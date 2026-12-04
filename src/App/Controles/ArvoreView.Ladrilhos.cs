using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Otimizador.App.Controles;

// A árvore em ladrilhos de 512 px por nível de zoom, desenhados em segundo plano a partir dos pedaços do PoB.
// Zoom e arraste só posicionam imagens prontas; um clique redesenha só os ladrilhos que tocam o que mudou.
public sealed partial class ArvoreView
{
    private const int LadoLadrilho = 512;
    // Pixels por unidade da árvore em cada nível, de raiz de 2 em raiz de 2 (1/64 a 2): o nível usado nunca é ampliado
    // na tela e é reduzido no máximo 1,41 vez, por isso fica nítido de perto e de longe
    private static readonly double[] Niveis = Enumerable.Range(-12, 15).Select(k => Math.Pow(2, k / 2.0)).ToArray();
    private const int MaxLadrilhos = 180;

    private sealed class Ladrilho
    {
        public BitmapSource? Imagem;
        // Cena com que a imagem foi desenhada; diferente da atual = continua na tela até a nova ficar pronta
        public int CenaId = -1;
        public bool Pedido;
        public long Uso;
    }

    private readonly Dictionary<(int Nivel, int X, int Y), Ladrilho> _ladrilhos = new();
    private long _usoLadrilhos;
    // Ladrilhos que a tela mostra agora; trocado inteiro a cada quadro, lido pelas threads de desenho
    private volatile HashSet<(int, int, int)> _visiveisAgora = new();
    private readonly DispatcherTimer _timerVisaoGeral;

    // Threads fixas que desenham ladrilhos (RenderTargetBitmap precisa de STA)
    private static readonly BlockingCollection<Action> Fila = new();

    static ArvoreView()
    {
        var n = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        for (var i = 0; i < n; i++)
        {
            var t = new Thread(() =>
            {
                foreach (var tarefa in Fila.GetConsumingEnumerable()) tarefa();
            }) { IsBackground = true, Name = "Ladrilhos" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }

    private static Rect AreaDoLadrilho((int Nivel, int X, int Y) k)
    {
        var lado = LadoLadrilho / Niveis[k.Nivel];
        return new Rect(k.X * lado, k.Y * lado, lado, lado);
    }

    // Troca de cena (clique, passo do guia, desfazer): só os ladrilhos que tocam o que mudou são redesenhados;
    // os outros passam para a cena nova como estão. Tudo de novo só quando é outra árvore (outra build)
    private void InvalidarLadrilhos(Cena? velha, Cena nova)
    {
        if (velha is null || Diferencas(velha, nova) is not { } mudancas) return;
        foreach (var (k, l) in _ladrilhos)
        {
            if (l.CenaId != velha.Id) continue;
            var area = AreaDoLadrilho(k);
            if (!mudancas.Any(m => m.IntersectsWith(area))) l.CenaId = nova.Id;
        }
    }

    // Áreas das chamadas que entraram ou saíram entre duas cenas; null = desenho diferente demais para comparar
    private static List<Rect>? Diferencas(Cena velha, Cena nova)
    {
        if (velha.Lado != nova.Lado || !ReferenceEquals(velha.Fundo, nova.Fundo) && velha.Fundo is not null && nova.Fundo is not null && velha.FundoTile != nova.FundoTile) return null;
        var r = new List<Rect>();
        foreach (var (k, g) in nova.Grupos)
        {
            if (!velha.Grupos.TryGetValue(k, out var v))
            {
                if (g.Pedaco is not null) r.Add(g.Pedaco.Limites);
                continue;
            }
            if (ReferenceEquals(v.Pedaco, g.Pedaco) || v.Linhas.SequenceEqual(g.Linhas)) continue;
            var velhas = v.Linhas.ToHashSet();
            var atuais = g.Linhas.ToHashSet();
            foreach (var l in g.Linhas.Where(l => !velhas.Contains(l)).Concat(v.Linhas.Where(l => !atuais.Contains(l))))
                if (AreaDaLinha(l, nova.Lado) is { } a) r.Add(a);
        }
        foreach (var (k, v) in velha.Grupos)
            if (!nova.Grupos.ContainsKey(k) && v.Pedaco is not null) r.Add(v.Pedaco.Limites);
        return r;
    }

    // Borda do ladrilho arredondada para o pixel da tela: ladrilhos vizinhos encostam sem fresta
    private Rect NaTela(Rect mundo, double dpi)
    {
        double x0 = Math.Round((mundo.X * _escala + _deslocamento.X) * dpi) / dpi, y0 = Math.Round((mundo.Y * _escala + _deslocamento.Y) * dpi) / dpi;
        double x1 = Math.Round((mundo.Right * _escala + _deslocamento.X) * dpi) / dpi, y1 = Math.Round((mundo.Bottom * _escala + _deslocamento.Y) * dpi) / dpi;
        return new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    private void DesenharLadrilhos(DrawingContext dc, Cena cena, Rect tela)
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var alvo = _escala * dpi;
        var nivel = Array.FindIndex(Niveis, v => v >= alvo * 0.999);
        if (nivel < 0) nivel = Niveis.Length - 1;
        var lado = LadoLadrilho / Niveis[nivel];
        var mundo = Rect.Intersect(new Rect(ParaMundo(tela.TopLeft), ParaMundo(tela.BottomRight)), cena.Limites);
        var visiveis = new HashSet<(int, int, int)>();
        var pedir = new List<(int, int, int)>();
        if (!mundo.IsEmpty)
        {
            int x0 = (int)Math.Floor(mundo.X / lado), x1 = (int)Math.Floor(mundo.Right / lado);
            int y0 = (int)Math.Floor(mundo.Y / lado), y1 = (int)Math.Floor(mundo.Bottom / lado);
            for (var ty = y0; ty <= y1; ty++)
            for (var tx = x0; tx <= x1; tx++)
            {
                var k = (nivel, tx, ty);
                visiveis.Add(k);
                if (!_ladrilhos.TryGetValue(k, out var l)) _ladrilhos[k] = l = new Ladrilho();
                l.Uso = ++_usoLadrilhos;
                var area = AreaDoLadrilho(k);
                var naTela = NaTela(area, dpi);
                if (l.Imagem is not null) dc.DrawImage(l.Imagem, naTela);
                else DesenharSubstituto(dc, k, area, naTela, dpi);
                if (l.CenaId != cena.Id && !l.Pedido) pedir.Add(k);
            }
        }
        _visiveisAgora = visiveis;
        // Do centro da tela para fora
        var centro = ParaMundo(new Point(tela.Width / 2, tela.Height / 2));
        foreach (var k in pedir.OrderBy(k => (AreaDoLadrilho(k).TopLeft + new Vector(lado / 2, lado / 2) - centro).LengthSquared))
            PedirLadrilho(k, cena);
        Descartar(visiveis);
    }

    // Enquanto o ladrilho não fica pronto: o de um nível menos detalhado, ampliado e recortado no lugar dele
    private void DesenharSubstituto(DrawingContext dc, (int Nivel, int X, int Y) k, Rect area, Rect naTela, double dpi)
    {
        for (var n = k.Nivel - 1; n >= 0; n--)
        {
            var lado = LadoLadrilho / Niveis[n];
            var k2 = (n, (int)Math.Floor(area.X / lado), (int)Math.Floor(area.Y / lado));
            if (!_ladrilhos.TryGetValue(k2, out var l) || l.Imagem is null) continue;
            dc.PushClip(new RectangleGeometry(naTela));
            dc.DrawImage(l.Imagem, NaTela(AreaDoLadrilho(k2), dpi));
            dc.Pop();
            return;
        }
    }

    private void PedirLadrilho((int Nivel, int X, int Y) k, Cena cena)
    {
        var l = _ladrilhos[k];
        l.Pedido = true;
        var area = AreaDoLadrilho(k);
        var escala = Niveis[k.Nivel];
        var pedacos = cena.Pedacos;
        Fila.Add(() =>
        {
            // Saiu da tela antes da vez dele: nem desenha
            BitmapSource? img = null;
            if (_visiveisAgora.Contains(k))
            {
                try
                {
                    var dv = new DrawingVisual();
                    RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                    using (var dc = dv.RenderOpen())
                    {
                        dc.PushTransform(new MatrixTransform(escala, 0, 0, escala, -area.X * escala, -area.Y * escala));
                        foreach (var p in pedacos)
                            if (p.Limites.IntersectsWith(area)) dc.DrawDrawing(p.Desenho);
                    }
                    var rtb = new RenderTargetBitmap(LadoLadrilho, LadoLadrilho, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    rtb.Freeze();
                    img = rtb;
                }
                catch (Exception ex) when (ex is OutOfMemoryException or InvalidOperationException or ArgumentException)
                {
                    img = null;
                }
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
            {
                if (!_ladrilhos.TryGetValue(k, out var atual) || !ReferenceEquals(atual, l)) return;
                l.Pedido = false;
                if (img is null) return;
                // Desenho de uma cena que já saiu: ainda serve até o certo chegar, se não havia nada
                if (_cena is null || cena.Id != _cena.Id)
                {
                    if (l.Imagem is null) l.Imagem = img;
                }
                else
                {
                    l.Imagem = img;
                    l.CenaId = cena.Id;
                }
                PedirRedesenho();
            });
        });
    }

    // Memória limitada: os ladrilhos fora da tela usados há mais tempo saem primeiro
    private void Descartar(HashSet<(int, int, int)> visiveis)
    {
        if (_ladrilhos.Count <= MaxLadrilhos) return;
        foreach (var (k, _) in _ladrilhos.Where(p => !visiveis.Contains(p.Key) && !p.Value.Pedido).OrderBy(p => p.Value.Uso).Take(_ladrilhos.Count - MaxLadrilhos).ToList())
            _ladrilhos.Remove(k);
    }
}
