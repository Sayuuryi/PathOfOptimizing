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

local function descreverNodo(node, build)
	local d = {
		id = node.id,
		nome = node.dn or node.name or ("Nodo " .. tostring(node.id)),
		tipo = node.type,
		texto = textoNodo(node),
		icone = iconeDoNodo(node, build),
		condicoes = painel.condicoesDoNodo(node, build),
		naoCalcula = painel.naoCalculadas(node),
		cluster = node.id >= 65536 and mapaClusters(build)[node.id] or nil,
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
		if not node.alloc and node.path and nodoNormal(node) and node.modKey ~= "" and not concedidos[node.id]
			and node.pathDist and node.pathDist >= 1 and node.pathDist <= maxDist
			and (node.type == "Normal" or node.type == "Notable" or (node.type == "Keystone" and opcoes.mexerKeystones)) then
			local caminho, conjunto, valido = { }, { }, true
			for _, p in ipairs(node.path) do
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

local function unir(a, b)
	local r = { }
	for k in pairs(a or { }) do r[k] = true end
	for k in pairs(b or { }) do r[k] = true end
	return r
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

local function listaDescritiva(conjunto, build, entra)
	local r = { }
	local calcFunc = build.calcsTab:GetMiscCalculator()
	local base = estatisticas(calcFunc({ }))
	for node in pairs(conjunto) do
		local d = descreverNodo(node, build)
		local outra = estatisticas(calcFunc(entra and { addNodes = { [node] = true } } or { removeNodes = { [node] = true } }))
		-- Entra: o que ele acrescenta; sai: o que se perde sem ele (sai negativo, em vermelho)
		d.impacto = contribuicao(base, outra)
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

local function otimizarComNivelFixo(build, args, avancarQuadros)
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
	local maxTrocas = tonumber(args.maxTrocas) or 20
	local travados = { }
	for _, id in ipairs(args.travados or { }) do
		travados[tonumber(id)] = true
	end
	-- Nodos cujo efeito depende de uma opção desligada (Fortify, Leech...) não saem: o PoB os vê valendo zero
	-- e nodos que só têm efeitos que o PoB não calcula (ele os vê valendo zero e a troca pareceria de graça)
	local travadosAuto = { }
	if args.protegerCondicoes then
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
	end

	local pontuar = criarPontuacao(opcoes.objetivo, opcoes.pesoDefesa)
	local _, saidaInicial = build.calcsTab:GetMiscCalculator()
	local statsAntes = estatisticas(build.calcsTab.mainOutput)
	local alocadosAntes = M.idsAlocados(build.spec)
	-- Limites sempre em relação à build original, mesmo otimizando de novo
	local referencia = type(args.saidaReferencia) == "table" and args.saidaReferencia or build.__saidaOriginal or saidaInicial
	opcoes.protegidas = criarProtegidas(referencia, opcoes)
	opcoes.tabu = { }
	local verificar = criarVerificacao(referencia, opcoes)
	local avisosIniciais = avisosDoPob(build)
	local pontuacaoInicial = pontuar(saidaInicial)

	local usados = build.spec:CountAllocNodes()
	local extra = build.calcsTab.mainOutput.ExtraPoints or 0
	local pontosLivres = 0
	if args.usarPontosLivres then
		pontosLivres = m_max(0, pontosDoNivel(build.characterLevel, extra) - usados)
	end

	local trocas = { }
	-- Estado da árvore antes de cada troca e depois da última: o guia do app desenha cada passo
	build.__passos = { build.spec:CreateUndoState() }
	local inicio = GetTime()
	local foiCancelado = false
	local memoria = { }
	local recusadas = 0
	for iteracao = 1, maxTrocas + 15 do
		if #trocas >= maxTrocas then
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
				foiCancelado = true
				break
			end
			error(troca, 0)
		end
		if not troca then
			break
		end
		local antes = estatisticas(build.calcsTab.mainOutput)
		local estadoAntes = build.spec:CreateUndoState()
		local registro = {
			remover = troca.rem and listaDescritiva(troca.rem.nodos, build, false) or { },
			adicionar = listaDescritiva(troca.add.conjunto, build, true),
			pontosRemovidos = troca.rem and troca.rem.pontos or 0,
			pontosAdicionados = troca.add.pontos,
		}
		aplicarNaArvore(build, troca, avancarQuadros)
		-- Rede de segurança: aviso novo no painel do PoB (ex.: skill sem mana) desfaz a troca
		local novo = avisoNovo(avisosIniciais, avisosDoPob(build))
		if novo then
			build.spec:RestoreUndoState(estadoAntes)
			build.buildFlag = true
			avancarQuadros()
			opcoes.tabu[(troca.rem and troca.rem.raiz.id or "-") .. "|" .. troca.add.nodo.id] = true
			recusadas = recusadas + 1
			evento({ tipo = "recusada", iteracao = iteracao, motivo = novo })
			if recusadas > 15 then
				break
			end
			goto proxima
		end
		pontosLivres = pontosLivres + registro.pontosRemovidos - registro.pontosAdicionados
		registro.antes = antes
		registro.depois = estatisticas(build.calcsTab.mainOutput)
		registro.painel = painel.stats(build)
		t_insert(trocas, registro)
		t_insert(build.__passos, build.spec:CreateUndoState())
		registro.numero = #trocas
		evento({ tipo = "troca", iteracao = #trocas, troca = registro })
		::proxima::
	end

	local statsDepois = estatisticas(build.calcsTab.mainOutput)
	return {
		objetivo = opcoes.objetivo,
		cancelado = foiCancelado,
		tempoMs = GetTime() - inicio,
		antes = statsAntes,
		depois = statsDepois,
		ganhoPontuacao = pontuar(build.calcsTab.mainOutput) - pontuacaoInicial,
		trocas = trocas,
		alocadosAntes = alocadosAntes,
		alocadosDepois = M.idsAlocados(build.spec),
		travadosAuto = travadosAuto,
		painelDepois = painel.stats(build),
		pontosLivresSobrando = pontosLivres,
		diagnostico = opcoes.diagnostico,
	}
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
function M.otimizar(build, args, avancarQuadros)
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
	local ok, resultado = pcall(otimizarComNivelFixo, build, args, avancarQuadros)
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
		local sem = estatisticas(calcFunc({ removeNodes = fora }))
		local r = { }
		for k, a in pairs(base) do
			local d = sem[k]
			if type(a) == "number" and type(d) == "number" and math.abs(a - d) > math.max(math.abs(a) * 0.0005, 0.05) then
				t_insert(r, { k = k, a = d, d = a })
			end
		end
		return #r > 0 and r or nil
	end
	for id, node in pairs(spec.nodes) do
		if node.x and node.y and not node.isProxy and (not node.ascendancyName or node.ascendancyName == spec.curAscendClassName) then
			t_insert(nodos, {
				id = id,
				x = math.floor(node.x),
				y = math.floor(node.y),
				t = node.type,
				n = node.dn or node.name,
				sd = node.sd,
				a = node.alloc or nil,
				asc = node.ascendancyName and true or nil,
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
