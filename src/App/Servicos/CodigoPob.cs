using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Otimizador.App.Servicos;

// Códigos do PoB são XML com zlib em base64; os sites são os de Modules/BuildSiteTools.lua
public static partial class CodigoPob
{
    private static readonly (string Nome, Regex Padrao, string Download)[] Sites =
    [
        ("Maxroll", new Regex(@"maxroll\.gg/poe/pob/(\S+)"), "https://maxroll.gg/poe/api/pob/{0}"),
        ("pob.codes", new Regex(@"pob\.codes/b/([^?\s]+)"), "https://api.pob.codes/{0}/raw"),
        ("pobb.in", new Regex(@"pobb\.in/(\S+)"), "https://pobb.in/pob/{0}"),
        ("poe.ninja", new Regex(@"poe\.ninja/(?:poe1/)?pob/(\w+)"), "https://poe.ninja/poe1/pob/raw/{0}"),
        ("Pastebin", new Regex(@"pastebin\.com/(?:raw/)?(\w+)"), "https://pastebin.com/raw/{0}"),
        ("Rentry", new Regex(@"rentry\.co/(\w+)"), "https://rentry.co/paste/{0}/raw"),
        ("poedb", new Regex(@"poedb\.tw/pob/(\S+)"), "https://poedb.tw/pob/{0}/raw"),
    ];

    private static readonly HttpClient Http = CriarHttp();

    private static HttpClient CriarHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OtimizadorArvorePoE/1.0");
        return http;
    }

    public static string Decodificar(string codigo)
    {
        var limpo = codigo.Trim().Replace('-', '+').Replace('_', '/');
        limpo = Regex.Replace(limpo, @"\s+", "");
        while (limpo.Length % 4 != 0) limpo += "=";
        byte[] bytes;
        try { bytes = Convert.FromBase64String(limpo); }
        catch (FormatException) { throw new FormatException("Isso não parece um código do Path of Building."); }
        using var entrada = new MemoryStream(bytes);
        using var zlib = new ZLibStream(entrada, CompressionMode.Decompress);
        using var leitor = new StreamReader(zlib, Encoding.UTF8);
        var xml = leitor.ReadToEnd();
        if (!xml.Contains("<PathOfBuilding")) throw new FormatException("O código não contém uma build do Path of Building.");
        return xml;
    }

    public static string Codificar(string xml)
    {
        using var saida = new MemoryStream();
        using (var zlib = new ZLibStream(saida, CompressionLevel.Optimal, true))
            zlib.Write(Encoding.UTF8.GetBytes(xml));
        return Convert.ToBase64String(saida.ToArray()).Replace('+', '-').Replace('/', '_');
    }

    // Aceita um código, um link de site de builds ou o próprio XML. Devolve o XML.
    public static async Task<string> ObterXmlAsync(string entrada)
    {
        var texto = entrada.Trim();
        if (texto.StartsWith('<')) return texto;
        if (texto.StartsWith("http", StringComparison.OrdinalIgnoreCase) || texto.Contains(".com/") || texto.Contains(".in/"))
        {
            foreach (var (nome, padrao, download) in Sites)
            {
                var m = padrao.Match(texto);
                if (!m.Success) continue;
                var url = string.Format(download, m.Groups[1].Value.TrimEnd('/'));
                string corpo;
                try { corpo = await Http.GetStringAsync(url); }
                catch (Exception e) { throw new InvalidOperationException($"Não foi possível baixar a build do {nome}: {e.Message}"); }
                return Decodificar(corpo);
            }
            throw new InvalidOperationException("Site não reconhecido. Aceitos: pobb.in, pastebin, poe.ninja, pob.codes, maxroll, rentry, poedb.");
        }
        return Decodificar(texto);
    }
}
