using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Otimizador.App.Controles;

// Texto com os códigos de cor do PoB (^xRRGGBB e ^0..^9) virando trechos coloridos num TextBlock
public static partial class TextoPob
{
    public static readonly DependencyProperty TextoProperty = DependencyProperty.RegisterAttached(
        "Texto", typeof(string), typeof(TextoPob), new PropertyMetadata(null, AoMudar));

    public static string? GetTexto(DependencyObject o) => (string?)o.GetValue(TextoProperty);
    public static void SetTexto(DependencyObject o, string? v) => o.SetValue(TextoProperty, v);

    // Mesmas cores de ^0..^9 do SimpleGraphic
    private static readonly Brush[] Digitos =
    [
        Cores.Hex("#000000"), Cores.Hex("#FF0000"), Cores.Hex("#00FF00"), Cores.Hex("#0000FF"), Cores.Hex("#FFFF00"),
        Cores.Hex("#FF00FF"), Cores.Hex("#00FFFF"), Cores.Hex("#FFFFFF"), Cores.Hex("#B3B3B3"), Cores.Hex("#666666"),
    ];

    [GeneratedRegex(@"\^(x[0-9A-Fa-f]{6}|\d)")]
    private static partial Regex Codigo();

    public static string Limpar(string? s) => Codigo().Replace(s ?? "", "");

    private static void AoMudar(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBlock tb) return;
        tb.Inlines.Clear();
        var s = e.NewValue as string ?? "";
        Brush? cor = null;
        var pos = 0;
        foreach (Match m in Codigo().Matches(s))
        {
            if (m.Index > pos) tb.Inlines.Add(Trecho(s[pos..m.Index], cor));
            var c = m.Groups[1].Value;
            cor = c[0] == 'x' ? Cores.Hex("#" + c[1..]) : Digitos[c[0] - '0'];
            pos = m.Index + m.Length;
        }
        if (pos < s.Length) tb.Inlines.Add(Trecho(s[pos..], cor));
    }

    private static Run Trecho(string t, Brush? cor)
    {
        var r = new Run(t);
        if (cor is not null) r.Foreground = cor;
        return r;
    }
}
