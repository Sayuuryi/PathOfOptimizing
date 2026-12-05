using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
    private string? _slotEscolhido;
    private int _versaoDetalhe;

    private static readonly Dictionary<string, string> CorDoTipo = new()
    {
        ["Physical"] = "#C8C8C8", ["Lightning"] = "#ADAA47", ["Cold"] = "#3F6DB3", ["Fire"] = "#B97123", ["Chaos"] = "#D02090",
        ["Bleed"] = "#C8C8C8", ["Ignite"] = "#B97123", ["Poison"] = "#D02090", ["Dot"] = "#C8C8C8",
    };

    private static readonly Brush FundoCartao = Cores.Hex("#101010");
    private static readonly Brush FundoCartaoMouse = Cores.Hex("#262626");
    private static readonly Brush BordaCartao = Cores.Hex("#3A3A3A");
    private static readonly Brush Cinza = Cores.Hex("#8C8C8C");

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

    private static Brush CorPob(string? codigo) =>
        codigo is { Length: 8 } && codigo.StartsWith("^x") ? Cores.Hex("#" + codigo[2..]) : Brushes.White;

    private static TextBlock Colorido(string textoPob, double tamanho = 13)
    {
        var tb = new TextBlock { FontSize = tamanho, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        TextoPob.SetTexto(tb, textoPob);
        return tb;
    }

    private static TextBlock Texto(string texto, double tamanho = 13, Brush? cor = null, bool negrito = false) => new()
    {
        Text = texto,
        FontSize = tamanho,
        Foreground = cor ?? Brushes.White,
        FontWeight = negrito ? FontWeights.Bold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Título pequeno de grupo, no tom dos rótulos de seção do PoB
    private static TextBlock Subtitulo(string texto) => new()
    {
        Text = texto.ToUpperInvariant(),
        FontSize = 11,
        Foreground = Cinza,
        Margin = new Thickness(2, 10, 0, 4),
    };

    // Cartão clicável: fundo acende no mouse, borda dourada quando escolhido
    private static Border Cartao(UIElement conteudo, bool escolhido, Action? clique)
    {
        var b = new Border
        {
            Child = conteudo,
            Background = FundoCartao,
            BorderBrush = escolhido ? Cores.Hex("#E0E070") : BordaCartao,
            BorderThickness = new Thickness(escolhido ? 2 : 1),
            Padding = escolhido ? new Thickness(9, 5, 9, 6) : new Thickness(10, 6, 10, 7),
            Margin = new Thickness(0, 0, 0, 4),
            SnapsToDevicePixels = true,
        };
        if (clique is null) return b;
        b.Cursor = Cursors.Hand;
        b.MouseEnter += (_, _) => b.Background = FundoCartaoMouse;
        b.MouseLeave += (_, _) => b.Background = FundoCartao;
        b.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && AcimaDe<CheckBox>(d, b)) return;
            clique();
        };
        return b;
    }

    private static bool AcimaDe<TC>(DependencyObject d, DependencyObject limite) where TC : DependencyObject
    {
        for (var x = d; x is not null && x != limite; x = VisualTreeHelper.GetParent(x))
            if (x is TC) return true;
        return false;
    }

    // Dica do PoB carregada só quando o mouse para em cima
    private void DicaDoPob(FrameworkElement alvo, Func<Task<JsonNode?>> carregar, bool soComparacao = false)
    {
        var pilha = new StackPanel();
        pilha.Children.Add(Texto(T("carregando"), 12, Cinza));
        alvo.ToolTip = new ToolTip { Content = pilha, MaxWidth = 560 };
        ToolTipService.SetShowDuration(alvo, 60000);
        ToolTipService.SetInitialShowDelay(alvo, 300);
        var carregada = false;
        alvo.ToolTipOpening += async (_, _) =>
        {
            if (carregada) return;
            carregada = true;
            try
            {
                var (item, comparacao) = SepararDica(await carregar());
                pilha.Children.Clear();
                if (!soComparacao || comparacao.Count == 0) pilha.Children.Add(CartaoItemPob(item));
                if (comparacao.Count > 0) pilha.Children.Add(BlocoComparacao(null, comparacao, soComparacao ? 0 : 8));
            }
            catch (Exception ex) when (ex is MotorException or InvalidOperationException)
            {
                carregada = false;
                pilha.Children.Clear();
                pilha.Children.Add(Texto(T("dicaIndisponivel"), 12, Cinza));
            }
        };
    }

    // A dica do PoB tem o item e, depois, "Equipping/Removing ... will give you:" com as mudanças
    private static (List<string> Item, List<string> Comparacao) SepararDica(JsonNode? r)
    {
        var linhas = (r?["linhas"] as JsonArray ?? []).Select(x => (string?)x ?? "").ToList();
        var i = linhas.FindIndex(l => TextoPob.Limpar(l).Contains("will give you"));
        if (i < 0) return (linhas, []);
        var item = linhas.Take(i).ToList();
        while (item.Count > 0 && item[^1].Length == 0) item.RemoveAt(item.Count - 1);
        return (item, linhas.Skip(i + 1).Where(l => l.Length > 0).ToList());
    }

    // Item desenhado como a dica do PoB: nome na cor da raridade em cima, mods centralizados, separadores finos
    private static Border CartaoItemPob(List<string> linhas)
    {
        var cor = linhas.Count > 0 && linhas[0].StartsWith("^x") ? CorPob(linhas[0][..Math.Min(8, linhas[0].Length)]) : Brushes.Gray;
        var cab = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var i = 0;
        for (; i < linhas.Count && linhas[i].Length > 0; i++)
        {
            var tb = Colorido(linhas[i], i == 0 ? 17 : 15);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.FontWeight = FontWeights.Bold;
            cab.Children.Add(tb);
        }
        var corpo = new StackPanel { Margin = new Thickness(12, 4, 12, 10) };
        for (; i < linhas.Count; i++)
        {
            if (linhas[i].Length == 0)
            {
                if (corpo.Children.Count > 0) corpo.Children.Add(new Border { Height = 1, Background = cor, Opacity = 0.35, Margin = new Thickness(30, 6, 30, 6) });
                continue;
            }
            var tb = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 1) };
            TextoPob.SetTexto(tb, linhas[i]);
            corpo.Children.Add(tb);
        }
        var tudo = new StackPanel();
        tudo.Children.Add(new Border
        {
            Child = cab,
            Background = Cores.Hex("#141414"),
            BorderBrush = cor,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 12, 8),
        });
        tudo.Children.Add(corpo);
        return new Border { Child = tudo, BorderBrush = cor, BorderThickness = new Thickness(1), Background = Brushes.Black, SnapsToDevicePixels = true };
    }

    // Mudanças nas stats, como no PoB: verde ganha, vermelho perde
    private static FrameworkElement BlocoComparacao(string? titulo, List<string> linhas, double topo)
    {
        var pilha = new StackPanel { Margin = new Thickness(0, topo, 0, 0) };
        if (titulo is not null) pilha.Children.Add(Subtitulo(titulo));
        var caixa = new StackPanel();
        foreach (var l in linhas)
        {
            var tb = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            TextoPob.SetTexto(tb, l.StartsWith('(') ? "^x8C8C8C" + TextoPob.Limpar(l) : l);
            caixa.Children.Add(tb);
        }
        pilha.Children.Add(new Border { Child = caixa, Background = FundoCartao, BorderBrush = BordaCartao, BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 6) });
        return pilha;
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
            if (combo.SelectedItem is ComboBoxItem { Tag: int id } ci)
                MudarEquipamento(new JsonObject { ["tipo"] = tipo, ["id"] = id }, T(chaveRotulo) + ": " + ci.Content);
        };
        return combo;
    }

    // Itens

    private JsonObject _dadosItens = [];

    private void MontarItens(JsonObject r)
    {
        _montandoEquipamento = true;
        _dadosItens = r;
        ListaItens.Children.Clear();
        var slots = (r["slots"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (_slotEscolhido is null || slots.All(s => (string?)s["slot"] != _slotEscolhido))
            _slotEscolhido = (string?)(slots.FirstOrDefault(s => ((int?)s["item"] ?? 0) != 0) ?? slots.FirstOrDefault())?["slot"];

        if ((r["conjuntos"] as JsonArray)?.Count > 1)
        {
            ListaItens.Children.Add(Subtitulo(T("conjuntoItens")));
            var combo = ComboDeConjuntos(r, "conjuntoItens", "conjunto_itens");
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;
            ListaItens.Children.Add(combo);
        }

        var soquetes = 0;
        string? grupoAtual = null;
        foreach (var s in slots)
        {
            var arvore = (bool?)s["arvore"] == true;
            var frasco = s["ativo"] is not null;
            var grupo = arvore ? "joiasArvore" : frasco ? "frascos" : "equipamento";
            if (grupo != grupoAtual)
            {
                ListaItens.Children.Add(Subtitulo(T(grupo)));
                grupoAtual = grupo;
            }
            var rotulo = arvore ? T("soquete", ++soquetes) : (string?)s["rotulo"] ?? "";
            ListaItens.Children.Add(CartaoDoSlot(s, rotulo));
        }
        _montandoEquipamento = false;
        _ = MostrarDetalheItemAsync();
    }

    private (string Titulo, string? Base, string Cor) DadosItem(int id)
    {
        var i = _dadosItens["itens"]?[id.ToString()];
        return ((string?)i?["titulo"] ?? (string?)i?["nome"] ?? "?", (string?)i?["base"], (string?)i?["cor"] ?? "^7");
    }

    private Border CartaoDoSlot(JsonObject s, string rotulo)
    {
        var slot = (string?)s["slot"] ?? "";
        var id = (int?)s["item"] ?? 0;
        var pilha = new StackPanel();
        var topo = new DockPanel();
        if (s["ativo"] is { } ativoNo)
        {
            var chk = new CheckBox { Content = T("frascoLigado"), IsChecked = (bool?)ativoNo == true, IsEnabled = id != 0, FontSize = 12, Margin = new Thickness(0), ToolTip = T("frascoAtivoDica") };
            chk.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "frasco", ["slot"] = slot, ["ativo"] = chk.IsChecked == true },
                rotulo + ": " + T(chk.IsChecked == true ? "ligado" : "desligado"));
            DockPanel.SetDock(chk, Dock.Right);
            topo.Children.Add(chk);
        }
        topo.Children.Add(Texto(rotulo, 11, Cinza));
        pilha.Children.Add(topo);
        if (id == 0)
        {
            pilha.Children.Add(Texto(T("espacoVazio"), 14, Cores.Hex("#5A5A5A")));
        }
        else
        {
            var (titulo, @base, cor) = DadosItem(id);
            pilha.Children.Add(Texto(titulo, 14, CorPob(cor), negrito: true));
            if (@base is not null) pilha.Children.Add(Texto(@base, 12, Cinza));
        }
        return Cartao(pilha, slot == _slotEscolhido, () =>
        {
            _slotEscolhido = slot;
            MontarItens(_dadosItens);
        });
    }

    // Item do espaço escolhido inteiro, o que ele dá à build e os itens que podem entrar no lugar
    private async Task MostrarDetalheItemAsync()
    {
        var versao = ++_versaoDetalhe;
        DetalheItem.Children.Clear();
        var s = (_dadosItens["slots"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(x => (string?)x["slot"] == _slotEscolhido);
        if (s is null)
        {
            DetalheItem.Children.Add(Texto(T("escolhaEspaco"), 13, Cinza));
            return;
        }
        var slot = (string?)s["slot"] ?? "";
        var atual = (int?)s["item"] ?? 0;
        var opcoes = (s["opcoes"] as JsonArray ?? []).Select(x => (int)x!).Where(i => i != atual).ToList();

        if (atual != 0)
        {
            DetalheItem.Children.Add(Texto(T("carregando"), 12, Cinza));
            List<string> item, comparacao;
            try
            {
                (item, comparacao) = SepararDica(await _motor.EnviarAsync("dica_item", new JsonObject { ["item"] = atual, ["slot"] = slot }));
            }
            catch (Exception ex) when (ex is MotorException or InvalidOperationException)
            {
                if (versao == _versaoDetalhe) DetalheItem.Children.Clear();
                return;
            }
            if (versao != _versaoDetalhe) return;
            DetalheItem.Children.Clear();
            DetalheItem.Children.Add(CartaoItemPob(item));
            if (comparacao.Count > 0) DetalheItem.Children.Add(BlocoComparacao(T("aoTirar"), comparacao, 8));
        }

        DetalheItem.Children.Add(Subtitulo(T("trocarPor")));
        foreach (var id in opcoes)
        {
            var (titulo, @base, cor) = DadosItem(id);
            var pilha = new StackPanel();
            pilha.Children.Add(Texto(titulo, 14, CorPob(cor), negrito: true));
            if (@base is not null) pilha.Children.Add(Texto(@base, 12, Cinza));
            var cartao = Cartao(pilha, false, () => MudarEquipamento(new JsonObject { ["tipo"] = "item", ["slot"] = slot, ["item"] = id }, $"{RotuloDoSlot(s)}: {titulo}"));
            // A dica mostra o item e o que muda ao equipar no lugar do atual
            DicaDoPob(cartao, () => _motor.EnviarAsync("dica_item", new JsonObject { ["item"] = id, ["slot"] = slot }));
            DetalheItem.Children.Add(cartao);
        }
        if (atual != 0)
        {
            DetalheItem.Children.Add(Cartao(Texto(T("deixarVazio"), 13, Cinza), false,
                () => MudarEquipamento(new JsonObject { ["tipo"] = "item", ["slot"] = slot, ["item"] = 0 }, $"{RotuloDoSlot(s)}: {T("nenhumItem")}")));
        }
        if (opcoes.Count == 0)
            DetalheItem.Children.Add(new TextBlock { Text = T("semOpcoes"), Foreground = Cinza, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        if (slot == "Amulet" && atual != 0) MontarAnoints();
    }

    // Anoint do amuleto: o app testa cada notable com óleo e mostra os melhores para o objetivo
    private JsonObject? _anoints;
    private string? _objetivoAnoint;
    private TextBlock? _textoAnoint;

    private async void SugerirAnoint_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || _xmlOriginal is null) return;
        _slotEscolhido = "Amulet";
        if (AbaItens.IsChecked != true) AbaItens.IsChecked = true;
        else await AtualizarEquipamentoAsync(forcar: true);
        await SugerirAnointAsync();
    }

    private void MontarAnoints()
    {
        var objetivo = (ComboObjetivo.SelectedItem as OpcaoObjetivo)?.Rotulo ?? _objetivo;
        DetalheItem.Children.Add(Subtitulo(T("anoint")));
        var atual = (string?)_anoints?["atual"];
        var botao = new Button
        {
            Content = T("sugerirAnointPara", objetivo),
            Height = 30,
            Margin = new Thickness(0, 2, 0, 4),
            IsEnabled = !_ocupado,
        };
        botao.Click += async (_, _) => await SugerirAnointAsync();
        DetalheItem.Children.Add(botao);
        _textoAnoint = new TextBlock { Foreground = Cinza, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 4) };
        DetalheItem.Children.Add(_textoAnoint);
        if (_anoints is null || _objetivoAnoint != _objetivo)
        {
            _textoAnoint.Text = T("anointExplica");
            return;
        }
        _textoAnoint.Text = T("anointResultado", _anoints["testados"], atual ?? T("nenhumAnoint"));
        foreach (var x in (_anoints["sugestoes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var id = (int?)x["id"] ?? 0;
            var nome = (string?)x["nome"] ?? "?";
            var ganho = (double?)x["ganho"] ?? 0;
            var topo = new DockPanel();
            var pct = Texto($"{ganho:+0.0;-0.0;0}%", 14, ganho > 0.05 ? Cores.Hex("#4CD964") : ganho < -0.05 ? Cores.Hex("#F05050") : Cinza, negrito: true);
            DockPanel.SetDock(pct, Dock.Right);
            topo.Children.Add(pct);
            topo.Children.Add(Texto(nome + (nome == atual ? "  " + T("anointAtualMarca") : ""), 14, Cores.Hex("#FFD24A"), negrito: true));
            var pilha = new StackPanel();
            pilha.Children.Add(topo);
            var oleos = string.Join(", ", (x["oleos"] as JsonArray ?? []).Select(o => ((string?)o ?? "").Replace("Oil", "")));
            pilha.Children.Add(Texto(T("oleos", oleos), 12, Cinza));
            pilha.Children.Add(Texto($"DPS {(double?)x["dps"] ?? 0:+0.0;-0.0;0}%   ·   EHP {(double?)x["ehp"] ?? 0:+0.0;-0.0;0}%   ·   {T("vidaCurto")} {(double?)x["vida"] ?? 0:+0.0;-0.0;0}%", 12, Cinza));
            var cartao = Cartao(pilha, nome == atual, () => MudarEquipamento(new JsonObject { ["tipo"] = "anoint", ["nodo"] = id }, T("anointDescricao", nome)));
            DicaDoPob(cartao, () => _motor.EnviarAsync("dica_anoint", new JsonObject { ["nodo"] = id }));
            DetalheItem.Children.Add(cartao);
        }
        if (atual is not null)
            DetalheItem.Children.Add(Cartao(Texto(T("removerAnoint", atual), 13, Cinza), false,
                () => MudarEquipamento(new JsonObject { ["tipo"] = "anoint", ["nodo"] = 0 }, T("removerAnoint", atual))));
    }

    private async Task SugerirAnointAsync()
    {
        if (_ocupado || _xmlOriginal is null) return;
        Ocupado(true);
        if (_textoAnoint is not null) _textoAnoint.Text = T("carregando");
        try
        {
            var r = await _motor.EnviarAsync("sugerir_anoint", new JsonObject
            {
                ["objetivo"] = _objetivo,
                ["pesoDefesa"] = SliderPeso.Value,
                ["quantos"] = 20,
            });
            _anoints = r as JsonObject;
            _objetivoAnoint = _objetivo;
            Status(T("anointPronto", (string?)r?["sugestoes"]?[0]?["nome"] ?? "?"));
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            MostrarErro(ex, T("erroAnoint"));
        }
        finally
        {
            Ocupado(false);
        }
        await MostrarDetalheItemAsync();
    }

    private static string RotuloDoSlot(JsonObject s) => (string?)s["rotulo"] ?? (string?)s["slot"] ?? "";

    // Gemas

    private void MontarGemas(JsonObject r)
    {
        _montandoEquipamento = true;
        CabecalhoGemas.Children.Clear();
        ListaGemas.Children.Clear();
        var grupos = (r["grupos"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var indicePrincipal = (int?)r["principal"] ?? 1;

        _dadosGemas = r;
        // Sem grupo escolhido (ou ele sumiu): abre o da skill principal
        if (!grupos.Any(g => (int?)g["indice"] == _grupoAberto))
        {
            _grupoAberto = indicePrincipal;
            _gemaAberta = null;
        }
        CabecalhoGemas.Children.Add(CartaoSkillPrincipal(r, grupos, indicePrincipal));
        CabecalhoGemas.Children.Add(Subtitulo(T("gemasGrupos")));
        foreach (var g in grupos) ListaGemas.Children.Add(CartaoDoGrupo(g, (int?)g["indice"] == indicePrincipal));
        MontarEditorGrupo();
        _montandoEquipamento = false;
        if (_gemaAberta is not null && _sugGemas is null) _ = SugerirGemasAsync();
    }

    // Campo de número da skill principal (estágios, minas); vazio = o padrão do PoB
    private TextBox CampoNumero(string valor, string campo, int grupo)
    {
        var caixa = new TextBox { Text = valor, Width = 60 };
        void Aplicar()
        {
            var t = caixa.Text.Trim();
            if (t == valor || t.Length > 0 && !int.TryParse(t, out _)) return;
            valor = t;
            JsonNode? v = t.Length == 0 ? JsonValue.Create("") : JsonValue.Create(int.Parse(t));
            MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = grupo, [campo] = v }, T(campo == "minas" ? "minasAtivas" : "estagios") + ": " + (t.Length == 0 ? "-" : t));
        }
        caixa.LostKeyboardFocus += (_, _) => Aplicar();
        caixa.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Aplicar();
        };
        return caixa;
    }

    private FrameworkElement CartaoSkillPrincipal(JsonObject r, List<JsonObject> grupos, int indicePrincipal)
    {
        var gp = grupos.FirstOrDefault(g => (int?)g["indice"] == indicePrincipal);
        var pilha = new StackPanel();

        // Nome grande na cor da gema, com o espaço do item embaixo
        var nome = (string?)r["skillPrincipal"] ?? "?";
        var gemaCor = (gp?["gemas"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(g => (string?)g["nome"] == nome)?["cor"];
        var cab = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if ((r["conjuntos"] as JsonArray)?.Count > 1)
        {
            var conj = CampoRotulado(T("conjuntoSkills"), ComboDeConjuntos(r, "conjuntoSkills", "conjunto_skills"));
            DockPanel.SetDock(conj, Dock.Right);
            cab.Children.Add(conj);
        }
        var titulos = new StackPanel();
        titulos.Children.Add(Texto(T("tituloSkillPrincipal"), 11, Cinza));
        var tbNome = Colorido(((string?)gemaCor ?? "^7") + nome, 22);
        tbNome.FontWeight = FontWeights.Bold;
        titulos.Children.Add(tbNome);
        if ((string?)gp?["slot"] is { Length: > 0 } sl) titulos.Children.Add(Texto(sl, 12, Cinza));
        cab.Children.Add(titulos);
        pilha.Children.Add(cab);

        // Grupo, skill e parte lado a lado, como os campos da barra lateral do PoB
        var escolhas = new WrapPanel();
        var comboGrupo = new ComboBox { MinWidth = 240 };
        foreach (var g in grupos.Where(g => (g["skills"] as JsonArray)?.Count > 0))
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
        escolhas.Children.Add(CampoRotulado(T("grupoPrincipal"), comboGrupo));
        if (gp is not null)
        {
            var skills = (gp["skills"] as JsonArray ?? []).Select(x => (string?)x ?? "").ToList();
            if (skills.Count > 1)
            {
                var atual = (int?)gp["skill"] ?? 1;
                var combo = new ComboBox { MinWidth = 180 };
                for (var i = 0; i < skills.Count; i++) combo.Items.Add(new ComboBoxItem { Content = skills[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, skills.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["skill"] = i }, T("tituloSkillPrincipal") + ": " + ci.Content);
                };
                escolhas.Children.Add(CampoRotulado(T("skillDoGrupo"), combo));
            }
            if (gp["partes"] is JsonArray partes && partes.Count > 1)
            {
                var atual = (int?)gp["parte"] ?? 1;
                var combo = new ComboBox { MinWidth = 150 };
                for (var i = 0; i < partes.Count; i++) combo.Items.Add(new ComboBoxItem { Content = (string?)partes[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, partes.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["parte"] = i }, T("parteSkill") + ": " + ci.Content);
                };
                escolhas.Children.Add(CampoRotulado(T("parteSkill"), combo));
            }
            // Estágios e minas: número digitado, aplicado ao sair do campo ou com Enter
            if (gp["estagios"] is { } est) escolhas.Children.Add(CampoRotulado(T("estagios"), CampoNumero((string?)est.ToString() ?? "", "estagios", indicePrincipal)));
            if (gp["minas"] is { } minas) escolhas.Children.Add(CampoRotulado(T("minasAtivas"), CampoNumero(minas.ToString(), "minas", indicePrincipal)));
            if (gp["lacaios"] is JsonArray lacaios && lacaios.Count > 0)
            {
                var atual = gp["lacaio"]?.ToString();
                var combo = new ComboBox { MinWidth = 180, IsEnabled = lacaios.Count > 1 };
                foreach (var l in lacaios.OfType<JsonObject>())
                {
                    var ci = new ComboBoxItem { Content = (string?)l["nome"], Tag = l["id"]?.ToString() };
                    combo.Items.Add(ci);
                    if (Equals(ci.Tag, atual)) combo.SelectedItem = ci;
                }
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: string id } ci && id != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["lacaio"] = id }, T("lacaio") + ": " + ci.Content);
                };
                escolhas.Children.Add(CampoRotulado(T("lacaio"), combo));
            }
            if (gp["skillsLacaio"] is JsonArray sLac && sLac.Count > 0)
            {
                var atual = (int?)gp["skillLacaio"] ?? 1;
                var combo = new ComboBox { MinWidth = 180, IsEnabled = sLac.Count > 1 };
                for (var i = 0; i < sLac.Count; i++) combo.Items.Add(new ComboBoxItem { Content = (string?)sLac[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, sLac.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indicePrincipal, ["skillLacaio"] = i }, T("skillLacaio") + ": " + ci.Content);
                };
                escolhas.Children.Add(CampoRotulado(T("skillLacaio"), combo));
            }
        }
        pilha.Children.Add(escolhas);
        pilha.Children.Add(BarraDeDano(r["dano"]));
        return new Border
        {
            Child = pilha,
            Background = FundoCartao,
            BorderBrush = Cores.Hex("#7A6A2A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 0, 10, 4),
        };
    }

    private static FrameworkElement CampoRotulado(string rotulo, FrameworkElement campo)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 12, 6) };
        p.Children.Add(Texto(rotulo, 11, Cinza));
        campo.Margin = new Thickness(0, 2, 0, 0);
        p.Children.Add(campo);
        return p;
    }

    // Barra com a parte de cada tipo no dano de acerto e, na legenda, o dano ao longo do tempo
    private static FrameworkElement BarraDeDano(JsonNode? dano)
    {
        var pilha = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        pilha.Children.Add(Texto(T("tiposDano"), 11, Cinza));
        var tipos = (dano?["acerto"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => (Tipo: (string?)t["tipo"] ?? "", Parte: (double?)t["parte"] ?? 0))
            .Where(t => t.Parte >= 0.005)
            .OrderByDescending(t => t.Parte)
            .ToList();
        if (tipos.Count > 0)
        {
            var barra = new Grid { Height = 8, Margin = new Thickness(0, 4, 0, 6) };
            foreach (var (tipo, parte) in tipos)
            {
                barra.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parte, GridUnitType.Star) });
                var seg = new Border { Background = Cores.Hex(CorDoTipo.GetValueOrDefault(tipo, "#C8C8C8")) };
                Grid.SetColumn(seg, barra.ColumnDefinitions.Count - 1);
                barra.Children.Add(seg);
            }
            pilha.Children.Add(barra);
        }
        var legenda = new WrapPanel();
        foreach (var (tipo, parte) in tipos)
            legenda.Children.Add(Etiqueta(CorDoTipo.GetValueOrDefault(tipo, "#C8C8C8"), $"{T("dano" + tipo)} {parte:P0}"));
        if (tipos.Count == 0) legenda.Children.Add(Texto(T("semDanoAcerto"), 12, Cinza));
        foreach (var t in (dano?["dot"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var tipo = (string?)t["tipo"] ?? "";
            legenda.Children.Add(Etiqueta(CorDoTipo.GetValueOrDefault(tipo, "#C8C8C8"), $"{T("dano" + tipo)} {Formatar.Numero((double?)t["valor"] ?? 0)}/s"));
        }
        pilha.Children.Add(legenda);
        return pilha;
    }

    private static FrameworkElement Etiqueta(string cor, string texto)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
        p.Children.Add(new Border { Width = 9, Height = 9, Background = Cores.Hex(cor), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        p.Children.Add(Texto(texto, 13, Cores.Hex(cor)));
        return p;
    }

    // Cores dos cartões de gema, no tom do pobb.in sobre o fundo preto do app
    private static readonly Brush FundoGrupo = Cores.Hex("#11151C");
    private static readonly Brush FundoGrupoMouse = Cores.Hex("#18202B");
    private static readonly Brush BordaGrupo = Cores.Hex("#232B36");
    private static readonly Brush Dourado = Cores.Hex("#E0E070");

    // Grupo resumido, como no pobb.in: ativas na cor delas, suportes ligados por ├ └, ícone do slot (arte do PoB) no canto
    private FrameworkElement CartaoDoGrupo(JsonObject g, bool ehPrincipal)
    {
        var indice = (int?)g["indice"] ?? 1;
        var ativoGrupo = (bool?)g["ativo"] == true;
        var escolhido = _grupoAberto == indice;
        // Ativas primeiro e os suportes embaixo delas, como o pobb.in (a posição real continua no editor)
        var todas = (g["gemas"] as JsonArray ?? []).OfType<JsonObject>().Select((x, i) => (Gema: x, Pos: i + 1)).ToList();
        var ordem = todas.Where(x => (bool?)x.Gema["suporte"] != true).Concat(todas.Where(x => (bool?)x.Gema["suporte"] == true)).ToList();
        var gemas = ordem.Select(x => x.Gema).ToList();
        var corpo = new Grid();
        corpo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        corpo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var linhas = new StackPanel();
        for (var i = 0; i < gemas.Count; i++)
        {
            var ge = gemas[i];
            var pos = ordem[i].Pos;
            var suporte = (bool?)ge["suporte"] == true;
            var proxSuporte = i + 1 < gemas.Count && (bool?)gemas[i + 1]["suporte"] == true;
            var cor = (string?)ge["cor"] ?? "^7";
            var nome = (string?)ge["nome"] ?? "?";
            var count = (int?)ge["count"] ?? 1;
            var linha = new DockPanel { Background = Brushes.Transparent };
            var nq = ColunaNivelQualidade((int?)ge["nivel"] ?? 1, (int?)ge["qualidade"] ?? 0);
            nq.Margin = new Thickness(8, 0, 0, 0);
            nq.ToolTip = T("nivelQualidadeDica");
            DockPanel.SetDock(nq, Dock.Right);
            linha.Children.Add(nq);
            var tb = Colorido((suporte ? cor + (proxSuporte ? "├" : "└") : "") + cor + (count > 1 ? count + "x " : "") + nome, 14);
            tb.Margin = new Thickness(suporte ? 8 : 0, 0, 0, 0);
            if (!suporte && ehPrincipal && i == 0) tb.FontWeight = FontWeights.Bold;
            linha.Children.Add(tb);
            if ((bool?)ge["ativa"] != true) linha.Opacity = 0.35;
            DicaDoPob(linha, () => _motor.EnviarAsync("dica_gema", new JsonObject { ["grupo"] = indice, ["gema"] = pos }));
            linhas.Children.Add(linha);
        }
        if (gemas.Count == 0) linhas.Children.Add(Texto((string?)g["rotulo"] ?? "", 14, Cinza));
        corpo.Children.Add(linhas);
        var canto = new StackPanel { Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        if ((string?)g["icone"] is { } icone && Controles.ArtePob.Arquivo(icone) is { } img)
        {
            var im = new Image { Source = img, Width = 20, Height = 20, ToolTip = (string?)g["slot"], HorizontalAlignment = HorizontalAlignment.Right };
            RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
            canto.Children.Add(im);
        }
        if ((bool?)g["fullDps"] == true)
        {
            var fd = Texto("Full", 10, Cinza);
            fd.HorizontalAlignment = HorizontalAlignment.Right;
            fd.ToolTip = T("fullDpsDica");
            canto.Children.Add(fd);
        }
        Grid.SetColumn(canto, 1);
        corpo.Children.Add(canto);

        var b = new Border
        {
            Child = corpo,
            Background = FundoGrupo,
            BorderBrush = escolhido ? Dourado : ehPrincipal ? Cores.Hex("#7A6A2A") : BordaGrupo,
            BorderThickness = new Thickness(escolhido ? 2 : 1),
            CornerRadius = new CornerRadius(7),
            Padding = escolhido ? new Thickness(13, 8, 11, 9) : new Thickness(14, 9, 12, 10),
            Margin = new Thickness(0, 0, 10, 10),
            Opacity = ativoGrupo ? 1 : 0.5,
            Cursor = Cursors.Hand,
            SnapsToDevicePixels = true,
        };
        b.MouseEnter += (_, _) => b.Background = FundoGrupoMouse;
        b.MouseLeave += (_, _) => b.Background = FundoGrupo;
        b.MouseLeftButtonUp += (_, _) => AbrirGrupo(indice);
        return b;
    }

    // Grupo aberto no editor à direita (como o painel de grupo da aba Skills do PoB)
    private int _grupoAberto;
    private JsonObject? _dadosGemas;

    private void AbrirGrupo(int indice)
    {
        if (_grupoAberto == indice) return;
        _grupoAberto = indice;
        _gemaAberta = null;
        _sugGemas = null;
        if (_dadosGemas is not null) MontarGemas(_dadosGemas);
    }

    private void MontarEditorGrupo()
    {
        ListaTrocaGema.Children.Clear();
        var grupos = (_dadosGemas?["grupos"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var g = grupos.FirstOrDefault(x => (int?)x["indice"] == _grupoAberto);
        if (g is null)
        {
            PainelTrocaGema.Visibility = Visibility.Collapsed;
            return;
        }
        PainelTrocaGema.Visibility = Visibility.Visible;
        var indice = _grupoAberto;
        var rotulo = (string?)g["rotulo"] ?? "";
        var doItem = (bool?)g["doItem"] == true;
        var ativoGrupo = (bool?)g["ativo"] == true;
        var ehPrincipal = (int?)_dadosGemas?["principal"] == indice;

        // Cabeçalho: ícone do slot, nome do grupo (dica do PoB) e o slot
        var cab = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if ((string?)g["icone"] is { } icone && Controles.ArtePob.Arquivo(icone) is { } img)
        {
            var im = new Image { Source = img, Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(im, Dock.Left);
            cab.Children.Add(im);
        }
        if ((string?)g["slot"] is { Length: > 0 } slot)
        {
            var sl = Texto(slot, 12, Cinza);
            DockPanel.SetDock(sl, Dock.Right);
            cab.Children.Add(sl);
        }
        var titulo = Texto(rotulo, 16, Dourado, negrito: true);
        DicaDoPob(titulo, () => _motor.EnviarAsync("dica_grupo", new JsonObject { ["grupo"] = indice }));
        cab.Children.Add(titulo);
        ListaTrocaGema.Children.Add(cab);

        // Opções do grupo: ligado, Full DPS, principal
        var opcoes = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var ativo = new CheckBox { Content = T("grupoLigado"), IsChecked = ativoGrupo, ToolTip = T("grupoAtivoDica"), Margin = new Thickness(0, 0, 14, 0) };
        ativo.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "grupo", ["grupo"] = indice, ["ativo"] = ativo.IsChecked == true },
            rotulo + ": " + T(ativo.IsChecked == true ? "ligado" : "desligado"));
        opcoes.Children.Add(ativo);
        var full = new CheckBox { Content = "Full DPS", IsChecked = (bool?)g["fullDps"] == true, ToolTip = T("fullDpsDica"), Margin = new Thickness(0, 0, 14, 0) };
        full.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "grupo", ["grupo"] = indice, ["fullDps"] = full.IsChecked == true },
            rotulo + " Full DPS: " + T(full.IsChecked == true ? "ligado" : "desligado"));
        opcoes.Children.Add(full);
        Button? apagarGrupo = null;
        if (!doItem)
        {
            // Apagar o grupo como o Delete da lista de grupos do PoB; a build salva no PoB não muda
            var apagar = new Button { Content = "🗑 " + T("apagarGrupo"), Padding = new Thickness(8, 1, 8, 2), FontSize = 12, Foreground = Cores.Hex("#F08080"), ToolTip = T("apagarGrupoDica") };
            apagar.Click += (_, _) =>
            {
                if (MessageBox.Show(this, T("apagarGrupoConfirma", rotulo), T("apagarGrupo"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                _grupoAberto = -1;
                _gemaAberta = null;
                _sugGemas = null;
                MudarEquipamento(new JsonObject { ["tipo"] = "apagar_grupo", ["grupo"] = indice }, T("grupoApagado", rotulo));
            };
            apagarGrupo = apagar;
        }
        if (ehPrincipal) opcoes.Children.Add(Etiqueta("#E0E070", T("principal")));
        else if (ativoGrupo && (g["skills"] as JsonArray)?.Count > 0)
        {
            var usar = new Button { Content = T("usarPrincipal"), FontSize = 11, Padding = new Thickness(6, 0, 6, 1) };
            usar.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "principal", ["grupo"] = indice }, T("tituloSkillPrincipal") + ": " + rotulo);
            opcoes.Children.Add(usar);
        }
        if (doItem) opcoes.Children.Add(Texto(T("vemDoItem"), 12, Cinza));
        foreach (var f in opcoes.Children.OfType<FrameworkElement>()) f.VerticalAlignment = VerticalAlignment.Center;
        // Opções do grupo à esquerda; apagar fica sozinho à direita, longe do resto
        var linhaOpcoes = new DockPanel { Margin = opcoes.Margin, LastChildFill = true };
        opcoes.Margin = new Thickness(0);
        if (apagarGrupo is not null)
        {
            apagarGrupo.Margin = new Thickness(16, 0, 0, 0);
            apagarGrupo.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(apagarGrupo, Dock.Right);
            linhaOpcoes.Children.Add(apagarGrupo);
        }
        linhaOpcoes.Children.Add(opcoes);
        ListaTrocaGema.Children.Add(linhaOpcoes);

        // Parte e estágios de cada skill do grupo (ex.: Smite "Melee Hit" / "Area Hit")
        foreach (var d in (g["detalhes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var skill = (int?)d["skill"] ?? 1;
            var linha = new WrapPanel();
            if (d["partes"] is JsonArray partes && partes.Count > 1)
            {
                var atual = (int?)d["parte"] ?? 1;
                var combo = new ComboBox { MinWidth = 160 };
                for (var i = 0; i < partes.Count; i++) combo.Items.Add(new ComboBoxItem { Content = (string?)partes[i], Tag = i + 1 });
                combo.SelectedIndex = Math.Clamp(atual - 1, 0, partes.Count - 1);
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: int i } ci && i != atual)
                        MudarEquipamento(new JsonObject { ["tipo"] = "parte_skill", ["grupo"] = indice, ["skill"] = skill, ["parte"] = i }, $"{d["nome"]}: {ci.Content}");
                };
                linha.Children.Add(CampoRotulado(T("parteDe", (string?)d["nome"] ?? ""), combo));
            }
            if (d["estagios"] is { } est)
            {
                var caixa = CampoNumero((int?)est ?? 1, !doItem, v => MudarEquipamento(
                    new JsonObject { ["tipo"] = "parte_skill", ["grupo"] = indice, ["skill"] = skill, ["estagios"] = v }, $"{d["nome"]}: {T("estagios")} {v}"));
                caixa.Width = 60;
                linha.Children.Add(CampoRotulado(T("estagios"), caixa));
            }
            ListaTrocaGema.Children.Add(linha);
        }

        var gemas = (g["gemas"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        ListaTrocaGema.Children.Add(TabelaDeGemas(gemas, indice, doItem, (int?)g["links"]));
        if (_gemaAberta is { } a && a.Grupo == indice) MontarTrocaGema();
    }

    // Gemas em linhas como na aba Skills do PoB: ligada, nome (dica completa; clique abre a troca), nível, qualidade e count
    private Grid TabelaDeGemas(List<JsonObject> gemas, int indice, bool doItem, int? links)
    {
        var tabela = new Grid { Margin = new Thickness(0, 2, 0, 4) };
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        tabela.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        void Celula(UIElement el, int linha, int coluna)
        {
            Grid.SetRow(el, linha);
            Grid.SetColumn(el, coluna);
            tabela.Children.Add(el);
        }
        tabela.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var (texto, dica, col) in new[] { (T("nivelCurto"), T("nivel"), 2), (T("qualidadeCurto"), T("qualidade"), 3), ("Count", T("countDica"), 4) })
        {
            var c = Texto(texto, 11, Cinza);
            c.HorizontalAlignment = HorizontalAlignment.Center;
            c.ToolTip = dica;
            Celula(c, 0, col);
        }
        for (var i = 0; i < gemas.Count; i++)
        {
            var ge = gemas[i];
            var pos = i + 1;
            var linha = i + 1;
            var nome = (string?)ge["nome"] ?? "?";
            var ligada = (bool?)ge["ativa"] == true;
            var aberta = _gemaAberta is { } a && a.Grupo == indice && a.Gema == pos;
            tabela.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (aberta)
            {
                var fundo = new Border { Background = FundoGrupoMouse, CornerRadius = new CornerRadius(3) };
                Grid.SetColumnSpan(fundo, 6);
                Celula(fundo, linha, 0);
            }
            var chk = new CheckBox { IsChecked = ligada, IsEnabled = !doItem, VerticalAlignment = VerticalAlignment.Center, ToolTip = T("gemaAtivaDica"), Margin = new Thickness(2, 1, 0, 1) };
            chk.Click += (_, _) => MudarEquipamento(new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["ativa"] = chk.IsChecked == true },
                nome + ": " + T(chk.IsChecked == true ? "ligado" : "desligado"));
            Celula(chk, linha, 0);
            var suporte = (bool?)ge["suporte"] == true;
            var nomeTb = Colorido(((string?)ge["cor"] ?? "^7") + nome + ((string?)ge["erro"] is { Length: > 0 } erro ? "   ^xF05050" + erro : ""), 14);
            nomeTb.Margin = new Thickness(suporte ? 10 : 0, 0, 4, 0);
            if (!suporte) nomeTb.FontWeight = FontWeights.SemiBold;
            if (!ligada) nomeTb.Opacity = 0.45;
            if (!doItem)
            {
                nomeTb.Cursor = Cursors.Hand;
                nomeTb.MouseEnter += (_, _) => nomeTb.TextDecorations = TextDecorations.Underline;
                nomeTb.MouseLeave += (_, _) => nomeTb.TextDecorations = null;
                nomeTb.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    AbrirTrocaGema(indice, pos, nome);
                };
            }
            DicaDoPob(nomeTb, () => _motor.EnviarAsync("dica_gema", new JsonObject { ["grupo"] = indice, ["gema"] = pos }));
            Celula(nomeTb, linha, 1);
            Celula(CampoNumero((int?)ge["nivel"] ?? 1, !doItem, v => MudarEquipamento(
                new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["nivel"] = v }, $"{nome}: {T("nivel")} {v}")), linha, 2);
            Celula(CampoNumero((int?)ge["qualidade"] ?? 0, !doItem, v => MudarEquipamento(
                new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["qualidade"] = v }, $"{nome}: {T("qualidade")} {v}")), linha, 3);
            Celula(CampoNumero((int?)ge["count"] ?? 1, !doItem, v => MudarEquipamento(
                new JsonObject { ["tipo"] = "gema", ["grupo"] = indice, ["gema"] = pos, ["count"] = v }, $"{nome}: Count {v}")), linha, 4);
            if (!doItem)
            {
                // Tira a gema do grupo (as de baixo sobem uma posição, como no PoB)
                var tirar = new TextBlock { Text = "✕", FontSize = 13, Foreground = Cinza, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = T("tirarGema", nome), Background = Brushes.Transparent };
                tirar.MouseEnter += (_, _) => tirar.Foreground = Cores.Hex("#F05050");
                tirar.MouseLeave += (_, _) => tirar.Foreground = Cinza;
                tirar.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    _gemaAberta = null;
                    _sugGemas = null;
                    MudarEquipamento(new JsonObject { ["tipo"] = "trocar_gema", ["grupo"] = indice, ["gema"] = pos, ["gemId"] = "" }, T("tirarGema", nome));
                };
                Celula(tirar, linha, 5);
            }
        }
        if (!doItem && links is { } l && gemas.Count >= l)
        {
            // Item cheio: no jogo não cabe outra gema ligada
            tabela.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var cheio = Texto(T("semSoqueteLivre", l), 12, Cinza);
            cheio.Margin = new Thickness(10, 4, 0, 0);
            cheio.TextWrapping = TextWrapping.Wrap;
            Celula(cheio, gemas.Count + 1, 1);
        }
        else if (!doItem)
        {
            tabela.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var novo = Texto("+ " + T("adicionarSuporte"), 12, Cinza);
            novo.Margin = new Thickness(10, 4, 0, 0);
            novo.Cursor = Cursors.Hand;
            novo.ToolTip = T("adicionarSuporteDica");
            novo.MouseEnter += (_, _) => novo.TextDecorations = TextDecorations.Underline;
            novo.MouseLeave += (_, _) => novo.TextDecorations = null;
            novo.MouseLeftButtonUp += (_, _) => AbrirTrocaGema(indice, gemas.Count + 1, null);
            Celula(novo, gemas.Count + 1, 1);
        }
        return tabela;
    }

    // Troca de gema: posição aberta, nível/qualidade escolhidos, resultado do motor e filtro por nome
    private (int Grupo, int Gema, string? Nome)? _gemaAberta;
    private int? _nivelGema, _qualGema;
    private JsonObject? _sugGemas;
    private string _filtroGema = "";
    private TextBlock? _textoSugGemas;
    private bool _calculandoGemas;

    // "Nv 20 · Q 20%" com os rótulos apagados, para não confundir nível com qualidade
    private static string NivelQualidade(int nivel, int qualidade) =>
        $"^x6E6E6E{T("nivelCurto")} ^xC8C8C8{nivel}^x6E6E6E  ·  Q ^xC8C8C8{qualidade}%";

    // Mesmo texto em larguras fixas, para os números ficarem alinhados de uma linha para outra no cartão
    private static StackPanel ColunaNivelQualidade(int nivel, int qualidade)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(Texto(T("nivelCurto"), 11, CinzaApagado));
        p.Children.Add(new TextBlock { Text = nivel.ToString(), FontSize = 11, Foreground = ValorClaro, Width = 18, TextAlignment = TextAlignment.Right });
        p.Children.Add(Texto("  ·  Q", 11, CinzaApagado));
        p.Children.Add(new TextBlock { Text = qualidade + "%", FontSize = 11, Foreground = ValorClaro, Width = 30, TextAlignment = TextAlignment.Right });
        return p;
    }

    private static readonly Brush CinzaApagado = Cores.Hex("#6E6E6E");
    private static readonly Brush ValorClaro = Cores.Hex("#C8C8C8");

    private void AbrirTrocaGema(int grupo, int gema, string? nome)
    {
        _gemaAberta = (grupo, gema, nome);
        _sugGemas = null;
        _filtroGema = "";
        MontarEditorGrupo();
        _ = SugerirGemasAsync();
    }

    private void FecharTrocaGema()
    {
        _gemaAberta = null;
        _sugGemas = null;
        MontarEditorGrupo();
    }

    // Seção de troca embaixo das gemas do grupo
    private void MontarTrocaGema()
    {
        if (_gemaAberta is not { } a) return;
        var objetivo = (ComboObjetivo.SelectedItem as OpcaoObjetivo)?.Rotulo ?? _objetivo;
        var secao = new Border { BorderBrush = BordaGrupo, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 8, 0, 0) };
        var pilha = new StackPanel();
        secao.Child = pilha;
        var cab = new DockPanel();
        var fechar = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 1), FontSize = 11, ToolTip = T("fechar") };
        fechar.Click += (_, _) => FecharTrocaGema();
        DockPanel.SetDock(fechar, Dock.Right);
        cab.Children.Add(fechar);
        cab.Children.Add(Texto(a.Nome is null ? T("adicionarSuporte") : T("trocarGemaTitulo", a.Nome), 14, Dourado, negrito: true));
        pilha.Children.Add(cab);
        pilha.Children.Add(new TextBlock { Text = T("trocarGemaExplica", objetivo), Foreground = Cinza, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 6) });

        // Nível e qualidade das gemas testadas, digitados pelo jogador; vazio = como cada uma está
        var linha = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        linha.Children.Add(CampoRotulado(T("nivel"), CampoOpcional(_nivelGema, 1, 30, T("nivelGemaDica"), v => { _nivelGema = v; RecalcularGemas(); })));
        linha.Children.Add(CampoRotulado(T("qualidade"), CampoOpcional(_qualGema, 0, 23, T("qualGemaDica"), v => { _qualGema = v; RecalcularGemas(); })));
        var busca = new TextBox { Text = _filtroGema, Width = 150 };
        busca.TextChanged += (_, _) =>
        {
            _filtroGema = busca.Text;
            MontarListaSugGemas();
        };
        linha.Children.Add(CampoRotulado(T("buscarGema"), busca));
        pilha.Children.Add(linha);
        _textoSugGemas = new TextBlock { Foreground = Cinza, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 4) };
        pilha.Children.Add(_textoSugGemas);
        _listaSug = new StackPanel();
        pilha.Children.Add(_listaSug);
        ListaTrocaGema.Children.Add(secao);
        MontarListaSugGemas();
    }

    private StackPanel? _listaSug;

    private void RecalcularGemas()
    {
        _sugGemas = null;
        MontarListaSugGemas();
        _ = SugerirGemasAsync();
    }

    // Número livre que pode ficar vazio (vazio = "como está"); aplica ao sair do campo ou com Enter
    private TextBox CampoOpcional(int? valor, int min, int max, string dica, Action<int?> aplicar)
    {
        var caixa = new TextBox { Text = valor?.ToString() ?? "", Width = 60, FontSize = 13, Padding = new Thickness(2, 0, 4, 0), Margin = new Thickness(0, 1, 6, 1), ToolTip = dica, HorizontalContentAlignment = HorizontalAlignment.Right };
        void Confirmar()
        {
            var t = caixa.Text.Trim();
            int? v = t.Length == 0 ? null : int.TryParse(t, out var n) ? Math.Clamp(n, min, max) : valor;
            caixa.Text = v?.ToString() ?? "";
            if (v != valor)
            {
                valor = v;
                aplicar(v);
            }
        }
        caixa.LostKeyboardFocus += (_, _) => Confirmar();
        caixa.KeyDown += (_, e) => { if (e.Key == Key.Enter) Confirmar(); };
        caixa.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        caixa.GotKeyboardFocus += (_, _) => caixa.SelectAll();
        return caixa;
    }

    private void MontarListaSugGemas()
    {
        if (_listaSug is null || _textoSugGemas is null || _gemaAberta is not { } a) return;
        _listaSug.Children.Clear();
        if (_sugGemas is null)
        {
            if (!_calculandoGemas) _textoSugGemas.Text = T("carregando");
            return;
        }
        var pos = (_sugGemas["posicoes"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault();
        var lista = (pos?["sugestoes"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        _textoSugGemas.Text = pos?["ativa"] is not null ? T("gemaAtivaSoNivel") : T("gemasTestadas", _sugGemas["testados"]);
        var filtro = _filtroGema.Trim();
        var sai = pos?["sai"] as JsonObject;
        var saiGanho = (double?)sai?["ganho"] ?? 0;
        foreach (var x in lista.Where(x => filtro.Length == 0 || ((string?)x["nome"] ?? "").Contains(filtro, StringComparison.OrdinalIgnoreCase)).Take(60))
        {
            var nome = (string?)x["nome"] ?? "?";
            var ganho = (double?)x["ganho"] ?? 0;
            var nivel = (int?)x["nivel"] ?? 1;
            var qual = (int?)x["qualidade"] ?? 0;
            var mesma = (bool?)x["mesma"] == true;
            var topo = new DockPanel();
            var pct = Texto($"{ganho:+0.00;-0.00;0}%", 14, ganho > 0.005 ? Cores.Hex("#4CD964") : ganho < -0.005 ? Cores.Hex("#F05050") : Cinza, negrito: true);
            DockPanel.SetDock(pct, Dock.Right);
            topo.Children.Add(pct);
            var tb = Colorido(((string?)x["cor"] ?? "^7") + nome + "   " + NivelQualidade(nivel, qual) + (mesma ? "  " + T("soNivelQualidade") : ""), 14);
            tb.FontWeight = FontWeights.SemiBold;
            topo.Children.Add(tb);
            var p = new StackPanel();
            p.Children.Add(topo);
            p.Children.Add(Texto($"DPS {(double?)x["dps"] ?? 0:+0.0;-0.0;0}%   ·   EHP {(double?)x["ehp"] ?? 0:+0.0;-0.0;0}%", 12, Cinza));
            // Valor escondido: ganho se a carga/condição que a gema usa estiver ligada
            foreach (var pt in (x["potencial"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var gp = (double?)pt["ganho"] ?? 0;
                var linhaPot = new TextBlock { FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap, ToolTip = T("potencialDica") };
                linhaPot.Inlines.Add(new Run("⚡ " + T("potencialSe", ((string?)pt["rotulo"] ?? "").TrimEnd('?', ':') + "?") + " ") { Foreground = Cores.Hex("#E0B040") });
                linhaPot.Inlines.Add(new Run($"{gp:+0.00;-0.00;0}%") { Foreground = gp > 0.005 ? Cores.Hex("#4CD964") : gp < -0.005 ? Cores.Hex("#F05050") : Cinza, FontWeight = FontWeights.SemiBold });
                p.Children.Add(linhaPot);
            }
            // Clear: mais área, projéteis, chain ou pierce (o PoB não calcula limpar mapa)
            var clear = (x["impacto"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(i => (string?)i["k"] is "raio" or "projeteis" or "corrente" or "perfura" && ((double?)i["d"] ?? 0) > ((double?)i["a"] ?? 0)).ToList();
            if (clear.Count > 0)
            {
                var cl = Texto("🧹 " + T("clearMelhor") + ": " + string.Join(", ", Comparar.Impacto(new JsonArray(clear.Select(c => c.DeepClone()).ToArray())).Select(v => v.Texto)), 12, Cores.Hex("#6CC4E0"));
                cl.TextWrapping = TextWrapping.Wrap;
                p.Children.Add(cl);
            }
            if (sai is not null && x["entra"] is not null && a.Nome is { } velha)
            {
                // Os dois lados da troca somam o total; nomes e explicação ficam na dica
                var entra = (double?)x["entra"] ?? 0;
                var ef = (double?)x["eficiencia"];
                var lados = new TextBlock { FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap };
                Run Parte(string texto, Brush cor, bool negrito = false) => new(texto) { Foreground = cor, FontWeight = negrito ? FontWeights.SemiBold : FontWeights.Normal };
                Brush CorDe(double v) => v > 0.005 ? Cores.Hex("#4CD964") : v < -0.005 ? Cores.Hex("#F05050") : Cinza;
                lados.Inlines.Add(Parte(T("saiCurto") + " ", Cinza));
                lados.Inlines.Add(Parte($"{saiGanho:+0.00;-0.00;0}%", CorDe(saiGanho)));
                lados.Inlines.Add(Parte("   ·   " + T("entraCurto") + " ", Cinza));
                lados.Inlines.Add(Parte($"{entra:+0.00;-0.00;0}%", CorDe(entra)));
                lados.Inlines.Add(Parte("   ·   " + T("eficienciaTroca") + " ", Cinza));
                lados.Inlines.Add(ef is { } e ? Parte($"{e:0.00}×", CorDe(e - 1), true) : Parte("—", Cinza));
                lados.ToolTip = ef is { } e2 ? T("eficienciaExplica", $"{e2 * 100:0}", velha, nome) : T("atualNaoRende", velha);
                p.Children.Add(lados);
            }
            var gemId = (string?)x["gemId"];
            var desc = a.Nome is null ? T("suporteAdicionado", nome, nivel, qual) : mesma ? $"{nome}: {TextoPob.Limpar(NivelQualidade(nivel, qual))}" : T("gemaTrocada", a.Nome, nome, nivel, qual);
            var cartao = new Border
            {
                Child = p,
                Background = FundoGrupo,
                BorderBrush = BordaGrupo,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(10, 5, 10, 6),
                Margin = new Thickness(0, 0, 0, 4),
                Cursor = Cursors.Hand,
            };
            cartao.MouseEnter += (_, _) => cartao.Background = FundoGrupoMouse;
            cartao.MouseLeave += (_, _) => cartao.Background = FundoGrupo;
            cartao.ToolTip = DicaTrocaGema(a.Nome, nome, sai, x);
            ToolTipService.SetInitialShowDelay(cartao, 250);
            ToolTipService.SetShowDuration(cartao, 60000);
            cartao.MouseLeftButtonUp += (_, _) =>
            {
                // Depois de trocar, a posição passa a ter a gema nova
                _gemaAberta = (a.Grupo, a.Gema, nome);
                MudarEquipamento(new JsonObject { ["tipo"] = "trocar_gema", ["grupo"] = a.Grupo, ["gema"] = a.Gema, ["gemId"] = gemId, ["nivel"] = nivel, ["qualidade"] = qual }, desc);
            };
            _listaSug.Children.Add(cartao);
        }
        if (a.Nome is not null && pos?["ativa"] is null)
            _listaSug.Children.Add(Cartao(Texto(T("tirarGema", a.Nome), 13, Cinza), false, () =>
            {
                var nome = a.Nome;
                _gemaAberta = null;
                _sugGemas = null;
                MudarEquipamento(new JsonObject { ["tipo"] = "trocar_gema", ["grupo"] = a.Grupo, ["gema"] = a.Gema, ["gemId"] = "" }, T("tirarGema", nome));
            }));
    }

    // Dica do cartão: stats que mudam ao tirar a atual, ao pôr a nova e o resultado da troca
    private static object? DicaTrocaGema(string? velha, string nova, JsonObject? sai, JsonObject x)
    {
        var p = new StackPanel { MaxWidth = 420 };
        void Bloco(string titulo, JsonNode? impacto)
        {
            var v = Comparar.Impacto(impacto);
            p.Children.Add(new TextBlock { Text = titulo, Foreground = Dourado, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, p.Children.Count > 0 ? 6 : 0, 0, 1) });
            if (v.Count == 0) p.Children.Add(new TextBlock { Text = "  " + T("semMudanca"), Foreground = Cinza, FontSize = 12 });
            foreach (var l in v) p.Children.Add(new TextBlock { Text = "  " + l.Texto, Foreground = l.Cor, FontSize = 12 });
        }
        if (sai is not null && velha is not null && x["entraImpacto"] is not null)
        {
            Bloco(T("tiraGema", velha), sai["impacto"]);
            Bloco(T("poeGema", nova), x["entraImpacto"]);
        }
        Bloco(T("resultadoTroca"), x["impacto"]);
        foreach (var pt in (x["potencial"] as JsonArray ?? []).OfType<JsonObject>())
            Bloco("⚡ " + T("potencialSe", ((string?)pt["rotulo"] ?? "").TrimEnd('?', ':') + "?"), pt["impacto"]);
        return p;
    }

    private async Task SugerirGemasAsync()
    {
        if (_gemaAberta is not { } a || _calculandoGemas || _xmlOriginal is null) return;
        // Logo depois de uma troca o app ainda está ocupado atualizando: espera terminar
        while (_ocupado)
        {
            await Task.Delay(100);
            if (_gemaAberta != a || _calculandoGemas) return;
        }
        _calculandoGemas = true;
        Ocupado(true);
        try
        {
            var r = await _motor.EnviarAsync("sugerir_gemas", new JsonObject
            {
                ["grupo"] = a.Grupo,
                ["gema"] = a.Gema,
                ["nivel"] = _nivelGema is { } nv ? nv : "atual",
                ["qualidade"] = _qualGema is { } q ? q : "atual",
                ["objetivo"] = _objetivo,
                ["pesoDefesa"] = SliderPeso.Value,
            });
            if (_gemaAberta == a) _sugGemas = r as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            _sugGemas = new JsonObject();
            MostrarErro(ex, T("erroGemas"));
        }
        finally
        {
            _calculandoGemas = false;
            Ocupado(false);
        }
        MontarListaSugGemas();
    }

    // Número aplicado ao sair do campo ou com Enter, só se mudou
    private static TextBox CampoNumero(int valor, bool editavel, Action<int> aplicar)
    {
        var caixa = new TextBox
        {
            Text = valor.ToString(),
            IsEnabled = editavel,
            Margin = new Thickness(3, 1, 3, 1),
            Padding = new Thickness(2, 0, 4, 0),
            FontSize = 13,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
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
        caixa.GotKeyboardFocus += (_, _) => caixa.SelectAll();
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
