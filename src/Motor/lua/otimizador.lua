-- Troca nodos da árvore para ganhar DPS ou Hit Pool, sem mexer em itens, joias e configurações
---@diagnostic disable: lowercase-global

local m_log, m_max, m_min, m_abs = math.log, math.max, math.min, math.abs
local t_insert, t_sort = table.insert, table.sort

local M = { }

local painel = dofile(MOTOR_DIR .. "/painel.lua")

local METRICAS = {
	dps = { rotulo = "DPS", valor = function(o) return (o.CombinedDPS or 0) + (o.Minion and o.Minion.CombinedDPS or 0) end },
	fulldps = { rotulo = "Full DPS", fullDps = true, valor = function(o)
		if o.FullDPS and o.FullDPS > 0 then return o.FullDPS end
		return (o.CombinedDPS or 0) + (o.Minion and o.Minion.CombinedDPS or 0)
	end },
	ehp = { rotulo = "Effective Hit Pool", valor = function(o) return o.TotalEHP or 0 end },
	maxhit = { rotulo = "Maior golpe aguentado", valor = function(o) return o.SecondMinimalMaximumHitTaken or 0 end },
	vida = { rotulo = "Vida", valor = function(o) return o.Life or 0 end },
	es = { rotulo = "Escudo de energia", valor = function(o) return o.EnergyShield or 0 end },
}
M.metricas = METRICAS

-- Stats que nenhuma troca pode derrubar além do limite; a métrica do objetivo fica de fora
local PROTEGIDAS = {
	{ id = "dps", rotulo = "DPS", valor = METRICAS.dps.valor },
	{ id = "ehp", rotulo = "Effective Hit Pool", valor = METRICAS.ehp.valor },
	{ id = "maxhit", rotulo = "Maior golpe aguentado", valor = METRICAS.maxhit.valor },
	{ id = "vida", rotulo = "Vida", valor = function(o) return o.Life end },
	{ id = "es", rotulo = "Escudo de energia", valor = function(o) return o.EnergyShield end },
	{ id = "ward", rotulo = "Ward", valor = function(o) return o.Ward end },
	{ id = "mana", rotulo = "Mana", valor = function(o) return o.Mana end },
	{ id = "vidaLivre", rotulo = "Vida sem reserva", valor = function(o) return o.LifeUnreserved end },
	{ id = "manaLivre", rotulo = "Mana sem reserva", valor = function(o) return o.ManaUnreserved end },
	{ id = "regenMana", rotulo = "Regeneração de mana", valor = function(o) return o.ManaRegenRecovery end },
	{ id = "armadura", rotulo = "Armadura", valor = function(o) return o.Armour end },
	{ id = "evasao", rotulo = "Evasão", valor = function(o) return o.Evasion end },
	{ id = "bloqueio", rotulo = "Bloqueio de ataques", valor = function(o) return o.EffectiveBlockChance end },
	{ id = "bloqueioMagia", rotulo = "Bloqueio de magias", valor = function(o) return o.EffectiveSpellBlockChance end },
	{ id = "supressao", rotulo = "Supressão de magias", valor = function(o) return o.EffectiveSpellSuppressionChance or o.SpellSuppressionChance end },
}
M.protegidas = PROTEGIDAS

local RESISTENCIAS = { "Fire", "Cold", "Lightning" }
local ATRIBUTOS = { "Str", "Dex", "Int" }

local function numero(v)
	if type(v) ~= "number" or v ~= v or v == math.huge or v == -math.huge then
		return 0
	end
	return v
end

local function textoNodo(node)
	local linhas = { }
	for _, linha in ipairs(node.sd or { }) do
		t_insert(linhas, linha)
	end
	return linhas
end

local function semCores(texto)
	return (tostring(texto):gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""))
end

-- Joia no soquete, com as linhas de mod como o PoB mostra
local function joiaDoSoquete(build, node)
	local id = build and build.spec.jewels[node.id]
	local item = id and id ~= 0 and build.itemsTab.items[id]
	if not item then
		return nil
	end
	local linhas = { }
	for _, lista in ipairs({ item.implicitModLines or { }, item.explicitModLines or { } }) do
		for _, l in ipairs(lista) do
			if l.line then
				t_insert(linhas, semCores(l.line))
			end
		end
	end
	return { nome = semCores(item.name), raridade = item.rarity, mods = linhas }
end

-- Uma imagem do PoB: arquivo original, retângulo em pixels e tamanho com que o PoB desenha
-- Nodo de cluster -> nome da joia de cluster que o criou (subgrafos do PassiveSpec)
local function mapaClusters(build)
	local spec = build.spec
	local r = { }
	for _, sg in pairs(spec.subGraphs or { }) do
		local id = sg.parentSocket and spec.jewels[sg.parentSocket.id]
		local item = id and id ~= 0 and build.itemsTab.items[id]
		if item then
			local nome = semCores(item.name or "")
			for _, n in ipairs(sg.nodes) do
				r[n.id] = nome
			end
		end
	end
	return r
end

local function imagemDoPob(dados)
	local h = type(dados) == "table" and dados.handle
	if not h or not h.caminho then
		return nil
	end
	local lw, lh = h:ImageSize()
	local x1, y1, x2, y2 = dados[1] or 0, dados[2] or 0, dados[3] or 1, dados[4] or 1
	local w, hh = dados.width, dados.height
	if not w or w == 0 then
		w, hh = (x2 - x1) * lw, (y2 - y1) * lh
	end
	return {
		arquivo = h.caminho,
		x = math.floor(x1 * lw + 0.5), y = math.floor(y1 * lh + 0.5),
		w = math.floor((x2 - x1) * lw + 0.5), h = math.floor((y2 - y1) * lh + 0.5),
		largura = w, altura = hh,
	}
end

-- Camadas que o PassiveTreeView do PoB usa para o nodo alocado: ícone e, por cima, moldura ou joia
local function iconeDoNodo(node, build)
	local tree = build and build.spec.tree
	if not tree then
		return nil
	end
	local base, sobre
	if node.type == "Socket" then
		local _, joia = build.itemsTab:GetSocketAndJewelForNodeID(node.id)
		local alt = node.expansionJewel and not (joia and joia.base.subType == "Blightcore")
		base = tree.assets[(node.name == "Charm Socket" and "Azmeri" or "") .. (node.overlay and node.overlay["alloc" .. (alt and "Alt" or "")] or "")]
		if joia then
			sobre = tree.assets[build.treeTab.viewer:GetJewelSocketOverlay(joia, alt) or ""]
		end
	elseif node.type == "Mastery" then
		local ms = node.masterySprites
		base = (ms and ms.activeIcon and ms.activeIcon.masteryActiveSelected) or (node.sprites and node.sprites.mastery)
	elseif node.sprites then
		base = node.sprites[node.type:lower() .. "Active"]
		local chave = "alloc" .. (node.ascendancyName and "Ascend" or "") .. (node.isBlighted and "Blighted" or "")
		sobre = node.overlay and tree.assets[node.overlay[chave] or ""]
	end
	local camadas = { }
	for _, d in ipairs({ base or false, sobre or false }) do
		local img = d and imagemDoPob(d)
		if img then
			t_insert(camadas, img)
		end
	end
	return #camadas > 0 and camadas or nil
end

local function descreverNodo(node, build, clusters)
	local d = {
		id = node.id,
		nome = node.dn or node.name or ("Nodo " .. tostring(node.id)),
		tipo = node.type,
		texto = textoNodo(node),
		icone = iconeDoNodo(node, build),
		condicoes = painel.condicoesDoNodo(node, build),
		naoCalcula = painel.naoCalculadas(node),
		cluster = node.id >= 65536 and (clusters or mapaClusters(build))[node.id] or nil,
	}
	if node.type == "Socket" then
		d.joia = joiaDoSoquete(build, node)
		d.soqueteVazio = d.joia == nil
	end
	return d
end

local function estatisticas(o)
	local r = {
		dps = numero(METRICAS.dps.valor(o)),
		fulldps = numero(o.FullDPS),
		ehp = numero(o.TotalEHP),
		maxhit = numero(o.SecondMinimalMaximumHitTaken),
		vida = numero(o.Life),
		es = numero(o.EnergyShield),
		mana = numero(o.Mana),
		armadura = numero(o.Armour),
		evasao = numero(o.Evasion),
		ward = numero(o.Ward),
		vidaLivre = numero(o.LifeUnreserved),
		manaLivre = numero(o.ManaUnreserved),
		regenMana = numero(o.ManaRegenRecovery),
		custoMana = numero(o.ManaCost),
		bloqueio = numero(o.EffectiveBlockChance),
		bloqueioMagia = numero(o.EffectiveSpellBlockChance),
		supressao = numero(o.EffectiveSpellSuppressionChance or o.SpellSuppressionChance),
		str = numero(o.Str), dex = numero(o.Dex), int = numero(o.Int),
		reqStr = numero(o.ReqStr), reqDex = numero(o.ReqDex), reqInt = numero(o.ReqInt),
		resFogo = numero(o.FireResist), resFrio = numero(o.ColdResist),
		resRaio = numero(o.LightningResist), resCaos = numero(o.ChaosResist),
		faltaFogo = numero(o.MissingFireResist), faltaFrio = numero(o.MissingColdResist),
		faltaRaio = numero(o.MissingLightningResist),
		-- Indicadores de clear (o PoB não calcula limpar mapa): raio de área, projéteis, chain e pierce
		raio = numero(o.AreaOfEffectRadiusMetres),
		projeteis = numero(o.ProjectileCount),
		corrente = numero(o.ChainMax),
		perfura = numero(o.PierceCount),
	}
	return r
end

function M.resumo(build)
	local spec = build.spec
	local usados, ascUsados = spec:CountAllocNodes()
	local extra = build.calcsTab.mainOutput and build.calcsTab.mainOutput.ExtraPoints or 0
	local skill
	pcall(function()
		local s = build.calcsTab.mainEnv.player.mainSkill
		skill = s.activeEffect.grantedEffect.name
	end)
	local itens = { }
	pcall(function()
		for _, slot in ipairs(build.itemsTab.orderedSlots) do
			local item = build.itemsTab.items[slot.selItemId]
			if item and not slot.nodeId then
				t_insert(itens, { slot = slot.label or slot.slotName, nome = item.name, raridade = item.rarity })
			end
		end
	end)
	local joias = { }
	for nodeId, itemId in pairs(spec.jewels) do
		local item = build.itemsTab.items[itemId]
		if item and spec.allocNodes[nodeId] then
			t_insert(joias, { nodo = nodeId, nome = item.name, raridade = item.rarity })
		end
	end
	local avisos = { }
	pcall(function()
		for _, linha in ipairs(build.controls.warnings.lines or { }) do
			t_insert(avisos, (linha:gsub("%^%x", ""):gsub("%^x%x%x%x%x%x%x", "")))
		end
	end)
	return {
		nome = build.buildName,
		classe = spec.curClassName,
		ascendencia = spec.curAscendClassName,
		nivel = build.characterLevel,
		skill = skill,
		pontosUsados = usados,
		pontosMaximos = 99 + 23 + extra,
		pontosAscendencia = ascUsados,
		versaoArvore = spec.treeVersion,
		itens = itens,
		joias = joias,
		avisos = avisos,
		stats = estatisticas(build.calcsTab.mainOutput),
		painel = painel.stats(build),
		alocados = M.idsAlocados(spec),
	}
end

function M.idsAlocados(spec)
	local ids = { }
	for id in pairs(spec.allocNodes) do
		t_insert(ids, id)
	end
	t_sort(ids)
	return ids
end

-- Log dos valores: 10% de ganho vale o mesmo em DPS e em Hit Pool
local function criarPontuacao(objetivo, pesoDefesa)
	local pesos
	if objetivo == "equilibrado" then
		local d = m_min(m_max(pesoDefesa or 0.5, 0), 1)
		pesos = { { METRICAS.dps, 1 - d }, { METRICAS.ehp, d } }
	else
		local metrica = METRICAS[objetivo]
		if not metrica then
			error("Objetivo desconhecido: " .. tostring(objetivo), 0)
		end
		pesos = { { metrica, 1 } }
	end
	return function(o)
		local total = 0
		for _, p in ipairs(pesos) do
			total = total + p[2] * m_log(m_max(numero(p[1].valor(o)), 1))
		end
		return total
	end
end

-- Regras que uma troca não pode quebrar.
local function criarVerificacao(base, opcoes)
	local guardas = { }
	if opcoes.manterResistencias ~= false then
		t_insert(guardas, function(o)
			for _, elem in ipairs(RESISTENCIAS) do
				if numero(o["Missing" .. elem .. "Resist"]) > numero(base["Missing" .. elem .. "Resist"]) then
					return "resistência a " .. elem .. " abaixo do máximo"
				end
			end
		end)
	end
	if opcoes.manterAtributos ~= false then
		t_insert(guardas, function(o)
			for _, attr in ipairs(ATRIBUTOS) do
				local req = numero(o["Req" .. attr])
				if numero(base[attr]) >= numero(base["Req" .. attr]) and numero(o[attr]) < req then
					return "falta " .. attr .. " para usar os equipamentos"
				end
			end
		end)
	end
	-- Mana e vida que pagam reservas e custos: os avisos de custo do PoB só saem no cálculo principal
	t_insert(guardas, function(o)
		local livre, baseLivre = numero(o.ManaUnreserved), numero(base.ManaUnreserved)
		if baseLivre >= 0 and livre < 0 then
			return "a mana sem reserva ficou negativa (auras não cabem)"
		end
		if baseLivre >= numero(base.ManaCost) and livre < numero(o.ManaCost) then
			return "a mana sem reserva não paga a skill principal"
		end
		if numero(base.LifeUnreserved) > 0 and numero(o.LifeUnreserved) <= 0 then
			return "a vida sem reserva acabou"
		end
	end)
	-- Nenhuma stat protegida cai mais que o limite em relação à build original
	for _, p in ipairs(opcoes.protegidas or { }) do
		t_insert(guardas, function(o)
			if numero(p.valor(o)) < p.piso then
				return p.rotulo .. " caiu mais de " .. opcoes.perdaMaximaOutra .. "%"
			end
		end)
	end
	return function(o)
		for _, g in ipairs(guardas) do
			local motivo = g(o)
			if motivo then
				return motivo
			end
		end
	end
end

local function criarProtegidas(base, opcoes)
	local perdaMax = tonumber(opcoes.perdaMaximaOutra)
	local lista = { }
	if not perdaMax or perdaMax < 0 then
		return lista
	end
	local foraDaLista = { [opcoes.objetivo] = true }
	if opcoes.objetivo == "fulldps" then foraDaLista.dps = true end
	if opcoes.objetivo == "equilibrado" then foraDaLista.dps, foraDaLista.ehp = true, true end
	-- A outra métrica principal vem primeiro: ela desempata a fila de estimativas
	local ofensivo = opcoes.objetivo == "dps" or opcoes.objetivo == "fulldps"
	local primeira = ofensivo and "ehp" or "dps"
	local ordem = { }
	for _, p in ipairs(PROTEGIDAS) do
		if p.id == primeira then t_insert(ordem, 1, p) else t_insert(ordem, p) end
	end
	for _, p in ipairs(ordem) do
		local v = numero(p.valor(base))
		if not foraDaLista[p.id] and v > 0 then
			t_insert(lista, { id = p.id, rotulo = p.rotulo, valor = p.valor, piso = v * (1 - perdaMax / 100) })
		end
	end
	return lista
end

local function nodoNormal(node)
	return node.type ~= "ClassStart" and node.type ~= "AscendClassStart" and not node.ascendancyName
		and not node.isProxy and node.modKey ~= nil
end

-- Cada nodo alocado sai junto com os que só se ligam à árvore por ele
local function gruposRemoviveis(build, opcoes, travados)
	local spec = build.spec
	local concedidos = build.calcsTab.mainEnv.grantedPassives or { }
	local function podeSair(node)
		if not nodoNormal(node) or concedidos[node.id] or travados[node.id] then
			return false
		end
		if node.type == "Keystone" and not opcoes.mexerKeystones then
			return false
		end
		-- Soquetes com joia ficam: a análise é baseada nas joias equipadas.
		if node.type == "Socket" and spec.jewels[node.id] and spec.jewels[node.id] ~= 0 then
			return false
		end
		return true
	end
	local grupos = { }
	local maxRamo = opcoes.maxPontosRamo or 4
	for _, node in pairs(spec.allocNodes) do
		if podeSair(node) and node.depends and #node.depends <= maxRamo then
			local ok, conjunto, pontos = true, { }, 0
			for _, dep in ipairs(node.depends) do
				if not podeSair(dep) then
					ok = false
					break
				end
				conjunto[dep] = true
				pontos = pontos + 1
			end
			if ok and pontos > 0 then
				t_insert(grupos, { raiz = node, nodos = conjunto, pontos = pontos })
			end
		end
	end
	return grupos
end

local function candidatosAdicao(build, opcoes, maxDist)
	local spec = build.spec
	local concedidos = build.calcsTab.mainEnv.grantedPassives or { }
	local lista = { }
	for _, node in pairs(spec.nodes) do
		-- Nodo no raio de Thread of Hope/Intuitive Leap: o AllocNode do PoB aloca só ele, sem o caminho
		local salto = node.intuitiveLeapLikesAffecting and #node.intuitiveLeapLikesAffecting > 0
		local dist = salto and 1 or node.pathDist
		if not node.alloc and node.path and nodoNormal(node) and node.modKey ~= "" and not concedidos[node.id]
			and dist and dist >= 1 and dist <= maxDist
			and (node.type == "Normal" or node.type == "Notable" or (node.type == "Keystone" and opcoes.mexerKeystones)) then
			local caminho, conjunto, valido = { }, { }, true
			for _, p in ipairs(salto and { node } or node.path) do
				if p.ascendancyName then
					valido = false
					break
				end
				conjunto[p] = true
				t_insert(caminho, p)
			end
			if valido then
				t_insert(lista, { nodo = node, caminho = caminho, conjunto = conjunto, pontos = #caminho })
			end
		end
	end
	return lista
end

-- O caminho só vale se o nodo onde ele encosta não for removido
local function caminhoContinuaLigado(candidato, removidos)
	local ultimo = candidato.caminho[#candidato.caminho]
	for _, vizinho in ipairs(ultimo.linked or { }) do
		if vizinho.alloc and not removidos[vizinho] then
			return true
		end
	end
	for _, leap in ipairs(candidato.nodo.intuitiveLeapLikesAffecting or { }) do
		if leap.alloc and not removidos[leap] then
			return true
		end
	end
	return false
end

-- O que cada nodo dá à build, sozinho: com e sem ele, pelo cálculo do PoB (entra = ganho, sai = o que se perde)
local function contribuicao(sem, com)
	local r = { }
	for k, a in pairs(com) do
		local d = sem[k]
		if type(a) == "number" and type(d) == "number" and math.abs(a - d) > math.max(math.abs(a) * 0.0005, 0.05) then
			t_insert(r, { k = k, a = d, d = a })
		end
	end
	return r
end

-- presentes: nodos que entraram e já estão alocados na árvore atual (o ganho é a build com ele menos sem ele)
-- removidos: o que sai na mesma troca; o ganho de quem entra é medido já sem eles, para os dois lados somarem a troca
local function listaDescritiva(conjunto, build, entra, presentes, removidos)
	local r = { }
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local semRemovidos = entra and removidos and next(removidos) and removidos or nil
	local base = estatisticas(calcFunc(semRemovidos and { removeNodes = semRemovidos } or { }))
	local clusters = mapaClusters(build)
	for node in pairs(conjunto) do
		local d = descreverNodo(node, build, clusters)
		if presentes then
			d.impacto = contribuicao(estatisticas(calcFunc({ removeNodes = { [node] = true } })), base)
		else
			-- Entra: o que ele acrescenta; sai: o que se perde sem ele (sai negativo, em vermelho)
			d.impacto = contribuicao(base, estatisticas(calcFunc(entra and { addNodes = { [node] = true }, removeNodes = semRemovidos }
				or { removeNodes = { [node] = true } })))
		end
		d.valeZero = #d.impacto == 0 or nil
		t_insert(r, d)
	end
	t_sort(r, function(a, b)
		local pa = a.tipo == "Notable" and 0 or a.tipo == "Keystone" and 0 or 1
		local pb = b.tipo == "Notable" and 0 or b.tipo == "Keystone" and 0 or 1
		if pa ~= pb then return pa < pb end
		return a.nome < b.nome
	end)
	return r
end

local function evento(tabela)
	if Motor_Evento then
		Motor_Evento(tabela)
	end
end

local function cancelado()
	return __host_cancelado and __host_cancelado()
end

-- Durante a busca, manda para a tela o que já mudou em relação à árvore original e o que está sendo medido agora
-- (no máximo a cada 250 ms)
local aoVivo, ultimoParcial, testandoAgora = nil, 0, nil

local function ligarAoVivo(spec)
	aoVivo = { }
	for id in pairs(spec.allocNodes) do
		aoVivo[id] = true
	end
	ultimoParcial, testandoAgora = 0, nil
end

-- Conjunto de nodos sendo medido (chaves são os nodos)
local function marcarTestando(conjunto)
	testandoAgora = conjunto
end

local function mostrarParcial(spec, forcar)
	local antes = aoVivo
	if not antes then
		return
	end
	local agora = GetTime()
	if not forcar and agora - ultimoParcial < 250 then
		return
	end
	ultimoParcial = agora
	local sai, entra = { }, { }
	for id in pairs(antes) do
		if not spec.allocNodes[id] then
			t_insert(sai, id)
		end
	end
	for id in pairs(spec.allocNodes) do
		if not antes[id] then
			t_insert(entra, id)
		end
	end
	local testando = { }
	for n in pairs(testandoAgora or { }) do
		if type(n) == "table" and n.id then
			t_insert(testando, n.id)
		end
	end
	evento({ tipo = "parcial", sai = sai, entra = entra, testando = testando })
end

local function chaveConjunto(prefixo, conjunto)
	local ids = { }
	for node in pairs(conjunto) do
		t_insert(ids, node.id)
	end
	t_sort(ids)
	return prefixo .. table.concat(ids, ",")
end

-- memoria reaproveita medições anteriores; as melhores trocas são sempre recalculadas antes de aplicar
local function melhorTroca(build, opcoes, travados, pontuar, verificar, pontosLivres, iteracao, memoria)
	local calcFunc, calcBase = build.calcsTab:GetMiscCalculator()
	local usarFull = opcoes.metrica and opcoes.metrica.fullDps or false
	local function calcular(override)
		return calcFunc(override, usarFull)
	end
	local baseSaida = calcular({ })
	local base = pontuar(baseSaida)
	-- As stats protegidas entram na estimativa para não gastar a conferência em trocas que quebram o limite
	local protegidas = opcoes.protegidas or { }
	local valoresBase = { }
	for i, p in ipairs(protegidas) do
		valoresBase[i] = numero(p.valor(baseSaida))
	end
	local function variacoes(o)
		local d = { }
		for i, p in ipairs(protegidas) do
			d[i] = numero(p.valor(o)) - valoresBase[i]
		end
		return d
	end

	local grupos = gruposRemoviveis(build, opcoes, travados)
	local maxDist = m_max(1, (opcoes.maxPontosRamo or 4) + pontosLivres)
	local adicoes = candidatosAdicao(build, opcoes, maxDist)
	local total = #grupos + #adicoes
	local feitos = 0
	local ultimoAviso = GetTime()

	local function progresso(fase)
		feitos = feitos + 1
		if GetTime() - ultimoAviso > 150 then
			ultimoAviso = GetTime()
			evento({ tipo = "progresso", iteracao = iteracao, fase = fase, feitos = feitos, total = total })
			mostrarParcial(build.spec)
			if cancelado() then
				error({ cancelado = true })
			end
		end
	end

	local medidos = 0
	for _, g in ipairs(grupos) do
		local chave = chaveConjunto("R", g.nodos)
		if memoria[chave] == nil then
			local saida = calcular({ removeNodes = g.nodos })
			memoria[chave] = { base - pontuar(saida), variacoes(saida) }
			medidos = medidos + 1
		end
		g.perda, g.d = memoria[chave][1], memoria[chave][2]
		g.outra = g.d[1] or 0
		marcarTestando(g.nodos)
		progresso("Medindo o que cada nodo alocado vale")
	end
	for _, a in ipairs(adicoes) do
		local chave = chaveConjunto("A", a.conjunto)
		if memoria[chave] == nil then
			local saida = calcular({ addNodes = a.conjunto })
			memoria[chave] = { pontuar(saida) - base, variacoes(saida) }
			medidos = medidos + 1
		end
		a.ganho, a.d = memoria[chave][1], memoria[chave][2]
		a.outra = a.d[1] or 0
		marcarTestando(a.conjunto)
		progresso("Medindo o que cada nodo livre daria")
	end

	local uteis = { }
	for _, a in ipairs(adicoes) do
		if a.ganho > 1e-6 then
			t_insert(uteis, a)
		end
	end
	-- Empates (muito comuns: tirar DPS não custa EHP) se resolvem pela outra métrica e depois pelo id, sempre igual
	t_sort(uteis, function(x, y)
		local vx, vy = x.ganho / x.pontos, y.ganho / y.pontos
		if vx ~= vy then return vx > vy end
		if x.outra ~= y.outra then return x.outra > y.outra end
		return x.nodo.id < y.nodo.id
	end)
	t_sort(grupos, function(x, y)
		local vx, vy = x.perda / x.pontos, y.perda / y.pontos
		if vx ~= vy then return vx < vy end
		if x.outra ~= y.outra then return x.outra > y.outra end
		return x.raiz.id < y.raiz.id
	end)
	local function quebraLimite(d1, d2)
		for i, p in ipairs(protegidas) do
			if valoresBase[i] + (d1 and d1[i] or 0) + (d2 and d2[i] or 0) < p.piso then
				return true
			end
		end
		return false
	end
	local tabu = opcoes.tabu or { }

	-- Estimativa: ganho do que entra menos a perda do que sai
	local estimativas = { }
	if opcoes.diagnostico then
		opcoes.diagnostico = { grupos = #grupos, adicoes = #adicoes, uteis = #uteis }
	end
	if pontosLivres > 0 then
		for _, a in ipairs(uteis) do
			if a.pontos <= pontosLivres then
				if not tabu["-|" .. a.nodo.id] then
					t_insert(estimativas, { add = a, est = a.ganho, quebra = quebraLimite(a.d), id = a.nodo.id })
				end
			end
		end
	end
	local limiteGrupos = m_min(#grupos, opcoes.maxGruposAvaliados or 40)
	local limiteAdicoes = m_min(#uteis, opcoes.maxAdicoesAvaliadas or 60)
	for i = 1, limiteGrupos do
		local g = grupos[i]
		for j = 1, limiteAdicoes do
			local a = uteis[j]
			if a.pontos <= g.pontos + pontosLivres and not tabu[g.raiz.id .. "|" .. a.nodo.id] and caminhoContinuaLigado(a, g.nodos) then
				local est = a.ganho - g.perda
				if est > 0 then
					t_insert(estimativas, { rem = g, add = a, est = est, quebra = quebraLimite(g.d, a.d), id = g.raiz.id * 100000 + a.nodo.id })
				end
			end
		end
	end
	-- Trocas previstas para quebrar o limite vão para o fim, mas continuam na fila
	t_sort(estimativas, function(x, y)
		if x.quebra ~= y.quebra then return not x.quebra end
		if x.est ~= y.est then return x.est > y.est end
		return x.id < y.id
	end)

	-- Os efeitos não somam de forma exata, então as melhores estimativas são recalculadas
	local melhor
	local conferir = m_min(#estimativas, opcoes.trocasConferidas or 25)
	for i = 1, conferir do
		local e = estimativas[i]
		local saida = calcular({ addNodes = e.add.conjunto, removeNodes = e.rem and e.rem.nodos or nil })
		local ganho = pontuar(saida) - base
		local motivo = verificar(saida)
		if opcoes.diagnostico then
			t_insert(opcoes.diagnostico, { rem = e.rem and e.rem.raiz.dn, add = e.add.nodo.dn, est = e.est, previstoQuebrar = e.quebra, ganho = ganho, motivo = motivo })
		end
		if not motivo and ganho > (opcoes.ganhoMinimo or 0.002) and (not melhor or ganho > melhor.ganho) then
			melhor = { rem = e.rem, add = e.add, ganho = ganho, saida = saida }
		end
		if cancelado() then
			error({ cancelado = true })
		end
	end
	return melhor, medidos < total
end

-- Diagnóstico: o que a busca enxerga agora, medido sem cache
function M.candidatos(build, args)
	local opcoes = { objetivo = args.objetivo or "ehp", maxPontosRamo = tonumber(args.maxPontosRamo) or 4, mexerKeystones = args.mexerKeystones == true }
	local pontuar = criarPontuacao(opcoes.objetivo, tonumber(args.pesoDefesa))
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base = pontuar(calcFunc({ }))
	local r = { grupos = { }, adicoes = { } }
	for _, g in ipairs(gruposRemoviveis(build, opcoes, { })) do
		t_insert(r.grupos, { raiz = g.raiz.id, nome = g.raiz.dn, pontos = g.pontos, perda = base - pontuar(calcFunc({ removeNodes = g.nodos })) })
	end
	for _, a in ipairs(candidatosAdicao(build, opcoes, opcoes.maxPontosRamo)) do
		local ids = { }
		for _, p in ipairs(a.caminho) do t_insert(ids, p.id) end
		t_insert(r.adicoes, { nodo = a.nodo.id, nome = a.nodo.dn, caminho = ids, pontos = a.pontos, ganho = pontuar(calcFunc({ addNodes = a.conjunto })) - base })
	end
	-- Medição exata de uma troca (raiz do ramo que sai, nodo que entra) com o motivo de recusa
	if args.remover and args.adicionar then
		local saidaBase = calcFunc({ })
		local op = { objetivo = opcoes.objetivo, perdaMaximaOutra = 5 }
		op.protegidas = criarProtegidas(saidaBase, op)
		local verificar = criarVerificacao(saidaBase, op)
		local rem, add
		for _, g in ipairs(gruposRemoviveis(build, opcoes, { })) do
			if g.raiz.id == args.remover then rem = g end
		end
		for _, a in ipairs(candidatosAdicao(build, opcoes, opcoes.maxPontosRamo + 4)) do
			if a.nodo.id == args.adicionar then add = a end
		end
		if rem and add then
			local saida = calcFunc({ addNodes = add.conjunto, removeNodes = rem.nodos })
			r.troca = { ganho = pontuar(saida) - base, motivo = verificar(saida), ligado = caminhoContinuaLigado(add, rem.nodos),
				estimativa = (pontuar(calcFunc({ addNodes = add.conjunto })) - base) - (base - pontuar(calcFunc({ removeNodes = rem.nodos }))) }
		else
			r.troca = { faltando = rem and "adicao" or "remocao" }
		end
	end
	return r
end

-- Linhas do painel de avisos do PoB, sem códigos de cor
local function avisosDoPob(build)
	local r = { }
	pcall(function()
		for _, linha in ipairs(build.controls.warnings.lines or { }) do
			r[semCores(linha)] = true
		end
	end)
	return r
end

local function avisoNovo(iniciais, atuais)
	for linha in pairs(atuais) do
		if not iniciais[linha] then
			return linha
		end
	end
end

local function aplicarNaArvore(build, troca, avancarQuadros)
	local spec = build.spec
	if troca.rem then
		spec:DeallocNode(troca.rem.raiz)
	end
	spec:AllocNode(troca.add.nodo, troca.add.caminho)
	if spec.AddUndoState then
		spec:AddUndoState()
	end
	build.buildFlag = true
	avancarQuadros()
end

-- Atos do Modules/Build.lua do PoB: nível mínimo de cada ato e pontos de missão até ele
local ATOS = { { 1, 0 }, { 12, 2 }, { 22, 4 }, { 32, 6 }, { 40, 7 }, { 44, 9 }, { 50, 12 }, { 54, 15 }, { 60, 18 }, { 64, 20 }, { 67, 23 } }

-- Nível que o modo Auto do PoB daria a esta quantidade de pontos (EstimatePlayerProgress)
local function nivelEstimado(pontos, extra)
	local ato, nivel = 0, 1
	repeat
		ato = ato + 1
		nivel = m_min(m_max(pontos + 1 - ATOS[ato][2] - (ato > 2 and extra or 0), ATOS[ato][1]), 100)
	until ato == #ATOS or nivel <= ATOS[ato + 1][1]
	return nivel
end
M.nivelEstimado = nivelEstimado

-- Pontos de passiva que um personagem deste nível tem
local function pontosDoNivel(nivel, extra)
	local p = 0
	while p < 99 + 23 + extra and nivelEstimado(p + 1, extra) <= nivel do
		p = p + 1
	end
	return p
end
M.pontosDoNivel = pontosDoNivel

local function lerOpcoes(args)
	local opcoes = {
		objetivo = args.objetivo or "dps",
		pesoDefesa = tonumber(args.pesoDefesa),
		manterResistencias = args.manterResistencias,
		manterAtributos = args.manterAtributos,
		perdaMaximaOutra = args.perdaMaximaOutra == nil and 5 or args.perdaMaximaOutra,
		mexerKeystones = args.mexerKeystones == true,
		maxPontosRamo = tonumber(args.maxPontosRamo) or 4,
		ganhoMinimo = tonumber(args.ganhoMinimo) or 0.002,
		maxGruposAvaliados = tonumber(args.maxGruposAvaliados),
		maxAdicoesAvaliadas = tonumber(args.maxAdicoesAvaliadas),
		trocasConferidas = tonumber(args.trocasConferidas),
		diagnostico = args.diagnostico and { } or nil,
	}
	opcoes.metrica = METRICAS[opcoes.objetivo]
	return opcoes
end

-- Nodos protegidos pelo usuário e, com protegerCondicoes, os que o PoB vê valendo zero:
-- efeito que depende de uma opção desligada (Fortify, Leech...) ou só efeitos que o PoB não calcula
local function lerTravados(build, args)
	local travados, travadosAuto = { }, { }
	for _, id in ipairs(args.travados or { }) do
		travados[tonumber(id)] = true
	end
	if not args.protegerCondicoes then
		return travados, travadosAuto
	end
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base
	for id, node in pairs(build.spec.allocNodes) do
		if not travados[id] and node.type ~= "ClassStart" and node.type ~= "AscendClassStart" then
			local proteger = false
			for _, c in ipairs(painel.condicoesDoNodo(node, build) or { }) do
				if not c.ativa then
					proteger = true
					break
				end
			end
			if not proteger and painel.naoCalculadas(node) then
				base = base or estatisticas(calcFunc({ }))
				proteger = #contribuicao(estatisticas(calcFunc({ removeNodes = { [node] = true } })), base) == 0
			end
			if proteger then
				travados[id] = true
				t_insert(travadosAuto, id)
			end
		end
	end
	return travados, travadosAuto
end

-- Tudo que as duas buscas usam: regras, pontuação e o estado inicial da build
local function prepararContexto(build, args)
	local ctx = { opcoes = lerOpcoes(args) }
	ctx.travados, ctx.travadosAuto = lerTravados(build, args)
	ctx.pontuar = criarPontuacao(ctx.opcoes.objetivo, ctx.opcoes.pesoDefesa)
	local _, saidaInicial = build.calcsTab:GetMiscCalculator()
	ctx.statsAntes = estatisticas(build.calcsTab.mainOutput)
	ctx.alocadosAntes = M.idsAlocados(build.spec)
	-- Limites sempre em relação à build original, mesmo otimizando de novo
	ctx.referencia = type(args.saidaReferencia) == "table" and args.saidaReferencia or build.__saidaOriginal or saidaInicial
	ctx.opcoes.protegidas = criarProtegidas(ctx.referencia, ctx.opcoes)
	ctx.opcoes.tabu = { }
	ctx.verificar = criarVerificacao(ctx.referencia, ctx.opcoes)
	ctx.avisosIniciais = avisosDoPob(build)
	ctx.pontuacaoInicial = ctx.pontuar(saidaInicial)
	ctx.inicio = GetTime()
	return ctx
end

-- Aplica a melhor troca, repete até maxTrocas ou nada melhorar; as trocas entram em trocas e em build.__passos
-- Sem a lista trocas, só aplica (fases internas da reinicialização)
local function buscarTrocas(build, ctx, trocas, pontosLivres, maxTrocas, avancarQuadros)
	local opcoes, travados, pontuar, verificar = ctx.opcoes, ctx.travados, ctx.pontuar, ctx.verificar
	local memoria = { }
	local recusadas, feitas = 0, 0
	for iteracao = 1, maxTrocas + 15 do
		if feitas >= maxTrocas then
			break
		end
		local ok, troca, usouMemoria = pcall(melhorTroca, build, opcoes, travados, pontuar, verificar, pontosLivres, iteracao, memoria)
		if ok and not troca and usouMemoria then
			-- Nada encontrado com valores antigos: mede tudo de novo antes de desistir.
			memoria = { }
			ok, troca = pcall(melhorTroca, build, opcoes, travados, pontuar, verificar, pontosLivres, iteracao, memoria)
		end
		if not ok then
			if type(troca) == "table" and troca.cancelado then
				return true, pontosLivres
			end
			error(troca, 0)
		end
		if not troca then
			break
		end
		local antes = estatisticas(build.calcsTab.mainOutput)
		local estadoAntes = build.spec:CreateUndoState()
		local registro = {
			remover = trocas and troca.rem and listaDescritiva(troca.rem.nodos, build, false) or { },
			adicionar = trocas and listaDescritiva(troca.add.conjunto, build, true, false, troca.rem and troca.rem.nodos) or { },
			pontosRemovidos = troca.rem and troca.rem.pontos or 0,
			pontosAdicionados = troca.add.pontos,
		}
		aplicarNaArvore(build, troca, avancarQuadros)
		-- Rede de segurança: aviso novo no painel do PoB (ex.: skill sem mana) desfaz a troca
		local novo = avisoNovo(ctx.avisosIniciais, avisosDoPob(build))
		if novo then
			build.spec:RestoreUndoState(estadoAntes)
			build.buildFlag = true
			avancarQuadros()
			opcoes.tabu[(troca.rem and troca.rem.raiz.id or "-") .. "|" .. troca.add.nodo.id] = true
			recusadas = recusadas + 1
			if trocas then
				evento({ tipo = "recusada", iteracao = iteracao, motivo = novo })
			end
			if recusadas > 15 then
				break
			end
			goto proxima
		end
		pontosLivres = pontosLivres + registro.pontosRemovidos - registro.pontosAdicionados
		feitas = feitas + 1
		if not trocas then
			goto proxima
		end
		registro.antes = antes
		registro.depois = estatisticas(build.calcsTab.mainOutput)
		registro.painel = painel.stats(build)
		t_insert(trocas, registro)
		t_insert(build.__passos, build.spec:CreateUndoState())
		registro.numero = #trocas
		evento({ tipo = "troca", iteracao = #trocas, troca = registro })
		::proxima::
	end
	return false, pontosLivres
end

local function resultadoDaBusca(build, ctx, trocas, foiCancelado, pontosLivres)
	return {
		objetivo = ctx.opcoes.objetivo,
		cancelado = foiCancelado,
		tempoMs = GetTime() - ctx.inicio,
		antes = ctx.statsAntes,
		depois = estatisticas(build.calcsTab.mainOutput),
		ganhoPontuacao = ctx.pontuar(build.calcsTab.mainOutput) - ctx.pontuacaoInicial,
		trocas = trocas,
		alocadosAntes = ctx.alocadosAntes,
		alocadosDepois = M.idsAlocados(build.spec),
		travadosAuto = ctx.travadosAuto,
		painelDepois = painel.stats(build),
		pontosLivresSobrando = pontosLivres,
		diagnostico = ctx.opcoes.diagnostico,
	}
end

local function otimizarComNivelFixo(build, args, avancarQuadros)
	local ctx = prepararContexto(build, args)
	ligarAoVivo(build.spec)
	local pontosLivres = 0
	if args.usarPontosLivres then
		local extra = build.calcsTab.mainOutput.ExtraPoints or 0
		pontosLivres = m_max(0, pontosDoNivel(build.characterLevel, extra) - build.spec:CountAllocNodes())
	end
	local trocas = { }
	-- Estado da árvore antes de cada troca e depois da última: o guia do app desenha cada passo
	build.__passos = { build.spec:CreateUndoState() }
	local foiCancelado
	foiCancelado, pontosLivres = buscarTrocas(build, ctx, trocas, pontosLivres, tonumber(args.maxTrocas) or 20, avancarQuadros)
	return resultadoDaBusca(build, ctx, trocas, foiCancelado, pontosLivres)
end

-- Pontuação da montagem do zero: as regras viram desconto, para a árvore ir atrás do que falta
-- (resistência, atributo, mana, stats protegidas) antes de gastar pontos só no objetivo
local function criarPontuacaoComRegras(pontuar, ref, opcoes)
	local protegidas = opcoes.protegidas or { }
	local atributosOk = { }
	for _, a in ipairs(ATRIBUTOS) do
		atributosOk[a] = numero(ref[a]) >= numero(ref["Req" .. a])
	end
	local manaOk = numero(ref.ManaUnreserved) >= numero(ref.ManaCost)
	local vidaOk = numero(ref.LifeUnreserved) > 0
	return function(o)
		local s = pontuar(o)
		if opcoes.manterResistencias ~= false then
			for _, e in ipairs(RESISTENCIAS) do
				local falta = numero(o["Missing" .. e .. "Resist"]) - numero(ref["Missing" .. e .. "Resist"])
				if falta > 0 then s = s - 0.02 * falta end
			end
		end
		if opcoes.manterAtributos ~= false then
			for _, a in ipairs(ATRIBUTOS) do
				local falta = numero(o["Req" .. a]) - numero(o[a])
				if atributosOk[a] and falta > 0 then s = s - 0.01 * falta end
			end
		end
		for _, p in ipairs(protegidas) do
			local v = numero(p.valor(o))
			if v < p.piso then s = s - 6 * (m_log(m_max(p.piso, 1)) - m_log(m_max(v, 1))) end
		end
		local livre, custo = numero(o.ManaUnreserved), numero(o.ManaCost)
		if manaOk and livre < custo then s = s - 0.01 * (custo - livre) end
		if vidaOk and numero(o.LifeUnreserved) <= 0 then s = s - 5 end
		return s
	end
end

-- Maestria com o efeito que a build original escolheu, sem alocar: o PoB soma todos os efeitos numa maestria livre
local function maestriaComEfeito(spec, node, efeitoId)
	local efeito = efeitoId and spec.tree.masteryEffects[efeitoId]
	if not efeito then
		return nil
	end
	local copia = setmetatable({ sd = copyTable(efeito.sd), allMasteryOptions = false }, { __index = node })
	spec.tree:ProcessStats(copia)
	return copia
end

local function alocarComMaestria(spec, node, selecoes)
	if node.type == "Mastery" then
		spec.masterySelections[node.id] = selecoes[node.id]
	end
	spec:AllocNode(node)
end

local function caminhoForaDaAscendencia(caminho)
	for _, p in ipairs(caminho) do
		if p.ascendancyName then
			return false
		end
	end
	return true
end

-- Liga os nodos que ficam (joias, protegidos, keystones) pelo caminho mais curto, sempre o mais perto primeiro
local function ligarFixos(spec, fixos, selecoes)
	local pendentes = { }
	for _, id in ipairs(fixos) do
		pendentes[id] = true
	end
	while next(pendentes) do
		local melhor
		for id in pairs(pendentes) do
			local n = spec.nodes[id]
			if n and n.alloc then
				pendentes[id] = nil
			elseif n and n.path and caminhoForaDaAscendencia(n.path) and (not melhor or n.pathDist < melhor.pathDist or (n.pathDist == melhor.pathDist and id < melhor.id)) then
				melhor = n
			end
		end
		if not melhor then
			break
		end
		alocarComMaestria(spec, melhor, selecoes)
		pendentes[melhor.id] = nil
	end
	local faltando = { }
	for id in pairs(pendentes) do
		t_insert(faltando, id)
	end
	return faltando
end

-- Gasta os pontos um caminho por vez: entra o que dá mais pontuação por ponto, medido pelo PoB.
-- Valores antigos servem de estimativa e o melhor é medido de novo antes de entrar; de tempos em tempos as
-- melhores estimativas são medidas de novo, porque o valor de um nodo muda com a árvore (crítico, multiplicadores)
local function crescerArvore(build, ctx, orcamento, selecoes, pontuarR, avancarQuadros, fase, alcance)
	local spec = build.spec
	local opcoes = ctx.opcoes
	local usarFull = opcoes.metrica and opcoes.metrica.fullDps or false
	ctx.memoriaCrescer = ctx.memoriaCrescer or { }
	local memoria = ctx.memoriaCrescer
	ctx.geracao = (ctx.geracao or 0) + 1
	local passo = 0
	local ultimoAviso = 0
	local intervalo = m_max(6, math.floor(orcamento * 0.08))
	local refazerEm = spec:CountAllocNodes() + intervalo
	while true do
		local usados = spec:CountAllocNodes()
		local restante = orcamento - usados
		if restante <= 0 then
			break
		end
		local refazer = usados >= refazerEm
		if refazer then
			ctx.geracao = ctx.geracao + 1
			refazerEm = usados + intervalo
		end
		passo = passo + 1
		local calcFunc = build.calcsTab:GetMiscCalculator()
		local base = pontuarR(calcFunc({ }, usarFull))
		local cands = candidatosAdicao(build, opcoes, m_min(restante, alcance or 10))
		for id, efeito in pairs(selecoes) do
			local n = spec.nodes[id]
			if n and not n.alloc and n.path and n.pathDist <= restante and caminhoForaDaAscendencia(n.path) then
				local copia = maestriaComEfeito(spec, n, efeito)
				if copia then
					local conjunto = { }
					for _, p in ipairs(n.path) do
						conjunto[p == n and copia or p] = true
					end
					t_insert(cands, { nodo = n, conjunto = conjunto, pontos = #n.path })
				end
			end
		end
		local medidas, total = 0, #cands
		local function avaliar(c)
			marcarTestando(c.conjunto)
			c.est = pontuarR(calcFunc({ addNodes = c.conjunto }, usarFull)) - base
			c.fresco = true
			memoria[c.chave] = { c.est, ctx.geracao, passo }
			medidas = medidas + 1
			ctx.medidas = (ctx.medidas or 0) + 1
			if GetTime() - ultimoAviso > 150 then
				ultimoAviso = GetTime()
				evento({ tipo = "progresso", iteracao = usados, fase = fase .. " (" .. usados .. " de " .. orcamento .. " pontos)", feitos = m_min(medidas, total), total = total })
				mostrarParcial(spec)
				if cancelado() then
					error({ cancelado = true })
				end
			end
		end
		if ctx.proibidos then
			local livres = { }
			for _, c in ipairs(cands) do
				local ok = true
				for n in pairs(c.conjunto) do
					if ctx.proibidos[n.id] then ok = false break end
				end
				if ok then t_insert(livres, c) end
			end
			cands = livres
		end
		local velhos = { }
		for _, c in ipairs(cands) do
			c.chave = chaveConjunto("A", c.conjunto)
			local m = memoria[c.chave]
			if not m then
				avaliar(c)
			else
				c.est = m[1]
				c.fresco = m[2] == ctx.geracao and m[3] == passo
				if m[2] ~= ctx.geracao then
					t_insert(velhos, c)
				end
			end
		end
		-- Medição nova só para as estimativas velhas que ainda podem ganhar
		if refazer or passo == 1 then
			t_sort(velhos, function(x, y) return x.est / x.pontos > y.est / y.pontos end)
			for i = 1, m_min(#velhos, 60) do
				avaliar(velhos[i])
			end
		end
		local escolhido
		for _ = 1, 80 do
			local melhor, mv
			for _, c in ipairs(cands) do
				local v = c.est / c.pontos
				if not melhor or v > mv or (v == mv and c.nodo.id < melhor.nodo.id) then
					melhor, mv = c, v
				end
			end
			if not melhor or mv <= 1e-6 then
				break
			end
			if melhor.fresco then
				escolhido = melhor
				break
			end
			avaliar(melhor)
		end
		-- Muitas estimativas velhas seguidas: fica o melhor já medido neste passo
		if not escolhido then
			local mv = 1e-6
			for _, c in ipairs(cands) do
				if c.fresco and c.est / c.pontos > mv then
					escolhido, mv = c, c.est / c.pontos
				end
			end
		end
		if not escolhido then
			break
		end
		alocarComMaestria(spec, escolhido.nodo, selecoes)
		build.buildFlag = true
		mostrarParcial(spec)
		avancarQuadros()
	end
end

-- Trocas sem registro, com as regras como desconto na pontuação: podem consertar uma regra quebrada
local function trocasInternas(build, opcoesR, travados, pontuarR, pontosLivres, maxTrocas, avancarQuadros)
	local memoria = { }
	local function livre() end
	for i = 1, maxTrocas do
		local ok, troca, usouMemoria = pcall(melhorTroca, build, opcoesR, travados, pontuarR, livre, pontosLivres, i, memoria)
		if ok and not troca and usouMemoria then
			memoria = { }
			ok, troca = pcall(melhorTroca, build, opcoesR, travados, pontuarR, livre, pontosLivres, i, memoria)
		end
		if not ok then
			error(troca, 0)
		end
		if not troca then
			break
		end
		aplicarNaArvore(build, troca, avancarQuadros)
		pontosLivres = pontosLivres + (troca.rem and troca.rem.pontos or 0) - troca.add.pontos
	end
end

-- Tira os ramos que menos valem por ponto até liberar a quantidade pedida
local function podar(build, opcoesR, travados, pontuarR, pontos, avancarQuadros)
	local spec = build.spec
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base = pontuarR(calcFunc({ }))
	local grupos = gruposRemoviveis(build, opcoesR, travados)
	for _, g in ipairs(grupos) do
		g.perda = (base - pontuarR(calcFunc({ removeNodes = g.nodos }))) / g.pontos
		if cancelado() then
			error({ cancelado = true })
		end
	end
	t_sort(grupos, function(x, y)
		if x.perda ~= y.perda then return x.perda < y.perda end
		return x.raiz.id < y.raiz.id
	end)
	local tirados = 0
	for _, g in ipairs(grupos) do
		if tirados >= pontos then
			break
		end
		local inteiro = true
		for n in pairs(g.nodos) do
			if not n.alloc then inteiro = false end
		end
		if inteiro then
			local antes = spec:CountAllocNodes()
			spec:DeallocNode(g.raiz)
			tirados = tirados + antes - spec:CountAllocNodes()
		end
	end
	build.buildFlag = true
	avancarQuadros()
end

-- Trocas de sempre sem registro; parar no meio vale para a reinicialização inteira
local function trocasSilenciosas(build, ctx, pontosLivres, maxTrocas, avancarQuadros)
	if buscarTrocas(build, ctx, nil, pontosLivres, maxTrocas, avancarQuadros) then
		error({ cancelado = true })
	end
end

-- Árvore aceita como ponto de partida: respeita as regras e não traz aviso novo do PoB
local function arvoreValida(build, ctx)
	local saida = build.calcsTab.mainOutput
	return not ctx.verificar(saida) and not avisoNovo(ctx.avisosIniciais, avisosDoPob(build))
end

-- Ramos grandes (uma região da árvore) do que menos vale por ponto ao que mais vale
local function regioes(build, opcoesR, travados, pontuarR, orcamento)
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base = pontuarR(calcFunc({ }))
	local op = setmetatable({ maxPontosRamo = m_max(6, math.floor(orcamento * 0.35)) }, { __index = opcoesR })
	local lista = { }
	for _, g in ipairs(gruposRemoviveis(build, op, travados)) do
		if g.pontos >= 5 then
			g.perda = (base - pontuarR(calcFunc({ removeNodes = g.nodos }))) / g.pontos
			t_insert(lista, g)
		end
		if cancelado() then
			error({ cancelado = true })
		end
	end
	t_sort(lista, function(x, y)
		if x.perda ~= y.perda then return x.perda < y.perda end
		return x.raiz.id < y.raiz.id
	end)
	return lista
end

-- Rodadas que derrubam trechos da árvore e remontam a rota; cada rodada só fica se a árvore continuar válida
-- e a pontuação melhorar. Rodadas ímpares tiram uma região inteira e proíbem a entrada dela, para a
-- montagem achar outro caminho até lá (ou gastar os pontos em outro lugar); as pares tiram os ramos que menos valem por ponto
local function arruinarERefazer(build, ctx, orcamento, selecoes, travadosR, opcoesR, pontuarR, avancarQuadros, limiteMs)
	local spec = build.spec
	local function atual()
		return ctx.pontuar(build.calcsTab.mainOutput)
	end
	local melhor = atual()
	local fracoes = { 0.15, 0.3, 0.2, 0.4 }
	local tentadas = { }
	local maxRodadas = 6
	ctx.diag.rodadas, ctx.diag.aceitas = 0, 0
	for rodada = 1, maxRodadas do
		if GetTime() - ctx.inicio > limiteMs then
			break
		end
		local fase = "Refazendo rotas (rodada " .. rodada .. " de " .. maxRodadas .. ")"
		evento({ tipo = "progresso", iteracao = rodada, fase = fase, feitos = rodada - 1, total = maxRodadas })
		mostrarParcial(build.spec, true)
		local estado = spec:CreateUndoState()
		ctx.proibidos = nil
		if rodada % 2 == 1 then
			-- Ramos que se sobrepõem a um já tentado são a mesma região vista de outra raiz
			local regiao
			for _, g in ipairs(regioes(build, opcoesR, travadosR, pontuarR, orcamento)) do
				local repetida = false
				for n in pairs(g.nodos) do
					if tentadas[n.id] then repetida = true break end
				end
				if not repetida then
					regiao = g
					break
				end
			end
			if not regiao then
				goto proxima
			end
			for n in pairs(regiao.nodos) do
				tentadas[n.id] = true
			end
			ctx.proibidos = { [regiao.raiz.id] = true }
			spec:DeallocNode(regiao.raiz)
			build.buildFlag = true
			avancarQuadros()
		else
			podar(build, opcoesR, travadosR, pontuarR, m_max(4, math.floor(orcamento * fracoes[(rodada / 2 - 1) % #fracoes + 1])), avancarQuadros)
		end
		crescerArvore(build, ctx, orcamento, selecoes, pontuarR, avancarQuadros, fase, 8)
		ctx.proibidos = nil
		trocasInternas(build, opcoesR, travadosR, pontuarR, m_max(0, orcamento - spec:CountAllocNodes()), 6, avancarQuadros)
		if arvoreValida(build, ctx) then
			trocasSilenciosas(build, ctx, m_max(0, orcamento - spec:CountAllocNodes()), 10, avancarQuadros)
		end
		ctx.diag.rodadas = ctx.diag.rodadas + 1
		if atual() > melhor + 1e-4 and arvoreValida(build, ctx) then
			melhor = atual()
			ctx.diag.aceitas = ctx.diag.aceitas + 1
		else
			spec:RestoreUndoState(estado)
			build.buildFlag = true
			avancarQuadros()
		end
		::proxima::
	end
	ctx.proibidos = nil
end

-- Nodos que custam ponto da árvore principal (sem início de classe e ascendência)
local function contaPonto(node)
	return node.type ~= "ClassStart" and node.type ~= "AscendClassStart" and not node.ascendancyName
end

-- A árvore refeita como uma troca só: o que sai (medido na original) e o que entra (medido na nova)
local function registroDoReinicio(build, antes)
	local spec, original = build.spec, build.__specOriginal
	local sai, entra = { }, { }
	local pr, pa = 0, 0
	for id, node in pairs(original.allocNodes) do
		if contaPonto(node) and not spec.allocNodes[id] then
			sai[node] = true
			pr = pr + 1
		end
	end
	for id, node in pairs(spec.allocNodes) do
		if contaPonto(node) and not original.allocNodes[id] then
			entra[node] = true
			pa = pa + 1
		end
	end
	if pr == 0 and pa == 0 then
		return nil
	end
	build.spec = original
	local ok, remover = pcall(listaDescritiva, sai, build, false)
	build.spec = spec
	if not ok then
		error(remover, 0)
	end
	return {
		reinicio = true,
		remover = remover,
		adicionar = listaDescritiva(entra, build, true, true),
		pontosRemovidos = pr,
		pontosAdicionados = pa,
		antes = antes,
		depois = estatisticas(build.calcsTab.mainOutput),
		painel = painel.stats(build),
	}
end

-- Reinicialização otimizada:
-- 1. a árvore volta à classe e à ascendência; ficam soquetes com joia, nodos protegidos e keystones (se não
--    puderem mudar), ligados pelo caminho mais curto, e os pontos da build são gastos de novo, do zero;
-- 2. a melhor entre essa árvore e a atual passa por rodadas que derrubam trechos e remontam a rota;
-- 3. as trocas de sempre refinam o resultado, com as regras conferidas como no modo normal
local function reiniciarComNivelFixo(build, args, avancarQuadros)
	local ctx = prepararContexto(build, args)
	local opcoes = ctx.opcoes
	local spec = build.spec
	local estadoOriginal = spec:CreateUndoState()
	ligarAoVivo(spec)
	local usados = spec:CountAllocNodes()
	local orcamento = usados
	if args.usarPontosLivres then
		orcamento = m_max(usados, pontosDoNivel(build.characterLevel, build.calcsTab.mainOutput.ExtraPoints or 0))
	end
	build.__passos = { estadoOriginal }

	local base, fixos, selecoes = { }, { }, { }
	for id, efeito in pairs(spec.masterySelections) do
		selecoes[id] = efeito
	end
	for id, node in pairs(spec.allocNodes) do
		local joia = spec.jewels[id]
		if not contaPonto(node) then
			t_insert(base, id)
		elseif ctx.travados[id] or (node.type == "Socket" and joia and joia ~= 0) or (node.type == "Keystone" and not opcoes.mexerKeystones) then
			t_insert(fixos, id)
		end
	end
	t_sort(fixos)

	local function voltar(estado)
		spec:RestoreUndoState(estado)
		spec:BuildClusterJewelGraphs()
		build.buildFlag = true
		avancarQuadros()
	end
	local function semMudanca(motivo, foiCancelado)
		local r = resultadoDaBusca(build, ctx, { }, foiCancelado or false, 0)
		r.reinicio = true
		r.motivoReinicio = motivo
		r.diagReinicio = ctx.diag
		return r
	end

	-- Fixos também ficam nas fases de refino; regras só como desconto, a conferência de verdade é no fim
	local pontuarR = criarPontuacaoComRegras(ctx.pontuar, ctx.referencia, opcoes)
	local travadosR = { }
	for id in pairs(ctx.travados) do travadosR[id] = true end
	for _, id in ipairs(fixos) do travadosR[id] = true end
	local opcoesR = setmetatable({ protegidas = { }, tabu = { }, maxPontosRamo = m_max(opcoes.maxPontosRamo, 6), diagnostico = false }, { __index = opcoes })
	local limiteMs = (tonumber(args.limiteSegundos) or 180) * 1000
	local pontosLivresDaAtual = orcamento - usados
	ctx.diag = { }

	local ok, erro = pcall(function()
		local relogio = GetTime()
		spec:RestoreUndoState({
			classId = estadoOriginal.classId,
			ascendClassId = estadoOriginal.ascendClassId,
			secondaryAscendClassId = estadoOriginal.secondaryAscendClassId,
			hashList = base,
			hashOverrides = copyTable(estadoOriginal.hashOverrides, true),
			masteryEffects = { },
			treeVersion = estadoOriginal.treeVersion,
		})
		spec:BuildClusterJewelGraphs()
		local faltando = ligarFixos(spec, fixos, selecoes)
		build.buildFlag = true
		avancarQuadros()
		if #faltando > 0 then
			error({ motivo = "não foi possível ligar " .. #faltando .. " nodo(s) protegido(s) à árvore" })
		end
		if spec:CountAllocNodes() > orcamento then
			error({ motivo = "as joias e os nodos protegidos já usam mais pontos do que a build tem" })
		end
		crescerArvore(build, ctx, orcamento, selecoes, pontuarR, avancarQuadros, "Montando a árvore do zero", 10)
		trocasInternas(build, opcoesR, travadosR, pontuarR, m_max(0, orcamento - spec:CountAllocNodes()), 30, avancarQuadros)
		ctx.diag.zeroValida = arvoreValida(build, ctx)
		if ctx.diag.zeroValida then
			trocasSilenciosas(build, ctx, m_max(0, orcamento - spec:CountAllocNodes()), 20, avancarQuadros)
		end
		ctx.diag.zeroMs = GetTime() - relogio
		ctx.diag.zero = ctx.pontuar(build.calcsTab.mainOutput) - ctx.pontuacaoInicial
		local estadoZero = spec:CreateUndoState()
		-- A árvore atual com as trocas de sempre é a outra candidata; a melhor das duas segue para as rodadas
		relogio = GetTime()
		voltar(estadoOriginal)
		opcoes.tabu = { }
		trocasSilenciosas(build, ctx, pontosLivresDaAtual, 20, avancarQuadros)
		ctx.diag.atualMs = GetTime() - relogio
		ctx.diag.atual = ctx.pontuar(build.calcsTab.mainOutput) - ctx.pontuacaoInicial
		if ctx.diag.zeroValida and ctx.diag.zero > ctx.diag.atual then
			voltar(estadoZero)
			ctx.origem = "zero"
		else
			ctx.origem = "atual"
		end
		relogio = GetTime()
		arruinarERefazer(build, ctx, orcamento, selecoes, travadosR, opcoesR, pontuarR, avancarQuadros, limiteMs)
		ctx.diag.refazerMs = GetTime() - relogio
		ctx.diag.refeita = ctx.pontuar(build.calcsTab.mainOutput) - ctx.pontuacaoInicial
		ctx.diag.medidas = ctx.medidas
	end)
	if not ok then
		voltar(estadoOriginal)
		if type(erro) == "table" and erro.cancelado then
			return semMudanca(nil, true)
		end
		if type(erro) == "table" and erro.motivo then
			return semMudanca(erro.motivo)
		end
		error(erro, 0)
	end

	-- A árvore nova inteira vira um passo só do guia: no jogo é um respec
	local trocas = { }
	local registro = registroDoReinicio(build, ctx.statsAntes)
	if registro then
		registro.origem = ctx.origem
		t_insert(trocas, registro)
		t_insert(build.__passos, spec:CreateUndoState())
		registro.numero = 1
		evento({ tipo = "troca", iteracao = 1, troca = registro })
	end
	local pontosLivres = m_max(0, orcamento - spec:CountAllocNodes())
	local foiCancelado = false

	-- Rede de segurança: a árvore nova só fica se respeita as regras e é melhor que a original
	local saida = build.calcsTab.mainOutput
	local motivo = ctx.verificar(saida) or avisoNovo(ctx.avisosIniciais, avisosDoPob(build))
	if not motivo and #trocas > 0 and ctx.pontuar(saida) - ctx.pontuacaoInicial <= opcoes.ganhoMinimo then
		motivo = "a árvore montada do zero não ficou melhor que a atual"
	end
	ctx.diag.final = ctx.pontuar(saida) - ctx.pontuacaoInicial
	if motivo then
		voltar(estadoOriginal)
		build.__passos = { estadoOriginal }
		evento({ tipo = "reinicio_desfeito", motivo = motivo })
		return semMudanca(motivo, foiCancelado)
	end
	local r = resultadoDaBusca(build, ctx, trocas, foiCancelado, pontosLivres)
	r.reinicio = true
	r.origem = ctx.origem
	r.rodadasAceitas = ctx.diag.aceitas or 0
	r.diagReinicio = ctx.diag
	return r
end

-- Números de primeiro nível (e DPS dos lacaios), fora do alcance dos próximos cálculos
local function copiarSaida(o)
	local r = { }
	for k, v in pairs(o) do
		if type(v) == "number" then
			r[k] = v
		end
	end
	if type(o.Minion) == "table" then
		r.Minion = { CombinedDPS = o.Minion.CombinedDPS }
	end
	return r
end

-- A árvore fica alterada no fim; para voltar, o app recarrega o XML original
-- O nível é do personagem: sem isso o modo Auto do PoB baixa o nível quando a árvore gasta menos pontos
local function comNivelFixo(build, args, avancarQuadros, busca)
	-- Só a reinicialização liga o ao vivo; começa desligado mesmo se a anterior terminou com erro
	aoVivo = nil
	-- Cópia da árvore antes das trocas, do mesmo jeito que a aba Compare do PoB copia uma árvore
	if not build.__specOriginal then
		local copia = new("PassiveSpec"):PassiveSpec(build, build.spec.treeVersion)
		copia:RestoreUndoState(build.spec:CreateUndoState())
		copia.jewels = copyTable(build.spec.jewels)
		copia:BuildClusterJewelGraphs()
		build.__specOriginal = copia
		local _, saida = build.calcsTab:GetMiscCalculator()
		build.__saidaOriginal = copiarSaida(saida)
	end
	local nivel, auto = build.characterLevel, build.characterLevelAutoMode
	build.characterLevelAutoMode = false
	local ok, resultado = pcall(busca, build, args, avancarQuadros)
	build.characterLevel = nivel
	if auto then
		local usados = build.spec:CountAllocNodes()
		local extra = build.calcsTab.mainOutput.ExtraPoints or 0
		-- Só volta ao Auto se o PoB chegar ao mesmo nível; senão a build salva fica em Manual no nível real
		build.characterLevelAutoMode = nivelEstimado(usados, extra) == nivel
	end
	if not ok then
		error(resultado, 0)
	end
	resultado.nivel = nivel
	resultado.nivelFixoManual = auto and not build.characterLevelAutoMode
	return resultado
end

-- Melhor anoint para o objetivo: mede cada notable no amuleto (como a ordenação por stat do Anoint do PoB)
function M.sugerirAnoints(build, args, equip)
	local item = equip.amuletoAnointavel(build)
	if not item then
		error("Não há amuleto que aceite anoint equipado", 0)
	end
	local pontuar = criarPontuacao(args.objetivo or "dps", tonumber(args.pesoDefesa))
	local calcMisc = build.calcsTab:GetMiscCalculator()
	-- Full DPS só é calculado quando o objetivo pede
	local full = METRICAS[args.objetivo or "dps"] and METRICAS[args.objetivo or "dps"].fullDps or nil
	local function calcFunc(o)
		return calcMisc(o, full)
	end
	local saidaAtual = calcFunc({ repSlotName = "Amulet", repItem = item })
	local base, statsBase = pontuar(saidaAtual), estatisticas(saidaAtual)
	local lista = equip.notablesAnointaveis(build)
	local atual = equip.anointAtual(item)
	local metrica = METRICAS[args.objetivo or "dps"]
	local peso = m_min(m_max(tonumber(args.pesoDefesa) or 0.5, 0), 1)
	local valorBase = metrica and metrica.valor(saidaAtual) or 0
	local function pctMetrica(saida)
		return valorBase ~= 0 and (metrica.valor(saida) - valorBase) / m_abs(valorBase) * 100 or 0
	end
	local r = { }
	local ultimo = 0
	for i, node in ipairs(lista) do
		if cancelado() then
			error({ cancelado = true })
		end
		local saida = calcFunc({ repSlotName = "Amulet", repItem = equip.copiaAnointada(item, node) })
		local st = estatisticas(saida)
		local function pct(k)
			return statsBase[k] ~= 0 and (st[k] - statsBase[k]) / math.abs(statsBase[k]) * 100 or 0
		end
		t_insert(r, {
			id = node.id,
			nome = node.dn,
			oleos = node.recipe,
			pontos = pontuar(saida) - base,
			-- Ganho mostrado = % da métrica do objetivo (no equilibrado, a média ponderada de DPS e EHP)
			ganho = metrica and pctMetrica(saida) or (pct("dps") * (1 - peso) + pct("ehp") * peso),
			dps = pct("dps"),
			ehp = pct("ehp"),
			vida = pct("vida"),
		})
		local agora = GetTime()
		if agora - ultimo > 120 then
			ultimo = agora
			evento({ tipo = "progresso_anoint", feitos = i, total = #lista })
		end
	end
	t_sort(r, function(a, b)
		if a.pontos ~= b.pontos then return a.pontos > b.pontos end
		return a.nome < b.nome
	end)
	local top = { }
	for i = 1, m_min(#r, tonumber(args.quantos) or 25) do
		top[i] = r[i]
	end
	return { sugestoes = top, atual = atual, testados = #lista, amuleto = item.title ~= "" and item.title or item.name }
end

-- Sugestão de gemas: cada suporte possível no lugar de uma gema do grupo (ou numa posição nova), no nível e qualidade
-- escolhidos, calculado como o "sort by DPS" do seletor de gemas do PoB (troca na lista, calcula, devolve a original)
function M.sugerirGemas(build, args, equip)
	local grupo = equip.grupoDoIndice(build, args.grupo)
	if grupo.source then
		error("Gemas que vêm de um item não podem ser mudadas aqui", 0)
	end
	local objetivo = args.objetivo or "dps"
	local pontuar = criarPontuacao(objetivo, tonumber(args.pesoDefesa))
	local calcMisc = build.calcsTab:GetMiscCalculator()
	local full = METRICAS[objetivo] and METRICAS[objetivo].fullDps or nil
	local saidaBase = calcMisc({ }, full)
	local base, statsBase = pontuar(saidaBase), estatisticas(saidaBase)
	local metrica = METRICAS[objetivo]
	local peso = m_min(m_max(tonumber(args.pesoDefesa) or 0.5, 0), 1)
	local valorBase = metrica and metrica.valor(saidaBase) or 0
	local lista = grupo.gemList

	local function comGema(pos, gd, nivel, qual)
		local g = lista[pos]
		local salvo = g and { g.gemData, g.level, g.quality, g.enabled, g.displayEffect }
		if not g then
			g = { count = 1, enabled = true, enableGlobal1 = true, enableGlobal2 = true, gemId = gd.id, nameSpec = gd.name, skillId = gd.grantedEffectId }
			lista[pos] = g
		end
		g.gemData, g.level, g.quality, g.enabled, g.displayEffect = gd, nivel, qual, true, nil
		local ok, saida = pcall(calcMisc, { }, full)
		if salvo then
			g.gemData, g.level, g.quality, g.enabled, g.displayEffect = salvo[1], salvo[2], salvo[3], salvo[4], salvo[5]
		else
			lista[pos] = nil
		end
		if not ok then
			error(saida, 0)
		end
		return saida
	end

	-- Mesmo cálculo com a gema da posição desligada: o que se perde ao tirá-la
	local function semGema(pos)
		local g = lista[pos]
		local salvo = g.enabled
		g.enabled = false
		local ok, saida = pcall(calcMisc, { }, full)
		g.enabled = salvo
		if not ok then
			error(saida, 0)
		end
		return saida
	end

	local function medir(saida)
		local st = estatisticas(saida)
		local function pct(k)
			return statsBase[k] ~= 0 and (st[k] - statsBase[k]) / m_abs(statsBase[k]) * 100 or 0
		end
		local ganho = metrica and (valorBase ~= 0 and (metrica.valor(saida) - valorBase) / m_abs(valorBase) * 100 or 0)
			or (pct("dps") * (1 - peso) + pct("ehp") * peso)
		return pontuar(saida) - base, ganho, pct("dps"), pct("ehp"), st
	end

	-- Valor escondido: a gema usa uma condição ou carga que está desligada na Configuration (o PoB conta zero).
	-- Lê os mods da própria gema (statMap e baseMods), sem calcular; só as que acham algo são medidas de novo
	local mapa = painel.mapaCondicoes()
	local envAtual = build.calcsTab.mainEnv
	local tab = build.configTab
	local set = tab.configSets and tab.configSets[tab.activeConfigSetId]
	local input = set and set.input or tab.input
	local CARGAS = {
		{ padrao = "frenzy_charge", var = "useFrenzyCharges", mult = "FrenzyCharge" },
		{ padrao = "power_charge", var = "usePowerCharges", mult = "PowerCharge" },
		{ padrao = "endurance_charge", var = "useEnduranceCharges", mult = "EnduranceCharge" },
		{ padrao = "onslaught", var = "buffOnslaught" },
	}
	local rotuloPorVar = { }
	for _, vd in ipairs(painel.opcoesDeConfig and painel.opcoesDeConfig() or { }) do
		if vd.var then
			rotuloPorVar[vd.var] = vd.label
		end
	end
	local function opcoesDesligadas(ge)
		local vars, vistos = { }, { }
		local function add(vd)
			if vd and vd.var and vd.type == "check" and not input[vd.var] and not vistos[vd.var] then
				vistos[vd.var] = true
				t_insert(vars, { var = vd.var, rotulo = vd.label })
			end
		end
		local function olharMod(mod)
			if type(mod) ~= "table" then return end
			for _, tag in ipairs(mod) do
				if type(tag) == "table" and tag.type == "Condition" and not tag.neg then
					local inimigo = tag.actor == "enemy"
					local ator = envAtual and (inimigo and envAtual.enemy or envAtual.player)
					for _, v in ipairs(tag.varList or { tag.var }) do
						if not (ator and ator.modDB:GetCondition(v)) then
							add((inimigo and mapa.inimigo or mapa.jogador)[v])
						end
					end
				elseif type(tag) == "table" and tag.type == "Multiplier" and not tag.actor then
					for _, c in ipairs(CARGAS) do
						if c.mult and tag.var == c.mult then
							add({ var = c.var, type = "check", label = rotuloPorVar[c.var] or c.var })
						end
					end
				end
			end
		end
		for _, mods in pairs(ge.statMap or { }) do
			if type(mods) == "table" then
				for _, mod in ipairs(mods) do
					olharMod(mod)
				end
			end
		end
		for _, mod in ipairs(ge.baseMods or { }) do
			olharMod(mod)
		end
		-- Gema que gera carga ou Onslaught: o stat dela diz "gain ... charge"
		local nomes = { }
		for _, st in ipairs(ge.stats or { }) do t_insert(nomes, st) end
		for _, cs in ipairs(ge.constantStats or { }) do t_insert(nomes, cs[1]) end
		for _, st in ipairs(nomes) do
			for _, c in ipairs(CARGAS) do
				if tostring(st):find(c.padrao, 1, true) and (tostring(st):find("gain", 1, true) or tostring(st):find("grant", 1, true) or tostring(st):find("_on_", 1, true)) then
					add({ var = c.var, type = "check", label = rotuloPorVar[c.var] or c.var })
				end
			end
		end
		return vars
	end
	-- Mede a gema com a opção ligada contra a build também com ela ligada: o quanto a gema vale se você usa isso
	local baseCom = { }
	local function comOpcao(var, f)
		local antes = input[var]
		input[var] = true
		tab:BuildModList()
		local ok, a, b = pcall(f)
		input[var] = antes
		tab:BuildModList()
		if not ok then
			error(a, 0)
		end
		return a, b
	end
	local function potencial(pos, gd, nivel, qual)
		local vars = opcoesDesligadas(gd.grantedEffect)
		if #vars == 0 then
			return nil
		end
		local r = { }
		for i = 1, m_min(#vars, 3) do
			local v = vars[i]
			local base2, cand = comOpcao(v.var, function()
				baseCom[v.var] = baseCom[v.var] or calcMisc({ }, full)
				return baseCom[v.var], comGema(pos, gd, nivel, qual)
			end)
			local vb = metrica and metrica.valor(base2) or pontuar(base2)
			local vc = metrica and metrica.valor(cand) or pontuar(cand)
			t_insert(r, { var = v.var, rotulo = tostring(v.rotulo or v.var):gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""),
				ganho = vb ~= 0 and (vc - vb) / m_abs(vb) * 100 or 0, impacto = contribuicao(estatisticas(base2), estatisticas(cand)) })
		end
		return r
	end

	-- Posições: a pedida, ou todos os suportes do grupo e uma posição nova
	local posicoes = { }
	if args.gema then
		posicoes[1] = tonumber(args.gema)
		local links = equip.linksDoGrupo(build, grupo)
		if posicoes[1] > #lista and links and #lista >= links then
			error("O item só tem " .. links .. " soquetes ligados: não cabe outra gema neste grupo", 0)
		end
	else
		for i, g in ipairs(lista) do
			if not (g.gemData and not g.gemData.grantedEffect.support) then
				t_insert(posicoes, i)
			end
		end
		-- Posição nova só se o item ainda tem soquete ligado livre (6 links = no máximo 6 gemas)
		local links = equip.linksDoGrupo(build, grupo)
		if not links or #lista < links then
			t_insert(posicoes, #lista + 1)
		end
	end
	local trabalho, total = { }, 0
	for _, pos in ipairs(posicoes) do
		local cands, atual = equip.gemasCandidatas(build, args.grupo, pos)
		t_insert(trabalho, { pos = pos, cands = cands, atual = atual })
		total = total + #cands + 1
	end
	local feitos, ultimo = 0, 0
	local function passo()
		feitos = feitos + 1
		if cancelado() then
			error({ cancelado = true })
		end
		local agora = GetTime()
		if agora - ultimo > 120 then
			ultimo = agora
			evento({ tipo = "progresso_gemas", feitos = feitos, total = total })
		end
	end
	local r = { }
	for _, t in ipairs(trabalho) do
		local itens = { }
		local atual = t.atual
		-- A própria gema no nível e qualidade escolhidos
		if atual and atual.gemData then
			local nv = equip.nivelNoPadrao(build, atual.gemData, args.nivel, atual.level)
			local q = equip.qualidadeNoPadrao(args.qualidade, atual.quality)
			if nv ~= atual.level or q ~= (atual.quality or 0) then
				local pontos, ganho, dps, ehp, st = medir(comGema(t.pos, atual.gemData, nv, q))
				t_insert(itens, { gemId = atual.gemData.id, nome = atual.gemData.name, cor = atual.color, nivel = nv, qualidade = q, mesma = true,
					pontos = pontos, ganho = ganho, dps = dps, ehp = ehp, impacto = contribuicao(statsBase, st) })
			end
		end
		-- Suporte atual: mede a build sem ele, e cada candidata vira "tira a atual" + "põe a nova" (os dois lados somam a troca)
		local sai
		if atual and atual.gemData and atual.gemData.grantedEffect.support and atual.enabled ~= false then
			local _, ganhoSem, _, _, stSem = medir(semGema(t.pos))
			sai = { ganho = ganhoSem, st = stSem, impacto = contribuicao(statsBase, stSem) }
		end
		passo()
		local qAtual = atual and atual.quality or build.skillsTab.defaultGemQuality or 0
		for _, gd in ipairs(t.cands) do
			local nv = equip.nivelNoPadrao(build, gd, args.nivel, nil)
			local q = equip.qualidadeNoPadrao(args.qualidade, qAtual)
			local pontos, ganho, dps, ehp, st = medir(comGema(t.pos, gd, nv, q))
			local ge = gd.grantedEffect
			local item = { gemId = gd.id, nome = gd.name, nivel = nv, qualidade = q, pontos = pontos, ganho = ganho, dps = dps, ehp = ehp,
				cor = ge.color == 1 and colorCodes.STRENGTH or ge.color == 2 and colorCodes.DEXTERITY or ge.color == 3 and colorCodes.INTELLIGENCE or colorCodes.NORMAL,
				impacto = contribuicao(statsBase, st) }
			if sai then
				-- Entra = o que a nova devolve partindo da build sem a atual; eficiência = quanto ela rende perto da atual
				item.entra = ganho - sai.ganho
				item.entraImpacto = contribuicao(sai.st, st)
				item.eficiencia = sai.ganho < -0.005 and item.entra / -sai.ganho or nil
			end
			t_insert(itens, item)
			passo()
		end
		for _, item in ipairs(itens) do
			if not item.mesma then
				-- Só fica o que a gema ganharia a mais com a opção ligada (e que ainda é ganho); o resto não muda a escolha
				local pot = { }
				for _, p in ipairs(potencial(t.pos, build.data.gems[item.gemId], item.nivel, item.qualidade) or { }) do
					if p.ganho > item.ganho + 0.05 and p.ganho > 0.005 then
						t_insert(pot, p)
					end
				end
				item.potencial = #pot > 0 and pot or nil
			end
		end
		t_sort(itens, function(a, b)
			if a.pontos ~= b.pontos then return a.pontos > b.pontos end
			return a.nome < b.nome
		end)
		local top = { }
		for i = 1, m_min(#itens, tonumber(args.quantos) or 400) do
			top[i] = itens[i]
		end
		t_insert(r, {
			gema = t.pos,
			atual = atual and atual.gemData and { nome = atual.gemData.name, cor = atual.color, nivel = atual.level, qualidade = atual.quality or 0 } or nil,
			ativa = atual and atual.gemData and not atual.gemData.grantedEffect.support or nil,
			sai = sai and { ganho = sai.ganho, impacto = sai.impacto } or nil,
			sugestoes = top,
		})
	end
	evento({ tipo = "progresso_gemas", feitos = total, total = total })
	return { grupo = tonumber(args.grupo), posicoes = r, testados = total }
end

function M.otimizar(build, args, avancarQuadros)
	return comNivelFixo(build, args, avancarQuadros, otimizarComNivelFixo)
end

function M.reinicializar(build, args, avancarQuadros)
	return comNivelFixo(build, args, avancarQuadros, reiniciarComNivelFixo)
end

-- Posição e texto dos nodos, para a dica do mouse e o enquadramento; o desenho vem do PoB (desenho.lua)
function M.arvore(build)
	local spec = build.spec
	local nodos = { }
	local clusters = mapaClusters(build)
	-- Quanto cada joia equipada vale: a build sem o soquete (e o que depende dele), como o "removing" do PoB
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base = estatisticas(calcFunc({ }))
	local function impacto(node)
		local fora = { }
		for _, dep in ipairs(node.depends or { node }) do
			fora[dep] = true
		end
		fora[node] = true
		local r = contribuicao(estatisticas(calcFunc({ removeNodes = fora })), base)
		return #r > 0 and r or nil
	end
	-- Como o PassiveTreeView: todo nodo desenhado tem dica, inclusive a Bloodline e as ascendências de outras classes
	local principal = spec.curAscendClassBaseName or spec.curAscendClassName
	local secundaria = spec.curSecondaryAscendClass and spec.curSecondaryAscendClass.id
	for id, node in pairs(spec.nodes) do
		if node.x and node.y and not node.isProxy and not (node.group and node.group.isProxy) then
			local asc = node.ascendancyName
			t_insert(nodos, {
				id = id,
				x = math.floor(node.x),
				y = math.floor(node.y),
				t = node.type,
				n = node.dn or node.name,
				sd = node.sd,
				a = node.alloc or nil,
				asc = asc and true or nil,
				-- Ascendência que a build não usa: só a dica, sem comparação nem clique
				outra = asc and asc ~= principal and asc ~= spec.curAscendClassName and asc ~= secundaria or nil,
				r = node.rsq and math.floor(math.sqrt(node.rsq)) or nil,
				j = node.type == "Socket" and joiaDoSoquete(build, node) or nil,
				c = painel.condicoesDoNodo(node, build),
				nc = painel.naoCalculadas(node),
				cl = clusters[id],
				ji = node.type == "Socket" and node.alloc and spec.jewels[id] and spec.jewels[id] ~= 0 and impacto(node) or nil,
			})
		end
	end
	return { nodos = nodos }
end

return M
