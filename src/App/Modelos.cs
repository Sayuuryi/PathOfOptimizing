using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace Otimizador.App;

// Joia num soquete, com a cor de raridade do PoB (colorCodes do Data/Global.lua)
public sealed record JoiaVM(string Nome, Brush Cor, IReadOnlyList<string> Mods)
{
    public static JoiaVM? De(JsonNode? j)
    {
        if (j is null) return null;
        var cor = ((string?)j["raridade"])?.ToUpperInvariant() switch
        {
            "UNIQUE" or "RELIC" => Cores.Hex("#AF6025"),
            "RARE" => Cores.Hex("#FFFF77"),
            "MAGIC" => Cores.Hex("#8888FF"),
            _ => Cores.Hex("#C8C8C8"),
        };
        return new JoiaVM((string?)j["nome"] ?? "Joia", cor, (j["mods"] as JsonArray ?? []).Select(m => (string?)m ?? "").ToList());
    }
}

// Uma camada do ícone: pedaço do arquivo original do PoB, no tamanho relativo que o PoB usa
public sealed record CamadaVM(ImageSource Imagem, double Largura, double Altura);

// Efeito do nodo que só vale com uma opção da configuração do PoB (Fortified, Leeching, inimigo Chilled...)
public sealed record CondicaoVM(string Texto, Brush Cor, bool Ativa, string Rotulo)
{
    public static CondicaoVM[] Lista(JsonNode? lista) => (lista as JsonArray ?? []).OfType<JsonObject>().Select(c =>
    {
        var rotulo = (string?)c["rotulo"] ?? (string?)c["condicao"] ?? "?";
        var ativa = (bool?)c["ativa"] == true;
        var negada = (bool?)c["negada"] == true;
        var chave = (negada, ativa) switch
        {
            (false, true) => "condicaoLigada",
            (false, false) => "condicaoDesligada",
            (true, true) => "condicaoNegOk",
            (true, false) => "condicaoNegLigada",
        };
        return new CondicaoVM(Textos.T(chave, rotulo), ativa ? Cores.Hex("#33FF77") : Cores.Hex("#FF9922"), ativa, rotulo);
    }).ToArray();
}

public sealed record NodoVM(int Id, string Nome, string Tipo, IReadOnlyList<string> Linhas, IReadOnlyList<CamadaVM> Icone, JoiaVM? Joia, bool SoqueteVazio,
    IReadOnlyList<CondicaoVM> Condicoes, IReadOnlyList<VariacaoVM> Impacto, bool ValeZero, string? Cluster, IReadOnlyList<string> NaoCalcula)
{
    public bool TemNaoCalcula => NaoCalcula.Count > 0;
    public const double LadoIcone = 40;

    public static NodoVM De(JsonNode n)
    {
        return new((int?)n["id"] ?? 0, (string?)n["nome"] ?? "?", (string?)n["tipo"] ?? "",
            (n["texto"] as JsonArray ?? []).Select(t => ((string?)t ?? "").Trim()).Where(t => t.Length > 0).ToList(),
            Camadas(n["icone"] as JsonArray), JoiaVM.De(n["joia"]), (bool?)n["soqueteVazio"] == true, CondicaoVM.Lista(n["condicoes"]),
            Comparar.Impacto(n["impacto"]), (bool?)n["valeZero"] == true, (string?)n["cluster"] is { } c ? Textos.T("deCluster", c) : null,
            (n["naoCalcula"] as JsonArray ?? []).Select(t => (string?)t ?? "").ToList());
    }

    // Ícone e moldura vêm dos arquivos do PoB (só leitura); a maior camada ocupa o quadro todo
    private static List<CamadaVM> Camadas(JsonArray? lista)
    {
        var dados = (lista ?? []).OfType<JsonObject>().Select(c => (
            Img: Controles.ArtePob.Recorte((string?)c["arquivo"] ?? "",
                new System.Windows.Int32Rect((int?)c["x"] ?? 0, (int?)c["y"] ?? 0, (int?)c["w"] ?? 0, (int?)c["h"] ?? 0), Colors.White),
            W: (double?)c["largura"] ?? 0, H: (double?)c["altura"] ?? 0)).Where(c => c.Img is not null && c.W > 0 && c.H > 0).ToList();
        if (dados.Count == 0) return [];
        var k = LadoIcone / dados.Max(c => Math.Max(c.W, c.H));
        return dados.Select(c => new CamadaVM(c.Img!, c.W * k, c.H * k)).ToList();
    }

    public bool Destaque => Tipo is "Notable" or "Keystone";
    // Cores do colorCodes do PoB: keystone em RARE, notável em amarelo claro, maestria em lilás
    public Brush CorNome => Tipo switch
    {
        "Keystone" => Cores.Hex("#FFFF77"),
        "Notable" => Cores.Hex("#E0E070"),
        "Mastery" => Cores.Hex("#CBA5F1"),
        "Socket" => Cores.Hex("#88FFFF"),
        _ => Cores.Hex("#FFFFFF"),
    };
}

// Variação de uma stat numa troca, já formatada
public sealed record VariacaoVM(string Texto, Brush Cor);

public sealed record TrocaVM(int Numero, IReadOnlyList<NodoVM> Remover, IReadOnlyList<NodoVM> Adicionar,
    IReadOnlyList<VariacaoVM> Variacoes, string Pontos)
{
    public bool TemRemocao => Remover.Count > 0;
    public string Resumo => string.Join(" · ", Variacoes.Select(v => v.Texto));
}

public static class Cores
{
    private static readonly Dictionary<string, Brush> Cache = new();

    public static Brush Hex(string hex)
    {
        if (Cache.TryGetValue(hex, out var b)) return b;
        b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return Cache[hex] = b;
    }
}

// Linha da barra de stats do PoB: rótulo e valor com os códigos de cor do PoB, diferença desde o original
public sealed record StatLinha(string Rotulo, string Valor, string Delta, Brush CorDelta, bool Sep, bool Destaque, string? Dica);

// Um passo do guia: 0 = árvore original, 1..n = trocas, n+1 = resultado final; Painel = barra lateral do PoB naquele ponto
public sealed record PassoVM(int Indice, string Rotulo, string Titulo, Brush CorTitulo, string Sub, TrocaVM? Troca, JsonNode? Stats,
    JsonArray? Painel, string? Alerta = null)
{
    public bool EhOriginal => Indice == 0;
    public bool EhFinal => Troca is null && Indice > 0;
}

public sealed record BuildLocal(string Nome, string Pasta, string Caminho)
{
    public override string ToString() => string.IsNullOrEmpty(Pasta) ? Nome : $"{Pasta} / {Nome}";
}

public sealed record OpcaoObjetivo(string Id, string Rotulo, string Descricao)
{
    public override string ToString() => Rotulo;
}

// Variações das stats principais entre dois momentos (troca, passo, joia); o objetivo vem primeiro
public static class Comparar
{
    // Pontos = chance em %, mostrada em pontos
    public static readonly (string Chave, string Rotulo, bool Pontos)[] Stats =
    [
        ("dps", "vDps", false), ("fulldps", "vFull", false), ("ehp", "vEhp", false), ("maxhit", "vMaxhit", false),
        ("vida", "vVida", false), ("es", "vEs", false), ("ward", "vWard", false), ("mana", "vMana", false),
        ("manaLivre", "vManaLivre", false), ("regenMana", "vRegen", false), ("armadura", "vArmadura", false),
        ("evasao", "vEvasao", false), ("bloqueio", "vBloqueio", true), ("bloqueioMagia", "vBloqMagia", true),
        ("supressao", "vSupressao", true), ("resFogo", "vResFogo", true), ("resFrio", "vResFrio", true),
        ("resRaio", "vResRaio", true), ("resCaos", "vResCaos", true),
        ("raio", "vRaioArea", false), ("projeteis", "vProjeteis", false), ("corrente", "vCorrente", false), ("perfura", "vPerfura", false),
    ];

    public static List<VariacaoVM> Variacoes(JsonNode antes, JsonNode depois, string? objetivo, bool comResistencias = false)
    {
        var verde = Cores.Hex("#33FF77");
        var vermelho = Cores.Hex("#DD0022");
        var r = new List<VariacaoVM>();
        foreach (var (chave, rotulo, pontos) in Stats.OrderBy(x => x.Chave == objetivo || (objetivo == "equilibrado" && x.Chave is "dps" or "ehp") ? 0 : 1))
        {
            if (!comResistencias && chave.StartsWith("res")) continue;
            var a = (double?)antes[chave] ?? 0;
            var d = (double?)depois[chave] ?? 0;
            if (pontos)
            {
                if (Math.Abs(d - a) < 0.5) continue;
                r.Add(new VariacaoVM($"{Textos.T(rotulo)} {(d > a ? "+" : "")}{d - a:0}", d > a ? verde : vermelho));
            }
            else
            {
                if (a == 0 && d == 0 || a != 0 && Math.Abs(d / a - 1) < 0.0005) continue;
                // Número exato e a porcentagem: "Hit Pool +5,123 (+10.5%)"
                var diff = d - a;
                var numero = (diff >= 0 ? "+" : "") + Formatar.Compacto(diff, Math.Abs(diff) < 10 ? 1 : 0);
                r.Add(new VariacaoVM($"{Textos.T(rotulo)} {numero} ({Formatar.Percentual(a, d)})", d > a ? verde : vermelho));
            }
        }
        return r;
    }

    // Impacto da joia vindo do motor: lista de {k, a = sem a joia, d = com ela}
    public static List<VariacaoVM> Impacto(JsonNode? lista)
    {
        if (lista is not JsonArray arr) return [];
        var antes = new JsonObject();
        var depois = new JsonObject();
        foreach (var x in arr.OfType<JsonObject>())
        {
            var k = (string?)x["k"] ?? "";
            antes[k] = (double?)x["a"] ?? 0;
            depois[k] = (double?)x["d"] ?? 0;
        }
        return Variacoes(antes, depois, "dps", comResistencias: true);
    }

    // Impacto já em texto curto para a dica da árvore e o detalhe do passo
    public static string Resumo(IReadOnlyList<VariacaoVM> v) => string.Join(" · ", v.Select(x => x.Texto));
}

public static partial class Formatar
{
    // Mesma regra em toda a tela: milhões como 1.02M, milhares sem casas (48,843), pequenos com as casas do PoB
    public static string Compacto(double v, int casas)
    {
        var a = Math.Abs(v);
        var c = System.Globalization.CultureInfo.InvariantCulture;
        if (a >= 1e9) return (v / 1e9).ToString("0.##", c) + "B";
        if (a >= 1e6) return (v / 1e6).ToString("0.##", c) + "M";
        if (a >= 1000) return v.ToString("#,0", c);
        if (a >= 100) return v.ToString("0", c);
        return v.ToString("0." + new string('#', Math.Max(0, casas)), c);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(\^x[0-9A-Fa-f]{6}|\^\d)|(-?\d[\d,]*(?:\.\d+)?)")]
    private static partial System.Text.RegularExpressions.Regex NumeroOuCor();

    // Reescreve só o primeiro número do texto do PoB (os códigos de cor e o resto ficam iguais)
    public static string ValorPob(string texto)
    {
        var feito = false;
        return NumeroOuCor().Replace(texto, m =>
        {
            if (feito || m.Groups[1].Success) return m.Value;
            feito = true;
            var bruto = m.Value.Replace(",", "");
            if (!double.TryParse(bruto, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return m.Value;
            var casas = bruto.Contains('.') ? bruto.Length - bruto.IndexOf('.') - 1 : 0;
            return Compacto(v, casas);
        });
    }

    public static string Numero(double v)
    {
        var a = Math.Abs(v);
        if (a >= 1e9) return (v / 1e9).ToString("0.##") + " B";
        if (a >= 1e6) return (v / 1e6).ToString("0.##") + " M";
        if (a >= 1e4) return (v / 1e3).ToString("0.#") + " k";
        return v.ToString("#,0");
    }

    public static string Percentual(double antes, double depois)
    {
        if (antes == 0) return depois == 0 ? "0%" : Textos.T("novo");
        var p = (depois / antes - 1) * 100;
        return (p >= 0 ? "+" : "") + p.ToString("0.0") + "%";
    }
}

public static class BuildsDoPob
{
    public static string PastaPadrao =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Path of Building", "Builds");

    public static List<BuildLocal> Listar(string pasta)
    {
        if (!Directory.Exists(pasta)) return [];
        return Directory.EnumerateFiles(pasta, "*.xml", SearchOption.AllDirectories)
            .Select(c => new BuildLocal(
                Path.GetFileNameWithoutExtension(c),
                Path.GetRelativePath(pasta, Path.GetDirectoryName(c)!) is "." ? "" : Path.GetRelativePath(pasta, Path.GetDirectoryName(c)!),
                c))
            .OrderBy(b => b.Pasta).ThenBy(b => b.Nome)
            .ToList();
    }
}
