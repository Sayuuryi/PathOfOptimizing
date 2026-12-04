using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Otimizador.App.Servicos;

// Mesmos endereços da aba Import do PoB; exige a aba de personagens do perfil pública
public static class ContaPoe
{
    private const string Site = "https://www.pathofexile.com/";
    private static readonly HttpClient Http = CriarHttp();

    private static HttpClient CriarHttp()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("OtimizadorArvorePoE/1.0");
        return http;
    }

    public record Personagem(string Nome, string Classe, string Liga, int Nivel, JsonObject Dados);

    private static string NormalizarConta(string conta)
    {
        var c = Regex.Replace(conta.Trim(), @"\s+", "");
        // Aceita "Nome-1234" e "Nome#1234", como o PoB.
        return Regex.Replace(c, @"^(.*)[#\-](\d{4})$", "$1#$2");
    }

    private static string Codificar(string texto) => Uri.EscapeDataString(texto);

    private static async Task<string> BaixarAsync(string url)
    {
        using var resp = await Http.GetAsync(url);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidOperationException("O perfil está privado ou a conta não existe. Deixe a aba de personagens pública no site do PoE.");
        if (resp.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("Conta não encontrada. Confira o nome e os 4 números depois do #.");
        if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            throw new InvalidOperationException("O site do PoE pediu para esperar um pouco (muitas consultas). Tente de novo em 1 minuto.");
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync();
    }

    // Lista os personagens e devolve também o nome da conta como o site grava (maiúsculas importam).
    public static async Task<(string Conta, List<Personagem> Personagens)> ListarAsync(string conta, string realm = "pc")
    {
        var nome = NormalizarConta(conta);
        if (!Regex.IsMatch(nome, @"#\d{4}$"))
            throw new InvalidOperationException("Use o nome da conta com o # e os 4 números, por exemplo: MinhaConta#1234.");
        var corpo = await BaixarAsync($"{Site}character-window/get-characters?accountName={Codificar(nome)}&realm={realm}");
        var lista = JsonNode.Parse(corpo) as JsonArray ?? throw new InvalidOperationException("Resposta inesperada do site do PoE.");

        // O site ignora maiúsculas na lista, mas não nas outras consultas: o PoB pega o nome certo pelo perfil.
        try
        {
            var perfil = await BaixarAsync($"{Site}account/view-profile/{Codificar(nome)}");
            var m = Regex.Match(perfil, @"/view-profile/([^/""]+)/characters");
            if (m.Success) nome = NormalizarConta(Uri.UnescapeDataString(m.Groups[1].Value));
        }
        catch { /* mantém o nome digitado */ }

        var personagens = lista.OfType<JsonObject>()
            .Select(p => new Personagem(
                (string?)p["name"] ?? "?",
                (string?)p["class"] ?? "?",
                (string?)p["league"] ?? "?",
                (int?)p["level"] ?? 0,
                p))
            .OrderByDescending(p => p.Nivel)
            .ToList();
        return (nome, personagens);
    }

    public static async Task<(JsonNode Itens, JsonNode Passivas)> BaixarPersonagemAsync(string conta, string personagem, string realm = "pc")
    {
        var nome = NormalizarConta(conta);
        var baseUrl = $"accountName={Codificar(nome)}&character={Codificar(personagem)}&realm={realm}";
        var itens = await BaixarAsync($"{Site}character-window/get-items?{baseUrl}");
        var passivas = await BaixarAsync($"{Site}character-window/get-passive-skills?{baseUrl}");
        if (itens.Trim() == "false" || passivas.Trim() == "false")
            throw new InvalidOperationException("O site do PoE não devolveu os dados do personagem.");
        return (JsonNode.Parse(itens)!, JsonNode.Parse(passivas)!);
    }
}
