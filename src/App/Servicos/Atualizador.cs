using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Otimizador.App.Servicos;

// Atualização automática pelas releases do GitHub: baixa o .exe novo, confere o SHA-256 e troca o arquivo
public static class Atualizador
{
    public const string Repositorio = "Sayuuryi/PathOfOptimizing";
    private const string NomeExe = "PathOfOptimizing.exe";

    private static readonly HttpClient Http = CriarHttp();

    private static HttpClient CriarHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("PathOfOptimizing-Updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    public sealed record Versao(Version Numero, string Tag, string UrlExe, string? Sha256, long Tamanho);

    public static Version Atual => Normalizar(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    public static string TextoAtual => $"{Atual.Major}.{Atual.Minor}.{Atual.Build}";

    private static Version Normalizar(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    // A última release publicada, se for mais nova que esta e tiver o .exe anexado
    public static async Task<Versao?> ProcurarAsync(CancellationToken ct = default)
    {
        var json = JsonNode.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repositorio}/releases/latest", ct));
        var tag = (string?)json?["tag_name"] ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var numero) || Normalizar(numero) <= Atual) return null;
        var asset = (json?["assets"] as JsonArray ?? []).OfType<JsonObject>()
            .FirstOrDefault(a => string.Equals((string?)a["name"], NomeExe, StringComparison.OrdinalIgnoreCase));
        if (asset is null || (string?)asset["browser_download_url"] is not { } url) return null;
        var digest = (string?)asset["digest"];
        var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
        return new Versao(Normalizar(numero), tag, url, sha, (long?)asset["size"] ?? 0);
    }

    private static string Exe => Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do programa desconhecido.");

    // Baixa ao lado do .exe atual e confere o SHA-256; nada é trocado ainda
    public static async Task BaixarAsync(Versao v, IProgress<double>? progresso, CancellationToken ct = default)
    {
        var novo = Exe + ".new";
        using (var resp = await Http.GetAsync(v.UrlExe, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? v.Tamanho;
            await using var origem = await resp.Content.ReadAsStreamAsync(ct);
            await using var destino = File.Create(novo);
            var buffer = new byte[1 << 16];
            long lidos = 0;
            int n;
            while ((n = await origem.ReadAsync(buffer, ct)) > 0)
            {
                await destino.WriteAsync(buffer.AsMemory(0, n), ct);
                lidos += n;
                if (total > 0) progresso?.Report((double)lidos / total);
            }
        }
        if (v.Sha256 is not null)
        {
            await using var f = File.OpenRead(novo);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            if (!hash.Equals(v.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(novo);
                throw new InvalidDataException("O arquivo baixado não confere com o SHA-256 da release.");
            }
        }
    }

    // Desistiu de instalar agora: o arquivo baixado sai
    public static void DescartarDownload()
    {
        try
        {
            if (File.Exists(Exe + ".new")) File.Delete(Exe + ".new");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // O Windows deixa renomear o .exe em uso: o novo assume o nome e abre; quem chama fecha o app depois
    public static void TrocarEAbrir()
    {
        var exe = Exe;
        var novo = exe + ".new";
        var velho = exe + ".old";
        if (File.Exists(velho)) File.Delete(velho);
        File.Move(exe, velho);
        try
        {
            File.Move(novo, exe);
        }
        catch
        {
            // Sem conseguir pôr o novo no lugar, o antigo volta
            File.Move(velho, exe);
            throw;
        }
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
    }

    // Sobra da versão anterior depois de uma atualização
    public static void LimparSobras()
    {
        try
        {
            if (Environment.ProcessPath is { } exe)
            {
                if (File.Exists(exe + ".old")) File.Delete(exe + ".old");
                if (File.Exists(exe + ".new")) File.Delete(exe + ".new");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // O processo antigo pode ainda estar fechando; fica para a próxima vez
        }
    }
}
