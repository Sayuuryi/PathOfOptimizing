using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Otimizador.App.Controles;

// Mostra a árvore desenhada pelo próprio PoB: o app só repete as chamadas de desenho gravadas pelo motor
public sealed partial class ArvoreView : FrameworkElement
{
    private sealed class Nodo
    {
        public int Id;
        public double X, Y;
        public string Tipo = "";
        public string Nome = "";
        public string[] Texto = [];
        public bool Asc;
        public bool Alocado;
        // Joia do soquete e condições da configuração; viram linhas da dica só quando o mouse passa
        public JoiaVM? Joia;
        public CondicaoVM[] Condicoes = [];
        public string? Cluster;
        public JsonNode? Impacto;
        public string[] NaoCalcula = [];
    }

    // Comparação que o PoB faz na dica ("Allocating this node will give you"), pedida ao motor quando o mouse para
    public event Action<int>? NodoSobMouse;
    private int _comparacaoId = -1;
    private IReadOnlyList<(string Texto, Brush Cor)>? _comparacao;

    public void DefinirComparacao(int id, IReadOnlyList<(string Texto, Brush Cor)> linhas)
    {
        _comparacaoId = id;
        _comparacao = linhas;
        if (_sobMouse?.Id == id) RefazerDica();
    }

    private void RefazerDica()
    {
        if (_sobMouse is null) return;
        _textosDica = LinhasDaDica(_sobMouse, VisualTreeHelper.GetDpi(this).PixelsPerDip, _travadosIds.Contains(_sobMouse.Id),
            _comparacaoId == _sobMouse.Id ? _comparacao : null);
        DesenharDica();
    }

    private readonly List<Nodo> _nodos = new();
    private double _escala = 0.05;
    private Vector _deslocamento;
    private Point? _arrasteInicio;
    private Vector _deslocamentoInicio;
    private Nodo? _sobMouse;
    private Point _posMouse;
    private bool _precisaEnquadrar;

    // Pedaços do desenho do PoB por camada e região: só os visíveis vão para a tela
    private sealed record Pedaco(int Camada, Rect Limites, DrawingGroup Desenho);
    // Um desenho completo do PoB (árvore atual, um passo do guia...), pronto para mostrar
    // Limites = o que foi desenhado de fato (as ascendências ficam fora do quadrado da árvore do PoB)
    // Id identifica a cena nos ladrilhos; BaseId e Mudancas dizem o que mudou desde a cena usada de base (null = tudo)
    private sealed record Cena(List<Pedaco> Pedacos, double Lado, Rect Limites, BitmapSource? Fundo, Rect FundoTile,
        Dictionary<(int, int, int), Grupo> Grupos, int Id, int BaseId, List<Rect>? Mudancas);
    private static int _proximaCena;
    // Linhas do motor de um pedaço; pedaço com as mesmas linhas da cena anterior é reaproveitado sem remontar
    private sealed record Grupo(List<string> Linhas, Pedaco? Pedaco);

    // Uma chamada de desenho do PoB, lida da linha "camada tipo imagem r g b a números..." do motor
    private sealed class Cmd
    {
        public char T;
        public int I;
        public double R, G, B, A;
        public double[] P = [];
        public double[] Uv = [];
        public double H;
        public string Alinhar = "", Fonte = "", Texto = "";
    }
    private const double LadoRegiao = 2048;
    private static readonly object TravaDesenho = new();

    private readonly Dictionary<string, Cena> _cenas = new();
    private Cena? _cena;

    // Árvore inteira numa imagem de tamanho fixo, gerada em segundo plano, para quando ela está pequena na tela
    private const int LadoVisaoGeral = 4096;
    private BitmapSource? _visaoGeral;
    // Limites da cena da imagem de visão geral: a anterior continua na tela até a nova ficar pronta
    private Rect _limitesVisaoGeral;
    private int _geracao;

    // Nodos do passo do guia: anel vermelho (sai) e verde (entra)
    private List<Nodo> _marcasSai = new(), _marcasEntra = new(), _marcasTestando = new();
    private readonly Dictionary<int, Nodo> _porId = new();
    private static readonly Pen AnelTestando = Congelar(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)), 2) { DashStyle = DashStyles.Dot });
    private static readonly Pen AnelSai = Congelar(new Pen(new SolidColorBrush(Color.FromRgb(0xDD, 0x00, 0x22)), 3));
    private static readonly Pen AnelEntra = Congelar(new Pen(new SolidColorBrush(Color.FromRgb(0x33, 0xFF, 0x77)), 3));
    private static readonly Pen AnelSombra = Congelar(new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), 6));

    // Voo da câmera até os nodos do passo
    private readonly System.Diagnostics.Stopwatch _relogioVoo = new();
    private double _vooDuracao;
    private double _vooEscala0, _vooEscala1, _vooQueda;
    private Point _vooCentro0, _vooCentro1;
    private bool _voando;

    // Partes da área cobertas por painéis por cima da árvore; o enquadramento usa só o que sobra
    public Thickness Cobertura { get; set; }

    // Setas do teclado pedem o passo anterior/próximo do guia
    public event Action<int>? PassoPedido;

    private readonly DrawingVisual _camadaArvore = new();
    private readonly DrawingVisual _camadaDica = new();
    private bool _redesenharNoQuadro;

    private FormattedText? _textoAviso;
    private List<FormattedText> _textosDica = new();
    private string _mensagem = "Carregue uma build para ver a árvore.";

    private static readonly Brush Fundo = Congelar(new SolidColorBrush(Colors.Black));
    private static readonly Brush FundoDica = Congelar(new SolidColorBrush(Color.FromArgb(0xee, 0x16, 0x19, 0x21)));
    private static readonly Pen BordaDica = Congelar(new Pen(new SolidColorBrush(Color.FromRgb(0x5a, 0x4a, 0x2a)), 1));
    private static readonly Brush CorTitulo = Congelar(new SolidColorBrush(Color.FromRgb(0xd8, 0xb4, 0x5a)));
    private static readonly Brush CorTexto = Congelar(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0xff)));
    private static readonly Brush CorAviso = Congelar(new SolidColorBrush(Colors.Gainsboro));
    private static readonly Brush CorNaoCalcula = Congelar(new SolidColorBrush(Color.FromRgb(0xDD, 0x00, 0x22)));
    private static readonly Typeface Fonte = new("Segoe UI");
    private static readonly Dictionary<Color, Brush> Pinceis = new();

    private static T Congelar<T>(T f) where T : Freezable { f.Freeze(); return f; }

    [GeneratedRegex(@"\^(x[0-9A-Fa-f]{6}|\d)")]
    private static partial Regex CodigoDeCor();

    public ArvoreView()
    {
        ClipToBounds = true;
        Focusable = true;
        RenderOptions.SetBitmapScalingMode(_camadaArvore, BitmapScalingMode.HighQuality);
        _timerVisaoGeral = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(1200) };
        _timerVisaoGeral.Tick += (_, _) =>
        {
            _timerVisaoGeral.Stop();
            if (_cena is { } c) GerarVisaoGeral(c, ++_geracao);
        };
        AddVisualChild(_camadaArvore);
        AddVisualChild(_camadaDica);
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _camadaArvore : _camadaDica;

    // Posições e textos dos nodos, para a dica do mouse e o enquadramento
    public void Carregar(JsonNode arvore, bool enquadrar = true)
    {
        _nodos.Clear();
        foreach (var n in arvore["nodos"]!.AsArray().OfType<JsonObject>())
        {
            _nodos.Add(new Nodo
            {
                Id = (int?)n["id"] ?? 0,
                X = (double)n["x"]!,
                Y = (double)n["y"]!,
                Tipo = (string?)n["t"] ?? "Normal",
                Nome = (string?)n["n"] ?? "",
                Asc = (bool?)n["asc"] ?? false,
                Alocado = (bool?)n["a"] == true,
                Texto = n["sd"] is JsonArray sd ? sd.Select(s => ((string?)s ?? "").Trim()).Where(s => s.Length > 0).ToArray() : [],
                Joia = JoiaVM.De(n["j"]),
                Condicoes = CondicaoVM.Lista(n["c"]),
                Cluster = (string?)n["cl"],
                Impacto = n["ji"]?.DeepClone(),
                NaoCalcula = n["nc"] is JsonArray nc ? nc.Select(s => (string?)s ?? "").ToArray() : [],
            });
        }
        _porId.Clear();
        foreach (var n in _nodos) _porId[n.Id] = n;
        _sobMouse = null;
        _comparacaoId = -1;
        _travados = _nodos.Where(n => _travadosIds.Contains(n.Id)).ToList();
        if (enquadrar)
        {
            _precisaEnquadrar = true;
            Enquadrar();
        }
        DesenharDica();
    }

    public void DefinirMensagem(string texto)
    {
        _mensagem = texto;
        _textoAviso = null;
        DesenharDica();
    }

    public bool TemCena(string chave) => _cenas.ContainsKey(chave);

    public void LimparCenas()
    {
        _cenas.Clear();
        _cena = null;
        _visaoGeral = null;
        _ladrilhos.Clear();
        _geracao++;
        DesenharCamadaArvore();
    }

    // Monta a cena fora da thread da tela (desenhos congelados podem ir de uma thread para outra)
    public async Task GuardarCenaAsync(string chave, JsonNode d, bool mostrar)
    {
        var anterior = _cena;
        var cena = await Task.Run(() => { lock (TravaDesenho) return Montar(d, anterior); });
        _cenas[chave] = cena;
        if (mostrar) MostrarCena(chave);
    }

    public void MostrarCena(string chave)
    {
        if (!_cenas.TryGetValue(chave, out var cena) || ReferenceEquals(cena, _cena)) return;
        var velha = _cena;
        _cena = cena;
        InvalidarLadrilhos(velha, cena);
        // A imagem da árvore inteira é pesada: com a árvore pequena na tela vem já, senão quando as mudanças param
        if (_visaoGeral is null || UsandoVisaoGeral()) GerarVisaoGeral(cena, ++_geracao);
        else
        {
            _timerVisaoGeral.Stop();
            _timerVisaoGeral.Start();
        }
        DesenharCamadaArvore();
    }

    // Chamadas do PassiveTreeView:Draw do PoB, em coordenadas da árvore (a origem do PoB fica em lado/2)
    // Só os pedaços cujas linhas mudaram desde a cena anterior são montados de novo (clique num nodo muda poucos)
    private static Cena Montar(JsonNode d, Cena? anterior)
    {
        var lado = (double)d["lado"]!;
        var imagens = (d["imagens"] as JsonArray ?? []).Select(x => (string?)x ?? "").ToArray();
        var texto = (string?)d["linhas"] ?? "";
        BitmapSource? fundo = null;
        var tile = Rect.Empty;
        // Separa por (camada, região), que vêm no começo da linha; dentro de cada pedaço a ordem do PoB se mantém
        // Os números só são lidos nos pedaços que precisam ser montados
        var grupos = new Dictionary<(int, int, int), List<string>>();
        var primeiras = 0;
        foreach (var linha in texto.Split('\n'))
        {
            if (!Chave(linha, out var chave, out var inicio)) continue;
            // O fundo é uma das primeiras chamadas do PoB
            if (fundo is null && primeiras++ < 4 && Ler(linha[inicio..]) is { } f && EhFundo(f, imagens, lado, out fundo, out tile)) continue;
            if (!grupos.TryGetValue(chave, out var g)) grupos[chave] = g = new();
            g.Add(linha);
        }
        var deslocar = Congelar(new TranslateTransform(-lado / 2, -lado / 2));
        var pedacos = new List<Pedaco>(grupos.Count);
        var novos = new Dictionary<(int, int, int), Grupo>(grupos.Count);
        var mudancas = anterior is null ? null : new List<Rect>();
        var limites = Rect.Empty;
        foreach (var (chave, linhas) in grupos.OrderBy(g => g.Key))
        {
            Pedaco? pedaco;
            if (anterior is not null && anterior.Grupos.TryGetValue(chave, out var velho) && velho.Linhas.SequenceEqual(linhas))
            {
                pedaco = velho.Pedaco;
            }
            else
            {
                var g = new DrawingGroup();
                using (var dc = g.Open())
                {
                    dc.PushTransform(deslocar);
                    foreach (var linha in linhas)
                        if (Chave(linha, out _, out var inicio) && Ler(linha[inicio..]) is { } c) Repetir(dc, c, imagens);
                    dc.Pop();
                }
                // Sem suavização nas bordas dos triângulos, como no SimpleGraphic (evita a costura entre os dois)
                RenderOptions.SetEdgeMode(g, EdgeMode.Aliased);
                // Linhas finas reduzidas sem filtro viram pontilhado; o PoB filtra a textura como mipmap
                RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.HighQuality);
                g.Freeze();
                pedaco = g.Bounds.IsEmpty ? null : new Pedaco(chave.Item1, g.Bounds, g);
            }
            if (mudancas is not null && (anterior is null || !anterior.Grupos.TryGetValue(chave, out var v0) || !ReferenceEquals(v0.Pedaco, pedaco)))
            {
                // Só a área das chamadas que entraram ou saíram (um clique muda poucas), não o pedaço inteiro
                if (anterior is not null && anterior.Grupos.TryGetValue(chave, out var v1))
                {
                    var velhas = v1.Linhas.ToHashSet();
                    var atuais = linhas.ToHashSet();
                    foreach (var l in linhas.Where(l => !velhas.Contains(l)).Concat(v1.Linhas.Where(l => !atuais.Contains(l))))
                        if (AreaDaLinha(l, lado) is { } r) mudancas.Add(r);
                }
                else if (pedaco is not null) mudancas.Add(pedaco.Limites);
            }
            novos[chave] = new Grupo(linhas, pedaco);
            if (pedaco is null) continue;
            pedacos.Add(pedaco);
            limites.Union(pedaco.Limites);
        }
        if (limites.IsEmpty) limites = new Rect(-lado / 2, -lado / 2, lado, lado);
        // Pedaço que existia e sumiu também conta como mudança
        if (mudancas is not null && anterior is not null)
            foreach (var (chave, g) in anterior.Grupos)
                if (!novos.ContainsKey(chave) && g.Pedaco is not null) mudancas.Add(g.Pedaco.Limites);
        return new Cena(pedacos, lado, limites, fundo, tile, novos, Interlocked.Increment(ref _proximaCena), anterior?.Id ?? 0, mudancas);
    }

    // Área que uma chamada ocupa, em coordenadas da cena (com folga para borda e brilho)
    private static Rect? AreaDaLinha(string linha, double lado)
    {
        if (!Chave(linha, out _, out var inicio) || Ler(linha[inicio..]) is not { } c || c.P.Length < 2) return null;
        var p = c.P;
        double x0, y0, x1, y1;
        switch (c.T)
        {
            case 'i' when p.Length == 4:
                (x0, y0, x1, y1) = (Math.Min(p[0], p[0] + p[2]), Math.Min(p[1], p[1] + p[3]), Math.Max(p[0], p[0] + p[2]), Math.Max(p[1], p[1] + p[3]));
                break;
            case 'q' when p.Length == 8:
                x0 = Math.Min(Math.Min(p[0], p[2]), Math.Min(p[4], p[6]));
                x1 = Math.Max(Math.Max(p[0], p[2]), Math.Max(p[4], p[6]));
                y0 = Math.Min(Math.Min(p[1], p[3]), Math.Min(p[5], p[7]));
                y1 = Math.Max(Math.Max(p[1], p[3]), Math.Max(p[5], p[7]));
                break;
            default:
                // Texto: tamanho não conhecido aqui; folga larga
                (x0, y0, x1, y1) = (p[0] - 400, p[1] - 100, p[0] + 400, p[1] + 100);
                break;
        }
        return new Rect(x0 - lado / 2 - 8, y0 - lado / 2 - 8, x1 - x0 + 16, y1 - y0 + 16);
    }

    // "camada rx ry resto": só os três inteiros do começo; inicio = onde o resto começa
    private static bool Chave(string linha, out (int, int, int) chave, out int inicio)
    {
        chave = default;
        inicio = 0;
        var span = linha.AsSpan();
        var a = span.IndexOf(' ');
        if (a < 0) return false;
        var b = span[(a + 1)..].IndexOf(' ') + a + 1;
        if (b <= a) return false;
        var c = span[(b + 1)..].IndexOf(' ') + b + 1;
        if (c <= b) return false;
        if (!int.TryParse(span[..a], out var camada) || !int.TryParse(span[(a + 1)..b], out var rx) || !int.TryParse(span[(b + 1)..c], out var ry)) return false;
        chave = (camada, rx, ry);
        inicio = c + 1;
        return true;
    }

    // "tipo imagem r g b a números..." (o texto, se houver, vai no fim)
    private static Cmd? Ler(string linha)
    {
        var partes = linha.Split(' ');
        if (partes.Length < 6 || partes[0].Length != 1) return null;
        var c = new Cmd { T = partes[0][0] };
        _ = int.TryParse(partes[1], out c.I);
        c.R = Num(partes[2]);
        c.G = Num(partes[3]);
        c.B = Num(partes[4]);
        c.A = Num(partes[5]);
        switch (c.T)
        {
            case 'i' when partes.Length >= 14:
                c.P = [Num(partes[6]), Num(partes[7]), Num(partes[8]), Num(partes[9])];
                c.Uv = [Num(partes[10]), Num(partes[11]), Num(partes[12]), Num(partes[13])];
                break;
            case 'q' when partes.Length >= 22:
                c.P = new double[8];
                c.Uv = new double[8];
                for (var k = 0; k < 8; k++)
                {
                    c.P[k] = Num(partes[6 + k]);
                    c.Uv[k] = Num(partes[14 + k]);
                }
                break;
            case 's' when partes.Length >= 11:
                c.P = [Num(partes[6]), Num(partes[7])];
                c.H = Num(partes[8]);
                c.Alinhar = partes[9];
                c.Fonte = partes[10];
                c.Texto = string.Join(' ', partes, 11, partes.Length - 11);
                break;
            default:
                return null;
        }
        return c;
    }

    private static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // Desenho congelado pode ir para outra thread: a imagem da árvore inteira sai sem travar a janela
    private void GerarVisaoGeral(Cena cena, int geracao)
    {
        var (pedacos, b) = (cena.Pedacos, cena.Limites);
        var t = new Thread(() =>
        {
            try
            {
                // Lado maior com 4096 px; o menor segue a proporção do desenho
                var e = EscalaVisaoGeral(b);
                var (w, h) = (Math.Max(1, (int)Math.Ceiling(b.Width * e)), Math.Max(1, (int)Math.Ceiling(b.Height * e)));
                var dv = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                using (var dc = dv.RenderOpen())
                {
                    dc.PushTransform(new MatrixTransform(e, 0, 0, e, -b.X * e, -b.Y * e));
                    // Pedaços congelados: podem ser desenhados nesta thread, na ordem das camadas
                    foreach (var p in pedacos) dc.DrawDrawing(p.Desenho);
                }
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                Dispatcher.BeginInvoke(() =>
                {
                    if (geracao != _geracao || !ReferenceEquals(cena, _cena)) return;
                    _visaoGeral = rtb;
                    _limitesVisaoGeral = b;
                    DesenharCamadaArvore();
                });
            }
            catch (Exception ex) when (ex is OutOfMemoryException or InvalidOperationException or ArgumentException)
            {
                // Sem a imagem, a árvore continua aparecendo pelos pedaços
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private static double EscalaVisaoGeral(Rect b) => LadoVisaoGeral / Math.Max(b.Width, b.Height);

    // Fundo repetido (como o PoB cobre a janela), a imagem da árvore inteira por baixo e os ladrilhos visíveis por cima
    private void DesenharCamadaArvore()
    {
        using var dc = _camadaArvore.RenderOpen();
        var tela = new Rect(0, 0, Math.Max(ActualWidth, 1), Math.Max(ActualHeight, 1));
        if (_cena is not { } cena) return;
        if (cena.Fundo is not null)
        {
            var t = cena.FundoTile;
            var pincel = new ImageBrush(cena.Fundo)
            {
                TileMode = TileMode.Tile,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(t.X * _escala + _deslocamento.X, t.Y * _escala + _deslocamento.Y, t.Width * _escala, t.Height * _escala),
            };
            pincel.Freeze();
            dc.DrawRectangle(pincel, null, tela);
        }
        if (_visaoGeral is not null)
        {
            var b = _limitesVisaoGeral;
            dc.DrawImage(_visaoGeral, new Rect(b.X * _escala + _deslocamento.X, b.Y * _escala + _deslocamento.Y, b.Width * _escala, b.Height * _escala));
        }
        if (!UsandoVisaoGeral()) DesenharLadrilhos(dc, cena, tela);
        Aneis(dc, _travados, AnelTravado);
        Aneis(dc, _marcasSai, AnelSai);
        Aneis(dc, _marcasEntra, AnelEntra);
        Aneis(dc, _marcasTestando, AnelTestando);
    }

    private void Aneis(DrawingContext dc, List<Nodo> nodos, Pen caneta)
    {
        foreach (var n in nodos)
        {
            var c = new Point(n.X * _escala + _deslocamento.X, n.Y * _escala + _deslocamento.Y);
            var r = Math.Max(Raio(n) * _escala * 1.35, 9);
            dc.DrawEllipse(null, AnelSombra, c, r, r);
            dc.DrawEllipse(null, caneta, c, r, r);
        }
    }

    // Nodos protegidos pelo usuário (clique direito): anel dourado; o otimizador nunca os tira
    private HashSet<int> _travadosIds = new();
    private List<Nodo> _travados = new();
    private static readonly Pen AnelTravado = Congelar(new Pen(new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0x70)), 2) { DashStyle = DashStyles.Dash });

    public event Action<int>? NodoAlternado;

    // Clique esquerdo sem arrastar em cima de um nodo: tira ou coloca o ponto
    public event Action<int>? NodoClicado;

    public void DefinirTravados(IEnumerable<int> ids)
    {
        _travadosIds = ids.ToHashSet();
        _travados = _nodos.Where(n => _travadosIds.Contains(n.Id)).ToList();
        PedirRedesenho();
        RefazerDica();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (_sobMouse is { } n && n.Tipo is not ("ClassStart" or "AscendClassStart") && !n.Asc)
        {
            NodoAlternado?.Invoke(n.Id);
            e.Handled = true;
        }
    }

    private List<Nodo> Nodos(IEnumerable<int> ids) => ids.Select(i => _porId.GetValueOrDefault(i)).OfType<Nodo>().ToList();

    public void DefinirMarcas(IEnumerable<int> sai, IEnumerable<int> entra)
    {
        _marcasSai = Nodos(sai);
        _marcasEntra = Nodos(entra);
        PedirRedesenho();
    }

    // Nodos que a busca está medindo agora (anel pontilhado branco)
    public void DefinirTestando(IEnumerable<int> ids)
    {
        if (_marcasTestando.Count == 0 && !ids.Any()) return;
        _marcasTestando = Nodos(ids);
        PedirRedesenho();
    }

    public bool EstaAlocado(int id) => _porId.TryGetValue(id, out var n) && n.Alocado;

    public string TipoDoNodo(int id) => _porId.TryGetValue(id, out var n) ? n.Tipo : "";

    public HashSet<int> IdsAlocados() => _nodos.Where(n => n.Alocado).Select(n => n.Id).ToHashSet();

    // Depois de tirar ou colocar pontos à mão: só o estado dos nodos muda, sem refazer a lista
    public void AtualizarAlocados(IEnumerable<int> ids)
    {
        var alocados = ids.ToHashSet();
        foreach (var n in _nodos) n.Alocado = alocados.Contains(n.Id);
        RefazerDica();
    }

    // Esquece os desenhos guardados mas continua mostrando o atual até o novo chegar (a tela nunca fica preta)
    public void EsquecerCenas() => _cenas.Clear();

    // Leva a câmera até os nodos (ou à parte alocada, sem ids), num voo curto que se afasta e se aproxima
    public void IrPara(IReadOnlyCollection<int> ids, bool animar = true)
    {
        var alvo = ids.Count > 0 ? _nodos.Where(n => ids.Contains(n.Id)).ToList() : _nodos.Where(n => n.Alocado && !n.Asc).ToList();
        if (alvo.Count == 0 || ActualWidth < 10 || ActualHeight < 10) return;
        var folga = ids.Count > 0 ? 900 : 600;
        double minX = alvo.Min(n => n.X) - folga, maxX = alvo.Max(n => n.X) + folga;
        double minY = alvo.Min(n => n.Y) - folga, maxY = alvo.Max(n => n.Y) + folga;
        // Nunca mais perto que uma área de 3000 unidades: o passo fica com o entorno visível
        double w = Math.Max(maxX - minX, 3000), h = Math.Max(maxY - minY, 3000);
        var livreL = Math.Max(ActualWidth - Cobertura.Left - Cobertura.Right, 100);
        var livreA = Math.Max(ActualHeight - Cobertura.Top - Cobertura.Bottom, 100);
        var escala = Math.Clamp(Math.Min(livreL / w, livreA / h), 0.01, 1.5);
        // Centro da área livre levado para o centro da tela: desloca o alvo pela diferença
        var desvio = new Vector((Cobertura.Left - Cobertura.Right) / 2 / escala, (Cobertura.Top - Cobertura.Bottom) / 2 / escala);
        var centro = new Point((minX + maxX) / 2, (minY + maxY) / 2) - desvio;
        _precisaEnquadrar = false;
        if (!animar)
        {
            Posicionar(centro, escala);
            return;
        }
        _vooCentro0 = ParaMundo(new Point(ActualWidth / 2, ActualHeight / 2));
        _vooEscala0 = _escala;
        _vooCentro1 = centro;
        _vooEscala1 = escala;
        // Quanto mais longe, mais a câmera se afasta no meio do caminho
        var distTela = (centro - _vooCentro0).Length * Math.Min(_vooEscala0, escala) / Math.Max(ActualWidth, ActualHeight);
        _vooQueda = Math.Clamp(distTela * 0.6, 0, 0.55);
        _vooDuracao = 420 + Math.Min(distTela, 1.5) * 260;
        _relogioVoo.Restart();
        if (!_voando)
        {
            _voando = true;
            CompositionTarget.Rendering += Voar;
        }
    }

    private void Voar(object? sender, EventArgs e)
    {
        var t = Math.Min(1, _relogioVoo.Elapsed.TotalMilliseconds / _vooDuracao);
        var k = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        var log = Math.Log(_vooEscala0) + (Math.Log(_vooEscala1) - Math.Log(_vooEscala0)) * k;
        var escala = Math.Exp(log) * (1 - _vooQueda * Math.Sin(Math.PI * k));
        var centro = _vooCentro0 + (_vooCentro1 - _vooCentro0) * k;
        Posicionar(centro, escala);
        if (t >= 1) PararVoo();
    }

    private void PararVoo()
    {
        if (!_voando) return;
        _voando = false;
        CompositionTarget.Rendering -= Voar;
    }

    private void Posicionar(Point centro, double escala)
    {
        _escala = escala;
        _deslocamento = new Vector(ActualWidth / 2 - centro.X * escala, ActualHeight / 2 - centro.Y * escala);
        PedirRedesenho();
        if (_sobMouse is not null) DesenharDica();
    }

    // Zoom, arraste e mudanças pedem no máximo um redesenho por quadro da tela (só posiciona ladrilhos prontos)
    private void PedirRedesenho()
    {
        if (_redesenharNoQuadro) return;
        _redesenharNoQuadro = true;
        CompositionTarget.Rendering += AoRenderizar;
    }

    private void AoRenderizar(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= AoRenderizar;
        _redesenharNoQuadro = false;
        DesenharCamadaArvore();
    }

    // O PoB cobre a janela inteira com o fundo repetido; aqui ele vira um ladrilho em coordenadas da árvore
    private static bool EhFundo(Cmd c, string[] imagens, double lado, out BitmapSource? fundo, out Rect tile)
    {
        fundo = null;
        tile = Rect.Empty;
        var (uv, p, idx) = (c.Uv, c.P, c.I);
        if (c.T != 'i' || p.Length != 4 || uv.Length != 4 || idx < 1 || idx > imagens.Length) return false;
        if (!uv.Any(v => v < -0.001 || v > 1.001)) return false;
        double du = uv[2] - uv[0], dv = uv[3] - uv[1];
        if (du <= 0 || dv <= 0 || ArtePob.Arquivo(imagens[idx - 1]) is not { } img) return false;
        double tw = p[2] / du, th = p[3] / dv;
        fundo = img;
        tile = new Rect(p[0] - uv[0] * tw - lado / 2, p[1] - uv[1] * th - lado / 2, tw, th);
        return true;
    }

    private static void Repetir(DrawingContext dc, Cmd c, string[] imagens)
    {
        var col = Color.FromRgb(Byte(c.R), Byte(c.G), Byte(c.B));
        var alfa = Math.Clamp(c.A, 0, 1);
        if (alfa <= 0) return;
        var (p, uv, idx) = (c.P, c.Uv, c.I);
        var caminho = idx >= 1 && idx <= imagens.Length ? imagens[idx - 1] : null;
        if (alfa < 1) dc.PushOpacity(alfa);
        switch (c.T)
        {
            case 'i' when p.Length == 4:
                if (caminho is null) dc.DrawRectangle(Pincel(col), null, new Rect(p[0], p[1], Math.Max(0, p[2]), Math.Max(0, p[3])));
                else Imagem(dc, caminho, col, p, uv);
                break;
            case 'q' when p.Length == 8 && uv.Length == 8 && caminho is not null:
                Quad(dc, caminho, col, p, uv);
                break;
            case 's' when p.Length == 2:
                Texto(dc, c, col, p);
                break;
        }
        if (alfa < 1) dc.Pop();
    }

    private static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);

    private static Brush Pincel(Color c)
    {
        if (!Pinceis.TryGetValue(c, out var b)) Pinceis[c] = b = Congelar(new SolidColorBrush(c));
        return b;
    }

    // DrawImage do SimpleGraphic: coordenadas de textura invertidas espelham a imagem
    private static void Imagem(DrawingContext dc, string caminho, Color col, double[] p, double[] uv)
    {
        if (ArtePob.Arquivo(caminho) is not { } fonte || uv.Length < 4) return;
        if (uv.Any(v => v < -0.001 || v > 1.001))
        {
            TexturaRepetida(dc, caminho, col, p, uv);
            return;
        }
        double u1 = uv[0] * fonte.PixelWidth, v1 = uv[1] * fonte.PixelHeight, u2 = uv[2] * fonte.PixelWidth, v2 = uv[3] * fonte.PixelHeight;
        var r = Recorte(fonte, Math.Min(u1, u2), Math.Min(v1, v2), Math.Max(u1, u2), Math.Max(v1, v2));
        if (ArtePob.Recorte(caminho, r, col) is not { } img) return;
        var destino = new Rect(p[0], p[1], Math.Abs(p[2]), Math.Abs(p[3]));
        var espelhar = u2 < u1 || v2 < v1;
        if (espelhar)
            dc.PushTransform(new ScaleTransform(u2 < u1 ? -1 : 1, v2 < v1 ? -1 : 1, destino.X + destino.Width / 2, destino.Y + destino.Height / 2));
        dc.DrawImage(img, destino);
        if (espelhar) dc.Pop();
    }

    // Textura repetida (fundo da árvore): cada unidade de coordenada é uma cópia da imagem
    private static void TexturaRepetida(DrawingContext dc, string caminho, Color col, double[] p, double[] uv)
    {
        var du = uv[2] - uv[0];
        var dv = uv[3] - uv[1];
        if (Math.Abs(du) < 1e-9 || Math.Abs(dv) < 1e-9) return;
        var fonte = ArtePob.Arquivo(caminho)!;
        if (ArtePob.Recorte(caminho, new Int32Rect(0, 0, fonte.PixelWidth, fonte.PixelHeight), col) is not { } img) return;
        double tw = p[2] / du, th = p[3] / dv;
        var pincel = new ImageBrush(img)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(p[0] - uv[0] * tw, p[1] - uv[1] * th, tw, th),
        };
        pincel.Freeze();
        dc.DrawRectangle(pincel, null, new Rect(p[0], p[1], p[2], p[3]));
    }

    // DrawImageQuad do SimpleGraphic: dois triângulos (1-2-3 e 1-3-4) com a textura repetida além de 0..1
    private static void Quad(DrawingContext dc, string caminho, Color col, double[] p, double[] uv)
    {
        if (PincelRepetido(caminho, col) is not { } pincel) return;
        var fonte = ArtePob.Arquivo(caminho)!;
        Triangulo(dc, pincel, p, uv, fonte.PixelWidth, fonte.PixelHeight, 0, 1, 2);
        Triangulo(dc, pincel, p, uv, fonte.PixelWidth, fonte.PixelHeight, 0, 2, 3);
    }

    private static readonly Dictionary<(string, Color), ImageBrush?> PinceisRepetidos = new();

    private static ImageBrush? PincelRepetido(string caminho, Color col)
    {
        if (PinceisRepetidos.TryGetValue((caminho, col), out var pronto)) return pronto;
        ImageBrush? b = null;
        if (ArtePob.Arquivo(caminho) is { } fonte
            && ArtePob.Recorte(caminho, new Int32Rect(0, 0, fonte.PixelWidth, fonte.PixelHeight), col) is { } img)
        {
            b = new ImageBrush(img)
            {
                TileMode = TileMode.Tile,
                Stretch = Stretch.Fill,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, fonte.PixelWidth, fonte.PixelHeight),
            };
            b.Freeze();
        }
        PinceisRepetidos[(caminho, col)] = b;
        return b;
    }

    // Triângulo desenhado no espaço da textura e levado para a tela pela transformação afim dos três cantos
    private static void Triangulo(DrawingContext dc, Brush pincel, double[] p, double[] uv, double W, double H, int a, int b, int c)
    {
        Point ta = new(uv[2 * a] * W, uv[2 * a + 1] * H), tb = new(uv[2 * b] * W, uv[2 * b + 1] * H), tc = new(uv[2 * c] * W, uv[2 * c + 1] * H);
        double ax = tb.X - ta.X, ay = tb.Y - ta.Y, bx = tc.X - ta.X, by = tc.Y - ta.Y;
        double ex = p[2 * b] - p[2 * a], ey = p[2 * b + 1] - p[2 * a + 1];
        double gx = p[2 * c] - p[2 * a], gy = p[2 * c + 1] - p[2 * a + 1];
        var det = ax * by - ay * bx;
        if (Math.Abs(det) < 1e-9) return;
        var m11 = (ex * by - gx * ay) / det;
        var m21 = (gx * ax - ex * bx) / det;
        var m12 = (ey * by - gy * ay) / det;
        var m22 = (gy * ax - ey * bx) / det;
        var ox = p[2 * a] - (m11 * ta.X + m21 * ta.Y);
        var oy = p[2 * a + 1] - (m12 * ta.X + m22 * ta.Y);
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(ta, true, true);
            g.LineTo(tb, false, false);
            g.LineTo(tc, false, false);
        }
        geo.Freeze();
        dc.PushTransform(new MatrixTransform(m11, m12, m21, m22, ox, oy));
        dc.DrawGeometry(pincel, null, geo);
        dc.Pop();
    }

    private static Int32Rect Recorte(BitmapSource fonte, double x1, double y1, double x2, double y2)
    {
        var x = (int)Math.Clamp(Math.Floor(x1), 0, fonte.PixelWidth - 1);
        var y = (int)Math.Clamp(Math.Floor(y1), 0, fonte.PixelHeight - 1);
        var w = (int)Math.Clamp(Math.Ceiling(x2) - x, 1, fonte.PixelWidth - x);
        var h = (int)Math.Clamp(Math.Ceiling(y2) - y, 1, fonte.PixelHeight - y);
        return new Int32Rect(x, y, w, h);
    }

    // DrawString do PoB (ex.: frase da ascendência); a fonte Fontin do jogo não vem com o Windows
    private static void Texto(DrawingContext dc, Cmd c, Color col, double[] p)
    {
        var texto = CodigoDeCor().Replace(c.Texto, "");
        var altura = c.H;
        if (texto.Length == 0 || altura <= 0) return;
        var fonte = c.Fonte;
        var ft = new FormattedText(texto, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Georgia"), fonte.Contains("ITALIC") ? FontStyles.Italic : FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            altura, Pincel(col), 1.0);
        var x = c.Alinhar switch
        {
            "CENTER" or "CENTER_X" => p[0] - ft.Width / 2,
            "RIGHT" or "RIGHT_X" => p[0] - ft.Width,
            _ => p[0],
        };
        dc.DrawText(ft, new Point(x, p[1]));
    }

    // Raio de acerto do mouse, no tamanho das molduras do PoB
    private static double Raio(Nodo n) => n.Tipo switch
    {
        "Keystone" => 110,
        "Notable" or "Socket" => 77,
        "Mastery" => 70,
        "ClassStart" or "AscendClassStart" => 80,
        _ => 52,
    };

    // Ajusta o zoom para mostrar a parte alocada da árvore.
    public void Enquadrar()
    {
        var foco = _nodos.Where(n => n.Alocado && !n.Asc).ToList();
        if (foco.Count == 0) foco = _nodos;
        if (foco.Count == 0 || ActualWidth < 10 || ActualHeight < 10) return;
        _precisaEnquadrar = false;
        PararVoo();
        double minX = foco.Min(n => n.X) - 600, maxX = foco.Max(n => n.X) + 600;
        double minY = foco.Min(n => n.Y) - 600, maxY = foco.Max(n => n.Y) + 600;
        _escala = Math.Min(ActualWidth / (maxX - minX), ActualHeight / (maxY - minY));
        _deslocamento = new Vector(
            ActualWidth / 2 - (minX + maxX) / 2 * _escala,
            ActualHeight / 2 - (minY + maxY) / 2 * _escala);
        DesenharCamadaArvore();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        // A aba pode estar escondida quando a build carrega; enquadra quando ganhar tamanho
        if (_precisaEnquadrar || info.PreviousSize.Width < 10) Enquadrar();
        else PedirRedesenho();
        DesenharDica();
    }

    protected override void OnDpiChanged(DpiScale antigo, DpiScale novo)
    {
        base.OnDpiChanged(antigo, novo);
        _textoAviso = null;
        PedirRedesenho();
        DesenharDica();
    }

    // O elemento em si só pinta o preto de trás; nunca muda
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Fundo, null, new Rect(RenderSize));

    // Camada leve: aviso fixo e dica do nodo sob o mouse
    private void DesenharDica()
    {
        var ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _textoAviso ??= Formatar(_mensagem, 13, CorAviso, ppd);
        using var dc = _camadaDica.RenderOpen();
        dc.DrawRoundedRectangle(FundoDica, BordaDica, new Rect(8, 8, _textoAviso.Width + 16, _textoAviso.Height + 10), 4, 4);
        dc.DrawText(_textoAviso, new Point(16, 13));
        if (_sobMouse is null || _textosDica.Count == 0) return;
        var largura = _textosDica.Max(t => t.Width) + 16;
        var altura = _textosDica.Sum(t => t.Height) + 12;
        var x = Math.Max(4, Math.Min(_posMouse.X + 16, ActualWidth - largura - 4));
        var y = Math.Max(4, Math.Min(_posMouse.Y + 16, ActualHeight - altura - 4));
        dc.DrawRoundedRectangle(FundoDica, BordaDica, new Rect(x, y, largura, altura), 4, 4);
        var yy = y + 6;
        foreach (var t in _textosDica)
        {
            dc.DrawText(t, new Point(x + 8, yy));
            yy += t.Height;
        }
    }

    // Nome, texto do nodo, joia equipada (cor da raridade) e as condições da configuração do PoB
    private static List<FormattedText> LinhasDaDica(Nodo n, double ppd, bool travado, IReadOnlyList<(string Texto, Brush Cor)>? comparacao)
    {
        var r = new List<FormattedText> { Formatar(n.Nome, 14, CorTitulo, ppd) };
        if (!n.Asc && n.Tipo is not ("ClassStart" or "AscendClassStart"))
            r.Add(Formatar(Textos.T(travado ? "travadoSim" : "travadoDica"), 11, travado ? CorTitulo : CorAviso, ppd));
        r.AddRange(n.Texto.Select(t => Formatar(t, 12, CorTexto, ppd)));
        if (n.Cluster is { } cl) r.Add(Formatar(Textos.T("deCluster", cl), 12, CorAviso, ppd));
        if (n.Joia is { } j)
        {
            r.Add(Formatar(" ", 6, CorTexto, ppd));
            r.Add(Formatar(j.Nome, 14, j.Cor, ppd));
            r.AddRange(j.Mods.Select(m => Formatar(m, 12, CorTexto, ppd)));
            var impacto = Comparar.Impacto(n.Impacto);
            if (impacto.Count > 0)
            {
                r.Add(Formatar(" ", 6, CorTexto, ppd));
                r.Add(Formatar(Textos.T("joiaImpacto"), 12, CorAviso, ppd));
                r.AddRange(impacto.Select(v => Formatar("  " + v.Texto, 12, v.Cor, ppd)));
            }
        }
        else if (n.Tipo == "Socket")
        {
            r.Add(Formatar(Textos.T("soqueteVazio"), 12, CorAviso, ppd));
        }
        r.AddRange(n.Condicoes.Select(c => Formatar(c.Texto, 12, c.Cor, ppd)));
        if (n.NaoCalcula.Length > 0)
        {
            r.Add(Formatar(Textos.T("naoCalcula"), 12, CorNaoCalcula, ppd));
            r.AddRange(n.NaoCalcula.Select(t => Formatar("  " + t, 12, CorNaoCalcula, ppd)));
        }
        if (n.Tipo is "ClassStart" or "AscendClassStart") return r;
        r.Add(Formatar(" ", 6, CorTexto, ppd));
        if (comparacao is null) r.Add(Formatar(Textos.T("calculando"), 12, CorAviso, ppd));
        else r.AddRange(comparacao.Select(c => Formatar(c.Texto, c.Texto.EndsWith(':') ? 12 : 13, c.Cor, ppd)));
        return r;
    }

    private static FormattedText Formatar(string s, double tamanho, Brush cor, double ppd) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Fonte, tamanho, cor, ppd);

    private Point ParaMundo(Point tela) => new((tela.X - _deslocamento.X) / _escala, (tela.Y - _deslocamento.Y) / _escala);

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        PararVoo();
        var p = e.GetPosition(this);
        var mundo = ParaMundo(p);
        var fator = e.Delta > 0 ? 1.2 : 1 / 1.2;
        _escala = Math.Clamp(_escala * fator, 0.01, 1.5);
        _deslocamento = new Vector(p.X - mundo.X * _escala, p.Y - mundo.Y * _escala);
        PedirRedesenho();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (e.ClickCount == 2)
        {
            // Duplo clique no vazio enquadra; em cima de nodo o primeiro clique já editou
            if (_sobMouse is null) Enquadrar();
            return;
        }
        PararVoo();
        _arrasteInicio = e.GetPosition(this);
        _deslocamentoInicio = _deslocamento;
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var inicio = _arrasteInicio;
        _arrasteInicio = null;
        ReleaseMouseCapture();
        if (inicio is { } i && (e.GetPosition(this) - i).Length < 4 && _sobMouse is { } n && n.Tipo is not ("ClassStart" or "AscendClassStart"))
            NodoClicado?.Invoke(n.Id);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        _posMouse = e.GetPosition(this);
        if (_arrasteInicio is { } inicio)
        {
            _deslocamento = _deslocamentoInicio + (_posMouse - inicio);
            PedirRedesenho();
            return;
        }
        // Só conta como "em cima" dentro do nodo (mínimo de 6 px na tela quando a árvore está pequena)
        var mundo = ParaMundo(_posMouse);
        var minimo = 6 / _escala;
        Nodo? achado = null;
        var melhor = double.MaxValue;
        foreach (var n in _nodos)
        {
            var dx = n.X - mundo.X;
            var dy = n.Y - mundo.Y;
            var d = dx * dx + dy * dy;
            var r = Math.Max(Raio(n), minimo);
            if (d < r * r && d < melhor)
            {
                melhor = d;
                achado = n;
            }
        }
        if (achado != _sobMouse)
        {
            _sobMouse = achado;
            if (achado is null)
            {
                _textosDica = new();
                DesenharDica();
            }
            else
            {
                RefazerDica();
                if (achado.Tipo is not ("ClassStart" or "AscendClassStart")) NodoSobMouse?.Invoke(achado.Id);
            }
        }
        else if (achado is not null)
        {
            DesenharDica();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var passo = e.Key switch { Key.Left or Key.Up or Key.PageUp => -1, Key.Right or Key.Down or Key.PageDown or Key.Space => 1, _ => 0 };
        if (passo == 0 || PassoPedido is null) return;
        PassoPedido(passo);
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_sobMouse is null) return;
        _sobMouse = null;
        DesenharDica();
    }
}
