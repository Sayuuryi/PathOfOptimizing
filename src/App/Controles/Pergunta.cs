using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Otimizador.App.Controles;

// Janela pequena que pede um nome (salvar, renomear, duplicar), no mesmo visual escuro do app
public static class Pergunta
{
    public static string? Texto(Window dono, string titulo, string rotulo, string inicial)
    {
        var caixa = new TextBox { Text = inicial, Margin = new Thickness(0, 6, 0, 0), MinWidth = 360 };
        var ok = new Button { Content = Textos.T("ok"), IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 6, 0) };
        var cancelar = new Button { Content = Textos.T("cancelar"), IsCancel = true, MinWidth = 80 };
        var botoes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        botoes.Children.Add(ok);
        botoes.Children.Add(cancelar);
        var corpo = new StackPanel { Margin = new Thickness(14) };
        corpo.Children.Add(new TextBlock { Text = rotulo, TextWrapping = TextWrapping.Wrap });
        corpo.Children.Add(caixa);
        corpo.Children.Add(botoes);
        var janela = new Window
        {
            Title = titulo,
            Owner = dono,
            Content = corpo,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Brushes.Black,
            Foreground = Brushes.White,
            FontFamily = dono.FontFamily,
        };
        ok.Click += (_, _) => janela.DialogResult = true;
        janela.Loaded += (_, _) =>
        {
            caixa.Focus();
            caixa.SelectAll();
        };
        caixa.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) janela.DialogResult = true;
        };
        return janela.ShowDialog() == true && caixa.Text.Trim().Length > 0 ? caixa.Text.Trim() : null;
    }
}
