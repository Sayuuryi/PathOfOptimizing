-- Itens e gemas da build: o que as abas Items e Skills do PoB mostram, e as mesmas mudanças que elas fazem
local M = { }
local t_insert = table.insert

-- Dica montada pelo próprio PoB, guardada como linhas com os códigos de cor (o app quebra as linhas)
local function dicaDoPob(montar)
	local linhas = { }
	local dica = { lines = { } }
	function dica:AddLine(_, texto)
		for l in tostring(texto or ""):gmatch("([^\n]*)\n?") do
			if l ~= "" and not l:find("Tip: Press Ctrl", 1, true) then
				t_insert(linhas, l)
			end
		end
	end
	function dica:AddSeparator()
		if #linhas > 0 and linhas[#linhas] ~= "" then
			t_insert(linhas, "")
		end
	end
	local ok, erro = pcall(montar, dica)
	if not ok then
		t_insert(linhas, "^xF05050" .. tostring(erro))
	end
	while linhas[#linhas] == "" do
		linhas[#linhas] = nil
	end
	return linhas
end

local function nomeDoItem(item)
	if item.title and item.title ~= "" and item.baseName and item.title ~= item.baseName then
		return item.title .. ", " .. item.baseName
	end
	return item.name or item.baseName or "?"
end

local function corDaRaridade(item)
	return (colorCodes[item.rarity or "NORMAL"] or colorCodes.NORMAL)
end

-- Espaço aparece como no PoB: troca de arma só com o segundo conjunto ligado, soquetes só se o nodo/item existir
local function slotVisivel(slot)
	local ok, visivel = pcall(function()
		return slot:IsShown()
	end)
	if ok then
		return visivel
	end
	return not slot.inactive
end

function M.itens(build)
	local tab = build.itemsTab
	local r = { conjuntos = { }, conjunto = tab.activeItemSetId, slots = { }, itens = { } }
	for _, id in ipairs(tab.itemSetOrderList or { }) do
		local set = tab.itemSets[id]
		t_insert(r.conjuntos, { id = id, nome = set and set.title or "Default" })
	end
	local usados = { }
	local function registrar(id)
		local item = tab.items[id]
		if not item or usados[id] then
			return
		end
		usados[id] = true
		-- Raro e único têm nome próprio; mágico e normal usam o nome inteiro (com prefixo e sufixo)
		local titulo = item.title ~= "" and item.title or nil
		if not titulo and item.name and item.name ~= item.baseName then
			titulo = item.name
		end
		r.itens[tostring(id)] = {
			nome = nomeDoItem(item),
			titulo = titulo or item.baseName or item.name,
			base = titulo and titulo ~= item.baseName and item.baseName or nil,
			cor = corDaRaridade(item),
			raridade = item.rarity,
		}
	end
	local spec = build.spec
	for _, slot in ipairs(tab.orderedSlots) do
		-- Soquete da árvore só com o nodo alocado; espaço vazio sem nenhum item possível fica de fora
		local visivel = slotVisivel(slot)
		if slot.nodeId then
			visivel = spec.allocNodes[slot.nodeId] ~= nil
		elseif (slot.selItemId or 0) == 0 and #(slot.items or { }) <= 1 then
			visivel = false
		end
		if visivel then
			local s = {
				slot = slot.slotName,
				rotulo = slot.label or slot.slotName,
				item = slot.selItemId or 0,
				opcoes = { },
				arvore = slot.nodeId and true or nil,
			}
			if slot.controls and slot.controls.activate then
				s.ativo = slot.active and true or false
			end
			-- Lista do próprio dropdown do PoB: itens da build que servem nesse espaço
			for _, id in ipairs(slot.items or { }) do
				if id ~= 0 then
					t_insert(s.opcoes, id)
					registrar(id)
				end
			end
			registrar(s.item)
			t_insert(r.slots, s)
		end
	end
	return r
end

-- Dica do item igual à do PoB; fora do espaço, inclui o que muda ao equipar
function M.dicaItem(build, id, slotNome)
	local tab = build.itemsTab
	local item = tab.items[tonumber(id)]
	if not item then
		return { }
	end
	local slot = slotNome and tab.slots[slotNome]
	return dicaDoPob(function(dica)
		tab:AddItemTooltip(dica, item, slot)
	end)
end

function M.definirItem(build, slotNome, id)
	local tab = build.itemsTab
	local slot = tab.slots[slotNome]
	if not slot then
		error("Espaço desconhecido: " .. tostring(slotNome), 0)
	end
	id = tonumber(id) or 0
	if id ~= 0 and not tab.items[id] then
		error("Item desconhecido", 0)
	end
	slot:SetSelItemId(id)
	tab:PopulateSlots()
	build.buildFlag = true
end

function M.definirFrasco(build, slotNome, ativo)
	local tab = build.itemsTab
	local slot = tab.slots[slotNome]
	if not slot or not (slot.controls and slot.controls.activate) then
		error("Espaço sem ativar: " .. tostring(slotNome), 0)
	end
	slot.active = ativo and true or false
	slot.controls.activate.state = slot.active
	tab.activeItemSet[slotNome].active = slot.active
	build.buildFlag = true
end

function M.conjuntoItens(build, id)
	build.itemsTab:SetActiveItemSet(tonumber(id))
end

-- Item copiado do jogo (Ctrl+C) ou do PoB: entra na build e, se couber, vai para o espaço pedido
function M.colarItem(build, texto, slotNome)
	local tab = build.itemsTab
	-- Mesmo caminho do "Create custom" do PoB
	local ok, item = pcall(function()
		return new("Item"):Item(texto)
	end)
	if not ok or not item or not item.base then
		error("Não reconheci esse item. Copie no jogo com Ctrl+C e tente de novo.", 0)
	end
	item:NormaliseQuality()
	item:BuildModList()
	tab:AddItem(item, true)
	slotNome = slotNome or item:GetPrimarySlot()
	local slot = slotNome and tab.slots[slotNome]
	if slot and tab:IsItemValidForSlot(item, slotNome) then
		slot:SetSelItemId(item.id)
	end
	tab:PopulateSlots()
	build.buildFlag = true
	return item.id
end

local function grupoDoIndice(build, indice)
	local grupo = build.skillsTab.socketGroupList[tonumber(indice)]
	if not grupo then
		error("Grupo de gemas desconhecido", 0)
	end
	return grupo
end

local function nomeDaGema(g)
	if g.gemData then
		return g.gemData.name
	end
	if g.grantedEffect then
		return g.grantedEffect.name
	end
	return g.nameSpec ~= "" and g.nameSpec or "?"
end

-- Parte do dano de acerto de cada tipo na skill principal e o dano ao longo do tempo
local function tiposDeDano(build)
	local saida = build.calcsTab.mainOutput or { }
	local mao = saida.MainHand or saida
	local tipos, total = { }, 0
	for _, tipo in ipairs({ "Physical", "Lightning", "Cold", "Fire", "Chaos" }) do
		local v = mao[tipo .. "HitAverage"] or saida[tipo .. "HitAverage"] or 0
		total = total + v
		t_insert(tipos, { tipo = tipo, valor = v })
	end
	for _, t in ipairs(tipos) do
		t.parte = total > 0 and t.valor / total or 0
	end
	local dot = { }
	for _, par in ipairs({ { "Bleed", "BleedDPS" }, { "Ignite", "IgniteDPS" }, { "Poison", "PoisonDPS" }, { "Dot", "TotalDot" } }) do
		local v = saida[par[2]] or 0
		if v > 0 then
			t_insert(dot, { tipo = par[1], valor = v })
		end
	end
	return { acerto = tipos, total = total, dot = dot }
end

function M.gemas(build)
	local tab = build.skillsTab
	local r = { conjuntos = { }, conjunto = tab.activeSkillSetId, principal = build.mainSocketGroup, grupos = { } }
	for _, id in ipairs(tab.skillSetOrderList or { }) do
		local set = tab.skillSets[id]
		t_insert(r.conjuntos, { id = id, nome = set and set.title or "Default" })
	end
	for i, grupo in ipairs(tab.socketGroupList) do
		local g = {
			indice = i,
			rotulo = grupo.displayLabel or grupo.label or ("Grupo " .. i),
			slot = grupo.slot,
			ativo = grupo.enabled and true or false,
			fullDps = grupo.includeInFullDPS and true or false,
			doItem = grupo.source and true or nil,
			skills = { },
			skill = grupo.mainActiveSkill or 1,
			gemas = { },
		}
		for _, s in ipairs(grupo.displaySkillList or { }) do
			t_insert(g.skills, s.activeEffect.grantedEffect.name)
		end
		local principal = grupo.displaySkillList and grupo.displaySkillList[g.skill]
		local efeito = principal and principal.activeEffect
		if efeito and efeito.grantedEffect.parts and #efeito.grantedEffect.parts > 1 then
			g.partes = { }
			for _, p in ipairs(efeito.grantedEffect.parts) do
				t_insert(g.partes, p.name)
			end
			g.parte = efeito.srcInstance.skillPart or 1
		end
		for _, gema in ipairs(grupo.gemList) do
			local efeitoGema = gema.grantedEffect or (gema.gemData and gema.gemData.grantedEffect)
			t_insert(g.gemas, {
				nome = nomeDaGema(gema),
				cor = gema.color or colorCodes.NORMAL,
				nivel = gema.level or 1,
				qualidade = gema.quality or 0,
				ativa = gema.enabled ~= false,
				suporte = efeitoGema and efeitoGema.support or false,
				erro = gema.errMsg,
			})
		end
		t_insert(r.grupos, g)
	end
	r.dano = tiposDeDano(build)
	pcall(function()
		local s = build.calcsTab.mainEnv.player.mainSkill
		r.skillPrincipal = s.activeEffect.grantedEffect.name
	end)
	return r
end

function M.dicaGrupo(build, indice)
	local grupo = grupoDoIndice(build, indice)
	return dicaDoPob(function(dica)
		build.skillsTab:AddSocketGroupTooltip(dica, grupo)
	end)
end

function M.definirGrupo(build, indice, ativo, fullDps)
	local grupo = grupoDoIndice(build, indice)
	if ativo ~= nil then
		grupo.enabled = ativo and true or false
	end
	if fullDps ~= nil then
		grupo.includeInFullDPS = fullDps and true or false
	end
	build.buildFlag = true
end

-- Nível e qualidade passam pela mesma validação do PoB (o nível volta ao limite da gema)
function M.definirGema(build, indice, posicao, nivel, qualidade, ativa)
	local grupo = grupoDoIndice(build, indice)
	if grupo.source then
		error("Gemas que vêm de um item não podem ser mudadas aqui", 0)
	end
	local gema = grupo.gemList[tonumber(posicao)]
	if not gema then
		error("Gema desconhecida", 0)
	end
	if nivel ~= nil then
		gema.level = math.max(1, math.floor(tonumber(nivel) or gema.level))
	end
	if qualidade ~= nil then
		gema.quality = math.max(0, math.min(23, math.floor(tonumber(qualidade) or gema.quality)))
	end
	if ativa ~= nil then
		gema.enabled = ativa and true or false
	end
	build.skillsTab:ProcessSocketGroup(grupo)
	build.buildFlag = true
end

function M.definirPrincipal(build, indice, skill, parte)
	local grupo = grupoDoIndice(build, indice)
	build.mainSocketGroup = tonumber(indice)
	if skill then
		grupo.mainActiveSkill = tonumber(skill)
	end
	if parte then
		local s = grupo.displaySkillList and grupo.displaySkillList[grupo.mainActiveSkill or 1]
		if s then
			s.activeEffect.srcInstance.skillPart = tonumber(parte)
		end
	end
	build.modFlag = true
	build.buildFlag = true
end

function M.conjuntoSkills(build, id)
	build.skillsTab:SetActiveSkillSet(tonumber(id))
end

-- Anoint: amuleto equipado (ou outro item que aceite óleo, pela mesma regra do PoB)
local function podeAnointar(item)
	return item and item.base and not item.base.cannotBeAnointed and (item.canBeAnointed or item.base.type == "Amulet")
end

function M.amuletoAnointavel(build)
	local tab = build.itemsTab
	local slot = tab.slots["Amulet"]
	local item = slot and tab.items[slot.selItemId or 0]
	if not podeAnointar(item) then
		return nil
	end
	return item
end

-- Cópia do item com o anoint trocado, igual ao ItemsTab:anointItem do PoB (primeiro encantamento)
function M.copiaAnointada(item, node)
	local novo = new("Item"):Item(item:BuildRaw())
	novo.id = item.id
	if #novo.enchantModLines >= 1 then
		table.remove(novo.enchantModLines, 1)
	end
	if node then
		local linha = novo.base.subType == "Blightcore" and ("1 Added Passive Skill is " .. node.dn) or ("Allocates " .. node.dn)
		t_insert(novo.enchantModLines, 1, { crafted = true, line = linha })
	end
	novo:BuildAndParseRaw()
	return novo
end

-- Notables que aceitam óleo e não estão alocados (alocado não muda nada, como o PoB avisa)
function M.notablesAnointaveis(build)
	local lista = { }
	for _, node in pairs(build.spec.tree.nodes) do
		if node.recipe and #node.recipe >= 1 and node.modKey ~= "" and not build.spec.allocNodes[node.id] then
			t_insert(lista, node)
		end
	end
	table.sort(lista, function(a, b) return a.dn < b.dn end)
	return lista
end

function M.anointAtual(item)
	for _, l in ipairs(item.enchantModLines or { }) do
		local nome = l.line and l.line:match("^Allocates (.+)$")
		if nome then
			return nome
		end
	end
end

-- "Anointing X will give you:" do PoB, com o texto do notable antes
function M.dicaAnoint(build, nodeId)
	local item = M.amuletoAnointavel(build)
	local node = build.spec.tree.nodes[tonumber(nodeId)]
	if not item or not node then
		return { }
	end
	return dicaDoPob(function(dica)
		dica:AddLine(16, "^xFFD24A" .. node.dn)
		for _, l in ipairs(node.sd or { }) do
			dica:AddLine(14, "^x8888FF" .. l)
		end
		dica:AddSeparator()
		local calcFunc = build.calcsTab:GetMiscCalculator()
		local antes = calcFunc({ repSlotName = "Amulet", repItem = item })
		local depois = calcFunc({ repSlotName = "Amulet", repItem = M.copiaAnointada(item, node) })
		if build:AddStatComparesToTooltip(dica, antes, depois, "^7Anointing " .. node.dn .. " will give you: ") == 0 then
			dica:AddLine(14, "^7Anointing " .. node.dn .. " changes nothing.")
		end
	end)
end

-- Mesmo "Anoint" + salvar do PoB: o item é trocado pela cópia anointada com o mesmo id
function M.anointar(build, nodeId)
	local tab = build.itemsTab
	local item = M.amuletoAnointavel(build)
	if not item then
		error("Não há amuleto que aceite anoint equipado", 0)
	end
	local node = (tonumber(nodeId) or 0) ~= 0 and build.spec.tree.nodes[tonumber(nodeId)] or nil
	tab:AddItem(M.copiaAnointada(item, node), true)
	tab:PopulateSlots()
	tab:AddUndoState()
	build.buildFlag = true
end

return M
