-- Comandos que o app pede ao motor
---@diagnostic disable: lowercase-global

local json = require("dkjson")
local otimizador = dofile(MOTOR_DIR .. "/otimizador.lua")
local desenho = dofile(MOTOR_DIR .. "/desenho.lua")

local main = launch.main

local function buildAtual()
	return main.modes["BUILD"]
end

local function esquecerOriginal()
	local b = main.modes["BUILD"]
	if b then
		b.__specOriginal, b.__saidaOriginal, b.__passos, b.__guiaAntes, b.__guiaDepois = nil, nil, nil, nil, nil
	end
end

local function avancarQuadros()
	runCallback("OnFrame")
	if launch.promptMsg then
		local msg = launch.promptMsg
		launch.promptMsg = nil
		error(msg, 0)
	end
end

local comandos = { }

function comandos.versao()
	return { pob = launch.versionNumber, ramo = launch.versionBranch }
end

function comandos.carregar_xml(args)
	-- O PoB reaproveita o mesmo objeto de build: a árvore e as stats originais da build anterior saem
	esquecerOriginal()
	main:SetMode("BUILD", false, args.nome or "Build", args.xml)
	avancarQuadros()
	local build = buildAtual()
	if not build or not build.spec then
		error("O Path of Building não conseguiu abrir esta build.", 0)
	end
	build.buildFlag = true
	avancarQuadros()
	-- Ctrl+Z começa na árvore aberta, como no PoB
	build.spec:ResetUndo()
	return otimizador.resumo(build)
end

-- Mesmo fluxo da aba Import do PoB; xmlBase mantém a configuração de uma build salva
function comandos.importar_personagem(args)
	-- O PoB reaproveita o mesmo objeto de build: a árvore e as stats originais da build anterior saem
	esquecerOriginal()
	main:SetMode("BUILD", false, args.nome or "Personagem", args.xmlBase)
	avancarQuadros()
	local build = buildAtual()
	local charData = copyTable(args.personagem or { })
	charData.equipment = args.itens and args.itens.items or { }
	charData.guardian = args.itens and args.itens.guardian
	build.importTab:ImportItemsAndSkills(charData, true, true, false)
	local passivas = args.passivas or { }
	passivas.bandit_choice = passivas.bandit_choice or build.configTab.input.bandit
	passivas.pantheon_major = passivas.pantheon_major or build.configTab.input.pantheonMajorGod
	passivas.pantheon_minor = passivas.pantheon_minor or build.configTab.input.pantheonMinorGod
	charData.passives = passivas
	charData.jewels = passivas.items
	build.importTab:ImportPassiveTreeAndJewels(charData, true)
	build.buildFlag = true
	avancarQuadros()
	avancarQuadros()
	build.spec:ResetUndo()
	return otimizador.resumo(build)
end

-- Todos os números de primeiro nível da saída principal do PoB, para conferência
function comandos.saida()
	local r = { }
	for k, v in pairs(buildAtual().calcsTab.mainOutput) do
		if type(v) == "number" and v == v and v ~= math.huge and v ~= -math.huge then
			r[k] = v
		end
	end
	return r
end

-- Itens, joias, ascendência e conexão da árvore, para checar que a otimização só mexeu na árvore
function comandos.verificar_arvore()
	local build = buildAtual()
	local spec = build.spec
	local itens = { }
	for nome, slot in pairs(build.itemsTab.slots) do
		local item = build.itemsTab.items[slot.selItemId]
		if item and not slot.nodeId then
			itens[nome] = item.raw
		end
	end
	local joias = { }
	for nodeId, itemId in pairs(spec.jewels) do
		local item = build.itemsTab.items[itemId]
		if item and spec.allocNodes[nodeId] then
			joias[tostring(nodeId)] = item.raw
		end
	end
	local ascendencia, alcancados, fila = { }, { }, { }
	for id, node in pairs(spec.allocNodes) do
		if node.ascendancyName then
			table.insert(ascendencia, id)
		end
		if node.type == "ClassStart" or node.type == "AscendClassStart" then
			alcancados[node] = true
			table.insert(fila, node)
		end
	end
	table.sort(ascendencia)
	while #fila > 0 do
		local node = table.remove(fila)
		for _, outro in ipairs(node.linked or { }) do
			if outro.alloc and not alcancados[outro] then
				alcancados[outro] = true
				table.insert(fila, outro)
			end
		end
	end
	local desconectados = { }
	for id, node in pairs(spec.allocNodes) do
		local viaJoia = false
		for _, leap in ipairs(node.intuitiveLeapLikesAffecting or { }) do
			if leap.alloc then viaJoia = true end
		end
		local maestriaOk = false
		if node.type == "Mastery" and node.group then
			for _, outro in pairs(spec.allocNodes) do
				if outro.group == node.group and outro.type == "Notable" then maestriaOk = true end
			end
		end
		if not alcancados[node] and not viaJoia and not maestriaOk then
			table.insert(desconectados, { id = id, nome = node.dn or node.name, tipo = node.type })
		end
	end
	local usados, ascUsados = spec:CountAllocNodes()
	return {
		classe = spec.curClassName,
		ascendencia = spec.curAscendClassName,
		pontosUsados = usados,
		pontosAscendencia = ascUsados,
		nodosAscendencia = ascendencia,
		itens = itens,
		joias = joias,
		desconectados = desconectados,
		nivel = build.characterLevel,
	}
end

function comandos.resumo()
	return otimizador.resumo(buildAtual())
end

function comandos.otimizar(args)
	return otimizador.otimizar(buildAtual(), args, avancarQuadros)
end

-- Reinicialização otimizada: a árvore é montada de novo a partir da classe, com os itens e joias da build
function comandos.reinicializar(args)
	return otimizador.reinicializar(buildAtual(), args, avancarQuadros)
end

function comandos.arvore()
	return otimizador.arvore(buildAtual())
end

function comandos.candidatos(args)
	return otimizador.candidatos(buildAtual(), args)
end

-- De onde vem uma stat do jogador, como na aba Calcs do PoB (usado para diagnóstico)
function comandos.composicao(args)
	local env = buildAtual().calcsTab.mainEnv
	local r = { }
	for _, linha in ipairs(env.player.modDB:Tabulate(nil, nil, args.stat)) do
		local m = linha.mod
		table.insert(r, { tipo = m.type, valor = type(linha.value) == "number" and linha.value or tostring(linha.value), fonte = m.source })
	end
	return r
end

-- Tentativas do PoB de gravar na própria pasta que o host.lua descartou
function comandos.gravacoes_bloqueadas()
	return gravacoesBloqueadas
end

-- Chamadas de desenho da árvore feitas pelo próprio PoB; depois de otimizar, no modo de comparação dele
function comandos.desenhar_arvore()
	local build = buildAtual()
	local original = build.__specOriginal
	if not original then
		return desenho.desenhar(build, nil)
	end
	-- Principal = original e comparada = otimizada: o PoB pinta de vermelho o que sai e de verde o que entra
	local atual = build.spec
	build.spec = original
	local ok, r = pcall(desenho.desenhar, build, atual)
	build.spec = atual
	if not ok then
		error(r, 0)
	end
	return r
end

-- Imagem que o PoB repete no fundo da janela (main:DrawBackground), para o app usar a mesma
function comandos.arte_interface()
	local arvore = main.tree and main.tree[latestTreeVersion]
	local assets = arvore and arvore.assets or { }
	local fundo = assets.Background2 or assets.Background1
	return { fundo = fundo and fundo.handle and fundo.handle.caminho or nil }
end

-- Cópia da árvore só para desenhar um passo do guia; a árvore da build não muda e não recalcula
local function specDoPasso(build, chave, estado)
	local s = build[chave]
	if not s or s.treeVersion ~= build.spec.treeVersion then
		s = new("PassiveSpec"):PassiveSpec(build, build.spec.treeVersion)
		build[chave] = s
	end
	s:RestoreUndoState(estado)
	s.jewels = copyTable(build.spec.jewels)
	s:BuildClusterJewelGraphs()
	return s
end

-- Dica do nodo igual à do PoB (PassiveTreeView:AddNodeTooltip): o que ganha ou perde ao alocar ou tirar,
-- montada pela própria função do PoB (AddStatComparesToTooltip) numa dica que só guarda as linhas
local function linhasDeComparacao(build, base, saida, titulo, pontos)
	local linhas = { }
	local dica = {
		AddLine = function(_, _, texto)
			for l in tostring(texto):gmatch("[^\n]+") do
				table.insert(linhas, l)
			end
		end,
		AddSeparator = function() end,
	}
	local n = build:AddStatComparesToTooltip(dica, base, saida, titulo, pontos)
	return n > 0 and linhas or nil
end

function comandos.dica_nodo(args)
	local build = buildAtual()
	local passos = build.__passos
	local n = tonumber(args.passo)
	local spec = build.spec
	if n and passos then
		if n == 0 and build.__specOriginal then
			spec = build.__specOriginal
		elseif n >= 1 and n < #passos then
			spec = specDoPasso(build, "__guiaAntes", passos[n])
		end
	end
	local atual = build.spec
	build.spec = spec
	local ok, r = pcall(function()
		local node = spec.nodes[tonumber(args.nodo)]
		if not node then
			return { }
		end
		local calcFunc = build.calcsTab:GetMiscCalculator(build)
		local base = calcFunc({ })
		local caminho = (node.alloc and node.depends) or node.path or { }
		local nosCaminho = { }
		for _, x in pairs(caminho) do
			nosCaminho[x] = true
		end
		local concedido = build.calcsTab.mainEnv.grantedPassives[node.id]
		local saidaNodo, saidaCaminho
		if node.alloc then
			saidaNodo = calcFunc({ removeNodes = { [node] = true } })
			if #caminho > 1 then
				saidaCaminho = calcFunc({ removeNodes = nosCaminho })
			end
		elseif concedido then
			saidaNodo = calcFunc({ removeNodes = { [node.id] = true } })
		elseif node.type == "Mastery" then
			return { alocado = false, pontos = node.pathDist }
		else
			saidaNodo = calcFunc({ addNodes = { [node] = true } })
			if #caminho > 1 then
				saidaCaminho = calcFunc({ addNodes = nosCaminho })
			end
		end
		local r = {
			alocado = node.alloc or false,
			pontos = node.alloc and #(node.depends or { }) or node.pathDist,
			nodo = linhasDeComparacao(build, base, saidaNodo, node.alloc and "^7Unallocating this node will give you:"
				or concedido and "^7This node is granted by an item. Removing it will give you:" or "^7Allocating this node will give you:"),
		}
		if saidaCaminho then
			r.caminho = linhasDeComparacao(build, base, saidaCaminho, node.alloc and "^7Unallocating this node and all nodes depending on it will give you:"
				or "^7Allocating this node and all nodes leading to it will give you:", #caminho)
		end
		return r
	end)
	build.spec = atual
	if not ok then
		error(r, 0)
	end
	return r
end

-- Passo N do guia: o PoB compara a árvore antes e depois da troca N (vermelho sai, verde entra)
-- Passo 0 = árvore original sozinha; fora da lista = original comparada com o resultado final
function comandos.desenhar_passo(args)
	local build = buildAtual()
	local passos = build.__passos
	local n = tonumber(args.passo) or 0
	if n == 0 and passos and build.__specOriginal then
		local atual = build.spec
		build.spec = build.__specOriginal
		local ok, r = pcall(desenho.desenhar, build, nil)
		build.spec = atual
		if not ok then
			error(r, 0)
		end
		return r
	end
	if not passos or n < 1 or n >= #passos then
		return comandos.desenhar_arvore()
	end
	local antes = specDoPasso(build, "__guiaAntes", passos[n])
	local depois = specDoPasso(build, "__guiaDepois", passos[n + 1])
	local atual = build.spec
	build.spec = antes
	local ok, r = pcall(desenho.desenhar, build, depois)
	build.spec = atual
	if not ok then
		error(r, 0)
	end
	return r
end

local painel = dofile(MOTOR_DIR .. "/painel.lua")

-- Barra lateral de stats do PoB para a árvore atual
function comandos.painel()
	return painel.stats(buildAtual())
end

-- Aba Configuration do PoB
function comandos.config()
	return painel.config(buildAtual())
end

-- Muda opções da configuração (como na aba do PoB) e recalcula
function comandos.definir_config(args)
	local build = buildAtual()
	for _, item in ipairs(args.mudancas or { }) do
		painel.definirConfig(build, item.var, item.valor)
	end
	avancarQuadros()
	avancarQuadros()
	return otimizador.resumo(build)
end

-- Quanto muda a build com uma opção da configuração, sem deixar a mudança aplicada
local function simular(build, var, valor)
	local tab = build.configTab
	local set = tab.configSets and tab.configSets[tab.activeConfigSetId]
	local input = set and set.input or tab.input
	local antes = input[var]
	painel.definirConfig(build, var, valor)
	avancarQuadros()
	avancarQuadros()
	local depois = otimizador.resumo(build).stats
	painel.definirConfig(build, var, antes)
	avancarQuadros()
	avancarQuadros()
	return depois
end

function comandos.simular_config(args)
	local build = buildAtual()
	local antes = otimizador.resumo(build).stats
	return { antes = antes, depois = simular(build, args.var, args.valor) }
end

-- Para cada opção de marcar que a build usa e está desligada: as stats com ela ligada
function comandos.ganhos_config(args)
	local build = buildAtual()
	local antes = otimizador.resumo(build).stats
	local r, vistos = { }, { }
	for _, var in ipairs(args.vars or { }) do
		if not vistos[var] and #r < 12 then
			vistos[var] = true
			table.insert(r, { var = var, depois = simular(build, var, true) })
		end
	end
	return { antes = antes, opcoes = r }
end

-- Clique num nodo, como na árvore do PoB: alocado sai (com o que depende dele), livre entra pelo caminho mais curto
local function nodoEditavel(build, id)
	local node = build.spec.nodes[tonumber(id)]
	if not node then
		error("Nodo desconhecido", 0)
	end
	if node.type == "ClassStart" or node.type == "AscendClassStart" then
		error("O início da classe não sai da árvore", 0)
	end
	return node
end

-- Maestria livre: os efeitos que ainda não foram escolhidos em outra maestria igual (mesma regra do PoB)
function comandos.opcoes_maestria(args)
	local build = buildAtual()
	local node = nodoEditavel(build, args.nodo)
	if node.alloc or node.type ~= "Mastery" or not node.masteryEffects then
		return { maestria = false }
	end
	local opcoes = { }
	for _, efeito in ipairs(node.masteryEffects) do
		local usado = isValueInTable(build.spec.masterySelections, efeito.effect)
		if not usado or usado == node.id then
			table.insert(opcoes, { id = efeito.effect, texto = table.concat(efeito.stats, " / ") })
		end
	end
	return { maestria = true, nome = node.name, opcoes = opcoes }
end

local function contarNodos(spec)
	local n = 0
	for _ in pairs(spec.nodes) do
		n = n + 1
	end
	return n
end

-- O topo da pilha de desfazer do PoB tem que ser a árvore atual (a otimização muda a árvore sem passar por ela)
local function baseDoDesfazer(spec)
	local topo = spec.undo and spec.undo[1]
	local igual = topo ~= nil
	if topo then
		for _, id in ipairs(topo.hashList) do
			if not spec.allocNodes[id] then
				igual = false
				break
			end
		end
		if igual then
			local n = 0
			for _ in pairs(spec.allocNodes) do
				n = n + 1
			end
			igual = n == #topo.hashList
		end
	end
	if not igual then
		spec:AddUndoState()
	end
end

-- Como no PoB: a árvore muda e é desenhada na hora; o cálculo fica marcado para o comando "recalcular"
local function arvoreMudou(build, nodosAntes, r)
	build.buildFlag = true
	esquecerOriginal()
	r.alocados = otimizador.idsAlocados(build.spec)
	-- Soquete de cluster cria ou apaga nodos: aí a tela precisa da lista de nodos de novo
	r.nodosMudaram = contarNodos(build.spec) ~= nodosAntes or nil
	r.desenho = desenho.desenhar(build, nil)
	return r
end

-- Mesmo caminho do clique na árvore do PoB (PassiveTreeView:OnKeyUp)
function comandos.editar_nodo(args)
	local build = buildAtual()
	local spec = build.spec
	local node = nodoEditavel(build, args.nodo)
	local nome = node.dn or node.name
	local nodosAntes = contarNodos(spec)
	baseDoDesfazer(spec)
	if node.alloc then
		spec:DeallocNode(node)
	else
		if not node.path then
			error("Esse nodo não tem caminho até a árvore", 0)
		end
		if node.type == "Mastery" and node.masteryEffects then
			local efeito = tonumber(args.efeito)
			if not efeito then
				error("Escolha o efeito da maestria", 0)
			end
			spec.masterySelections[node.id] = efeito
		end
		spec:AllocNode(node)
	end
	spec:AddUndoState()
	return arvoreMudou(build, nodosAntes, { nodoNome = nome, alocado = node.alloc and true or false })
end

-- Ctrl+Z e Ctrl+Y da árvore do PoB (spec:Undo e spec:Redo)
function comandos.desfazer_arvore(args)
	local build = buildAtual()
	local spec = build.spec
	baseDoDesfazer(spec)
	local refazer = args.refazer and true or false
	local pilha = refazer and spec.redo or spec.undo
	if not (refazer and pilha[1] or not refazer and pilha[2]) then
		return { mudou = false }
	end
	local nodosAntes = contarNodos(spec)
	if refazer then
		spec:Redo()
	else
		spec:Undo()
	end
	return arvoreMudou(build, nodosAntes, { mudou = true, restantes = refazer and #spec.redo or #spec.undo - 1 })
end

-- Cálculo depois de mudar a árvore: stats, pontos e painel
function comandos.recalcular()
	local build = buildAtual()
	avancarQuadros()
	avancarQuadros()
	return otimizador.resumo(build)
end

-- Abas Items e Skills do PoB: ver e mudar o que entra no cálculo
local equipamento = dofile(MOTOR_DIR .. "/equipamento.lua")

function comandos.itens()
	return equipamento.itens(buildAtual())
end

function comandos.gemas()
	return equipamento.gemas(buildAtual())
end

function comandos.dica_item(args)
	return { linhas = equipamento.dicaItem(buildAtual(), args.item, args.slot) }
end

function comandos.sugerir_anoint(args)
	local build = buildAtual()
	local ok, r = pcall(otimizador.sugerirAnoints, build, args, equipamento)
	if not ok then
		if type(r) == "table" and r.cancelado then
			return { cancelado = true, sugestoes = { } }
		end
		error(r, 0)
	end
	return r
end

function comandos.sugerir_gemas(args)
	local build = buildAtual()
	local ok, r = pcall(otimizador.sugerirGemas, build, args, equipamento)
	if not ok then
		if type(r) == "table" and r.cancelado then
			return { cancelado = true, posicoes = { } }
		end
		error(r, 0)
	end
	return r
end

function comandos.dica_anoint(args)
	return { linhas = equipamento.dicaAnoint(buildAtual(), args.nodo) }
end

function comandos.dica_gema(args)
	return { linhas = equipamento.dicaGema(buildAtual(), args.grupo, args.gema) }
end

function comandos.dica_grupo(args)
	return { linhas = equipamento.dicaGrupo(buildAtual(), args.grupo) }
end

-- Uma mudança de item ou gema, aplicada como o PoB faz; devolve o resumo recalculado
local mudancas = {
	item = function(b, a) equipamento.definirItem(b, a.slot, a.item) end,
	frasco = function(b, a) equipamento.definirFrasco(b, a.slot, a.ativo) end,
	conjunto_itens = function(b, a) equipamento.conjuntoItens(b, a.id) end,
	colar_item = function(b, a) equipamento.colarItem(b, a.texto, a.slot) end,
	grupo = function(b, a) equipamento.definirGrupo(b, a.grupo, a.ativo, a.fullDps) end,
	gema = function(b, a) equipamento.definirGema(b, a.grupo, a.gema, a.nivel, a.qualidade, a.ativa, a.count) end,
	parte_skill = function(b, a) equipamento.parteSkill(b, a.grupo, a.skill, a.parte, a.estagios) end,
	principal = function(b, a) equipamento.definirPrincipal(b, a.grupo, a.skill, a.parte, a) end,
	conjunto_skills = function(b, a) equipamento.conjuntoSkills(b, a.id) end,
	anoint = function(b, a) equipamento.anointar(b, a.nodo) end,
	trocar_gema = function(b, a) equipamento.trocarGema(b, a.grupo, a.gema, a.gemId, a.nivel, a.qualidade) end,
	apagar_grupo = function(b, a) equipamento.apagarGrupo(b, a.grupo) end,
}

function comandos.mudar_equipamento(args)
	local build = buildAtual()
	local f = mudancas[args.tipo]
	if not f then
		error("Mudança desconhecida: " .. tostring(args.tipo), 0)
	end
	f(build, args)
	avancarQuadros()
	avancarQuadros()
	return otimizador.resumo(build)
end

-- Aba Calcs do PoB
function comandos.calculos()
	return painel.calculos(buildAtual())
end

function comandos.exportar_xml()
	local build = buildAtual()
	return { xml = build:SaveDB("code") }
end

function Motor_Comando(linha)
	local args, _, erroJson = json.decode(linha)
	if not args then
		return json.encode({ tipo = "resposta", ok = false, erro = "JSON inválido: " .. tostring(erroJson) })
	end
	local fn = comandos[args.cmd]
	if not fn then
		return json.encode({ tipo = "resposta", id = args.id, ok = false, erro = "Comando desconhecido: " .. tostring(args.cmd) })
	end
	local ok, resultado = xpcall(fn, function(e)
		if type(e) == "string" and not e:find("\n") then
			return e .. "\n" .. debug.traceback("", 2)
		end
		return tostring(e)
	end, args)
	if not ok then
		return json.encode({ tipo = "resposta", id = args.id, cmd = args.cmd, ok = false, erro = resultado })
	end
	return json.encode({ tipo = "resposta", id = args.id, cmd = args.cmd, ok = true, dados = resultado })
end

function Motor_Evento(tabela)
	__host_evento(json.encode(tabela))
end
