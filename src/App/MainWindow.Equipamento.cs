using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Otimizador.App.Controles;
using Otimizador.App.Servicos;
using static Otimizador.App.Textos;

namespace Otimizador.App;

// Abas Itens e Gemas: o que o PoB usa no cálculo, com as mesmas mudanças que as abas Items e Skills dele
public partial class MainWindow
{
    private bool _equipamentoSujo = true;
    private bool _montandoEquipamento;

    private static readonly Dictionary<string, string> CorDoTipo = new()
    {
        ["Physical"] = "#C8C8C8", ["Lightning"] = "#ADAA47", ["Cold"] = "#3F6DB3", ["Fire"] = "#B97123", ["Chaos"] = "#D02090",
        ["Bleed"] = "#C8C8C8", ["Ignite"] = "#B97123", ["Poison"] = "#D02090", ["Dot"] = "#C8C8C8",
    };

    // Recarrega a aba aberta quando a build ou o cálculo mudaram
    private async Task AtualizarEquipamentoAsync(bool forcar = false)
    {
        if (forcar) _equipamentoSujo = true;
        if (!_equipamentoSujo || _xmlOriginal is null || (AbaItens.IsChecked != true && AbaGemas.IsChecked != true)) return;
        _equipamentoSujo = false;
        try
        {
            if (AbaItens.IsChecked == true) MontarItens(await _motor.EnviarAsync("itens") as JsonObject ?? []);
            else MontarGemas(await _motor.EnviarAsync("gemas") as JsonObject ?? []);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            _equipamentoSujo = true;
            Registrar("Itens e gemas indisponíveis: " + ex.Message);
        }
    }

    private void MudarEquipamento(JsonObject args, string descricao)
    {
        if (_montandoEquipamento) return;
        _ = AplicarMudancaAsync("mudar_equipamento", args, T("equipAplicado", descricao), "erroEquip", "equipMudouOtimizada");
    }

    // Dica do PoB carregada só quando o mouse para em cima
    private void DicaDoPob(FrameworkElement alvo, Func<Task<JsonNode?>> carregar)
    {
        var pilha = new StackPanel { MaxWidth = 520 };
        pilha.Children.Add(new TextBlock { Text = "…", Foreground = Brushes.Gray });
        alvo.ToolTip = new ToolTip { Content = pilha, Background = Brushes.Black };
        ToolTipService.SetShowDuration(alvo, 60000);
        ToolTipService.SetInitialShowDelay(alvo, 250);
        var carregada = false;
        alvo.ToolTipOpening += async (_, _) =>
        {
            if (carregada) return;
            carregada = true;
            try
            {
                var r = await carregar();
                pilha.Children.Clear();
                foreach (var l in (r?["linhas"] as JsonArray ?? []).Select(x => (string?)x ?? ""))
                {
                    if (l.Length == 0)
                    {
                        pilha.Children.Add(new Border { Height = 1, Background = Cores.Hex("#404040"), Margin = new Thickness(0, 4, 0, 4) });
                        continue;
                    }
                    var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
                    TextoPob.SetTexto(tb, l);
                    pilha.Children.Add(tb);
                }
            }
            catch (Exception ex) when (ex is MotorException or InvalidOperationException)
            {
                carregada = false;
                pilha.Children.Clear();
                pilha.Children.Add(new TextBlock { Text = T("dicaIndisponivel"), Foreground = Brushes.Gray });
            }
        };
    }

    private static Brush CorPob(string codigo) =>
        codigo.Length == 8 && codigo.StartsWith("^x") ? Cores.Hex("#" + codigo[2..]) : Brushes.White;

    private static TextBlock Colorido(string textoPob, double tamanho = 13)
    {
        var tb = new TextBlock { FontSize = tamanho, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        TextoPob.SetTexto(tb, textoPob);
        return tb;
    }

    private ComboBox ComboDeConjuntos(JsonObject r, string chaveRotulo, string tipo)
    {
        var combo = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
        var ativo = (int?)r["conjunto"] ?? 1;
        foreach (var c in (r["conjuntos"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var item = new ComboBoxItem { Content = (string?)c["nome"] ?? "Default", Tag = (int?)c["id"] ?? 1 };
            combo.Items.Add(item);
            if ((int?)c["id"] == ativo) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: int id })
                MudarEquipamento(new JsonObject { ["tipo"] = tipo, ["id"] = id }, T(chaveRotulo) + ": " + ((ComboBoxItem)combo.SelectedItem).Content);
        };
        return combo;
    }

    private static FrameworkElement Linha(string rotulo, FrameworkElement campo, double larguraRotulo = 150)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(larguraRotulo) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tb = new TextBlock { Text = rotulo, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Silver };
        g.Children.Add(tb);
        Grid.SetColumn(campo, 1);
        g.Children.Add(campo);
        return g;
    }

    private static HeaderedContentControl Secao(string titulo, UIElement conteudo, Window dono) => new()
    {
        Header = titulo,
        Content = conteudo,
        Style = (Style)dono.FindResource("Secao"),
        Margin = new Thickness(0, 0, 0, 10),
    };

    private void MontarItens(JsonObject r)
    {
        _montandoEquipamento = true;
        ListaItens.Children.Clear();
        var itens = r["itens"] as JsonObject ?? [];
        string Nome(int id) => itens[id.ToString()]?["nome"] is { } n ? (string?)n ?? "?" : "?";
        string Cor(int id) => (string?)itens[id.ToString()]?["cor"] ?? "^7";

        if ((r["conjuntos"] as JsonArray)?.Count > 1)
            ListaItens.Children.Add(Secao(T("conjuntoItens"), Linha(T("conjuntoAtivo"), ComboDeConjuntos(r, "conjuntoItens", "conjunto_itens")), this));

        var equipamento = new StackPanel();
        var joias = new StackPanel();
        var soquetes = 0;
        foreach (var s in (r["slots"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var slot = (string?)s["slot"] ?? "";
            var rotulo = (bool?)s["arvore"] == true ? T("soquete", ++soquetes) : (string?)s["rotulo"] ?? slot;
            var atual = (int?)s["item"] ?? 0;
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            var nenhum = new ComboBoxItem { Content = T("nenhumItem"), Foreground = Brushes.Gray, Tag = 0 };
            combo.Items.Add(nenhum);
            combo.SelectedItem = nenhum;
            foreach (var id in (s["opcoes"] as JsonArray ?? []).Select(x => (int)x!))
            {
                var ci = new ComboBoxItem { Content = Nome(id), Foreground = CorPob(Cor(id)), Tag = id };
                // Fora do espaço, a dica do PoB já traz o que muda ao equipar
                DicaDoPob(ci, () => _motor.EnviarAsync("dica_item", new JsonObject { ["item"] = id, ["slot"] = slot }));
                combo.Items.Add(ci);
                if (id == atual) combo.SelectedItem = ci;
            }
            combo.Foreground = (combo.SelectedItem as ComboBoxItem)?.Foreground ?? Brushes.White;
            if (atual != 0) DicaDoPob(combo, () => _motor.EnviarAsync("dica_item", new JsonObject { ["item"] = atual, ["slot"] = slot }));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not ComboBoxItem { Tag: int id } || id == atual) return;
                MudarEquipamento(new JsonObject { ["tipo"] = "item", ["slot"] = slot, ["item"] = id }, rotulo + ": " + (id == 0 ? T("nenhumItem") : TextoPob.Limpar(Nome(id))));
            };
            FrameworkElement campo = combo;
            if (s["ativo"] is { } ativoNo)
            {
                // Frasco: a caixa liga o efeito dele no cálculo, como no PoB
                var chk = new CheckBox { IsChecked = (bool?)ativoNo == true, IsEnabled = atual != 0, Margin = new Thickness(0, 0, 8, 0), ToolTip = T("frascoAtivoDica") };
                chk.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "frasco", ["slot"] = slot, ["ativo"] = chk.IsChecked == true },
                    rotulo + ": " + T(chk.IsChecked == true ? "ligado" : "desligado"));
                var dp = new DockPanel();
                DockPanel.SetDock(chk, Dock.Left);
                dp.Children.Add(chk);
                dp.Children.Add(combo);
                campo = dp;
            }
            ((bool?)s["arvore"] == true ? joias : equipamento).Children.Add(Linha(rotulo, campo));
        }
        ListaItens.Children.Add(Secao(T("equipamento"), equipamento, this));
        if (joias.Children.Count > 0) ListaItens.Children.Add(Secao(T("joiasArvore"), joias, this));
        _montandoEquipamento = false;
    }

    private void MontarGemas(JsonObject r)
    {
        _montandoEquipamento = true;
        ListaGemas.Children.Clear();
        var grupos = (r["grupos"] as JsonArray ?? []).OfType<JsonObject>().ToList();

        if ((r["conjuntos"] as JsonArray)?.Count > 1)
            ListaGemas.Children.Add(Secao(T("conjuntoSkills"), Linha(T("conjuntoAtivo"), ComboDeConjuntos(r, "conjuntoSkills", "conjunto_skills")), this));

        // Skill principal, como na barra lateral do PoB: grupo, skill do grupo e parte da skill
        var principal = new StackPanel();
        var indicePrincipal = (int?)r["principal"] ?? 1;
        var comboGrupo = new ComboBox();
        foreach (var g in grupos)
        {
            var ci = new ComboBoxItem { Content = (string?)g["rotulo"], Tag = (int?)g["indice"] ?? 1 };
            comboGrupo.Items.Add(ci);
            if ((int?)g["indice"] == indicePrincipal) comboGrupo.SelectedItem = ci;
        }
        comboGrupo.SelectionChanged += (_, _) =>
        {
            if (comboGrupo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != indicePrincipal)
                MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = i }, T("tituloSkillPrincipal") + ": " + ci.Content);
        };
        principal.Children.Add(Linha(T("grupoPrincipal"), comboGrupo));
        if (grupos.FirstOrDefault(g => (int?)g["indice"] == indicePrincipal) is { } gp)
        {
            var skills = (gp["skills"] as JsonArray ?? []).Select(x => (string?)x ?? "").ToList();
            if (skills.Count > 1)
            {
                var atual = (int?)gp["skill"] ?? 1;
                var combo = new ComboBox();
                for (var i = 0; i < skills.Count; i++) combo.Items.Add(new ComboBoxItem { Content = skills[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, skills.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["skill"] = i }, T("tituloSkillPrincipal") + ": " + ci.Content);
                };
                principal.Children.Add(Linha(T("skillDoGrupo"), combo));
            }
            if (gp["partes"] is JsonArray partes && partes.Count > 1)
            {
                var atual = (int?)gp["parte"] ?? 1;
                var combo = new ComboBox();
                for (var i = 0; i < partes.Count; i++) combo.Items.Add(new ComboBoxItem { Content = (string?)partes[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, partes.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["parte"] = i }, T("parteSkill") + ": " + ci.Content);
                };
                principal.Children.Add(Linha(T("parteSkill"), combo));
            }
        }
        principal.Children.Add(Linha(T("tiposDano"), TiposDeDano(r["dano"])));
        ListaGemas.Children.Add(Secao(T("tituloSkillPrincipal"), principal, this));

        foreach (var g in grupos) ListaGemas.Children.Add(BlocoDoGrupo(g, (int?)g["indice"] == indicePrincipal));
        _montandoEquipamento = false;
    }

    // Quanto do dano de acerto é de cada tipo, e o dano ao longo do tempo: é o que decide que nodos ajudam
    private FrameworkElement TiposDeDano(JsonNode? dano)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var partes = (dano?["acerto"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(t => ((double?)t["parte"] ?? 0) >= 0.005)
            .OrderByDescending(t => (double?)t["parte"] ?? 0)
            .Select(t => $"^x{CorDoTipo.GetValueOrDefault((string?)t["tipo"] ?? "", "#C8C8C8")[1..]}{T("dano" + t["tipo"])} {(double?)t["parte"] ?? 0:P0}")
            .ToList();
        var dot = (dano?["dot"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => $"^x{CorDoTipo.GetValueOrDefault((string?)t["tipo"] ?? "", "#C8C8C8")[1..]}{T("dano" + t["tipo"])} {Formatar.Numero((double?)t["valor"] ?? 0)}/s")
            .ToList();
        var texto = partes.Count > 0 ? T("danoAcerto") + " " + string.Join("^7 · ", partes) : T("semDanoAcerto");
        if (dot.Count > 0) texto += "^7   " + T("danoTempo") + " " + string.Join("^7 · ", dot);
        TextoPob.SetTexto(tb, "^7" + texto);
        return tb;
    }

    private FrameworkElement BlocoDoGrupo(JsonObject g, bool ehPrincipal)
    {
        var indice = (int?)g["indice"] ?? 1;
        var rotulo = (string?)g["rotulo"] ?? "";
        var doItem = (bool?)g["doItem"] == true;
        var corpo = new StackPanel();

        var cab = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent };
        var ativo = new CheckBox { IsChecked = (bool?)g["ativo"] == true, ToolTip = T("grupoAtivoDica"), VerticalAlignment = VerticalAlignment.Center };
        ativo.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "grupo", ["grupo"] = indice, ["ativo"] = ativo.IsChecked == true },
            rotulo + ": " + T(ativo.IsChecked == true ? "ligado" : "desligado"));
        DockPanel.SetDock(ativo, Dock.Left);
        cab.Children.Add(ativo);
        var full = new CheckBox { Content = "Full DPS", IsChecked = (bool?)g["fullDps"] == true, ToolTip = T("fullDpsDica"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        full.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "grupo", ["grupo"] = indice, ["fullDps"] = full.IsChecked == true },
            rotulo + " Full DPS: " + T(full.IsChecked == true ? "ligado" : "desligado"));
        DockPanel.SetDock(full, Dock.Right);
        cab.Children.Add(full);
        var titulo = Colorido((ehPrincipal ? "^xFFFF77★ " : "") + "^7" + rotulo + "^x7F7F7F" + ((string?)g["slot"] is { Length: > 0 } slot ? "   " + slot : "") + (doItem ? "   " + T("vemDoItem") : ""), 14);
        titulo.Margin = new Thickness(6, 0, 0, 0);
        DicaDoPob(titulo, () => _motor.EnviarAsync("dica_grupo", new JsonObject { ["grupo"] = indice }));
        cab.Children.Add(titulo);
        corpo.Children.Add(cab);

        var gemas = (g["gemas"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (gemas.Count > 0)
        {
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            void Celula(UIElement el, int linha, int coluna)
            {
                Grid.SetRow(el, linha);
                Grid.SetColumn(el, coluna);
                cols.Children.Add(el);
            }
            cols.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Celula(new TextBlock { Text = T("nivel"), Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(4, 0, 0, 2) }, 0, 2);
            Celula(new TextBlock { Text = T("qualidade"), Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(4, 0, 0, 2) }, 0, 3);
            for (var i = 0; i < gemas.Count; i++)
            {
                var ge = gemas[i];
                var pos = i + 1;
                var linha = i + 1;
                var nome = (string?)ge["nome"] ?? "?";
                cols.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var chk = new CheckBox { IsChecked = (bool?)ge["ativa"] == true, IsEnabled = !doItem, VerticalAlignment = VerticalAlignment.Center, ToolTip = T("gemaAtivaDica") };
                chk.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["ativa"] = chk.IsChecked == true },
                    nome + ": " + T(chk.IsChecked == true ? "ligado" : "desligado"));
                Celula(chk, linha, 0);
                var cor = (string?)ge["cor"] ?? "^7";
                var nomeTb = Colorido(cor + nome + ((string?)ge["erro"] is { Length: > 0 } erro ? "   ^xF05050" + erro : ""));
                if ((bool?)ge["suporte"] == true) nomeTb.Margin = new Thickness(14, 0, 0, 0);
                Celula(nomeTb, linha, 1);
                Celula(CampoNumero((int?)ge["nivel"] ?? 1, !doItem, v => MudarEquipamento(
                    new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["nivel"] = v }, $"{nome}: {T("nivel")} {v}")), linha, 2);
                Celula(CampoNumero((int?)ge["qualidade"] ?? 0, !doItem, v => MudarEquipamento(
                    new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["qualidade"] = v }, $"{nome}: {T("qualidade")} {v}")), linha, 3);
            }
            corpo.Children.Add(cols);
        }
        return new Border
        {
            Child = corpo,
            BorderBrush = ehPrincipal ? (Brush)FindResource("Ouro") : (Brush)FindResource("Borda"),
            BorderThickness = new Thickness(1),
            Background = Brushes.Black,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 8),
            Opacity = (bool?)g["ativo"] == true ? 1 : 0.6,
        };
    }

    // Número aplicado ao sair do campo ou com Enter, só se mudou
    private static TextBox CampoNumero(int valor, bool editavel, Action<int> aplicar)
    {
        var caixa = new TextBox { Text = valor.ToString(), IsEnabled = editavel, Margin = new Thickness(4, 1, 4, 1), HorizontalContentAlignment = HorizontalAlignment.Right };
        void Confirmar()
        {
            if (int.TryParse(caixa.Text.Trim(), out var v) && v != valor && v >= 0) aplicar(v);
            else caixa.Text = valor.ToString();
        }
        caixa.LostKeyboardFocus += (_, _) => Confirmar();
        caixa.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Confirmar();
            else if (e.Key == Key.Escape) caixa.Text = valor.ToString();
        };
        caixa.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        return caixa;
    }

    // Item copiado no jogo (Ctrl+C): entra na build e vai para o espaço dele
    private void ColarItem_Click(object sender, RoutedEventArgs e)
    {
        var texto = Clipboard.ContainsText() ? Clipboard.GetText() : "";
        if (texto.Trim().Length == 0)
        {
            Status(T("colarItemVazio"));
            return;
        }
        MudarEquipamento(new JsonObject { ["tipo"] = "colar_item", ["texto"] = texto }, T("itemColado"));
    }
}
