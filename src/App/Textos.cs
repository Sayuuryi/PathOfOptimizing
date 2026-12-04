using System.IO;
using System.Text.Json;
using System.Windows;

namespace Otimizador.App;

// Textos da interface em português e inglês; a janela usa {DynamicResource t.chave} e o código usa Textos.T
public static class Textos
{
    public static string Idioma { get; private set; } = "pt";

    private static readonly Dictionary<string, (string Pt, string En)> Tabela = new()
    {
        ["configuracoes"] = ("Configurações", "Settings"),
        ["fechar"] = ("Fechar", "Close"),
        ["atualizacoes"] = ("Atualizações", "Updates"),
        ["versaoAtual"] = ("Versão instalada: {0}", "Installed version: {0}"),
        ["procurarAoAbrir"] = ("Procurar atualizações ao abrir", "Check for updates on startup"),
        ["procurarAtualizacao"] = ("Procurar atualização", "Check for updates"),
        ["instalarVersao"] = ("Instalar {0}", "Install {0}"),
        ["procurarAgora"] = ("Procurar agora", "Check now"),
        ["procurando"] = ("Procurando...", "Checking..."),
        ["semAtualizacao"] = ("Você já está na versão mais nova.", "You are on the latest version."),
        ["erroAtualizacao"] = ("Não foi possível procurar atualizações: {0}", "Could not check for updates: {0}"),
        ["atualizacaoTitulo"] = ("Nova versão disponível: {0}", "New version available: {0}"),
        ["atualizacaoTexto"] = ("O programa baixa a versão nova, confere o arquivo e abre de novo sozinho.", "The app downloads the new version, checks the file and reopens by itself."),
        ["atualizar"] = ("Atualizar", "Update"),
        ["baixando"] = ("Baixando atualização... {0:0}%", "Downloading update... {0:0}%"),
        ["erroAtualizar"] = ("Não foi possível atualizar", "Could not update"),
        ["idioma"] = ("Idioma", "Language"),
        ["idiomaDica"] = ("Os textos do Path of Building (nodos, stats, opções) continuam em inglês, como no PoB.",
            "Path of Building texts (nodes, stats, options) stay as they are in PoB."),
        ["configPob"] = ("Configuração do PoB desta build", "PoB configuration for this build"),
        ["configPobDica"] = ("As mesmas opções da aba Configuration do PoB. Mudanças entram nos cálculos e vão junto ao copiar ou salvar a build; o arquivo original não é alterado.",
            "The same options as PoB's Configuration tab. Changes affect the calculations and are kept when copying or saving the build; the original file is not changed."),
        ["mostrarTodas"] = ("Mostrar todas as opções", "Show all options"),
        ["semBuildConfig"] = ("Abra uma build para ver a configuração dela.", "Open a build to see its configuration."),
        ["usadaDica"] = ("Algum item, nodo ou skill da sua build usa esta opção.", "An item, node or skill of your build uses this option."),
        ["configVazia"] = ("Nada está configurado na aba Configuration do PoB desta build (tudo no padrão).",
            "Nothing is set in this build's PoB Configuration tab (everything is default)."),
        ["configDesligadas"] = ("Sua build tem efeitos que só contam se estas opções estiverem ligadas:",
            "Your build has effects that only count when these options are enabled:"),
        ["configAlertaTitulo"] = ("Alerta: a Configuration do PoB está vazia", "Alert: PoB's Configuration is empty"),
        ["configAlerta"] = ("Nada está marcado na aba Configuration do PoB para esta build. Efeitos como Fortify, Leech e inimigo Chilled podem não contar no cálculo.",
            "Nothing is set in PoB's Configuration tab for this build. Effects like Fortify, Leech and enemy Chilled may not count."),
        ["configurar"] = ("Configurar", "Configure"),
        ["ignorar"] = ("Ignorar", "Dismiss"),
        ["trocarBuild"] = ("Trocar build", "Change build"),
        ["configMudouOtimizada"] = ("A configuração mudou: o guia de trocas foi desfeito. Otimize de novo para usar a nova configuração.",
            "The configuration changed: the swap guide was reset. Optimize again to use the new configuration."),
        ["configAplicada"] = ("Configuração aplicada: {0}.", "Configuration applied: {0}."),

        ["topoInicio"] = ("Escolha uma build do Path of Building para começar.", "Choose a Path of Building build to start."),
        ["restaurar"] = ("Voltar à árvore original", "Back to original tree"),
        ["copiar"] = ("Copiar código do PoB", "Copy PoB code"),
        ["salvar"] = ("Salvar build", "Save build"),
        ["secaoBuild"] = ("Build", "Build"),
        ["fonteBuilds"] = ("Builds do PoB", "PoB builds"),
        ["fonteCodigo"] = ("Código / link", "Code / link"),
        ["fonteConta"] = ("Conta do PoE", "PoE account"),
        ["abrir"] = ("Abrir", "Open"),
        ["atualizarLista"] = ("Atualizar lista", "Refresh list"),
        ["codigoDica"] = ("Cole o código do PoB (Import/Export → Generate) ou um link do pobb.in, pastebin, poe.ninja, pob.codes ou maxroll.",
            "Paste a PoB code (Import/Export → Generate) or a pobb.in, pastebin, poe.ninja, pob.codes or maxroll link."),
        ["carregar"] = ("Carregar", "Load"),
        ["buscar"] = ("Buscar", "Search"),
        ["contaDica"] = ("Ex.: MinhaConta#1234. A aba de personagens do perfil precisa estar pública.",
            "E.g. MyAccount#1234. The profile's character tab must be public."),
        ["usarConfigBase"] = ("Usar configurações da build marcada", "Use settings of the selected build"),
        ["importarPersonagem"] = ("Importar personagem", "Import character"),
        ["secaoPersonagem"] = ("Personagem", "Character"),
        ["secaoOtimizacao"] = ("Otimização", "Optimization"),
        ["objetivo"] = ("Objetivo:", "Goal:"),
        ["perdaMaxima"] = ("Quanto as outras stats podem cair (%)", "How much other stats may drop (%)"),
        ["perdaDica"] = ("Nenhuma troca pode derrubar mais que isso, em relação à build original: DPS, Hit Pool, maior golpe, vida, ES, ward, mana, mana e vida sem reserva, regeneração de mana, armadura, evasão, bloqueio e supressão. A stat do objetivo escolhido fica de fora. Trocas que fazem o PoB mostrar um aviso novo (ex.: auras sem mana) são desfeitas.",
            "No swap may lower any of these by more than this, compared with the original build: DPS, Hit Pool, max hit, life, ES, ward, mana, unreserved mana and life, mana regen, armour, evasion, block and suppression. The chosen goal is excluded. Swaps that make PoB show a new warning (e.g. auras without mana) are undone."),
        ["manterResist"] = ("Manter resistências no máximo", "Keep resistances capped"),
        ["manterAtributos"] = ("Manter atributos dos equipamentos", "Keep gear attribute requirements"),
        ["trocarKeystones"] = ("Permitir trocar keystones", "Allow swapping keystones"),
        ["pontosLivres"] = ("Usar pontos ainda não gastos", "Use unspent points"),
        ["avancadas"] = ("Opções avançadas", "Advanced options"),
        ["maxTrocas"] = ("Máximo de trocas", "Max swaps"),
        ["pontosRamo"] = ("Pontos por troca (ramo)", "Points per swap (branch)"),
        ["otimizar"] = ("Otimizar árvore", "Optimize tree"),
        ["parar"] = ("Parar", "Stop"),
        ["reinicializar"] = ("Reinicialização otimizada", "Optimized respec"),
        ["reinicializarDica"] = ("Monta a árvore de novo a partir do início da classe, sem se prender à rota atual, de acordo com os itens e as joias equipados. Ficam só a ascendência, os soquetes com joia, os nodos protegidos e as keystones (se a opção de trocá-las estiver desligada). Depois compara com a árvore atual otimizada, refaz trechos da rota para tentar achar caminhos melhores e só fica com o resultado se ele respeitar as mesmas regras e for melhor. Demora alguns minutos.",
            "Rebuilds the tree from the class start, without sticking to the current route, based on the equipped items and jewels. Only the ascendancy, sockets with jewels, protected nodes and keystones (unless swapping them is on) stay. Then it compares with the optimized current tree, rebuilds parts of the route looking for better paths and only keeps the result if it follows the same rules and is better. Takes a few minutes."),
        ["stReiniciando"] = ("Montando a árvore do zero com os itens e as joias da build...", "Building the tree from scratch with the build's items and jewels..."),
        ["msgReiniciando"] = ("Montando a árvore do zero e testando rotas novas... isso leva alguns minutos.", "Building the tree from scratch and testing new routes... this takes a few minutes."),
        ["stProgressoReinicio"] = ("{0} ({1:0}/{2:0})", "{0} ({1:0}/{2:0})"),
        ["arvoreRefeita"] = ("Árvore refeita", "Rebuilt tree"),
        ["reinicioDoZero"] = ("A árvore montada do zero ficou melhor que a atual e foi a base do resultado.", "The tree built from scratch beat the current one and was the base of the result."),
        ["reinicioDaAtual"] = ("A árvore montada do zero ficou pior que a atual; o resultado parte da árvore atual com a rota refeita onde valeu a pena.", "The tree built from scratch was worse than the current one; the result starts from the current tree with the route rebuilt where it paid off."),
        ["reinicioIgualNormal"] = ("Nenhuma rota nova superou a árvore atual: o resultado é o mesmo da otimização normal, mostrado como um passo só.", "No new route beat the current tree: the result is the same as the normal optimization, shown as a single step."),
        ["stReinicioSem"] = ("Nenhuma árvore nova ficou melhor que a atual com essas regras: {0}.", "No new tree beat the current one with these rules: {0}."),
        ["stReinicioPronto"] = ("{0}: árvore refeita em {1:0} s ({2} pontos saem, {3} entram). Siga o guia ou copie o código para abrir no PoB.", "{0}: tree rebuilt in {1:0} s ({2} points out, {3} in). Follow the guide or copy the code to open in PoB."),
        ["secaoStats"] = ("Estatísticas do PoB", "PoB stats"),
        ["statsDica"] = ("Valores como na barra lateral do PoB. Δ = diferença desde o original; linhas em destaque mudaram neste passo.",
            "Values as in PoB's sidebar. Δ = change since the original; highlighted rows changed in this step."),
        ["original"] = ("Original", "Original"),
        ["final"] = ("Final", "Final"),
        ["passoN"] = ("Passo {0}", "Step {0}"),
        ["valorOriginal"] = ("Original: {0}", "Original: {0}"),

        ["abaGuia"] = ("Guia na árvore", "Tree guide"),
        ["abaLista"] = ("Lista de trocas", "Swap list"),
        ["abaCalculos"] = ("Cálculos", "Calcs"),
        ["abaRegistro"] = ("Registro", "Log"),
        ["passos"] = ("Passos", "Steps"),
        ["semPassos"] = ("Depois de otimizar, cada troca aparece aqui. Clique numa delas (ou use as setas) para ver na árvore.", "After optimizing, each swap shows up here. Click one (or use the arrow keys) to see it on the tree."),
        ["tamanhoInterface"] = ("Tamanho da interface", "Interface size"),
        ["tamanhoDica"] = ("Automático acompanha o tamanho da janela. Atalhos: Ctrl + e Ctrl − aumentam e diminuem, Ctrl 0 volta ao automático.", "Automatic follows the window size. Shortcuts: Ctrl + and Ctrl − to grow or shrink, Ctrl 0 back to automatic."),
        ["automatico"] = ("Automático", "Automatic"),
        ["passosDica"] = ("Clique num passo ou use as setas do teclado. A árvore e as estatísticas mostram a build naquele ponto.",
            "Click a step or use the arrow keys. The tree and the stats show the build at that point."),
        ["anterior"] = ("◀ Anterior", "◀ Previous"),
        ["proximo"] = ("Próximo ▶", "Next ▶"),
        ["recolherDica"] = ("Esconder ou mostrar os detalhes do passo", "Hide or show the step details"),
        ["desenhando"] = ("Desenhando o passo...", "Drawing step..."),
        ["semTrocas"] = ("Escolha uma build e clique em 'Otimizar árvore'.", "Choose a build and click 'Optimize tree'."),
        ["verNaArvore"] = ("Ver na árvore ▶", "Show on tree ▶"),
        ["saiDaArvore"] = ("SAI DA ÁRVORE", "LEAVES THE TREE"),
        ["entraNaArvore"] = ("ENTRA NA ÁRVORE", "JOINS THE TREE"),
        ["nadaSai"] = ("nada (só usa pontos livres)", "nothing (uses free points only)"),
        ["soqueteVazio"] = ("Soquete vazio: não tem joia equipada", "Empty socket: no jewel equipped"),
        ["calculosVazio"] = ("Abra uma build para ver os cálculos do PoB.", "Open a build to see PoB's calculations."),
        ["calculosDica"] = ("As seções da aba Calcs do PoB para a árvore atual.", "The sections of PoB's Calcs tab for the current tree."),

        ["arvoreOriginal"] = ("Árvore original", "Original tree"),
        ["comoNoPob"] = ("como está no PoB", "as it is in PoB"),
        ["resultadoFinal"] = ("Resultado final", "Final result"),
        ["nTrocas"] = ("{0} trocas", "{0} swaps"),
        ["troca"] = ("Troca", "Swap"),
        ["pontosSaemEntram"] = ("{0} pontos saem · {1} entram", "{0} points out · {1} in"),
        ["passoDeN"] = ("Passo {0} de {1}", "Step {0} of {1}"),
        ["passoInfo"] = ("Vermelho sai da árvore, verde entra. As trocas anteriores já estão aplicadas.",
            "Red leaves the tree, green joins it. Earlier swaps are already applied."),
        ["finalInfo"] = ("Todas as {0} trocas juntas, na comparação do PoB: vermelho sai da árvore ({1}), verde entra ({2}). Copie o código ou salve nas builds do PoB pela barra de cima.",
            "All {0} swaps together, in PoB's comparison: red leaves the tree ({1}), green joins it ({2}). Copy the code or save to PoB builds from the top bar."),
        ["originalInfoN"] = ("Como a build está hoje no PoB. Avance (▶ ou seta do teclado) para ver as {0} trocas uma a uma.",
            "The build as it is in PoB today. Go forward (▶ or arrow key) to see the {0} swaps one by one."),
        ["originalInfo"] = ("Como a build está hoje no PoB.", "The build as it is in PoB today."),
        ["condicaoDesligada"] = ("⚠ Só conta com \"{0}\" ligado na configuração (está desligado)", "⚠ Only counts with \"{0}\" enabled in the configuration (it is off)"),
        ["condicaoLigada"] = ("✓ Conta: \"{0}\" está ligado na configuração", "✓ Counts: \"{0}\" is enabled in the configuration"),
        ["condicaoNegOk"] = ("✓ Conta: \"{0}\" está desligado na configuração", "✓ Counts: \"{0}\" is disabled in the configuration"),
        ["condicaoNegLigada"] = ("⚠ Só conta com \"{0}\" desligado (está ligado)", "⚠ Only counts with \"{0}\" disabled (it is on)"),
        ["alertaCondicao"] = ("⚠ depende de \"{0}\" (desligado)", "⚠ needs \"{0}\" (off)"),
        ["perdaGrande"] = ("Atenção: {0}", "Warning: {0}"),

        ["msgArvoreAtual"] = ("Esta é a árvore da build, desenhada pelo PoB. Escolha o objetivo à esquerda e clique em 'Otimizar árvore' (trocas pequenas, rápido) ou 'Reinicialização otimizada' (refaz a árvore inteira, demora mais).",
            "This is the build's tree, drawn by PoB. Pick a goal on the left and click 'Optimize tree' (small swaps, fast) or 'Optimized respec' (rebuilds the whole tree, slower)."),
        ["msgProcurando"] = ("Procurando trocas... cada troca encontrada aparece na lista de passos.", "Looking for swaps... each swap found shows up in the step list."),
        ["msgGuiaPronto"] = ("Guia pronto: clique nos passos (ou use as setas) para ver cada troca na árvore.", "Guide ready: click the steps (or use the arrows) to see each swap on the tree."),
        ["msgNenhuma"] = ("Nenhuma troca melhora a build com essas regras.", "No swap improves the build with these rules."),

        ["stAbrindoPob"] = ("Abrindo o Path of Building instalado... (leva alguns segundos)", "Opening the installed Path of Building... (takes a few seconds)"),
        ["stPobPronto"] = ("Path of Optimizing {0} · usando o Path of Building {1} instalado. Para começar, dê dois cliques numa build da lista à esquerda (ou cole um código em \"Código / link\").",
            "Path of Optimizing {0} · using your installed Path of Building {1}. To start, double-click a build in the list on the left (or paste a code under \"Code / link\")."),
        ["stErro"] = ("Erro: {0}", "Error: {0}"),
        ["erroIniciar"] = ("Não foi possível iniciar", "Could not start"),
        ["erroPob"] = ("O Path of Building Community precisa estar instalado.", "Path of Building Community must be installed."),
        ["stLendoCodigo"] = ("Lendo o código...", "Reading the code..."),
        ["stCalculando"] = ("Calculando '{0}' no Path of Building...", "Calculating '{0}' in Path of Building..."),
        ["stCarregada"] = ("'{0}' carregada. Escolha o objetivo à esquerda e clique em 'Otimizar árvore'.", "'{0}' loaded. Pick a goal on the left and click 'Optimize tree'."),
        ["stBuscandoConta"] = ("Buscando personagens no site do PoE...", "Looking up characters on the PoE website..."),
        ["stPersonagens"] = ("{0} personagens encontrados. Escolha um e clique em 'Importar personagem'.", "{0} characters found. Choose one and click 'Import character'."),
        ["stBaixando"] = ("Baixando {0} do site do PoE...", "Downloading {0} from the PoE website..."),
        ["stImportando"] = ("Importando {0} no Path of Building...", "Importing {0} into Path of Building..."),
        ["stVoltando"] = ("Voltando à árvore original antes de otimizar de novo...", "Going back to the original tree before optimizing again..."),
        ["stProcurando"] = ("Procurando as melhores trocas de nodos...", "Looking for the best node swaps..."),
        ["stNenhuma"] = ("Nenhuma troca melhora a build com essas regras. A árvore já está bem aproveitada para este objetivo.",
            "No swap improves the build with these rules. The tree is already well used for this goal."),
        ["stPronto"] = ("{0}: {1} trocas em {2:0} s. Siga o guia passo a passo ou copie o código para abrir no PoB.",
            "{0}: {1} swaps in {2:0} s. Follow the step-by-step guide or copy the code to open in PoB."),
        ["pronto"] = ("Pronto", "Done"),
        ["parado"] = ("Parado", "Stopped"),
        ["stParando"] = ("Parando... (a última troca encontrada é mantida)", "Stopping... (the last swap found is kept)"),
        ["stProgresso"] = ("Troca {0}: {1} ({2:0}/{3:0})", "Swap {0}: {1} ({2:0}/{3:0})"),
        ["stCopiado"] = ("Código copiado. No PoB: Import/Export Build → cole em 'Import from code'.", "Code copied. In PoB: Import/Export Build → paste into 'Import from code'."),
        ["stSalvo"] = ("Salva como '{0}'. Ela aparece na lista de builds do PoB.", "Saved as '{0}'. It shows up in PoB's build list."),
        ["erroLer"] = ("Não foi possível ler o arquivo da build", "Could not read the build file"),
        ["erroCodigo"] = ("Código inválido", "Invalid code"),
        ["erroAbrir"] = ("Não foi possível abrir a build", "Could not open the build"),
        ["erroConta"] = ("Não foi possível buscar a conta", "Could not look up the account"),
        ["erroImportar"] = ("Não foi possível importar o personagem", "Could not import the character"),
        ["erroOtimizar"] = ("Erro ao otimizar", "Error while optimizing"),
        ["erroCodigoGerar"] = ("Não foi possível gerar o código", "Could not generate the code"),
        ["erroSalvar"] = ("Não foi possível salvar", "Could not save"),
        ["erroConfig"] = ("Não foi possível mudar a configuração", "Could not change the configuration"),
        ["faltaBuild"] = ("Falta escolher a build", "No build selected"),
        ["faltaBuildMsg"] = ("Marque uma build na aba 'Builds do PoB' para usar as configurações dela, ou desmarque a opção.",
            "Select a build in the 'PoB builds' tab to use its settings, or untick the option."),
        ["avisoSemConfig"] = ("Aviso: personagem importado sem configurações (inimigo, buffs, cargas). O DPS pode diferir da sua build salva no PoB.",
            "Warning: character imported without settings (enemy, buffs, charges). DPS may differ from your saved PoB build."),
        ["classeNivel"] = ("{0} · nível {1}", "{0} · level {1}"),
        ["skillPrincipal"] = ("Skill principal: {0}", "Main skill: {0}"),
        ["pontosArvore"] = ("Pontos na árvore: {0} de {1} · árvore {2}", "Tree points: {0} of {1} · tree {2}"),
        ["itensJoias"] = ("{0} itens equipados e {1} joias na árvore ficam como estão.", "{0} equipped items and {1} tree jewels stay as they are."),
        ["avisosPob"] = ("Avisos do PoB: {0}", "PoB warnings: {0}"),

        ["objDps"] = ("Mais DPS (skill principal)", "More DPS (main skill)"),
        ["objDpsDica"] = ("Usa o DPS combinado da skill principal, como o PoB mostra na barra lateral.", "Uses the main skill's combined DPS, as PoB shows in its sidebar."),
        ["objFull"] = ("Mais Full DPS", "More Full DPS"),
        ["objFullDica"] = ("Soma todas as skills marcadas para 'Include in Full DPS' no PoB. Mais lento.", "Adds up all skills marked 'Include in Full DPS' in PoB. Slower."),
        ["objEhp"] = ("Mais Hit Pool (Effective Hit Pool)", "More Hit Pool (Effective Hit Pool)"),
        ["objEhpDica"] = ("O 'Effective Hit Pool' do PoB: quanto dano você aguenta considerando vida, ES, mana e mitigação.", "PoB's 'Effective Hit Pool': how much damage you can take considering life, ES, mana and mitigation."),
        ["objMaxhit"] = ("Aguentar o maior golpe", "Survive the biggest hit"),
        ["objMaxhitDica"] = ("O 'Eff. Maximum Hit Taken' do PoB: o maior golpe que você aguenta de uma vez.", "PoB's 'Eff. Maximum Hit Taken': the biggest single hit you can survive."),
        ["objEquilibrado"] = ("Equilibrado (DPS e Hit Pool)", "Balanced (DPS and Hit Pool)"),
        ["objEquilibradoDica"] = ("Melhora os dois juntos; o controle abaixo define o peso de cada um.", "Improves both together; the slider below sets the weight of each."),

        ["vDps"] = ("DPS", "DPS"), ["vFull"] = ("Full DPS", "Full DPS"), ["vEhp"] = ("Hit Pool", "Hit Pool"), ["vMaxhit"] = ("Maior golpe", "Max hit"),
        ["vVida"] = ("Vida", "Life"), ["vEs"] = ("ES", "ES"), ["vWard"] = ("Ward", "Ward"), ["vMana"] = ("Mana", "Mana"),
        ["vManaLivre"] = ("Mana sem reserva", "Unreserved mana"), ["vRegen"] = ("Regen. de mana", "Mana regen"), ["vArmadura"] = ("Armadura", "Armour"),
        ["vEvasao"] = ("Evasão", "Evasion"), ["vBloqueio"] = ("Bloqueio", "Block"), ["vBloqMagia"] = ("Bloq. de magias", "Spell block"),
        ["vSupressao"] = ("Supressão", "Suppression"),
        ["novo"] = ("novo", "new"),
        ["vResFogo"] = ("Res. fogo", "Fire res"), ["vResFrio"] = ("Res. frio", "Cold res"),
        ["vResRaio"] = ("Res. raio", "Lightning res"), ["vResCaos"] = ("Res. caos", "Chaos res"),
        ["travadoSim"] = ("🔒 Protegido: o otimizador não tira este nodo (clique direito para soltar)", "🔒 Protected: the optimizer won't remove this node (right-click to release)"),
        ["travadoDica"] = ("Clique direito: proteger este nodo", "Right-click: protect this node"),
        ["protegidos"] = ("Nodos protegidos: {0}", "Protected nodes: {0}"),
        ["protegidosDica"] = ("Clique direito num nodo da árvore para proteger ou soltar. Itens, joias e gemas nunca são mexidos pelo otimizador.", "Right-click a tree node to protect or release it. Items, jewels and gems are never changed by the optimizer."),
        ["limpar"] = ("Limpar", "Clear"),
        ["protegerCondicoes"] = ("Manter nodos que o PoB não consegue medir", "Keep nodes PoB can't measure"),
        ["protegerCondicoesDica"] = ("Alguns nodos dependem de uma opção desligada na Configuração (ex.: Fortify sem \"Are you Fortified?\") ou têm efeitos que o PoB não calcula. O PoB conta esses nodos como zero e eles pareceriam pontos de graça. Marcado, eles ficam na árvore.", "Some nodes need an option that is off in the Configuration (e.g. Fortify without \"Are you Fortified?\") or have effects PoB doesn't calculate. PoB counts them as zero, so they would look like free points. When ticked, they stay."),
        ["travadosAuto"] = ("{0} nodos protegidos por dependerem de opções desligadas.", "{0} nodes protected because they depend on disabled options."),
        ["naoCalcula"] = ("O PoB não calcula estas linhas (valem zero nos números):", "PoB doesn't calculate these lines (they count as zero):"),
        ["calculando"] = ("Calculando…", "Calculating…"),
        ["semMudanca"] = ("Nenhuma mudança ao alocar ou tirar este nodo.", "No changes from allocating or removing this node."),
        ["pontosAteNodo"] = ("{0} pontos até o nodo", "{0} points to node"),
        ["pontosDependentes"] = ("{0} pontos voltam ao tirar este nodo e os que dependem dele", "{0} points gained from removing this node and the ones that depend on it"),
        ["ganhosTitulo"] = ("Alerta: opções desligadas mudam sua build", "Alert: disabled options change your build"),
        ["aoLigar"] = ("ligando:", "turning on:"),
        ["aoLigarNada"] = ("ligando: nada muda nos números do PoB", "turning on: PoB's numbers don't change"),
        ["renomear"] = ("Renomear", "Rename"),
        ["duplicar"] = ("Duplicar", "Duplicate"),
        ["excluir"] = ("Excluir", "Delete"),
        ["mostrarPasta"] = ("Mostrar na pasta", "Show in folder"),
        ["novoNome"] = ("Nome da build:", "Build name:"),
        ["salvarComo"] = ("Salvar na pasta de builds do PoB com o nome:", "Save to PoB's builds folder as:"),
        ["jaExiste"] = ("Já existe uma build chamada '{0}'.", "A build named '{0}' already exists."),
        ["confirmarExcluir"] = ("Mandar '{0}' para a Lixeira?", "Send '{0}' to the Recycle Bin?"),
        ["confirmarSobrescrever"] = ("Já existe '{0}'. Escrever por cima?", "'{0}' already exists. Overwrite it?"),
        ["stRenomeada"] = ("Build renomeada para '{0}'.", "Build renamed to '{0}'."),
        ["stExcluida"] = ("'{0}' foi para a Lixeira.", "'{0}' was sent to the Recycle Bin."),
        ["ok"] = ("OK", "OK"),
        ["updateDisponivel"] = ("Um novo update está disponível ({0}). Clique para instalar.", "A new update is available ({0}). Click to install."),
        ["sobrescrever"] = ("Escrever por cima", "Overwrite"),
        ["erroInesperado"] = ("Erro inesperado", "Unexpected error"),
        ["atualizacaoBaixada"] = ("Versão {0} baixada", "Version {0} downloaded"),
        ["perguntaFechar"] = ("Para instalar, o Path of Optimizing precisa fechar e abrir de novo. Pode fechar agora?", "To install, Path of Optimizing needs to close and reopen. Close it now?"),
        ["perguntaSalvar"] = ("Para instalar, o Path of Optimizing precisa fechar e abrir de novo.\n\nA build '{0}' tem alterações que ainda não foram salvas. Quer salvar antes de fechar? O padrão é uma build nova, com o nome que você escolher; a original só é escrita por cima se você pedir.", "To install, Path of Optimizing needs to close and reopen.\n\nThe build '{0}' has changes that aren't saved yet. Save them before closing? By default it's a new build with the name you choose; the original is only overwritten if you ask."),
        ["salvarNovaEFechar"] = ("Salvar como build nova", "Save as a new build"),
        ["sobrescreverEFechar"] = ("Escrever por cima da original", "Overwrite the original"),
        ["comoSalvar"] = ("Como salvar as alterações de '{0}'?", "How do you want to save the changes to '{0}'?"),
        ["salvarNova"] = ("Salvar como build nova", "Save as a new build"),
        ["sobrescreverOriginal"] = ("Escrever por cima da original", "Overwrite the original"),
        ["fecharSemSalvar"] = ("Fechar sem salvar", "Close without saving"),
        ["fecharAgora"] = ("Fechar e atualizar", "Close and update"),
        ["depois"] = ("Agora não", "Not now"),
        ["atualizacaoAdiada"] = ("Atualização adiada. O botão 'Instalar' continua no topo para quando você quiser.", "Update postponed. The 'Install' button stays at the top for when you want it."),
        ["esperaOtimizar"] = ("Espere a otimização terminar (ou pare) antes de instalar a atualização.", "Wait for the optimization to finish (or stop it) before installing the update."),
        ["baixandoCurto"] = ("Baixando...", "Downloading..."),
        ["cancelar"] = ("Cancelar", "Cancel"),
        ["valeZero"] = ("Hoje não muda nenhuma stat no PoB (veja a configuração).", "Changes no stat in PoB right now (check the configuration)."),
        ["joiaImpacto"] = ("O que esta joia dá à build:", "What this jewel gives the build:"),
        ["deCluster"] = ("Nodo da joia de cluster: {0}", "Node from cluster jewel: {0}"),
        ["barraNivel"] = ("Nível {0}", "Level {0}"),
        ["barraPontos"] = ("Pontos: {0} / {1}", "Points: {0} / {1}"),
        ["barraLivres"] = ("{0} livres", "{0} unspent"),
        ["barraAsc"] = ("Ascendência: {0} / 8", "Ascendancy: {0} / 8"),
        ["barraPasso"] = ("Passo {0} de {1}: {2} saem, {3} entram", "Step {0} of {1}: {2} out, {3} in"),
        ["barraOriginal"] = ("Árvore original do PoB", "Original PoB tree"),
        ["barraFinal"] = ("Resultado final: {0} trocas aplicadas", "Final result: {0} swaps applied"),
        ["lacaio"] = ("Lacaio", "Minion"),
        ["jogador"] = ("Jogador", "Player"),
        ["sim"] = ("Sim", "Yes"),
    };

    public static string T(string chave) =>
        Tabela.TryGetValue(chave, out var t) ? (Idioma == "en" ? t.En : t.Pt) : chave;

    public static string T(string chave, params object?[] args) => string.Format(T(chave), args);

    // Troca o idioma e atualiza todos os {DynamicResource t.*} da janela
    public static void Aplicar(string idioma)
    {
        Idioma = idioma == "en" ? "en" : "pt";
        var r = Application.Current.Resources;
        foreach (var (chave, t) in Tabela) r["t." + chave] = Idioma == "en" ? t.En : t.Pt;
    }
}

// Preferências do usuário, fora da pasta do PoB
public sealed class Preferencias
{
    public string Idioma { get; set; } = "pt";
    public bool ProcurarAtualizacoes { get; set; } = true;
    public Dictionary<string, List<int>> Protegidos { get; set; } = new();
    // 0 = automático pelo tamanho da janela
    public double Escala { get; set; }
    public double LarguraEsquerda { get; set; }

    private static string Caminho => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OtimizadorArvorePoE", "preferencias.json");

    public static Preferencias Carregar()
    {
        try
        {
            if (File.Exists(Caminho)) return JsonSerializer.Deserialize<Preferencias>(File.ReadAllText(Caminho)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Arquivo estragado: volta ao padrão
        }
        return new();
    }

    public void Salvar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Caminho)!);
            File.WriteAllText(Caminho, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sem salvar: o idioma volta ao padrão na próxima vez
        }
    }
}
