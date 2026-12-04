using System.Windows;
using System.Windows.Controls;

namespace Otimizador.App.Controles;

// Caixas em colunas como nas abas Calcs e Configuration do PoB: cada caixa vai para a coluna mais baixa
// (as largas ocupam várias colunas), aproveitando a tela antes de precisar de rolagem
public sealed class PainelColunas : Panel
{
    public static readonly DependencyProperty LarguraColunaProperty = DependencyProperty.Register(
        nameof(LarguraColuna), typeof(double), typeof(PainelColunas),
        new FrameworkPropertyMetadata(300.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ColunasProperty = DependencyProperty.RegisterAttached(
        "Colunas", typeof(int), typeof(PainelColunas),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    // Esticar: as colunas dividem a largura toda em vez de deixar sobra à direita
    public static readonly DependencyProperty EsticarProperty = DependencyProperty.Register(
        nameof(Esticar), typeof(bool), typeof(PainelColunas),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public bool Esticar
    {
        get => (bool)GetValue(EsticarProperty);
        set => SetValue(EsticarProperty, value);
    }

    public double LarguraColuna
    {
        get => (double)GetValue(LarguraColunaProperty);
        set => SetValue(LarguraColunaProperty, value);
    }

    public static int GetColunas(DependencyObject o) => (int)o.GetValue(ColunasProperty);
    public static void SetColunas(DependencyObject o, int v) => o.SetValue(ColunasProperty, v);

    private const double Espaco = 8;
    private Rect[] _posicoes = [];

    private int QuantasColunas(double largura) =>
        double.IsInfinity(largura) ? 4 : Math.Max(1, (int)((largura + Espaco) / (LarguraColuna + Espaco)));

    protected override Size MeasureOverride(Size disponivel)
    {
        var n = QuantasColunas(disponivel.Width);
        var coluna = Esticar && !double.IsInfinity(disponivel.Width) ? Math.Max(LarguraColuna, (disponivel.Width - (n - 1) * Espaco) / n) : LarguraColuna;
        var alturas = new double[n];
        _posicoes = new Rect[InternalChildren.Count];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var filho = InternalChildren[i];
            var span = Math.Clamp(GetColunas(filho), 1, n);
            var largura = span * coluna + (span - 1) * Espaco;
            filho.Measure(new Size(largura, double.PositiveInfinity));
            // Coluna inicial onde a caixa fica mais alta na tela (menor topo entre as colunas que ela cobre)
            var melhor = 0;
            var topo = double.MaxValue;
            for (var c = 0; c + span <= n; c++)
            {
                var t = 0.0;
                for (var k = c; k < c + span; k++) t = Math.Max(t, alturas[k]);
                if (t < topo - 0.5)
                {
                    topo = t;
                    melhor = c;
                }
            }
            _posicoes[i] = new Rect(melhor * (coluna + Espaco), topo, largura, filho.DesiredSize.Height);
            for (var k = melhor; k < melhor + span; k++) alturas[k] = topo + filho.DesiredSize.Height + Espaco;
        }
        var w = n * coluna + (n - 1) * Espaco;
        return new Size(double.IsInfinity(disponivel.Width) ? w : Math.Min(w, disponivel.Width), alturas.DefaultIfEmpty(0).Max());
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < InternalChildren.Count && i < _posicoes.Length; i++) InternalChildren[i].Arrange(_posicoes[i]);
        return final;
    }
}
