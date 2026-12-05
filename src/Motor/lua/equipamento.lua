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

-- Ícone do slot como o ItemsTab do PoB (Assets/icon_*.png): o tipo do item equipado decide escudo, arco, aljava
local iconesTipo = { Weapon = "icon_weapon", Bow = "icon_bow", Quiver = "icon_quiver", Shield = "icon_shield", Helmet = "icon_helmet",
	["Body Armour"] = "icon_body_armour", Gloves = "icon_gloves", Boots = "icon_boots", Amulet = "icon_amulet", Ring = "icon_ring",
	Belt = "icon_belt", Flask = "icon_flask", Tincture = "icon_flask", Jewel = "icon_jewel" }

-- Maior grupo de soquetes ligados do item onde o grupo de gemas está (soquete abissal não leva gema); nil = sem item/slot
local function linksDoGrupo(build, grupo)
	local slot = grupo.slot and build.itemsTab.slots[grupo.slot]
	local item = slot and build.itemsTab.items[slot.selItemId]
	if not item or not item.sockets or #item.sockets == 0 then
		return nil
	end
	local porGrupo, maior = { }, 0
	for _, sk in ipairs(item.sockets) do
		if sk.color ~= "A" then
			porGrupo[sk.group] = (porGrupo[sk.group] or 0) + 1
			maior = math.max(maior, porGrupo[sk.group])
		end
	end
	return maior
end
M.linksDoGrupo = linksDoGrupo

local function iconeDoSlot(build, slot)
	if not slot or slot == "" then
		return nil
	end
	local s = build.itemsTab.slots[slot]
	local item = s and build.itemsTab.items[s.selItemId or 0]
	local arquivo
	if item and item.base then
		local tipo = item.base.type
		if tipo ~= "Shield" and tipo ~= "Quiver" and tipo ~= "Bow" and (item.base.weapon or tipo:find("Weapon") or tipo:find("Sword") or tipo:find("Axe")
			or tipo:find("Mace") or tipo:find("Staff") or tipo:find("Wand") or tipo:find("Dagger") or tipo:find("Claw") or tipo:find("Sceptre")) then
			tipo = "Weapon"
		end
		arquivo = iconesTipo[tipo]
	end
	if not arquivo then
		local base = slot:gsub(" Swap", ""):gsub(" %d$", "")
		arquivo = iconesTipo[base] or (slot:find("^Weapon") and "icon_weapon")
	end
	if arquivo and slot:find("^Weapon 2") and arquivo == "icon_weapon" then
		arquivo = "icon_weapon_2"
	end
	if arquivo == "icon_ring" then
		arquivo = slot == "Ring 2" and "icon_ring_right" or "icon_ring_left"
	end
	if arquivo and slot:find("Swap") and (arquivo == "icon_weapon" or arquivo == "icon_weapon_2" or arquivo == "icon_shield") then
		arquivo = arquivo .. "_swap"
	end
	return arquivo and (POB_DIR .. "/Assets/" .. arquivo .. ".png") or nil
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
			icone = iconeDoSlot(build, grupo.slot),
			links = linksDoGrupo(build, grupo),
			-- Partes e estágios de cada skill do grupo (o PoB guarda na gema: vale para o Full DPS e para quando ela for a principal)
			detalhes = { },
		}
		for k, s in ipairs(grupo.displaySkillList or { }) do
			t_insert(g.skills, s.activeEffect.grantedEffect.name)
			local ef = s.activeEffect
			local d = { skill = k, nome = ef.grantedEffect.name }
			if ef.grantedEffect.parts and #ef.grantedEffect.parts > 1 then
				d.partes = { }
				for _, p in ipairs(ef.grantedEffect.parts) do
					t_insert(d.partes, p.name)
				end
				d.parte = ef.srcInstance.skillPart or 1
				local ps = ef.grantedEffect.parts[d.parte]
				if ps and ps.stages then
					d.estagios = ef.srcInstance.skillStageCount or (s.skillData and s.skillData.stagesMax) or ps.stagesMin or 1
				end
			elseif s.skillFlags and s.skillFlags.multiStage then
				d.estagios = ef.srcInstance.skillStageCount or (s.skillData and (s.skillData.stagesMax or s.skillData.stagesMin)) or 1
			end
			if d.partes or d.estagios then
				t_insert(g.detalhes, d)
			end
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
		-- Os outros campos da barra lateral do PoB: estágios, minas ativas, lacaio e skill do lacaio
		if efeito then
			local inst, flags, dados = efeito.srcInstance, principal.skillFlags or { }, principal.skillData or { }
			local parteSel = efeito.grantedEffect.parts and #efeito.grantedEffect.parts > 1 and efeito.grantedEffect.parts[g.parte or 1]
			if parteSel and parteSel.stages then
				g.estagios = inst.skillStageCount or dados.stagesMax or parteSel.stagesMin or 1
			elseif flags.multiStage then
				g.estagios = inst.skillStageCount or dados.stagesMax or dados.stagesMin or 1
			end
			if flags.mine then
				g.minas = inst.skillMineCount or ""
			end
			if not flags.disable and (efeito.grantedEffect.minionList or (principal.minionList and principal.minionList[1])) then
				g.lacaios = { }
				if efeito.grantedEffect.minionHasItemSet then
					for _, id in ipairs(build.itemsTab.itemSetOrderList) do
						local set = build.itemsTab.itemSets[id]
						t_insert(g.lacaios, { id = "set:" .. id, nome = set and set.title or "Default Item Set" })
					end
					g.lacaio = "set:" .. tostring(inst.skillMinionItemSet or 1)
				else
					for _, id in ipairs(principal.minionList or { }) do
						local d = build.data.minions[id]
						t_insert(g.lacaios, { id = id, nome = d and d.name or id })
					end
					g.lacaio = inst.skillMinion or (g.lacaios[1] and g.lacaios[1].id)
				end
				if principal.minion then
					g.skillsLacaio = { }
					for _, ms in ipairs(principal.minion.activeSkillList or { }) do
						t_insert(g.skillsLacaio, ms.activeEffect.grantedEffect.name)
					end
					g.skillLacaio = inst.skillMinionSkill or 1
				end
			end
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
				count = gema.count or 1,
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
-- Dica completa da gema, a mesma do PoB (GemTooltip): dano, custo, requisitos, stats do nível
function M.dicaGema(build, indice, posicao)
	local grupo = grupoDoIndice(build, indice)
	local gema = grupo.gemList[tonumber(posicao)]
	if not gema then
		return { }
	end
	local gemTooltip = package.loaded["Classes.GemTooltip"] or require("Classes.GemTooltip")
	return dicaDoPob(function(dica)
		gemTooltip.AddGemTooltip(dica, build, gema)
	end)
end

-- Parte e estágios de uma skill de qualquer grupo (srcInstance da gema, como o seletor da barra do PoB)
function M.parteSkill(build, indice, skill, parte, estagios)
	local grupo = grupoDoIndice(build, indice)
	local s = grupo.displaySkillList and grupo.displaySkillList[tonumber(skill) or 1]
	if not s then
		error("Skill desconhecida", 0)
	end
	local inst = s.activeEffect.srcInstance
	if parte ~= nil then
		inst.skillPart = tonumber(parte)
	end
	if estagios ~= nil then
		inst.skillStageCount = tonumber(estagios)
	end
	build.modFlag = true
	build.buildFlag = true
end

function M.definirGema(build, indice, posicao, nivel, qualidade, ativa, count)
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
	if count ~= nil then
		gema.count = math.max(1, math.floor(tonumber(count) or 1))
	end
	build.skillsTab:ProcessSocketGroup(grupo)
	build.buildFlag = true
end

M.grupoDoIndice = grupoDoIndice

-- Nível de uma gema no padrão escolhido: 20 = o máximo normal dela (5 nas Awakened, 3 nas excepcionais), 21 = um acima.
-- "atual" mantém o nível de agora (ou o padrão do PoB numa gema nova)
function M.nivelNoPadrao(build, gemData, nivel, atual)
	if nivel == nil or nivel == "atual" or nivel == "" then
		return atual or build.skillsTab:ProcessGemLevel(gemData)
	end
	local natural = gemData.naturalMaxLevel or 20
	return math.max(1, math.min(natural + (tonumber(nivel) or 20) - 20, #gemData.grantedEffect.levels))
end

function M.qualidadeNoPadrao(qualidade, atual)
	if qualidade == nil or qualidade == "atual" or qualidade == "" then
		return atual or 0
	end
	return math.max(0, math.min(23, tonumber(qualidade) or 0))
end

-- Gemas que podem ir na posição: suportes que o PoB aceita para as skills do grupo (canSupport do GemSelectControl),
-- sem as que já estão nele. Posição com gema ativa só troca nível e qualidade
function M.gemasCandidatas(build, indice, posicao)
	local grupo = grupoDoIndice(build, indice)
	local pos = tonumber(posicao)
	local atual = grupo.gemList[pos]
	local r = { }
	if atual and atual.gemData and not atual.gemData.grantedEffect.support then
		return r, atual
	end
	-- Suportes que já chegam nas skills do grupo (gemas das outras posições e os que vêm do item): o jogo só aplica
	-- um de cada, e a versão Awakened substitui a normal (addBestSupport do PoB), então repetir não soma nada
	local skills = grupo.displaySkillList or { }
	local presentes = { }
	local function marcar(ge)
		presentes[ge.id] = true
		if ge.plusVersionOf then
			presentes[ge.plusVersionOf] = true
		end
	end
	for i, g in ipairs(grupo.gemList) do
		if g.gemData and i ~= pos then
			marcar(g.gemData.grantedEffect)
		end
	end
	for _, sk in ipairs(skills) do
		for _, ef in ipairs(sk.effectList or { }) do
			if ef.grantedEffect and ef.grantedEffect.support and ef.srcInstance ~= atual then
				marcar(ef.grantedEffect)
			end
		end
	end
	local function repetida(ge)
		return presentes[ge.id] or (ge.plusVersionOf and presentes[ge.plusVersionOf]) or false
	end
	for _, gd in pairs(build.data.gems) do
		local ge = gd.grantedEffect
		if ge.support and not ge.hideFromGemList and not ge.imbuedOnly and not ge.unsupported and not ge.legacy
			and not repetida(ge) and not (atual and atual.gemData == gd) then
			for _, sk in ipairs(skills) do
				if calcLib.canGrantedEffectSupportActiveSkill(ge, sk) then
					t_insert(r, gd)
					break
				end
			end
		end
	end
	table.sort(r, function(a, b) return a.name < b.name end)
	return r, atual
end

-- Troca (ou acrescenta, na posição seguinte à última) a gema como o campo de nome da aba Skills do PoB; gemId vazio tira a gema
function M.trocarGema(build, indice, posicao, gemId, nivel, qualidade)
	local grupo = grupoDoIndice(build, indice)
	if grupo.source then
		error("Gemas que vêm de um item não podem ser mudadas aqui", 0)
	end
	local pos = tonumber(posicao)
	local lista = grupo.gemList
	if not gemId or gemId == "" then
		if lista[pos] then
			table.remove(lista, pos)
		end
	else
		local gd = build.data.gems[gemId]
		if not gd then
			error("Gema desconhecida: " .. tostring(gemId), 0)
		end
		local g = lista[pos]
		local velha = g
		if not g then
			pos = #lista + 1
			g = { count = 1, enabled = true, enableGlobal1 = true, enableGlobal2 = true }
			lista[pos] = g
		end
		g.gemId, g.skillId, g.nameSpec, g.enabled = gd.id, nil, gd.name, true
		build.skillsTab:ProcessSocketGroup(grupo)
		g.level = M.nivelNoPadrao(build, gd, nivel, nil)
		g.naturalMaxLevel = gd.naturalMaxLevel
		g.quality = M.qualidadeNoPadrao(qualidade, velha and velha.quality or build.skillsTab.defaultGemQuality or 0)
	end
	build.skillsTab:ProcessSocketGroup(grupo)
	if build.skillsTab.AddUndoState then
		build.skillsTab:AddUndoState()
	end
	build.modFlag = true
	build.buildFlag = true
end

-- Apaga o grupo como o botão Delete da lista de grupos do PoB (SkillListClass:OnSelDelete), sem a confirmação
function M.apagarGrupo(build, indice)
	local tab = build.skillsTab
	local i = tonumber(indice)
	local grupo = grupoDoIndice(build, i)
	if grupo.source then
		error("Este grupo vem de um item equipado e não pode ser apagado", 0)
	end
	table.remove(tab.socketGroupList, i)
	tab:RebuildImbuedSupportBySlot()
	if tab.displayGroup == grupo then
		tab:SetDisplayGroup()
	end
	if build.mainSocketGroup > i then
		build.mainSocketGroup = build.mainSocketGroup - 1
	end
	local calcsIndice = build.calcsTab.input.skill_number
	if calcsIndice and calcsIndice > i then
		build.calcsTab.input.skill_number = calcsIndice - 1
	end
	if tab.AddUndoState then
		tab:AddUndoState()
	end
	build.modFlag = true
	build.buildFlag = true
end

-- extra: estagios, minas, lacaio, skillLacaio (os mesmos campos que a barra lateral do PoB grava na gema)
function M.definirPrincipal(build, indice, skill, parte, extra)
	local grupo = grupoDoIndice(build, indice)
	build.mainSocketGroup = tonumber(indice)
	if skill then
		grupo.mainActiveSkill = tonumber(skill)
	end
	local s = grupo.displaySkillList and grupo.displaySkillList[grupo.mainActiveSkill or 1]
	local inst = s and s.activeEffect.srcInstance
	if inst then
		if parte then
			inst.skillPart = tonumber(parte)
		end
		extra = extra or { }
		if extra.estagios ~= nil then
			inst.skillStageCount = tonumber(extra.estagios)
		end
		if extra.minas ~= nil then
			inst.skillMineCount = tonumber(extra.minas)
		end
		if extra.lacaio ~= nil then
			local set = tostring(extra.lacaio):match("^set:(.+)$")
			if set then
				inst.skillMinionItemSet = tonumber(set) or set
			else
				inst.skillMinion = extra.lacaio
			end
		end
		if extra.skillLacaio ~= nil then
			inst.skillMinionSkill = tonumber(extra.skillLacaio)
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
