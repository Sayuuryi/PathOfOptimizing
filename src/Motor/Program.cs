using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Otimizador.Motor;

// Roda o PoB instalado sem interface: comandos JSON no stdin, respostas no stdout, logs no stderr

Console.InputEncoding = new UTF8Encoding(false);
var saida = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
Host.Saida = saida;

var pastaPob = LerArg(args, "--pob") ?? Host.DetectarPob();
if (pastaPob is null || !File.Exists(Path.Combine(pastaPob, "Launch.lua")))
{
    Host.Escrever(new { tipo = "erro_fatal", mensagem = "Path of Building Community não encontrado. Informe a pasta com --pob." });
    return 2;
}

// No .exe único o app extrai os scripts e passa a pasta; rodando sozinho, ficam ao lado do Motor.exe
var pastaMotor = LerArg(args, "--lua") ?? Path.Combine(AppContext.BaseDirectory, "lua");
var pastaUsuario = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OtimizadorArvorePoE", "pob-usuario");
Directory.CreateDirectory(pastaUsuario);

var relogio = Stopwatch.StartNew();
Host.Relogio = relogio;

// O PoB lê os próprios arquivos com caminhos relativos
Directory.SetCurrentDirectory(pastaPob);
Host.SetDllDirectory(pastaPob);
Lua.Carregar(pastaPob);

var L = Lua.luaL_newstate();
Lua.luaL_openlibs(L);
unsafe
{
    Lua.RegistrarFuncao(L, "__host_inflate", &Host.Inflate);
    Lua.RegistrarFuncao(L, "__host_deflate", &Host.Deflate);
    Lua.RegistrarFuncao(L, "__host_tempo", &Host.Tempo);
    Lua.RegistrarFuncao(L, "__host_log", &Host.Log);
    Lua.RegistrarFuncao(L, "__host_evento", &Host.Evento);
    Lua.RegistrarFuncao(L, "__host_cancelado", &Host.Cancelado);
}
Lua.DefinirGlobal(L, "MOTOR_DIR", pastaMotor.Replace('\\', '/'));
Lua.DefinirGlobal(L, "POB_DIR", pastaPob.Replace('\\', '/'));
Lua.DefinirGlobal(L, "USER_DIR", pastaUsuario.Replace('\\', '/'));

try
{
    Lua.ExecutarArquivo(L, Path.Combine(pastaMotor, "host.lua"));
}
catch (Exception e)
{
    Host.Escrever(new { tipo = "erro_fatal", mensagem = "Falha ao iniciar o Path of Building: " + e.Message });
    return 3;
}

var versao = Lua.ChamarTexto(L, "Motor_Comando", "{\"cmd\":\"versao\"}");
Host.Log($"PoB carregado em {relogio.ElapsedMilliseconds} ms: {versao}");

// Teste pela linha de comando: carrega um XML e otimiza
var teste = LerArg(args, "--teste");
if (teste is not null)
{
    var xml = File.ReadAllText(teste);
    var cmd = JsonSerializer.Serialize(new { cmd = "carregar_xml", xml, nome = Path.GetFileNameWithoutExtension(teste) });
    saida.WriteLine(Lua.ChamarTexto(L, "Motor_Comando", cmd));
    var objetivo = LerArg(args, "--objetivo") ?? "dps";
    saida.WriteLine(Lua.ChamarTexto(L, "Motor_Comando", JsonSerializer.Serialize(new { cmd = "otimizar", objetivo })));
    return 0;
}

saida.WriteLine(JsonSerializer.Serialize(new { tipo = "pronto", versao = JsonDocument.Parse(versao).RootElement.GetProperty("dados") }));

// Thread separada para receber "cancelar" no meio de um cálculo longo
var fila = new BlockingCollection<string>();
var leitor = new Thread(() =>
{
    string? linha;
    while ((linha = Console.ReadLine()) is not null)
    {
        if (string.IsNullOrWhiteSpace(linha)) continue;
        // Só o comando de cancelar; um texto "cancelar" dentro de outro comando (nome de build) não conta
        if (linha.StartsWith("{\"cmd\":\"cancelar\"", StringComparison.Ordinal)) { Host.FlagCancelar = true; continue; }
        fila.Add(linha);
    }
    fila.CompleteAdding();
}) { IsBackground = true };
leitor.Start();

foreach (var linha in fila.GetConsumingEnumerable())
{
    Host.FlagCancelar = false;
    string resposta;
    try
    {
        resposta = Lua.ChamarTexto(L, "Motor_Comando", linha);
    }
    catch (Exception e)
    {
        string? id = null;
        try { using var doc = JsonDocument.Parse(linha); if (doc.RootElement.TryGetProperty("id", out var p)) id = p.ToString(); } catch { }
        resposta = JsonSerializer.Serialize(new { tipo = "resposta", id, ok = false, erro = e.Message });
    }
    saida.WriteLine(resposta);
}
return 0;

static string? LerArg(string[] args, string nome)
{
    var i = Array.IndexOf(args, nome);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

internal static unsafe class Host
{
    public static StreamWriter Saida = null!;
    public static Stopwatch Relogio = null!;
    public static volatile bool FlagCancelar;
    private static readonly object Trava = new();

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetDllDirectory(string caminho);

    public static string? DetectarPob()
    {
        var candidatos = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Path of Building Community"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Path of Building Community"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Path of Building Community"),
        };
        return candidatos.FirstOrDefault(c => File.Exists(Path.Combine(c, "Launch.lua")));
    }

    public static void Escrever(object obj)
    {
        lock (Trava) Saida.WriteLine(JsonSerializer.Serialize(obj));
    }

    public static void Log(string msg)
    {
        try { Console.Error.WriteLine(msg); } catch (IOException) { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Inflate(IntPtr L)
    {
        try
        {
            var dados = Lua.LerBytes(L, 1) ?? [];
            using var entrada = new MemoryStream(dados);
            Stream descomp = dados.Length > 1 && dados[0] == 0x1f && dados[1] == 0x8b
                ? new GZipStream(entrada, CompressionMode.Decompress)
                : new ZLibStream(entrada, CompressionMode.Decompress);
            using var saida = new MemoryStream();
            descomp.CopyTo(saida);
            descomp.Dispose();
            Lua.EmpilharBytes(L, saida.ToArray());
            return 1;
        }
        catch (Exception e)
        {
            Lua.lua_pushnil(L);
            Lua.EmpilharTexto(L, e.Message);
            return 2;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Deflate(IntPtr L)
    {
        try
        {
            var dados = Lua.LerBytes(L, 1) ?? [];
            var gzip = Lua.lua_toboolean(L, 2) != 0;
            using var saida = new MemoryStream();
            using (Stream comp = gzip
                ? new GZipStream(saida, CompressionLevel.Optimal, true)
                : new ZLibStream(saida, CompressionLevel.Optimal, true))
            {
                comp.Write(dados);
            }
            Lua.EmpilharBytes(L, saida.ToArray());
            return 1;
        }
        catch (Exception e)
        {
            Lua.lua_pushnil(L);
            Lua.EmpilharTexto(L, e.Message);
            return 2;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Tempo(IntPtr L)
    {
        Lua.lua_pushnumber(L, Relogio.ElapsedMilliseconds);
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Log(IntPtr L)
    {
        try { Log(Lua.LerTexto(L, 1) ?? ""); } catch (Exception) { }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Evento(IntPtr L)
    {
        // Exceção aqui atravessaria o código nativo do Lua e derrubaria o processo
        try
        {
            var json = Lua.LerTexto(L, 1) ?? "{}";
            lock (Trava) Saida.WriteLine(json);
        }
        catch (IOException) { }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Cancelado(IntPtr L)
    {
        Lua.lua_pushboolean(L, FlagCancelar ? 1 : 0);
        return 1;
    }
}
