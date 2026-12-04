using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Otimizador.App.Servicos;

// Conversa com o Motor.exe por JSON, uma mensagem por linha
public sealed class MotorCliente : IDisposable
{
    private Process? _processo;
    private int _proximoId;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pendentes = new();
    private TaskCompletionSource<JsonNode> _pronto = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _umComandoPorVez = new(1, 1);

    // Eventos que o motor manda durante um cálculo (progresso, troca encontrada).
    public event Action<JsonNode>? EventoRecebido;
    public event Action<string>? LogRecebido;

    public string? PastaPob { get; set; }

    public async Task<JsonNode> IniciarAsync()
    {
        // O próprio .exe vira o motor num processo separado (o PoB roda isolado da janela)
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do programa desconhecido.");
        var info = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
            StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = AppContext.BaseDirectory,
        };
        info.ArgumentList.Add(Inicio.ArgMotor);
        info.ArgumentList.Add("--lua");
        info.ArgumentList.Add(Inicio.ExtrairScripts());
        if (!string.IsNullOrWhiteSpace(PastaPob))
        {
            info.ArgumentList.Add("--pob");
            info.ArgumentList.Add(PastaPob);
        }
        _pronto = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _processo = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o motor.");
        _processo.EnableRaisingEvents = true;
        _processo.Exited += (_, _) =>
        {
            var erro = new InvalidOperationException("O motor de cálculo foi encerrado.");
            _pronto.TrySetException(erro);
            foreach (var p in _pendentes.Values) p.TrySetException(erro);
            _pendentes.Clear();
        };
        _ = Task.Run(LerSaidaAsync);
        _ = Task.Run(LerErrosAsync);
        return await _pronto.Task;
    }

    private async Task LerSaidaAsync()
    {
        var leitor = _processo!.StandardOutput;
        string? linha;
        while ((linha = await leitor.ReadLineAsync()) is not null)
        {
            JsonNode? msg;
            try { msg = JsonNode.Parse(linha); }
            catch { LogRecebido?.Invoke(linha); continue; }
            if (msg is null) continue;
            var tipo = (string?)msg["tipo"];
            switch (tipo)
            {
                case "pronto":
                    _pronto.TrySetResult(msg);
                    break;
                case "erro_fatal":
                    _pronto.TrySetException(new InvalidOperationException((string?)msg["mensagem"] ?? "Erro no motor."));
                    break;
                case "resposta":
                    var id = msg["id"]?.ToString();
                    if (id is not null && _pendentes.TryRemove(id, out var tcs))
                    {
                        if ((bool?)msg["ok"] == true) tcs.TrySetResult(msg["dados"]);
                        else tcs.TrySetException(new MotorException((string?)msg["erro"] ?? "Erro desconhecido."));
                    }
                    break;
                default:
                    EventoRecebido?.Invoke(msg);
                    break;
            }
        }
    }

    private async Task LerErrosAsync()
    {
        var leitor = _processo!.StandardError;
        string? linha;
        while ((linha = await leitor.ReadLineAsync()) is not null)
            LogRecebido?.Invoke(linha);
    }

    // Envia um comando e espera a resposta. Os comandos rodam um de cada vez.
    public async Task<JsonNode?> EnviarAsync(string cmd, JsonObject? args = null)
    {
        if (_processo is null || _processo.HasExited) throw new InvalidOperationException("O motor não está rodando.");
        await _umComandoPorVez.WaitAsync();
        try
        {
            var id = Interlocked.Increment(ref _proximoId).ToString();
            var msg = args ?? new JsonObject();
            msg["cmd"] = cmd;
            msg["id"] = id;
            var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendentes[id] = tcs;
            // O motor pode ter fechado entre a checagem acima e o registro do pedido; sem isso a espera não acabaria
            if (_processo.HasExited && _pendentes.TryRemove(id, out _)) throw new InvalidOperationException("O motor de cálculo foi encerrado.");
            await _processo.StandardInput.WriteLineAsync(msg.ToJsonString());
            await _processo.StandardInput.FlushAsync();
            return await tcs.Task;
        }
        finally
        {
            _umComandoPorVez.Release();
        }
    }

    // Pede para parar o cálculo em andamento (não espera a fila).
    public void Cancelar()
    {
        if (_processo is null || _processo.HasExited) return;
        _processo.StandardInput.WriteLine("{\"cmd\":\"cancelar\"}");
        _processo.StandardInput.Flush();
    }

    public void Dispose()
    {
        try
        {
            if (_processo is { HasExited: false })
            {
                _processo.StandardInput.Close();
                if (!_processo.WaitForExit(1500)) _processo.Kill();
            }
        }
        catch { }
        _processo?.Dispose();
    }
}

public sealed class MotorException(string mensagem) : Exception(mensagem)
{
    // Primeira linha da mensagem, sem o rastreamento interno do Lua.
    public string Resumo => Message.Split('\n')[0];
}
