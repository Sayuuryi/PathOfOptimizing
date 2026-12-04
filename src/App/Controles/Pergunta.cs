using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Otimizador.App.Controles;

// Janelas pequenas (nome, confirmação, mensagem) no mesmo visual do aviso do canto, no lugar da MessageBox do Windows
public static class Pergunta
{
    // Mesma escala da janela principal, para o texto não ficar menor que o resto
    public static double Escala { get; set; } = 1;

    private static Brush Recurso(string chave, Brush padrao) => Application.Current?.TryFindResource(chave) as Brush ?? padrao;

    private static (Window Janela, StackPanel Corpo, StackPanel Botoes) Montar(Window? dono, string titulo, bool erro)
    {
        var cor = erro ? Recurso("Vermelho", Brushes.IndianRed) : Recurso("Aviso", Brushes.Orange);
        var corpo = new StackPanel { Margin = new Thickness(16, 12, 16, 14), MaxWidth = 520 };
        corpo.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.Bold, FontSize = 14, Foreground = cor, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        var botoes = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var janela = new Window
        {
            Title = titulo,
            Owner = dono,
            Content = new Border { BorderBrush = cor, BorderThickness = new Thickness(1), Background = Brushes.Black, Child = corpo, LayoutTransform = new ScaleTransform(Escala, Escala) },
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            WindowStartupLocation = dono is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = dono is null,
            Background = Brushes.Black,
            Foreground = Brushes.White,
            FontFamily = dono?.FontFamily ?? SystemFonts.MessageFontFamily,
            FontSize = 13,
        };
        // Mesmo DPI ampliado da janela principal, para a caixa também não borrar
        janela.SourceInitialized += (_, _) =>
        {
            if (Escala == 1 || PresentationSource.FromVisual(janela)?.CompositionTarget is not { } alvo) return;
            var dpi = alvo.TransformToDevice.M11 * Escala;
            VisualTreeHelper.SetRootDpi(janela, new DpiScale(dpi, dpi));
            TextOptions.SetTextFormattingMode(janela, TextFormattingMode.Ideal);
        };
        // Sem barra de título: arrasta pelo corpo e Esc fecha
        corpo.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) janela.DragMove();
        };
        return (janela, corpo, botoes);
    }

    private static Button Botao(string texto, bool principal)
    {
        var b = new Button { Content = texto, MinWidth = 84, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 2, 10, 2) };
        if (principal && Application.Current?.TryFindResource("BotaoPrincipal") is Style s) b.Style = s;
        return b;
    }

    public static string? Texto(Window dono, string titulo, string rotulo, string inicial)
    {
        var (janela, corpo, botoes) = Montar(dono, titulo, erro: false);
        var caixa = new TextBox { Text = inicial, Margin = new Thickness(0, 6, 0, 0), MinWidth = 380 };
        var ok = Botao(Textos.T("ok"), principal: true);
        ok.IsDefault = true;
        var cancelar = Botao(Textos.T("cancelar"), principal: false);
        cancelar.IsCancel = true;
        botoes.Children.Add(ok);
        botoes.Children.Add(cancelar);
        corpo.Children.Add(new TextBlock { Text = rotulo, TextWrapping = TextWrapping.Wrap });
        corpo.Children.Add(caixa);
        corpo.Children.Add(botoes);
        ok.Click += (_, _) => janela.DialogResult = true;
        janela.Loaded += (_, _) =>
        {
            caixa.Focus();
            caixa.SelectAll();
        };
        return janela.ShowDialog() == true && caixa.Text.Trim().Length > 0 ? caixa.Text.Trim() : null;
    }

    // Sim/Não; o padrão (Enter) é a resposta segura quando a ação apaga ou escreve por cima
    public static bool Confirmar(Window dono, string titulo, string texto, string sim, string nao)
    {
        var (janela, corpo, botoes) = Montar(dono, titulo, erro: false);
        var bSim = Botao(sim, principal: true);
        var bNao = Botao(nao, principal: false);
        bNao.IsCancel = true;
        bNao.IsDefault = true;
        botoes.Children.Add(bSim);
        botoes.Children.Add(bNao);
        corpo.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap });
        corpo.Children.Add(botoes);
        bSim.Click += (_, _) => janela.DialogResult = true;
        return janela.ShowDialog() == true;
    }

    // Várias saídas; a primeira é o botão principal e a última vale para Esc e fechar
    public static int Escolher(Window dono, string titulo, string texto, params string[] opcoes)
    {
        var (janela, corpo, botoes) = Montar(dono, titulo, erro: false);
        var escolha = opcoes.Length - 1;
        // Mais de duas saídas com texto longo não cabem lado a lado: uma embaixo da outra, largura inteira
        var empilhar = opcoes.Length > 3 || opcoes.Sum(o => o.Length) > 44;
        if (empilhar)
        {
            botoes.Orientation = Orientation.Vertical;
            botoes.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        for (var i = 0; i < opcoes.Length; i++)
        {
            var indice = i;
            var b = Botao(opcoes[i], principal: i == 0);
            if (i == opcoes.Length - 1) b.IsCancel = true;
            if (empilhar) b.Margin = new Thickness(0, i == 0 ? 0 : 6, 0, 0);
            b.Click += (_, _) =>
            {
                escolha = indice;
                janela.DialogResult = true;
            };
            botoes.Children.Add(b);
        }
        corpo.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap });
        corpo.Children.Add(botoes);
        return janela.ShowDialog() == true ? escolha : opcoes.Length - 1;
    }

    public static void Mensagem(Window? dono, string titulo, string texto, bool erro = false)
    {
        var (janela, corpo, botoes) = Montar(dono, titulo, erro);
        var ok = Botao(Textos.T("ok"), principal: true);
        ok.IsDefault = true;
        ok.IsCancel = true;
        botoes.Children.Add(ok);
        corpo.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap });
        corpo.Children.Add(botoes);
        janela.ShowDialog();
    }
}
