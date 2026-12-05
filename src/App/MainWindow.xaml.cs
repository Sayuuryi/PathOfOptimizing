using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Otimizador.App.Controles;
using Otimizador.App.Servicos;
using static Otimizador.App.Textos;

namespace Otimizador.App;

public partial class MainWindow : Window
{
    private readonly MotorCliente _motor = new();
    private readonly Preferencias _prefs = Preferencias.Carregar();
    private readonly ObservableCollection<TrocaVM> _trocas = new();
    private readonly ObservableCollection<PassoVM> _passos = new();
    private readonly StringBuilder _log = new();
    private string? _xmlOriginal;
    private string _nomeBuild = "Build";
    private JsonNode? _statsOriginais;
    private JsonArray? _painelOriginal;
    private bool _arvoreAlterada;
    private bool _ocupado;
    private bool _otimizando;
    private bool _iniciado;
    private string _objetivo = "dps";
    private string? _contaImportada;
    // Cada clique num passo ganha um número; respostas atrasadas de cliques antigos não mudam a tela
    private int _versaoPasso;
    private PassoVM? _passoAtual;
    // Dados crus das trocas, para refazer os textos quando o idioma muda
    private readonly List<(int Numero, JsonNode Troca)> _eventosTroca = new();
    private JsonNode? _resultadoFinal;
    private string _chaveMensagem = "msgArvoreAtual";
    private JsonNode? _config;
    private bool _calculosSujos = true;
    private bool _montandoConfig;

    public MainWindow()
    {
        Textos.Aplicar(_prefs.Idioma);
        InitializeComponent();
        ComboIdioma.SelectedIndex = Idioma == "en" ? 1 : 0;
        Raiz.LayoutTransform = _escalaUi;
        PreencherEscalas();
        if (_prefs.LarguraEsquerda >= 320) ColunaEsquerda.Width = new GridLength(_prefs.LarguraEsquerda);
        SizeChanged += (_, _) => AplicarEscala();
        // Trocar de monitor devolve o DPI real à janela: a escala é aplicada de novo
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(AplicarEscala);
        ChkProcurarAtualizacoes.IsChecked = _prefs.ProcurarAtualizacoes;
        TextoVersao.Text = T("versaoAtual", Atualizador.TextoAtual);
        TextoVersaoTopo.Text = "v" + Atualizador.TextoAtual;
        Atualizador.LimparSobras();
        ListaTrocas.ItemsSource = _trocas;
        ListaPassos.ItemsSource = _passos;
        _trocas.CollectionChanged += (_, _) => TextoSemTrocas.Visibility = _trocas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _passos.CollectionChanged += (_, _) => TextoSemPassos.Visibility = _passos.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
        PreencherObjetivos(0);
        Arvore.PassoPedido += d => Navegar(d);
        Arvore.NodoAlternado += AlternarProtegido;
        Arvore.NodoClicado += id => _ = EditarNodoAsync(id);
        Arvore.NodoSobMouse += id =>
        {
            _dicaPendente = id;
            _relogioDica.Stop();
            _relogioDica.Start();
        };
        _relogioDica.Tick += async (_, _) =>
        {
            _relogioDica.Stop();
            await PedirComparacaoAsync(_dicaPendente);
        };
        AtualizarProtegidos();
        _motor.EventoRecebido += e => Dispatcher.BeginInvoke(() => TratarEvento(e));
        _motor.LogRecebido += l => Dispatcher.BeginInvoke(() => Registrar(l));
        Loaded += async (_, _) => await IniciarAsync();
        Closed += (_, _) => _motor.Dispose();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Configuracoes.Visibility == Visibility.Visible) FecharConfiguracoes_Click(this, new RoutedEventArgs());
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key is Key.OemPlus or Key.Add) { MudarEscala(+0.1); e.Handled = true; }
            else if (e.Key is Key.OemMinus or Key.Subtract) { MudarEscala(-0.1); e.Handled = true; }
            else if (e.Key is Key.D0 or Key.NumPad0) { DefinirEscala(1); e.Handled = true; }
            else if (e.Key is Key.Z or Key.Y && e.OriginalSource is not TextBox) { _ = DesfazerArvoreAsync(refazer: e.Key == Key.Y); e.Handled = true; }
        };
        _iniciado = true;
    }

    private readonly ScaleTransform _escalaUi = new(1, 1);
    private bool _mudandoEscala;

    private static readonly double[] Escalas = [0, 1, 1.15, 1.3, 1.5, 1.75];

    private void PreencherEscalas()
    {
        foreach (var e in Escalas)
        {
            var item = new ComboBoxItem { Tag = e };
            if (e == 0) item.SetResourceReference(ContentControl.ContentProperty, "t.automatico");
            else item.Content = $"{e * 100:0}%";
            ComboEscala.Items.Add(item);
        }
        MarcarEscala();
    }

    private void MarcarEscala()
    {
        _mudandoEscala = true;
        ComboEscala.SelectedIndex = Array.FindIndex(Escalas, x => Math.Abs(x - _prefs.Tamanho) < 0.001);
        _mudandoEscala = false;
    }

    // Automático: a tela de 1500x920 é a base; janelas maiores crescem até 160%. Nunca passa do que cabe na janela
    private void AplicarEscala()
    {
        if (ActualWidth <= 0 || PresentationSource.FromVisual(this)?.CompositionTarget is not { } alvo) return;
        var cabe = Math.Max(1, Math.Min(ActualWidth / 1180, ActualHeight / 720));
        var e = _prefs.Tamanho > 0 ? _prefs.Tamanho : Math.Clamp(Math.Min(ActualWidth / 1500, ActualHeight / 920), 1, 1.6);
        e = Math.Floor(Math.Min(e, cabe) * 20) / 20;
        var dpi = alvo.TransformToDevice.M11 * e;
        if (Math.Abs(_escalaUi.ScaleX - e) < 0.001 && Math.Abs(VisualTreeHelper.GetDpi(this).DpiScaleX - dpi) < 0.001) return;
        _escalaUi.ScaleX = _escalaUi.ScaleY = e;
        // A janela passa a se ver com o DPI já ampliado: bordas e textos caem em pixels inteiros em vez de borrar
        VisualTreeHelper.SetRootDpi(this, new DpiScale(dpi, dpi));
        TextOptions.SetTextFormattingMode(Raiz, e == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        Controles.Pergunta.Escala = e;
    }

    private void DefinirEscala(double escala)
    {
        _prefs.Tamanho = escala;
        _prefs.Salvar();
        MarcarEscala();
        AplicarEscala();
    }

    private void MudarEscala(double passo) => DefinirEscala(Math.Clamp(Math.Round((_escalaUi.ScaleX + passo) * 20) / 20, 0.8, 2));

    private void Escala_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_mudandoEscala || (ComboEscala.SelectedItem as ComboBoxItem)?.Tag is not double escala) return;
        DefinirEscala(escala);
    }

    private void Divisoria_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _prefs.LarguraEsquerda = ColunaEsquerda.ActualWidth;
        _prefs.Salvar();
    }

    private void PreencherObjetivos(int indice)
    {
        ComboObjetivo.ItemsSource = new OpcaoObjetivo[]
        {
            new("dps", T("objDps"), T("objDpsDica")),
            new("fulldps", T("objFull"), T("objFullDica")),
            new("ehp", T("objEhp"), T("objEhpDica")),
            new("maxhit", T("objMaxhit"), T("objMaxhitDica")),
            new("equilibrado", T("objEquilibrado"), T("objEquilibradoDica")),
        };
        ComboObjetivo.SelectedIndex = indice;
    }

    private void Objetivo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ComboObjetivo.SelectedItem is not OpcaoObjetivo o) return;
        _objetivo = o.Id;
        ComboObjetivo.ToolTip = o.Descricao;
        PainelPeso.Visibility = o.Id == "equilibrado" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Fonte_Checked(object sender, RoutedEventArgs e)
    {
        if (PainelBuilds is null) return;
        PainelBuilds.Visibility = FonteBuilds.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelCodigo.Visibility = FonteCodigo.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelConta.Visibility = FonteConta.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AbaResultado_Checked(object sender, RoutedEventArgs e)
    {
        if (PainelGuia is null) return;
        PainelGuia.Visibility = AbaGuia.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelLista.Visibility = AbaLista.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelCalculos.Visibility = AbaCalculos.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelItens.Visibility = AbaItens.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PainelGemas.Visibility = AbaGemas.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (AbaItens.IsChecked == true || AbaGemas.IsChecked == true) _ = AtualizarEquipamentoAsync(forcar: true);
        CaixaLog.Visibility = AbaRegistro.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (AbaRegistro.IsChecked == true) MostrarRegistro();
        if (AbaCalculos.IsChecked == true) _ = CarregarCalculosAsync();
    }

    private async Task IniciarAsync()
    {
        AtualizarListaBuilds();
        Status(T("stAbrindoPob"));
        try
        {
            var pronto = await _motor.IniciarAsync();
            Status(T("stPobPronto", Atualizador.TextoAtual, pronto["versao"]?["pob"]));
            await AplicarFundoDoPobAsync();
            if (_prefs.ProcurarAtualizacoes) _ = ProcurarAtualizacaoAsync(manual: false);
        }
        catch (Exception e)
        {
            Status(T("stErro", e.Message));
            Controles.Pergunta.Mensagem(this, T("erroIniciar"), e.Message + "\n\n" + T("erroPob"), erro: true);
        }
    }

    // O fundo do PoB: a imagem Background2 da árvore repetida a cada 100 px (main:DrawBackground)
    private async Task AplicarFundoDoPobAsync()
    {
        try
        {
            var arte = await _motor.EnviarAsync("arte_interface");
            if ((string?)arte?["fundo"] is not { } caminho || ArtePob.Arquivo(caminho) is not { } img) return;
            var pincel = new ImageBrush(img) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 100, 100) };
            pincel.Freeze();
            FundoJanela.Fill = pincel;
        }
        catch (Exception e) when (e is MotorException or InvalidOperationException)
        {
            Registrar("Fundo do PoB indisponível: " + e.Message);
        }
    }

    private void Status(string texto)
    {
        TextoStatus.Text = texto;
        Registrar("» " + texto);
    }

    private void MensagemArvore(string chave)
    {
        _chaveMensagem = chave;
        Arvore.DefinirMensagem(T(chave));
    }

    private void Registrar(string linha)
    {
        _log.AppendLine($"[{DateTime.Now:HH:mm:ss}] {linha}");
        if (_log.Length > 200_000) _log.Remove(0, _log.Length - 150_000);
        // A caixa só é refeita com a aba aberta: texto grande custa caro para refazer
        if (CaixaLog.Visibility == Visibility.Visible) MostrarRegistro();
    }

    private void MostrarRegistro()
    {
        CaixaLog.Text = _log.ToString();
        CaixaLog.ScrollToEnd();
    }

    // O botão que começou a busca vira "Parar" sem sumir nem piscar; o outro fica desabilitado
    private void Ocupado(bool ocupado, bool otimizando = false)
    {
        _ocupado = ocupado;
        _otimizando = otimizando;
        AbasFonte.IsEnabled = !ocupado;
        GradeConfig.IsEnabled = !ocupado;
        PainelItens.IsEnabled = PainelGemas.IsEnabled = !ocupado;
        var livre = !ocupado && _xmlOriginal is not null;
        BotaoOtimizar.SetResourceReference(ContentControl.ContentProperty, otimizando && !_modoReinicio ? "t.parar" : "t.otimizar");
        BotaoOtimizar.IsEnabled = (otimizando && !_modoReinicio) || livre;
        BotaoReiniciar.SetResourceReference(ContentControl.ContentProperty, otimizando && _modoReinicio ? "t.parar" : "t.reinicializar");
        BotaoReiniciar.IsEnabled = (otimizando && _modoReinicio) || livre;
        BotaoAnoint.IsEnabled = livre;
        Progresso.Visibility = ocupado ? Visibility.Visible : Visibility.Hidden;
        Progresso.IsIndeterminate = ocupado;
        BotaoCopiar.IsEnabled = BotaoRestaurar.IsEnabled = !ocupado && _arvoreAlterada;
        // Salvar vale para qualquer build aberta (com a configuração mudada aqui, por exemplo), não só a otimizada
        BotaoSalvar.IsEnabled = !ocupado && _xmlOriginal is not null;
        BotaoSalvar.Visibility = _xmlOriginal is not null ? Visibility.Visible : Visibility.Collapsed;
        // Só aparecem quando existe uma árvore otimizada; botão desabilitado à toa só polui a tela
        BotaoCopiar.Visibility = BotaoRestaurar.Visibility = _arvoreAlterada ? Visibility.Visible : Visibility.Collapsed;
        if (!ocupado) TextoProgresso.Text = "";
    }

    private void MostrarErro(Exception e, string titulo)
    {
        var msg = e is MotorException me ? me.Resumo : e.Message;
        Status(titulo + ": " + msg);
        if (e is MotorException) Registrar(e.Message);
        Controles.Pergunta.Mensagem(this, titulo, msg, erro: true);
    }

    private void AtualizarListaBuilds()
    {
        var selecionada = (ListaBuilds.SelectedItem as BuildLocal)?.Caminho;
        var builds = BuildsDoPob.Listar(BuildsDoPob.PastaPadrao);
        ListaBuilds.ItemsSource = builds;
        ListaBuilds.SelectedItem = builds.FirstOrDefault(b => string.Equals(b.Caminho, selecionada, StringComparison.OrdinalIgnoreCase));
        if (builds.Count == 0) Registrar("Nenhuma build encontrada em " + BuildsDoPob.PastaPadrao);
        VigiarPastaBuilds();
    }

    // A lista acompanha a pasta de builds sozinha (o PoB ou o Explorer criando, apagando ou renomeando arquivos)
    private FileSystemWatcher? _vigia;
    private readonly System.Windows.Threading.DispatcherTimer _relogioLista = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private void VigiarPastaBuilds()
    {
        if (_vigia is not null || !Directory.Exists(BuildsDoPob.PastaPadrao)) return;
        _relogioLista.Tick += (_, _) =>
        {
            _relogioLista.Stop();
            AtualizarListaBuilds();
        };
        _vigia = new FileSystemWatcher(BuildsDoPob.PastaPadrao, "*.xml")
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
        };
        FileSystemEventHandler mudou = (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _relogioLista.Stop();
            _relogioLista.Start();
        });
        _vigia.Created += mudou;
        _vigia.Deleted += mudou;
        _vigia.Renamed += (s, e) => mudou(s, e);
        _vigia.EnableRaisingEvents = true;
    }

    private static string NomeDeArquivo(string nome) => string.Concat(nome.Split(Path.GetInvalidFileNameChars())).Trim();

    private void ListaBuilds_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2) RenomearBuild_Click(sender, e);
        else if (e.Key == Key.Delete) ExcluirBuild_Click(sender, e);
        else if (e.Key == Key.Enter) AbrirBuildLocal_Click(sender, e);
    }

    private void RenomearBuild_Click(object sender, RoutedEventArgs e)
    {
        if (ListaBuilds.SelectedItem is not BuildLocal b) return;
        var novo = Controles.Pergunta.Texto(this, T("renomear"), T("novoNome"), b.Nome);
        if (novo is null || NomeDeArquivo(novo) is not { Length: > 0 } limpo || limpo == b.Nome) return;
        var destino = Path.Combine(Path.GetDirectoryName(b.Caminho)!, limpo + ".xml");
        try
        {
            if (File.Exists(destino) && !string.Equals(destino, b.Caminho, StringComparison.OrdinalIgnoreCase))
            {
                Controles.Pergunta.Mensagem(this, T("renomear"), T("jaExiste", limpo));
                return;
            }
            File.Move(b.Caminho, destino);
            // Proteções e o nome da build aberta acompanham o arquivo
            if (_prefs.Protegidos.Remove(b.Nome, out var ids))
            {
                _prefs.Protegidos[limpo] = ids;
                _prefs.Salvar();
            }
            if (_nomeBuild == b.Nome)
            {
                _nomeBuild = limpo;
                TextoNomeBuild.Text = limpo;
            }
            if (string.Equals(_caminhoBuild, b.Caminho, StringComparison.OrdinalIgnoreCase)) _caminhoBuild = destino;
            AtualizarListaBuilds();
            ListaBuilds.SelectedItem = (ListaBuilds.ItemsSource as List<BuildLocal>)?.FirstOrDefault(x => x.Caminho == destino);
            Status(T("stRenomeada", limpo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarErro(ex, T("renomear"));
        }
    }

    private void DuplicarBuild_Click(object sender, RoutedEventArgs e)
    {
        if (ListaBuilds.SelectedItem is not BuildLocal b) return;
        var novo = Controles.Pergunta.Texto(this, T("duplicar"), T("novoNome"), b.Nome + " (2)");
        if (novo is null || NomeDeArquivo(novo) is not { Length: > 0 } limpo) return;
        var destino = Path.Combine(Path.GetDirectoryName(b.Caminho)!, limpo + ".xml");
        try
        {
            if (File.Exists(destino))
            {
                Controles.Pergunta.Mensagem(this, T("duplicar"), T("jaExiste", limpo));
                return;
            }
            File.Copy(b.Caminho, destino);
            AtualizarListaBuilds();
            Status(T("stSalvo", limpo + ".xml"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarErro(ex, T("duplicar"));
        }
    }

    // Vai para a Lixeira, dá para recuperar
    private void ExcluirBuild_Click(object sender, RoutedEventArgs e)
    {
        if (ListaBuilds.SelectedItem is not BuildLocal b) return;
        if (!Controles.Pergunta.Confirmar(this, T("excluir"), T("confirmarExcluir", b.Nome), T("excluir"), T("cancelar"))) return;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(b.Caminho, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            if (string.Equals(_caminhoBuild, b.Caminho, StringComparison.OrdinalIgnoreCase)) _caminhoBuild = null;
            AtualizarListaBuilds();
            Status(T("stExcluida", b.Nome));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            MostrarErro(ex, T("excluir"));
        }
    }

    private void MostrarPasta_Click(object sender, RoutedEventArgs e)
    {
        var alvo = (ListaBuilds.SelectedItem as BuildLocal)?.Caminho;
        var args = alvo is not null ? $"/select,\"{alvo}\"" : $"\"{BuildsDoPob.PastaPadrao}\"";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    private void AtualizarBuilds_Click(object sender, RoutedEventArgs e) => AtualizarListaBuilds();

    private async void AbrirBuildLocal_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || ListaBuilds.SelectedItem is not BuildLocal b) return;
        string xml;
        try
        {
            xml = await File.ReadAllTextAsync(b.Caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MostrarErro(ex, T("erroLer"));
            return;
        }
        await CarregarXmlAsync(xml, b.Nome, alertar: true, caminho: b.Caminho);
    }

    private async void CarregarCodigo_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || string.IsNullOrWhiteSpace(CaixaCodigo.Text)) return;
        Ocupado(true);
        Status(T("stLendoCodigo"));
        string xml;
        try
        {
            xml = await CodigoPob.ObterXmlAsync(CaixaCodigo.Text);
        }
        catch (Exception ex)
        {
            Ocupado(false);
            MostrarErro(ex, T("erroCodigo"));
            return;
        }
        await CarregarXmlAsync(xml, "Build importada", alertar: true);
    }

    // Arquivo da build aberta na pasta do PoB; null para código, link ou personagem importado
    private string? _caminhoBuild;

    private async Task CarregarXmlAsync(string xml, string nome, bool alertar, string? caminho = null)
    {
        Ocupado(true);
        Status(T("stCalculando", nome));
        var ok = false;
        try
        {
            var resumo = await _motor.EnviarAsync("carregar_xml", new JsonObject { ["xml"] = xml, ["nome"] = nome });
            // Voltar à árvore original (mesmo XML) mantém a configuração mudada aqui como não salva
            var mesmaBuild = xml == _xmlOriginal;
            if (!mesmaBuild) _configNaoSalva = false;
            _caminhoBuild = caminho ?? (mesmaBuild ? _caminhoBuild : null);
            _xmlOriginal = xml;
            _xmlPendente = false;
            _nomeBuild = nome;
            await DepoisDeCarregarAsync(resumo!);
            ok = true;
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T("erroAbrir"));
        }
        finally
        {
            Ocupado(false);
        }
        if (ok) await VerificarConfigAsync(alertar);
    }

    private async Task DepoisDeCarregarAsync(JsonNode resumo)
    {
        _comparacoes.Clear();
        _protegidos = _prefs.Protegidos.TryGetValue(_nomeBuild, out var salvos) ? salvos.ToHashSet() : [];
        AtualizarProtegidos();
        _arvoreAlterada = false;
        _arvoreNaoSalva = false;
        _trocas.Clear();
        _eventosTroca.Clear();
        _resultadoFinal = null;
        _statsOriginais = resumo["stats"];
        _painelOriginal = resumo["painel"] as JsonArray;
        _calculosSujos = true;
        _anoints = null;
            _sugGemas = null;
        MostrarResumo(resumo);
        SecaoBuild.Visibility = Visibility.Collapsed;
        ReiniciarPassos();
        await RecarregarArvoreAsync(enquadrar: true);
        await MostrarPassoAsync(_passos[0], animar: false, forcar: true);
        ListaPassos.SelectedIndex = 0;
        MensagemArvore("msgArvoreAtual");
        Status(T("stCarregada", _nomeBuild));
        if (AbaCalculos.IsChecked == true) await CarregarCalculosAsync();
        await AtualizarEquipamentoAsync(forcar: true);
    }

    // Edição à mão, como no PoB: a árvore muda e aparece na hora; o cálculo vem logo depois sem travar o próximo clique
    private bool _editandoArvore;
    private readonly System.Diagnostics.Stopwatch _tempoClique = new();
    private double _msArvore;
    private int _versaoEdicao;

    private async Task EditarNodoAsync(int id)
    {
        if (_ocupado || _editandoArvore || _xmlOriginal is null) return;
        if (_arvoreAlterada && !Controles.Pergunta.Confirmar(this, T("editarOtimizadaTitulo"), T("editarOtimizadaTexto"), T("editar"), T("cancelar"))) return;
        _editandoArvore = true;
        _tempoClique.Restart();
        try
        {
            JsonNode? efeito = null;
            if (!Arvore.EstaAlocado(id) && Arvore.TipoDoNodo(id) == "Mastery")
            {
                var m = await _motor.EnviarAsync("opcoes_maestria", new JsonObject { ["nodo"] = id });
                if ((bool?)m?["maestria"] == true)
                {
                    var opcoes = (m!["opcoes"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                    if (opcoes.Count == 0)
                    {
                        Status(T("maestriaSemOpcao"));
                        return;
                    }
                    var textos = opcoes.Select(o => (string?)o["texto"] ?? "?").Append(T("cancelar")).ToArray();
                    var escolha = Controles.Pergunta.Escolher(this, (string?)m["nome"] ?? T("maestria"), T("escolhaMaestria"), textos);
                    if (escolha >= opcoes.Count) return;
                    efeito = (int?)opcoes[escolha]["id"];
                }
            }
            var r = await _motor.EnviarAsync("editar_nodo", new JsonObject { ["nodo"] = id, ["efeito"] = efeito });
            Status(T((bool?)r!["alocado"] == true ? "nodoColocado" : "nodoTirado", (string?)r["nodoNome"] ?? "?"));
            await MostrarArvoreEditadaAsync(r);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            MostrarErro(ex, T("erroEditar"));
        }
        finally
        {
            _editandoArvore = false;
        }
    }

    // Ctrl+Z e Ctrl+Y: a pilha de desfazer da própria árvore do PoB
    private async Task DesfazerArvoreAsync(bool refazer)
    {
        if (_ocupado || _editandoArvore || _xmlOriginal is null) return;
        if (_arvoreAlterada && !Controles.Pergunta.Confirmar(this, T("editarOtimizadaTitulo"), T("editarOtimizadaTexto"), T("editar"), T("cancelar"))) return;
        _editandoArvore = true;
        try
        {
            var r = await _motor.EnviarAsync("desfazer_arvore", new JsonObject { ["refazer"] = refazer });
            if ((bool?)r?["mudou"] != true)
            {
                Status(T(refazer ? "nadaRefazer" : "nadaDesfazer"));
                return;
            }
            Status(T(refazer ? "edicaoRefeita" : "edicaoDesfeita"));
            await MostrarArvoreEditadaAsync(r!);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            MostrarErro(ex, T("erroEditar"));
        }
        finally
        {
            _editandoArvore = false;
        }
    }

    // Desenho novo trocado só nos pedaços que mudaram, sem mexer na câmera; o guia (se havia) fecha
    private async Task MostrarArvoreEditadaAsync(JsonNode r)
    {
        var versao = ++_versaoEdicao;
        _arvoreAlterada = false;
        _arvoreNaoSalva = false;
        _configNaoSalva = true;
        _trocas.Clear();
        _eventosTroca.Clear();
        _resultadoFinal = null;
        _comparacoes.Clear();
        Arvore.DefinirMarcas([], []);
        if ((bool?)r["nodosMudaram"] == true) await RecarregarArvoreAsync(enquadrar: false);
        else
        {
            Arvore.EsquecerCenas();
            Arvore.AtualizarAlocados((r["alocados"] as JsonArray ?? []).Select(x => (int)x!));
        }
        ReiniciarPassos();
        var chave = CenaDoPasso(_passos[0]).Chave;
        if (r["desenho"] is { } d) await Arvore.GuardarCenaAsync(chave, d, mostrar: true);
        _msArvore = _tempoClique.Elapsed.TotalMilliseconds;
        _ = RecalcularAsync(versao);
    }

    private async Task RecalcularAsync(int versao)
    {
        try
        {
            var resumo = await _motor.EnviarAsync("recalcular");
            // Outro clique já veio: o cálculo dele é que vale
            if (versao != _versaoEdicao || resumo is null) return;
            _statsOriginais = resumo["stats"];
            _painelOriginal = resumo["painel"] as JsonArray;
            _calculosSujos = true;
            _anoints = null;
            _sugGemas = null;
            _comparacoes.Clear();
            MostrarResumo(resumo);
            // Tempo de cada clique no Registro: dá para comparar entre PCs
            if (_tempoClique.IsRunning) Registrar(T("tempoClique", _msArvore.ToString("F0"), _tempoClique.Elapsed.TotalMilliseconds.ToString("F0")));
            _tempoClique.Reset();
            ReiniciarPassos();
            await MostrarPassoAsync(_passos[0], animar: false, forcar: true, mover: false);
            ListaPassos.SelectedIndex = 0;
            MensagemArvore("msgArvoreEditada");
            var usados = (int?)resumo["pontosUsados"] ?? 0;
            var maximo = (int?)resumo["pontosMaximos"] ?? 0;
            // O resto (XML da build, Cálculos, Itens/Gemas) espera os cliques pararem, para não atrasar o próximo
            _xmlPendente = true;
            await Task.Delay(400);
            if (versao != _versaoEdicao) return;
            await SincronizarXmlAsync();
            if (AbaCalculos.IsChecked == true) await CarregarCalculosAsync();
            await AtualizarEquipamentoAsync(forcar: true);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            MostrarErro(ex, T("erroEditar"));
        }
    }

    // Build aberta depois de edições à mão: o XML é tirado do motor só quando alguém precisa dele
    private bool _xmlPendente;

    private async Task SincronizarXmlAsync()
    {
        if (!_xmlPendente) return;
        _xmlPendente = false;
        _xmlOriginal = (string?)(await _motor.EnviarAsync("exportar_xml"))?["xml"] ?? _xmlOriginal;
    }

    // Nodos protegidos (clique direito na árvore), guardados por build nas preferências
    private HashSet<int> _protegidos = [];

    private void AlternarProtegido(int id)
    {
        if (!_protegidos.Remove(id)) _protegidos.Add(id);
        SalvarProtegidos();
    }

    private void SalvarProtegidos()
    {
        if (_xmlOriginal is not null)
        {
            if (_protegidos.Count == 0) _prefs.Protegidos.Remove(_nomeBuild);
            else _prefs.Protegidos[_nomeBuild] = _protegidos.Order().ToList();
            _prefs.Salvar();
        }
        AtualizarProtegidos();
    }

    private void AtualizarProtegidos()
    {
        Arvore.DefinirTravados(_protegidos);
        TextoProtegidos.Text = "🔒 " + T("protegidos", _protegidos.Count);
        BotaoLimparProtegidos.IsEnabled = _protegidos.Count > 0;
    }

    private void LimparProtegidos_Click(object sender, RoutedEventArgs e)
    {
        _protegidos.Clear();
        SalvarProtegidos();
    }

    // Dica do mouse: o motor calcula com a função do PoB quanto o nodo dá ou tira; fica guardada por passo
    private readonly System.Windows.Threading.DispatcherTimer _relogioDica = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly Dictionary<(int Passo, int Id), List<(string, Brush)>> _comparacoes = new();
    private int _dicaPendente;
    private bool _pedindoDica;

    private async Task PedirComparacaoAsync(int id)
    {
        if (_ocupado || _pedindoDica || _xmlOriginal is null) return;
        var passo = _passoAtual is { } p ? CenaDoPasso(p).Passo : -1;
        if (_comparacoes.TryGetValue((passo, id), out var pronto))
        {
            Arvore.DefinirComparacao(id, pronto);
            return;
        }
        _pedindoDica = true;
        try
        {
            var r = await _motor.EnviarAsync("dica_nodo", new JsonObject { ["nodo"] = id, ["passo"] = passo });
            var linhas = new List<(string, Brush)>();
            foreach (var l in (r?["nodo"] as JsonArray ?? []).Concat(r?["caminho"] as JsonArray ?? []))
                linhas.Add(LinhaPob((string?)l ?? ""));
            if (linhas.Count == 0) linhas.Add((T("semMudanca"), Brushes.Gainsboro));
            var pontos = (int?)r?["pontos"] ?? 0;
            if (pontos > 1) linhas.Add((T((bool?)r?["alocado"] == true ? "pontosDependentes" : "pontosAteNodo", pontos), Brushes.Gainsboro));
            _comparacoes[(passo, id)] = linhas;
            Arvore.DefinirComparacao(id, linhas);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            Registrar("Dica do nodo: " + ex.Message);
        }
        finally
        {
            _pedindoDica = false;
        }
        // O mouse pode ter ido para outro nodo enquanto o motor calculava
        if (_dicaPendente != id) await PedirComparacaoAsync(_dicaPendente);
    }

    // Linha do PoB com códigos ^xRRGGBB: texto limpo e a cor do primeiro código
    private static (string, Brush) LinhaPob(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"\^x([0-9A-Fa-f]{6})");
        var cor = m.Success ? Cores.Hex("#" + m.Groups[1].Value) : Brushes.Gainsboro;
        return (Controles.TextoPob.Limpar(s), cor);
    }

    // Posições e textos dos nodos (dica do mouse e enquadramento); os desenhos de cada passo saem do PoB
    private async Task RecarregarArvoreAsync(bool enquadrar, bool limparCenas = true)
    {
        _comparacoes.Clear();
        // Mesma build: o desenho atual fica na tela até o novo chegar; outra build começa do zero
        if (limparCenas)
        {
            if (enquadrar) Arvore.LimparCenas();
            else Arvore.EsquecerCenas();
        }
        var arvore = await _motor.EnviarAsync("arvore");
        Arvore.Carregar(arvore!, enquadrar);
    }

    private PassoVM PassoOriginal() =>
        new(0, "0", T("arvoreOriginal"), Brushes.White, T("comoNoPob"), null, _statsOriginais, _painelOriginal);

    private void ReiniciarPassos()
    {
        _versaoPasso++;
        _passoAtual = null;
        _passos.Clear();
        _passos.Add(PassoOriginal());
    }

    private JsonNode? _resumo;

    // Barra de cima da árvore: nível, pontos usados no passo (e quanto mudou desde o original) e o que o passo faz
    private void AtualizarBarraArvore(PassoVM p)
    {
        if (_resumo is not { } r) return;
        var usados = (int?)r["pontosUsados"] ?? 0;
        var maximo = (int?)r["pontosMaximos"] ?? 0;
        var agora = usados;
        foreach (var x in _passos)
        {
            if (x.Troca is null || x.Indice > (p.EhFinal ? int.MaxValue : p.Indice)) continue;
            agora += ParsePontos(x.Troca.Numero, "pontosAdicionados") - ParsePontos(x.Troca.Numero, "pontosRemovidos");
        }
        BarraNivel.Text = T("barraNivel", r["nivel"]);
        // Pontos a mais que o nível permite: aviso suave na própria barra (o PoB também deixa, só mostra o número)
        BarraPontos.Text = T("barraPontos", agora, maximo) + (maximo > agora ? "  (" + T("barraLivres", maximo - agora) + ")"
            : agora > maximo && maximo > 0 ? "  · " + T("barraSobrando", agora - maximo) : "");
        BarraPontos.Foreground = agora > maximo && maximo > 0 ? (Brush)FindResource("Aviso") : (Brush)FindResource("Texto");
        BarraPontos.ToolTip = agora > maximo && maximo > 0 ? T("barraSobrandoDica", agora - maximo) : null;
        var delta = agora - usados;
        BarraPontosDelta.Text = delta == 0 ? "" : (delta > 0 ? "+" : "") + delta;
        BarraPontosDelta.Foreground = (Brush)FindResource(delta > 0 ? "Verde" : "Vermelho");
        var asc = (int?)r["pontosAscendencia"] ?? 0;
        BarraAsc.Text = T("barraAsc", asc) + (asc > 8 ? "  · " + T("barraSobrando", asc - 8) : "");
        BarraAsc.Foreground = asc > 8 ? (Brush)FindResource("Aviso") : (Brush)FindResource("Texto");
        var total = _passos.Count(x => x.Troca is not null);
        BarraPasso.Text = p.Troca is { } t
            ? T("barraPasso", t.Numero, total, ParsePontos(t.Numero, "pontosRemovidos"), ParsePontos(t.Numero, "pontosAdicionados"))
            : p.EhFinal ? T("barraFinal", total) : T("barraOriginal");
    }

    private int ParsePontos(int numero, string campo) =>
        _eventosTroca.Where(e => e.Numero == numero).Select(e => (int?)e.Troca[campo] ?? 0).FirstOrDefault();

    private void MostrarResumo(JsonNode r)
    {
        _resumo = r;
        CartaoBuild.Visibility = Visibility.Visible;
        TextoNomeBuild.Text = _nomeBuild;
        var asc = (string?)r["ascendencia"];
        var classe = string.IsNullOrEmpty(asc) || asc == "None" ? (string?)r["classe"] : asc;
        TextoClasse.Text = T("classeNivel", classe, r["nivel"]);
        TextoSkill.Text = T("skillPrincipal", (string?)r["skill"] ?? "—");
        TextoPontos.Text = T("pontosArvore", r["pontosUsados"], r["pontosMaximos"], ((string?)r["versaoArvore"])?.Replace('_', '.'));
        var itens = (r["itens"] as JsonArray ?? []).Count;
        var joias = (r["joias"] as JsonArray ?? []).Count;
        TextoNomeBuild.ToolTip = T("itensJoias", itens, joias);
        var avisos = (r["avisos"] as JsonArray ?? []).Select(a => (string?)a).Where(a => !string.IsNullOrEmpty(a)).ToList();
        TextoAvisos.Text = avisos.Count > 0 ? T("avisosPob", string.Join("; ", avisos)) : "";
        TextoAvisos.Visibility = avisos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoTopo.Text = $"{_nomeBuild}  ·  {TextoClasse.Text}";
    }

    // Barra de stats do PoB

    private readonly record struct ValorStat(double? N, string V, bool Pct, bool Menor, int Casas, string Suf, string Rotulo);

    private static Dictionary<string, ValorStat> Indexar(JsonArray? painel)
    {
        var r = new Dictionary<string, ValorStat>();
        foreach (var l in (painel ?? []).OfType<JsonObject>())
        {
            if ((string?)l["k"] is not { } k || r.ContainsKey(k)) continue;
            r[k] = new((double?)l["n"], (string?)l["v"] ?? "", (bool?)l["p"] == true, (bool?)l["m"] == true,
                (int?)l["d"] ?? 0, (string?)l["s"] ?? "", (string?)l["r"] ?? k);
        }
        return r;
    }

    // Diferença no formato da stat (casas e sufixo do PoB); as marcadas com compPercent mostram em %
    private string Diferenca(ValorStat o, double n, out Brush cor)
    {
        cor = (Brush)FindResource("Apagado");
        if (o.N is not { } a) return "";
        var diff = n - a;
        var limite = 0.5 * Math.Pow(10, -o.Casas);
        if (Math.Abs(diff) < limite) return "";
        var melhor = o.Menor ? diff < 0 : diff > 0;
        cor = (Brush)FindResource(melhor ? "Verde" : "Vermelho");
        if (o.Pct)
        {
            if (a == 0) return T("novo");
            var p = (n / a - 1) * 100;
            return (p >= 0 ? "+" : "") + p.ToString(Math.Abs(p) < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + "%";
        }
        return (diff >= 0 ? "+" : "") + Formatar.Compacto(diff, o.Casas) + o.Suf;
    }

    // Os valores do passo como o PoB mostra; Δ desde o original e destaque no que mudou neste passo
    private void MostrarPainel(JsonArray? atual, JsonArray? anterior, bool comparar)
    {
        var original = Indexar(_painelOriginal);
        var antes = anterior is null ? null : Indexar(anterior);
        var linhas = new List<StatLinha>();
        var apagado = (Brush)FindResource("Apagado");
        var vistos = new HashSet<string>();
        foreach (var l in (atual ?? []).OfType<JsonObject>())
        {
            if ((bool?)l["sep"] == true)
            {
                if (linhas.Count > 0 && !linhas[^1].Sep) linhas.Add(new StatLinha("", "", "", apagado, true, false, null));
                continue;
            }
            // Linha de informação do PoB (parte da skill, de onde vem, mensagem da skill): só texto
            if ((string?)l["nota"] is { } nota)
            {
                linhas.Add(new StatLinha(nota, "", "", apagado, false, false, null));
                continue;
            }
            if ((string?)l["titulo"] is { } titulo)
            {
                linhas.Add(new StatLinha("^xE0E070" + T(titulo == "minion" ? "lacaio" : "jogador"), "", "", apagado, false, false, null));
                continue;
            }
            var k = (string?)l["k"] ?? "";
            vistos.Add(k);
            var n = (double?)l["n"];
            var delta = "";
            Brush cor = apagado;
            string? dica = null;
            if (comparar && original.TryGetValue(k, out var o))
            {
                if (n is { } v) delta = Diferenca(o, v, out cor);
                dica = T("valorOriginal", TextoPob.Limpar(o.V));
            }
            else if (comparar && n is not null)
            {
                delta = T("novo");
                cor = (Brush)FindResource("Verde");
            }
            var destaque = antes is not null && (!antes.TryGetValue(k, out var p) || p.N is { } pn && n is { } nn && Math.Abs(pn - nn) > 1e-6);
            linhas.Add(new StatLinha((string?)l["r"] ?? "", Formatar.ValorPob((string?)l["v"] ?? ""), delta, cor, false, destaque, dica));
        }
        // Stats que sumiram no passo (ex.: ES zerado) ficam no fim, em vermelho
        if (comparar)
        {
            foreach (var (k, o) in original.Where(x => !vistos.Contains(x.Key) && x.Value.N is not null))
            {
                var delta = Diferenca(o, 0, out var cor);
                linhas.Add(new StatLinha(o.Rotulo, "^x808080—", delta, cor, false, antes?.ContainsKey(k) == true, T("valorOriginal", TextoPob.Limpar(o.V))));
            }
        }
        TabelaStats.ItemsSource = linhas;
    }

    private string RealmSelecionado => (ComboRealm.SelectedItem as ComboBoxItem)?.Tag as string ?? "pc";

    private async void BuscarPersonagens_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || string.IsNullOrWhiteSpace(CaixaConta.Text)) return;
        Ocupado(true);
        Status(T("stBuscandoConta"));
        try
        {
            var (conta, personagens) = await ContaPoe.ListarAsync(CaixaConta.Text, RealmSelecionado);
            _contaImportada = conta;
            CaixaConta.Text = conta;
            ListaPersonagens.ItemsSource = personagens;
            Status(T("stPersonagens", personagens.Count));
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T("erroConta"));
        }
        finally
        {
            Ocupado(false);
        }
    }

    private async void ImportarPersonagem_Click(object sender, RoutedEventArgs e)
    {
        if (_ocupado || ListaPersonagens.SelectedItem is not ContaPoe.Personagem p) return;
        string? xmlBase = null;
        if (UsarConfigBase.IsChecked == true)
        {
            if (ListaBuilds.SelectedItem is not BuildLocal b)
            {
                Controles.Pergunta.Mensagem(this, T("faltaBuild"), T("faltaBuildMsg"));
                return;
            }
            xmlBase = await File.ReadAllTextAsync(b.Caminho);
        }
        Ocupado(true);
        Status(T("stBaixando", p.Nome));
        var ok = false;
        try
        {
            var (itens, passivas) = await ContaPoe.BaixarPersonagemAsync(_contaImportada ?? CaixaConta.Text, p.Nome, RealmSelecionado);
            Status(T("stImportando", p.Nome));
            var args = new JsonObject
            {
                ["nome"] = p.Nome,
                ["personagem"] = p.Dados.DeepClone(),
                ["itens"] = itens,
                ["passivas"] = passivas,
            };
            if (xmlBase is not null) args["xmlBase"] = xmlBase;
            var resumo = await _motor.EnviarAsync("importar_personagem", args);
            _caminhoBuild = null;
            var xml = await _motor.EnviarAsync("exportar_xml");
            _xmlOriginal = (string?)xml!["xml"];
            _nomeBuild = p.Nome;
            await DepoisDeCarregarAsync(resumo!);
            if (xmlBase is null) Registrar(T("avisoSemConfig"));
            ok = true;
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T("erroImportar"));
        }
        finally
        {
            Ocupado(false);
        }
        if (ok) await VerificarConfigAsync(alertar: true);
    }

    private static double LerNumero(TextBox caixa, double padrao)
    {
        var t = caixa.Text.Replace(',', '.').Trim();
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : padrao;
    }

    private bool _modoReinicio;

    private async void Otimizar_Click(object sender, RoutedEventArgs e) => await BuscarAsync(reiniciar: false);

    private async void Reinicializar_Click(object sender, RoutedEventArgs e) => await BuscarAsync(reiniciar: true);

    // Trocas a partir da árvore atual ou, na reinicialização, a árvore montada de novo a partir da classe
    private async Task BuscarAsync(bool reiniciar)
    {
        if (_otimizando)
        {
            _motor.Cancelar();
            TextoProgresso.Text = T("stParando");
            return;
        }
        if (_ocupado || _xmlOriginal is null) return;
        _modoReinicio = reiniciar;
        Ocupado(true, otimizando: true);
        _trocas.Clear();
        _eventosTroca.Clear();
        _resultadoFinal = null;
        ReiniciarPassos();
        ListaPassos.SelectedIndex = 0;
        AbaGuia.IsChecked = true;
        try
        {
            await SincronizarXmlAsync();
            if (_arvoreAlterada)
            {
                Status(T("stVoltando"));
                await _motor.EnviarAsync("carregar_xml", new JsonObject { ["xml"] = _xmlOriginal, ["nome"] = _nomeBuild });
                _arvoreAlterada = false;
            }
            Status(T(reiniciar ? "stReiniciando" : "stProcurando"));
            // Full DPS sem nenhum grupo marcado no PoB vale zero: o motor usa o DPS da skill principal no lugar
            if (_objetivo == "fulldps" && _resumo is { } rs && ((double?)rs["stats"]?["fulldps"] ?? 0) <= 0) Registrar(T("fullDpsVazio"));
            MensagemArvore(reiniciar ? "msgReiniciando" : "msgProcurando");
            var args = new JsonObject
            {
                ["objetivo"] = _objetivo,
                ["pesoDefesa"] = SliderPeso.Value,
                ["perdaMaximaOutra"] = LerNumero(CaixaPerda, 5),
                ["manterResistencias"] = ChkResist.IsChecked == true,
                ["manterAtributos"] = ChkAtributos.IsChecked == true,
                ["mexerKeystones"] = ChkKeystones.IsChecked == true,
                ["usarPontosLivres"] = ChkPontosLivres.IsChecked == true,
                ["maxTrocas"] = (int)LerNumero(CaixaMaxTrocas, 20),
                ["maxPontosRamo"] = (int)Math.Clamp(LerNumero(CaixaRamo, 4), 1, 10),
                ["travados"] = new JsonArray(_protegidos.Select(i => (JsonNode)i).ToArray()),
                ["protegerCondicoes"] = ChkProtegerCondicoes.IsChecked == true,
            };
            var r = await _motor.EnviarAsync(reiniciar ? "reinicializar" : "otimizar", args);
            if ((r!["travadosAuto"] as JsonArray)?.Count is > 0 and var nAuto) Registrar(T("travadosAuto", nAuto));
            _arvoreAlterada = ((r!["trocas"] as JsonArray)?.Count ?? 0) > 0;
            _arvoreNaoSalva = _arvoreAlterada;
            // Reinicialização desfeita no fim (pior ou fora das regras): a árvore refeita mostrada ao vivo sai da lista
            if (!_arvoreAlterada && _trocas.Count > 0)
            {
                _trocas.Clear();
                _eventosTroca.Clear();
                ReiniciarPassos();
            }
            _calculosSujos = true;
            _anoints = null;
            _sugGemas = null;
            Arvore.DefinirTestando([]);
            await RecarregarArvoreAsync(enquadrar: false);
            Ocupado(false);
            if (_arvoreAlterada)
            {
                _resultadoFinal = r;
                _passos.Add(PassoFinal(r));
                MensagemArvore("msgGuiaPronto");
                ListaPassos.SelectedIndex = _passos.Count - 1;
            }
            else
            {
                MensagemArvore("msgNenhuma");
                await MostrarPassoAsync(_passos[0], animar: false, forcar: true);
            }
            var segundos = ((double?)r["tempoMs"] ?? 0) / 1000;
            var cancelado = (bool?)r["cancelado"] == true;
            if (reiniciar)
            {
                var refeita = (r["trocas"] as JsonArray)?.FirstOrDefault();
                if ((string?)r["motivoReinicio"] is { } motivo) Status(T("stReinicioSem", motivo));
                else if (refeita is null) Status(cancelado ? T("parado") : T("stNenhuma"));
                else
                {
                    Status(T("stReinicioPronto", T(cancelado ? "parado" : "pronto"), segundos, refeita["pontosRemovidos"], refeita["pontosAdicionados"]));
                    var origem = (string?)r["origem"] == "zero" ? "reinicioDoZero" : ((int?)r["rodadasAceitas"] ?? 0) > 0 ? "reinicioDaAtual" : "reinicioIgualNormal";
                    Registrar(T(origem));
                }
            }
            else Status(_trocas.Count == 0 ? T("stNenhuma") : T("stPronto", T(cancelado ? "parado" : "pronto"), _trocas.Count, segundos));
            var pontosSobrando = (int?)r["pontosLivresSobrando"] ?? 0;
            if (pontosSobrando > 0)
                Registrar($"A árvore otimizada deixou {pontosSobrando} ponto(s) sem usar.");
            // O modo Auto do PoB baixaria o nível por causa dos pontos sobrando
            if ((bool?)r["nivelFixoManual"] == true)
                Registrar($"O nível ficou fixo em {(int?)r["nivel"]} (Manual) na build otimizada, para o PoB não reduzi-lo pelos pontos sobrando.");
            if (AbaCalculos.IsChecked == true) await CarregarCalculosAsync();
        await AtualizarEquipamentoAsync(forcar: true);
        }
        catch (Exception ex)
        {
            Arvore.DefinirMarcas([], []);
            Arvore.DefinirTestando([]);
            MostrarErro(ex, T("erroOtimizar"));
        }
        finally
        {
            Ocupado(false);
        }
    }

    private PassoVM PassoFinal(JsonNode r)
    {
        var variacoes = Variacoes(_statsOriginais!, r["depois"]!);
        return new PassoVM(_passos.Count, "Σ", T("resultadoFinal"), variacoes.FirstOrDefault()?.Cor ?? Brushes.White,
            variacoes.FirstOrDefault()?.Texto ?? T("nTrocas", _trocas.Count), null, r["depois"], r["painelDepois"] as JsonArray);
    }

    private string TextoFinal()
    {
        if (_resultadoFinal is not { } r) return "";
        var antes = (r["alocadosAntes"] as JsonArray ?? []).Select(x => (int)x!).ToHashSet();
        var depois = (r["alocadosDepois"] as JsonArray ?? []).Select(x => (int)x!).ToHashSet();
        return T("finalInfo", _trocas.Count, antes.Except(depois).Count(), depois.Except(antes).Count());
    }

    private void TratarEvento(JsonNode e)
    {
        switch ((string?)e["tipo"])
        {
            case "progresso_gemas":
                if (_textoSugGemas is not null) _textoSugGemas.Text = T("testandoGemas", e["feitos"], e["total"]);
                Progresso.IsIndeterminate = false;
                Progresso.Maximum = Math.Max(1, (double?)e["total"] ?? 1);
                Progresso.Value = (double?)e["feitos"] ?? 0;
                break;
            case "progresso_anoint":
                if (_textoAnoint is not null) _textoAnoint.Text = T("testandoAnoint", e["feitos"], e["total"]);
                Progresso.IsIndeterminate = false;
                Progresso.Maximum = Math.Max(1, (double?)e["total"] ?? 1);
                Progresso.Value = (double?)e["feitos"] ?? 0;
                break;
            case "progresso":
                var feitos = (double?)e["feitos"] ?? 0;
                var total = Math.Max(1, (double?)e["total"] ?? 1);
                Progresso.IsIndeterminate = false;
                Progresso.Maximum = total;
                Progresso.Value = feitos;
                TextoProgresso.Text = _modoReinicio ? T("stProgressoReinicio", e["fase"], feitos, total) : T("stProgresso", e["iteracao"], e["fase"], feitos, total);
                break;
            case "troca":
                var t = e["troca"]!;
                var numero = (int?)e["iteracao"] ?? _trocas.Count + 1;
                _eventosTroca.Add((numero, t));
                var passo = PassoDaTroca(numero, t);
                _trocas.Add(passo.Troca!);
                _passos.Add(passo);
                Registrar((bool?)t["reinicio"] == true ? $"{T("arvoreRefeita")}: {passo.Troca!.Resumo}" : $"Troca {numero}: {passo.Troca!.Resumo}");
                break;
            case "parcial" when _otimizando:
                // Busca em andamento: verde entra, vermelho sai, pontilhado branco é o que está sendo medido agora
                var sai = (e["sai"] as JsonArray ?? []).Select(x => (int)x!).ToList();
                var entra = (e["entra"] as JsonArray ?? []).Select(x => (int)x!).ToList();
                Arvore.DefinirMarcas(sai, entra);
                Arvore.DefinirTestando((e["testando"] as JsonArray ?? []).Select(x => (int)x!));
                Arvore.DefinirMensagem(T("msgAoVivo", entra.Count, sai.Count));
                break;
            case "reinicio_desfeito":
                Registrar(T("stReinicioSem", e["motivo"]));
                break;
            case "recusada":
                Registrar($"Troca desfeita: o PoB passou a avisar \"{e["motivo"]}\".");
                break;
        }
    }

    private PassoVM PassoDaTroca(int numero, JsonNode t)
    {
        var troca = CriarTroca(numero, t);
        var primeira = troca.Variacoes.FirstOrDefault();
        var sub = (bool?)t["reinicio"] == true ? T("arvoreRefeita") + " · " + troca.Pontos : troca.Pontos;
        return new PassoVM(numero, numero.ToString(), primeira?.Texto ?? T("troca"), primeira?.Cor ?? Brushes.White,
            sub, troca, t["depois"], t["painel"] as JsonArray, AlertaDaTroca(troca, t));
    }

    // Marca trocas que merecem atenção: perda grande em alguma stat ou nodo que depende de uma opção desligada
    private string? AlertaDaTroca(TrocaVM troca, JsonNode t)
    {
        var antes = t["antes"]!;
        var depois = t["depois"]!;
        string? pior = null;
        var piorPerda = 0.0;
        foreach (var (chave, rotulo, pontos) in Comparar.Stats.Where(x => !x.Chave.StartsWith("res")))
        {
            if (chave == _objetivo) continue;
            var a = (double?)antes[chave] ?? 0;
            var d = (double?)depois[chave] ?? 0;
            var perda = pontos ? (a - d) / 5 : a > 0 ? (a - d) / a / 0.10 : 0;
            if (perda >= 1 && perda > piorPerda)
            {
                piorPerda = perda;
                pior = pontos ? $"{T(rotulo)} {d - a:0}" : $"{T(rotulo)} {Formatar.Percentual(a, d)}";
            }
        }
        if (pior is not null) return T("perdaGrande", pior);
        var condicao = troca.Remover.Concat(troca.Adicionar).SelectMany(n => n.Condicoes).FirstOrDefault(c => !c.Ativa);
        return condicao is null ? null : T("alertaCondicao", condicao.Rotulo);
    }

    private List<VariacaoVM> Variacoes(JsonNode antes, JsonNode depois) => Comparar.Variacoes(antes, depois, _objetivo);

    private TrocaVM CriarTroca(int numero, JsonNode t)
    {
        var rem = (t["remover"] as JsonArray ?? []).Select(n => NodoVM.De(n!)).ToList();
        var add = (t["adicionar"] as JsonArray ?? []).Select(n => NodoVM.De(n!)).ToList();
        return new TrocaVM(numero, rem, add, Variacoes(t["antes"]!, t["depois"]!), T("pontosSaemEntram", t["pontosRemovidos"], t["pontosAdicionados"]));
    }

    // Refaz trocas e passos com o idioma novo, ficando no mesmo passo
    private void RecriarPassos()
    {
        var indice = Math.Max(0, ListaPassos.SelectedIndex);
        _trocas.Clear();
        ReiniciarPassos();
        foreach (var (numero, t) in _eventosTroca)
        {
            var p = PassoDaTroca(numero, t);
            _trocas.Add(p.Troca!);
            _passos.Add(p);
        }
        if (_resultadoFinal is { } r && _arvoreAlterada) _passos.Add(PassoFinal(r));
        ListaPassos.SelectedIndex = Math.Min(indice, _passos.Count - 1);
    }

    // Guia passo a passo

    private void ListaPassos_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ListaPassos.SelectedItem is PassoVM p) _ = MostrarPassoAsync(p);
        if (ListaPassos.SelectedItem is not null) ListaPassos.ScrollIntoView(ListaPassos.SelectedItem);
    }

    private void Navegar(int delta)
    {
        if (_passos.Count == 0) return;
        var i = Math.Clamp(Math.Max(0, ListaPassos.SelectedIndex) + delta, 0, _passos.Count - 1);
        ListaPassos.SelectedIndex = i;
    }

    private void PassoAnterior_Click(object sender, RoutedEventArgs e) => Navegar(-1);
    private void PassoProximo_Click(object sender, RoutedEventArgs e) => Navegar(1);

    private void VerNaArvore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not int numero) return;
        AbaGuia.IsChecked = true;
        var p = _passos.FirstOrDefault(x => x.Troca?.Numero == numero);
        if (p is not null) ListaPassos.SelectedItem = p;
    }

    private void Recolher_Click(object sender, RoutedEventArgs e)
    {
        var aberto = RolagemPasso.Visibility == Visibility.Visible;
        RolagemPasso.Visibility = aberto ? Visibility.Collapsed : Visibility.Visible;
        BotaoRecolher.Content = aberto ? "▴" : "▾";
    }

    // Chave da cena desenhada pelo PoB para cada passo (o final usa a comparação completa)
    private static (string Chave, int Passo) CenaDoPasso(PassoVM p) => p.EhFinal ? ("final", -1) : ($"p{p.Indice}", p.Indice);

    // Painel, estatísticas e câmera mudam na hora; o desenho do PoB chega logo depois (e fica em cache)
    private async Task MostrarPassoAsync(PassoVM p, bool animar = true, bool forcar = false, bool mover = true)
    {
        if (ReferenceEquals(p, _passoAtual) && !forcar) return;
        _passoAtual = p;
        var versao = ++_versaoPasso;
        var indice = _passos.IndexOf(p);
        BotaoAnterior.IsEnabled = indice > 0;
        BotaoProximo.IsEnabled = indice >= 0 && indice < _passos.Count - 1;
        AtualizarPainelPasso(p);
        AtualizarStatsDoPasso(p);
        AtualizarBarraArvore(p);

        var sai = p.Troca?.Remover.Select(n => n.Id).ToList() ?? [];
        var entra = p.Troca?.Adicionar.Select(n => n.Id).ToList() ?? [];
        Arvore.DefinirMarcas(sai, entra);
        PainelPasso.UpdateLayout();
        Arvore.Cobertura = new Thickness(0, 44, 0, PainelPasso.Visibility == Visibility.Visible ? PainelPasso.ActualHeight + 20 : 0);
        if (mover) Arvore.IrPara(sai.Concat(entra).ToList(), animar);

        // Durante a otimização o motor está ocupado; o desenho vem quando ela terminar
        if (_ocupado && !forcar) return;
        var (chave, passo) = CenaDoPasso(p);
        if (Arvore.TemCena(chave))
        {
            Arvore.MostrarCena(chave);
        }
        else
        {
            TextoCarregandoPasso.Visibility = Visibility.Visible;
            try
            {
                var d = await _motor.EnviarAsync("desenhar_passo", new JsonObject { ["passo"] = passo });
                await Arvore.GuardarCenaAsync(chave, d!, mostrar: versao == _versaoPasso);
            }
            catch (Exception ex) when (ex is MotorException or InvalidOperationException)
            {
                Registrar("Não foi possível desenhar o passo: " + ex.Message);
            }
            finally
            {
                if (versao == _versaoPasso) TextoCarregandoPasso.Visibility = Visibility.Collapsed;
            }
        }
        if (versao == _versaoPasso) await PreCarregarVizinhosAsync(indice, versao);
    }

    // Deixa o próximo e o anterior prontos para a troca de passo ser instantânea
    private async Task PreCarregarVizinhosAsync(int indice, int versao)
    {
        foreach (var i in new[] { indice + 1, indice - 1 })
        {
            if (versao != _versaoPasso || _ocupado || i < 0 || i >= _passos.Count) return;
            var (chave, passo) = CenaDoPasso(_passos[i]);
            if (Arvore.TemCena(chave)) continue;
            try
            {
                var d = await _motor.EnviarAsync("desenhar_passo", new JsonObject { ["passo"] = passo });
                await Arvore.GuardarCenaAsync(chave, d!, mostrar: false);
            }
            catch (Exception ex) when (ex is MotorException or InvalidOperationException)
            {
                return;
            }
        }
    }

    private void AtualizarPainelPasso(PassoVM p)
    {
        var total = _passos.Count(x => x.Troca is not null);
        // Árvore original sem trocas: o cartão só repetiria o que a barra de cima e a lista já dizem
        PainelPasso.Visibility = p.EhOriginal && total == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (p.Troca is { } t)
        {
            TextoPassoTitulo.Text = T("passoDeN", t.Numero, total);
            TextoPassoPontos.Text = t.Pontos;
            ListaVariacoesPasso.ItemsSource = t.Variacoes;
            TextoPassoInfo.Text = p.Alerta ?? "";
            DetalhePasso.Content = t;
            DetalhePasso.Visibility = Visibility.Visible;
        }
        else if (p.EhFinal)
        {
            TextoPassoTitulo.Text = T("resultadoFinal");
            TextoPassoPontos.Text = "";
            ListaVariacoesPasso.ItemsSource = Variacoes(_statsOriginais!, p.Stats!);
            TextoPassoInfo.Text = TextoFinal();
            DetalhePasso.Content = null;
            DetalhePasso.Visibility = Visibility.Collapsed;
        }
        else
        {
            TextoPassoTitulo.Text = T("arvoreOriginal");
            TextoPassoPontos.Text = "";
            ListaVariacoesPasso.ItemsSource = null;
            TextoPassoInfo.Text = total > 0 ? T("originalInfoN", total) : T("originalInfo");
            DetalhePasso.Content = null;
            DetalhePasso.Visibility = Visibility.Collapsed;
        }
    }

    private void AtualizarStatsDoPasso(PassoVM p)
    {
        TextoPassoInfo.Visibility = TextoPassoInfo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TextoPassoInfo.Foreground = (Brush)FindResource(p.Alerta is not null && p.Troca is not null ? "Aviso" : "Apagado");
        if (p.EhOriginal)
        {
            TextoColunaAgora.SetResourceReference(TextBlock.TextProperty, "t.original");
            MostrarPainel(_painelOriginal, null, comparar: false);
            return;
        }
        var indice = _passos.IndexOf(p);
        // O final destaca o que mudou desde o original; um passo, o que mudou só nele
        var anterior = p.EhFinal ? _painelOriginal : _passos[Math.Max(0, indice - 1)].Painel ?? _painelOriginal;
        if (p.EhFinal) TextoColunaAgora.SetResourceReference(TextBlock.TextProperty, "t.final");
        else TextoColunaAgora.Text = T("passoN", p.Indice);
        MostrarPainel(p.Painel ?? _painelOriginal, anterior, comparar: true);
    }

    // Cálculos (aba Calcs do PoB)

    private async Task CarregarCalculosAsync()
    {
        if (!_calculosSujos || _ocupado || _xmlOriginal is null) return;
        _calculosSujos = false;
        try
        {
            var secoes = await _motor.EnviarAsync("calculos") as JsonArray ?? [];
            MontarCalculos(secoes);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            _calculosSujos = true;
            Registrar("Cálculos indisponíveis: " + ex.Message);
        }
    }

    // Aba Calcs organizada por assunto (os grupos do CalcSections do PoB): dano, recursos e defesa.
    // Tabelas largas ocupam a linha toda; as listas de "nome: valor" viram cartões iguais lado a lado
    private static readonly Brush FundoZebra = CriarPincel(0x16, 0x1B, 0x23);
    private static readonly Brush FundoCartaoCalc = CriarPincel(0x11, 0x15, 0x1C);
    private static readonly Brush BordaCartaoCalc = CriarPincel(0x23, 0x2B, 0x36);
    private static readonly Brush RotuloCalc = CriarPincel(0xA8, 0xA8, 0xA8);

    private static SolidColorBrush CriarPincel(byte r, byte g, byte b)
    {
        var p = new SolidColorBrush(Color.FromRgb(r, g, b));
        p.Freeze();
        return p;
    }

    private void MontarCalculos(JsonArray secoes)
    {
        GradeCalculos.Children.Clear();
        var todas = secoes.OfType<JsonObject>().ToList();
        foreach (var (grupo, titulo, explica) in new[] { (1, "calcGrupoDano", "calcGrupoDanoDica"), (2, "calcGrupoRecursos", "calcGrupoRecursosDica"), (3, "calcGrupoDefesa", "calcGrupoDefesaDica") })
        {
            var doGrupo = todas.Where(x => GrupoCalculo(x) == grupo).ToList();
            if (doGrupo.Count == 0) continue;
            GradeCalculos.Children.Add(new TextBlock { Text = T(titulo), FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Cores.Hex("#E0E070"), Margin = new Thickness(2, GradeCalculos.Children.Count > 0 ? 18 : 4, 0, 0) });
            GradeCalculos.Children.Add(new TextBlock { Text = T(explica), FontSize = 12, Foreground = Cinza, Margin = new Thickness(2, 1, 0, 8), TextWrapping = TextWrapping.Wrap });
            // Largas primeiro, uma por linha
            foreach (var sec in doGrupo.Where(x => ((int?)x["largura"] ?? 1) >= 3))
            {
                var c = CartaoCalculo(sec, largo: true);
                c.Margin = new Thickness(0, 0, 0, 10);
                GradeCalculos.Children.Add(c);
            }
            var colunas = new PainelColunas { LarguraColuna = 300, Esticar = true };
            foreach (var sec in doGrupo.Where(x => ((int?)x["largura"] ?? 1) < 3)) colunas.Children.Add(CartaoCalculo(sec, largo: false));
            if (colunas.Children.Count > 0) GradeCalculos.Children.Add(colunas);
        }
    }

    // Grupo do CalcSections do PoB; "Damage Taken" fica no grupo de dano lá, mas é defesa
    private static int GrupoCalculo(JsonObject s) => (string?)s["id"] == "DamageTaken" ? 3 : (int?)s["grupo"] ?? 1;

    // Um cartão por seção: faixa com a cor do PoB, título e o valor principal; depois cada parte com suas linhas
    private Border CartaoCalculo(JsonObject s, bool largo)
    {
        var corPob = (string?)s["cor"];
        var cor = corPob is not null && corPob.StartsWith("^x") ? Cores.Hex("#" + corPob[2..]) : Cores.Hex("#C8C8C8");
        var pilha = new StackPanel();
        Grid.SetIsSharedSizeScope(pilha, true);
        var partes = (s["partes"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        for (var pi = 0; pi < partes.Count; pi++)
        {
            var parte = partes[pi];
            // Título da parte e o resumo do PoB (ex.: "Skill Hit Damage    1,019,151.8 DPS")
            var cab = new DockPanel { Margin = new Thickness(0, pi == 0 ? 0 : 10, 0, 6) };
            if ((string?)parte["extra"] is { Length: > 0 } extra)
            {
                var ex = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right };
                TextoPob.SetTexto(ex, "^7" + extra);
                DockPanel.SetDock(ex, Dock.Right);
                cab.Children.Add(ex);
            }
            cab.Children.Add(new TextBlock { Text = TextoPob.Limpar((string?)parte["rotulo"]), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = cor, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            pilha.Children.Add(cab);
            pilha.Children.Add(TabelaCalculo((parte["linhas"] as JsonArray ?? []).OfType<JsonObject>().ToList(), largo));
        }
        // Faixa colorida à esquerda, como a cor da caixa no PoB
        var corpo = new DockPanel();
        corpo.Children.Add(new Border { Width = 4, Background = cor, CornerRadius = new CornerRadius(7, 0, 0, 7) });
        DockPanel.SetDock(corpo.Children[0], Dock.Left);
        corpo.Children.Add(new Border { Padding = new Thickness(12, 9, 12, 10), Child = pilha });
        return new Border
        {
            Background = FundoCartaoCalc,
            BorderBrush = BordaCartaoCalc,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Child = corpo,
        };
    }

    // Linhas da parte: nome à esquerda em cinza, valor em branco. Com uma coluna, o valor encosta à direita;
    // com várias (tipos de dano), a primeira linha sem nome vira o cabeçalho das colunas
    private static Grid TabelaCalculo(List<JsonObject> linhas, bool largo)
    {
        var colunas = linhas.Count == 0 ? 0 : linhas.Max(l => (l["celulas"] as JsonArray)?.Count ?? 0);
        // Três jeitos: tabela (várias colunas, alinhadas entre as partes da seção com SharedSizeGroup),
        // lista num cartão largo (valor logo depois do nome, à esquerda) e lista num cartão estreito (valor à direita)
        var listaLarga = largo && colunas <= 1;
        var g = new Grid();
        g.ColumnDefinitions.Add(colunas > 1 || listaLarga
            ? new ColumnDefinition { Width = GridLength.Auto, MinWidth = 160, SharedSizeGroup = "rotulo" }
            : new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var c = 0; c < colunas; c++)
            g.ColumnDefinitions.Add(colunas > 1
                ? new ColumnDefinition { Width = GridLength.Auto, MinWidth = 120, SharedSizeGroup = "col" + c }
                : new ColumnDefinition { Width = listaLarga ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        if (colunas > 1) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < linhas.Count; r++)
        {
            var linha = linhas[r];
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var rotulo = (string?)linha["rotulo"] ?? "";
            var cabecalho = rotulo.Length == 0 && colunas > 1;
            if (r % 2 == 1 && !cabecalho)
            {
                var zebra = new Border { Background = FundoZebra, CornerRadius = new CornerRadius(3) };
                Grid.SetRow(zebra, r);
                Grid.SetColumnSpan(zebra, g.ColumnDefinitions.Count);
                g.Children.Add(zebra);
            }
            var rot = new TextBlock { FontSize = 12.5, Foreground = RotuloCalc, Margin = new Thickness(6, 3, 14, 3), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (rotulo.Length > 0) TextoPob.SetTexto(rot, ((string?)linha["cor"] ?? "") + rotulo);
            rot.ToolTip = rotulo.Length > 0 ? TextoPob.Limpar(rotulo) : null;
            Grid.SetRow(rot, r);
            g.Children.Add(rot);
            var celulas = (linha["celulas"] as JsonArray ?? []).Select(c => (string?)c ?? "").ToList();
            for (var i = 0; i < celulas.Count; i++)
            {
                var texto = cabecalho ? celulas[i].TrimEnd().TrimEnd(':') : celulas[i];
                var tb = new TextBlock
                {
                    FontSize = cabecalho ? 11.5 : 12.5,
                    FontWeight = cabecalho ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(0, 3, colunas > 1 ? 12 : 6, cabecalho ? 5 : 3),
                    TextWrapping = colunas > 1 ? TextWrapping.NoWrap : TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = colunas > 1 || listaLarga ? TextAlignment.Left : TextAlignment.Right,
                    MaxWidth = colunas > 1 || listaLarga ? double.PositiveInfinity : 190,
                    ToolTip = TextoPob.Limpar(celulas[i]),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                TextoPob.SetTexto(tb, (texto.StartsWith('^') ? "" : "^7") + texto);
                Grid.SetRow(tb, r);
                Grid.SetColumn(tb, i + 1);
                g.Children.Add(tb);
            }
        }
        return g;
    }

    // Configurações: idioma e configuração do PoB

    private void AbrirConfiguracoes_Click(object sender, RoutedEventArgs e) => AbrirConfiguracoes();

    private void AbrirConfiguracoes()
    {
        Configuracoes.Visibility = Visibility.Visible;
        if (_config is null) GradeConfig.Children.Clear();
        TextoSemConfigVisivel();
    }

    private void TextoSemConfigVisivel()
    {
        if (_config is not null) return;
        GradeConfig.Children.Add(new TextBlock { Text = T("semBuildConfig"), Style = (Style)FindResource("Dica") });
    }

    private void FecharConfiguracoes_Click(object sender, RoutedEventArgs e) => Configuracoes.Visibility = Visibility.Collapsed;

    private void Idioma_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_iniciado || (ComboIdioma.SelectedItem as ComboBoxItem)?.Tag is not string idioma || idioma == Idioma) return;
        Textos.Aplicar(idioma);
        _prefs.Idioma = idioma;
        _prefs.Salvar();
        PreencherObjetivos(Math.Max(0, ComboObjetivo.SelectedIndex));
        Arvore.DefinirMensagem(T(_chaveMensagem));
        if (_xmlOriginal is not null && _statsOriginais is not null) RecriarPassos();
        if (_config is not null) MontarConfig();
        Ocupado(_ocupado, _otimizando);
    }

    private void TodasConfig_Changed(object sender, RoutedEventArgs e)
    {
        if (_config is not null) MontarConfig();
    }

    // Busca a configuração do PoB; sem nada configurado, avisa e oferece revisar
    private async Task VerificarConfigAsync(bool alertar)
    {
        try
        {
            _config = await _motor.EnviarAsync("config");
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            Registrar("Configuração indisponível: " + ex.Message);
            return;
        }
        await MedirGanhosConfigAsync();
        MontarConfig();
        var vazia = ((int?)_config?["alterados"] ?? 0) == 0;
        if (!alertar) return;
        // Opções desligadas que mudam a build, já com o número exato que o PoB dá ao ligar cada uma
        var ganhos = _ganhosConfig.Where(g => g.Value.Count > 0).Take(3)
            .Select(g => "• " + RotuloConfig(g.Key) + " → " + g.Value[0].Texto).ToList();
        if (vazia)
            MostrarAviso(T("configAlertaTitulo"), T("configAlerta") + (ganhos.Count > 0 ? "\n" + string.Join("\n", ganhos) : ""), T("configurar"), AbrirConfiguracoes);
        else if (ganhos.Count > 0)
            MostrarAviso(T("ganhosTitulo"), string.Join("\n", ganhos), T("configurar"), AbrirConfiguracoes);
    }

    // Para cada opção de marcar que a build usa e está desligada: o que muda ao ligar (o motor liga, mede e desliga)
    private Dictionary<string, List<VariacaoVM>> _ganhosConfig = new();

    private async Task MedirGanhosConfigAsync()
    {
        _ganhosConfig = new();
        var vars = (_config?["desligadas"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(d => (string?)d["tipo"] == "check").Select(d => (string?)d["config"]).OfType<string>().Distinct().ToList();
        if (vars.Count == 0) return;
        try
        {
            var r = await _motor.EnviarAsync("ganhos_config", new JsonObject { ["vars"] = new JsonArray(vars.Select(v => (JsonNode)v).ToArray()) });
            foreach (var o in (r?["opcoes"] as JsonArray ?? []).OfType<JsonObject>())
                _ganhosConfig[(string?)o["var"] ?? ""] = Variacoes(r!["antes"]!, o["depois"]!);
            // As que mais mudam o objetivo primeiro
            _ganhosConfig = _ganhosConfig.OrderByDescending(g => g.Value.Count > 0 ? 1 : 0).ToDictionary(g => g.Key, g => g.Value);
        }
        catch (Exception ex) when (ex is MotorException or InvalidOperationException)
        {
            Registrar("Ganhos da configuração: " + ex.Message);
        }
    }

    private string RotuloConfig(string var) =>
        (_config?["desligadas"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(d => (string?)d["config"] == var)?["rotulo"]?.GetValue<string>()?.TrimEnd(':') ?? var;

    // Aviso no canto (some sozinho)

    private const double SegundosAviso = 8;
    private readonly System.Windows.Threading.DispatcherTimer _relogioAviso = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly System.Diagnostics.Stopwatch _tempoAviso = new();
    private Action? _acaoAviso;

    private void MostrarAviso(string titulo, string texto, string acao, Action aoEscolher)
    {
        TextoAvisoTitulo.Text = titulo;
        TextoAviso.Text = texto;
        BotaoAvisoAcao.Content = acao;
        _acaoAviso = aoEscolher;
        Aviso.Visibility = Visibility.Visible;
        _tempoAviso.Restart();
        if (!_iniciadoRelogio)
        {
            _relogioAviso.Tick += (_, _) => AvancarAviso();
            _iniciadoRelogio = true;
        }
        _relogioAviso.Start();
    }

    private bool _iniciadoRelogio;

    private void AvancarAviso()
    {
        var resta = 1 - _tempoAviso.Elapsed.TotalSeconds / SegundosAviso;
        if (resta <= 0)
        {
            FecharAviso();
            return;
        }
        BarraAviso.Width = Math.Max(0, ((FrameworkElement)BarraAviso.Parent).ActualWidth * resta);
    }

    private void FecharAviso()
    {
        _relogioAviso.Stop();
        _tempoAviso.Reset();
        Aviso.Visibility = Visibility.Collapsed;
    }

    // Com o mouse em cima o tempo para, para dar tempo de ler
    private void Aviso_MouseEnter(object sender, MouseEventArgs e) => _tempoAviso.Stop();
    private void Aviso_MouseLeave(object sender, MouseEventArgs e)
    {
        if (Aviso.Visibility == Visibility.Visible) _tempoAviso.Start();
    }

    private void AvisoAcao_Click(object sender, RoutedEventArgs e)
    {
        var acao = _acaoAviso;
        FecharAviso();
        acao?.Invoke();
    }

    private void AvisoFechar_Click(object sender, RoutedEventArgs e) => FecharAviso();

    private void TrocarBuild_Click(object sender, RoutedEventArgs e) =>
        SecaoBuild.Visibility = SecaoBuild.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    // Aviso no cartão da build e no topo da tela de configurações
    private void AtualizarAvisoConfig()
    {
        var vazia = ((int?)_config?["alterados"] ?? 0) == 0;
        var desligadas = (_config?["desligadas"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        SinalConfig.Visibility = _config is not null && vazia ? Visibility.Visible : Visibility.Collapsed;
        var partes = new List<string>();
        if (vazia) partes.Add(T("configVazia"));
        if (desligadas.Count > 0)
            partes.Add(T("configDesligadas") + "\n" + string.Join("\n", desligadas.Select(d =>
                "• " + (string?)d["rotulo"] + ((d["fontes"] as JsonArray)?.Count > 0 ? "  (" + string.Join(", ", (d["fontes"] as JsonArray)!.Select(f => (string?)f)) + ")" : "")
                + ((string?)d["config"] is { } v && _ganhosConfig.TryGetValue(v, out var g)
                    ? "\n     " + (g.Count > 0 ? T("aoLigar") + " " + Comparar.Resumo(g) : T("aoLigarNada")) : ""))));
        TextoConfigAviso.Text = string.Join("\n\n", partes);
        BlocoConfigAviso.Visibility = partes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // As opções da aba Configuration do PoB, com os mesmos rótulos e valores; só as visíveis para esta build
    private void MontarConfig()
    {
        AtualizarAvisoConfig();
        var rolagem = GradeConfig.Parent as ScrollViewer;
        var offset = rolagem?.VerticalOffset ?? 0;
        _montandoConfig = true;
        GradeConfig.Children.Clear();
        var todas = ChkTodasConfig.IsChecked == true;
        foreach (var s in (_config?["secoes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var opcoes = (s["opcoes"] as JsonArray ?? []).OfType<JsonObject>().Where(o => todas || (bool?)o["visivel"] == true).ToList();
            if (opcoes.Count == 0) continue;
            var pilha = new StackPanel();
            foreach (var o in opcoes) pilha.Children.Add(ControleDeOpcao(o));
            GradeConfig.Children.Add(new HeaderedContentControl
            {
                Style = (Style)FindResource("Secao"),
                Header = (string?)s["nome"],
                Margin = new Thickness(0),
                Content = pilha,
            });
        }
        _montandoConfig = false;
        rolagem?.ScrollToVerticalOffset(offset);
    }

    // Linha como na aba Configuration: rótulo alinhado à direita e o campo numa coluna fixa
    private FrameworkElement ControleDeOpcao(JsonObject o)
    {
        var var = (string?)o["var"] ?? "";
        var rotulo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 6, 0) };
        TextoPob.SetTexto(rotulo, ((bool?)o["usada"] == true ? "^xFF9922● ^7" : "") + ((string?)o["rotulo"] ?? var));
        var dica = string.Join("\n\n", new[] { (string?)o["dica"], (bool?)o["usada"] == true ? T("usadaDica") : null }.Where(x => !string.IsNullOrEmpty(x)));
        FrameworkElement campo;
        switch ((string?)o["tipo"])
        {
            case "check":
                var chk = new CheckBox { IsChecked = (bool?)o["valor"] == true, VerticalAlignment = VerticalAlignment.Center };
                chk.Checked += (_, _) => _ = AplicarConfigAsync(var, JsonValue.Create(true), rotulo.Text);
                chk.Unchecked += (_, _) => _ = AplicarConfigAsync(var, null, rotulo.Text);
                campo = chk;
                break;
            case "list":
                var itens = (o["lista"] as JsonArray ?? []).OfType<JsonObject>().ToList();
                var combo = new ComboBox { FontSize = 12, MinHeight = 0, Height = 20, Padding = new Thickness(4, 0, 4, 0), ItemsSource = itens.Select(i => (string?)i["rotulo"] ?? "").ToList() };
                var atual = o["valor"] ?? o["padrao"];
                combo.SelectedIndex = Math.Max(0, itens.FindIndex(i => JsonNode.DeepEquals(i["val"], atual)));
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex >= 0) _ = AplicarConfigAsync(var, itens[combo.SelectedIndex]["val"]?.DeepClone(), rotulo.Text);
                };
                campo = combo;
                break;
            default:
                var caixa = new TextBox { Width = 90, FontSize = 12, MinHeight = 0, Height = 20, Padding = new Thickness(3, 0, 3, 0), Text = o["valor"]?.ToString() ?? "", HorizontalAlignment = HorizontalAlignment.Left };
                if (o["placeholder"] is { } ph) caixa.ToolTip = ph.ToString();
                var anterior = caixa.Text;
                void Confirmar()
                {
                    if (caixa.Text == anterior) return;
                    anterior = caixa.Text;
                    var t = caixa.Text.Replace(',', '.').Trim();
                    JsonNode? valor = double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? JsonValue.Create(v) : null;
                    _ = AplicarConfigAsync(var, valor, rotulo.Text);
                }
                caixa.LostFocus += (_, _) => Confirmar();
                caixa.KeyDown += (_, e) => { if (e.Key == Key.Enter) Confirmar(); };
                campo = caixa;
                break;
        }
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        Grid.SetColumn(campo, 1);
        g.Children.Add(rotulo);
        g.Children.Add(campo);
        if (dica.Length > 0) g.ToolTip = dica;
        return g;
    }

    // Muda a opção no PoB carregado (o arquivo da build não é alterado) e recalcula tudo a partir dela
    private Task AplicarConfigAsync(string var, JsonNode? valor, string rotulo)
    {
        if (_montandoConfig) return Task.CompletedTask;
        return AplicarMudancaAsync("definir_config", new JsonObject
        {
            ["mudancas"] = new JsonArray(new JsonObject { ["var"] = var, ["valor"] = valor }),
        }, T("configAplicada", rotulo), "erroConfig", "configMudouOtimizada");
    }

    // Configuração, item ou gema mudados no PoB carregado: vira a nova build de partida e tudo é recalculado
    private async Task AplicarMudancaAsync(string comando, JsonObject args, string textoFeito, string chaveErro, string chaveGuiaDesfeito)
    {
        if (_ocupado || _xmlOriginal is null) return;
        Ocupado(true);
        try
        {
            await SincronizarXmlAsync();
            var tinhaGuia = _arvoreAlterada;
            if (tinhaGuia) await _motor.EnviarAsync("carregar_xml", new JsonObject { ["xml"] = _xmlOriginal, ["nome"] = _nomeBuild });
            var resumo = await _motor.EnviarAsync(comando, args);
            _xmlOriginal = (string?)(await _motor.EnviarAsync("exportar_xml"))?["xml"] ?? _xmlOriginal;
            _configNaoSalva = true;
            if (tinhaGuia)
            {
                await DepoisDeCarregarAsync(resumo!);
                MensagemArvore(chaveGuiaDesfeito);
            }
            else
            {
                // Sem guia, a árvore é a mesma: só stats e dicas mudam, sem redesenhar nem mexer na câmera
                _statsOriginais = resumo!["stats"];
                _painelOriginal = resumo["painel"] as JsonArray;
                _calculosSujos = true;
                _anoints = null;
            _sugGemas = null;
                MostrarResumo(resumo);
                // Passo atual já marcado: a seleção não dispara voo de câmera
                _passos[0] = PassoOriginal();
                _passoAtual = _passos[0];
                ListaPassos.SelectedIndex = 0;
                await RecarregarArvoreAsync(enquadrar: false, limparCenas: false);
                AtualizarStatsDoPasso(_passos[0]);
            }
            Status(textoFeito);
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T(chaveErro));
        }
        finally
        {
            Ocupado(false);
        }
        await VerificarConfigAsync(alertar: false);
        if (AbaCalculos.IsChecked == true) await CarregarCalculosAsync();
        await AtualizarEquipamentoAsync(forcar: true);
    }

    // Atualização automática

    private bool _procurandoAtualizacao;
    private string? _avisoAtualizacaoMostrado;

    private async Task ProcurarAtualizacaoAsync(bool manual)
    {
        if (_procurandoAtualizacao) return;
        if (_versaoNova is not null)
        {
            if (manual) TextoAtualizacao.Text = T("atualizacaoTitulo", _versaoNova.Tag);
            return;
        }
        _procurandoAtualizacao = true;
        BotaoProcurarAgora.IsEnabled = false;
        if (manual) TextoAtualizacao.Text = T("procurando");
        try
        {
            var v = await Atualizador.ProcurarAsync();
            if (v is null)
            {
                if (manual)
                {
                    TextoAtualizacao.Text = T("semAtualizacao");
                    Status(T("semAtualizacao") + " (" + Atualizador.TextoAtual + ")");
                }
                return;
            }
            _versaoNova = v;
            TextoAtualizacao.Text = T("atualizacaoTitulo", v.Tag);
            // O botão fica no topo depois que o aviso some, para não perder a atualização
            // Aviso discreto que fica: ponto laranja no botão e a dica "um novo update está disponível"
            TextoBotaoAtualizacao.Text = "● " + T("instalarVersao", v.Tag);
            BotaoAtualizacao.ToolTip = T("updateDisponivel", v.Tag);
            BotaoAtualizacao.Style = (Style)FindResource("BotaoPrincipal");
            BotaoInstalar.Content = T("instalarVersao", v.Tag);
            BotaoInstalar.Visibility = Visibility.Visible;
            if (_avisoAtualizacaoMostrado != v.Tag)
            {
                _avisoAtualizacaoMostrado = v.Tag;
                MostrarAviso(T("atualizacaoTitulo", v.Tag), T("atualizacaoTexto"), T("instalarVersao", v.Tag), () => _ = AtualizarAsync(v));
            }
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // Sem internet não é erro para o usuário; só aparece quando ele pediu
            Registrar(T("erroAtualizacao", e.Message));
            if (manual) TextoAtualizacao.Text = T("erroAtualizacao", e.Message);
        }
        finally
        {
            BotaoProcurarAgora.IsEnabled = true;
            _procurandoAtualizacao = false;
        }
    }

    private Atualizador.Versao? _versaoNova;

    private async void BotaoAtualizacao_Click(object sender, RoutedEventArgs e)
    {
        // Como no PoB: o botão "Instalar vX" já é a confirmação
        if (_versaoNova is { } v)
        {
            await AtualizarAsync(v);
            return;
        }
        BotaoAtualizacao.IsEnabled = false;
        TextoBotaoAtualizacao.Text = T("procurando");
        try
        {
            await ProcurarAtualizacaoAsync(manual: true);
        }
        finally
        {
            BotaoAtualizacao.IsEnabled = true;
            if (_versaoNova is null) TextoBotaoAtualizacao.SetResourceReference(TextBlock.TextProperty, "t.procurarAtualizacao");
        }
    }

    private bool _instalando;

    private async Task AtualizarAsync(Atualizador.Versao v)
    {
        if (_instalando) return;
        if (_otimizando)
        {
            Status(T("esperaOtimizar"));
            return;
        }
        _instalando = true;
        FecharAviso();
        BotaoAtualizacao.IsEnabled = BotaoInstalar.IsEnabled = false;
        TextoBotaoAtualizacao.Text = T("baixandoCurto");
        Ocupado(true);
        try
        {
            var progresso = new Progress<double>(f =>
            {
                Progresso.IsIndeterminate = false;
                Progresso.Maximum = 1;
                Progresso.Value = f;
                Status(T("baixando", f * 100));
            });
            await Atualizador.BaixarAsync(v, progresso);
            Ocupado(false);
            // Sem nada a perder, reinicia direto; com alterações não salvas, um aviso curto antes
            if (_xmlOriginal is not null && (_arvoreNaoSalva || _configNaoSalva))
            {
                var escolha = Controles.Pergunta.Escolher(this, T("reiniciarTitulo", v.Tag), T("reiniciarTexto", _nomeBuild),
                    T("salvar"), T("naoSalvar"), T("cancelar"));
                // Salvar segue a regra de sempre: build nova, ou por cima da original só se pedir
                var segue = escolha == 1 || (escolha == 0 && await SalvarComPerguntaAsync());
                if (!segue)
                {
                    Atualizador.DescartarDownload();
                    _instalando = false;
                    BotaoAtualizacao.IsEnabled = BotaoInstalar.IsEnabled = true;
                    TextoBotaoAtualizacao.Text = T("instalarVersao", v.Tag);
                    Status(T("atualizacaoAdiada"));
                    return;
                }
            }
            Atualizador.TrocarEAbrir();
            Close();
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException or UnauthorizedAccessException
            or InvalidDataException or TaskCanceledException or InvalidOperationException)
        {
            MostrarErro(e, T("erroAtualizar"));
            _instalando = false;
            BotaoAtualizacao.IsEnabled = BotaoInstalar.IsEnabled = true;
            TextoBotaoAtualizacao.Text = T("instalarVersao", v.Tag);
        }
        finally
        {
            Ocupado(false);
        }
    }

    private void ProcurarAgora_Click(object sender, RoutedEventArgs e) => _ = ProcurarAtualizacaoAsync(manual: true);

    private void ProcurarAtualizacoes_Changed(object sender, RoutedEventArgs e)
    {
        if (!_iniciado) return;
        _prefs.ProcurarAtualizacoes = ChkProcurarAtualizacoes.IsChecked == true;
        _prefs.Salvar();
    }

    // Exportar

    private async Task<string?> XmlAtualAsync()
    {
        var r = await _motor.EnviarAsync("exportar_xml");
        return (string?)r?["xml"];
    }

    private async void Copiar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var xml = await XmlAtualAsync();
            if (xml is null) return;
            Clipboard.SetText(CodigoPob.Codificar(xml));
            Status(T("stCopiado"));
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T("erroCodigoGerar"));
        }
    }

    // Alterações que só existem no app: árvore otimizada ou configuração mudada aqui
    private bool _arvoreNaoSalva;
    private bool _configNaoSalva;

    // Nome livre sugerido para a build nova: a original nunca é a sugestão
    private string SugestaoNome()
    {
        var pasta = BuildsDoPob.PastaPadrao;
        var raiz = NomeDeArquivo(_nomeBuild) + (_arvoreAlterada ? " (otimizada)" : " (alterada)");
        var nome = raiz;
        for (var i = 2; File.Exists(Path.Combine(pasta, nome + ".xml")); i++) nome = $"{raiz} {i}";
        return nome;
    }

    private async Task GravarAsync(string caminho)
    {
        var xml = await XmlAtualAsync() ?? throw new InvalidOperationException("O motor não devolveu a build.");
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        await File.WriteAllTextAsync(caminho, xml, new UTF8Encoding(false));
        _arvoreNaoSalva = _configNaoSalva = false;
        AtualizarListaBuilds();
        Status(T("stSalvo", Path.GetFileName(caminho)));
    }

    // Padrão: build nova com o nome que o usuário escolher. Escrever por cima da original só se ele pedir e confirmar.
    // Devolve false quando ele desiste
    private async Task<bool> SalvarComPerguntaAsync(bool jaEscolheuNova = false)
    {
        if (!jaEscolheuNova && _caminhoBuild is not null && File.Exists(_caminhoBuild))
        {
            var modo = Controles.Pergunta.Escolher(this, T("salvar"), T("comoSalvar", _nomeBuild), T("salvarNova"), T("sobrescreverOriginal"), T("cancelar"));
            if (modo == 2) return false;
            if (modo == 1)
            {
                if (!Controles.Pergunta.Confirmar(this, T("salvar"), T("confirmarSobrescrever", _nomeBuild), T("sobrescrever"), T("cancelar"))) return false;
                await GravarAsync(_caminhoBuild);
                return true;
            }
        }
        var nome = Controles.Pergunta.Texto(this, T("salvarNova"), T("salvarComo"), SugestaoNome());
        if (nome is null || NomeDeArquivo(nome) is not { Length: > 0 } limpo) return false;
        var caminho = Path.Combine(BuildsDoPob.PastaPadrao, limpo + ".xml");
        // Nome de uma build que já existe: escrever por cima só com confirmação
        if (File.Exists(caminho) && !Controles.Pergunta.Confirmar(this, T("salvar"), T("confirmarSobrescrever", limpo), T("sobrescrever"), T("cancelar"))) return false;
        await GravarAsync(caminho);
        return true;
    }

    private async void Salvar_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await SalvarComPerguntaAsync();
        }
        catch (Exception ex)
        {
            MostrarErro(ex, T("erroSalvar"));
        }
    }

    private async void Restaurar_Click(object sender, RoutedEventArgs e)
    {
        if (_xmlOriginal is null) return;
        await SincronizarXmlAsync();
        await CarregarXmlAsync(_xmlOriginal, _nomeBuild, alertar: false);
    }
}
