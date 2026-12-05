-- Informações das telas do próprio PoB: barra lateral de stats, aba Configuration, aba Calcs e condições dos nodos
---@diagnostic disable: lowercase-global

local t_insert = table.insert

local M = { }

local function opcoesDeConfig()
	return package.loaded["Modules.ConfigOptions"] or require("Modules.ConfigOptions")
end

-- Igual ao matchFlags (local) do Modules/Build.lua
local function combinaFlags(req, nao, flags)
	if type(req) == "string" then
		req = { req }
	end
	if req then
		for _, f in ipairs(req) do
			if not flags[f] then
				return false
			end
		end
	end
	if type(nao) == "string" then
		nao = { nao }
	end
	if nao then
		for _, f in ipairs(nao) do
			if flags[f] then
				return false
			end
		end
	end
	return true
end

-- Casas decimais e sufixo do formato do PoB (".1f", "d%%", ".2fs"...), para o app formatar a diferença
local function formato(fmt)
	local casas = tonumber((fmt or ""):match("%.(%d)")) or 0
	local suf = (fmt or ""):match("%%%%") and "%" or ((fmt or ""):match("fs$") and "s" or "")
	return casas, suf
end

-- Mesmas regras do buildMode:AddDisplayStatList; cada linha leva a chave e o número para comparar passos
local function listaDeStats(build, lista, actor, prefixo, r)
	local flags = actor.mainSkill and actor.mainSkill.skillFlags or { }
	local o = actor.output
	for _, sd in ipairs(lista) do
		if combinaFlags(sd.flag, sd.notFlag, flags) then
			if sd.stat then
				local v = o[sd.stat]
				if v and sd.childStat then
					v = type(v) == "table" and v[sd.childStat] or nil
				end
				if sd.stat == "SkillDPS" and type(v) == "table" then
					-- Como o PoB: maior dano primeiro, com o gatilho, a parte da skill e de onde ela vem
					local lista = { }
					for _, s in ipairs(v) do
						t_insert(lista, s)
					end
					table.sort(lista, function(a, b) return (a.dps * a.count) > (b.dps * b.count) end)
					for _, s in ipairs(lista) do
						local gatilho = s.trigger and s.trigger ~= "" and (colorCodes.WARNING .. " (" .. s.trigger .. ")" .. colorCodes.CUSTOM) or ""
						t_insert(r, { k = prefixo .. "SkillDPS:" .. tostring(s.name) .. "|" .. tostring(s.skillPart or "") .. "|" .. tostring(s.source or ""),
							r = colorCodes.CUSTOM .. (s.count >= 2 and (s.count .. "x ") or "") .. tostring(s.name) .. gatilho .. ":",
							v = build:FormatStat({ fmt = ".1f", compactValue = sd.compactValue }, s.dps * s.count), n = s.dps * s.count, p = true, d = 1, s = "" })
						if s.skillPart then
							t_insert(r, { nota = "^8" .. s.skillPart })
						end
						if s.source then
							t_insert(r, { nota = colorCodes.WARNING .. "from " .. s.source })
						end
					end
				elseif type(v) == "number" and not sd.hideStat and ((sd.condFunc and sd.condFunc(v, o)) or (not sd.condFunc and v ~= 0)) then
					local over = sd.overCapStat and o[sd.overCapStat] or nil
					if over and sd.overCapStatCondFunc and not sd.overCapStatCondFunc(v, o) then
						over = nil
					end
					local alerta = o[sd.stat .. "Warning"] or (sd.warnFunc and sd.warnFunc(v, o) and sd.warnColor)
					local txt = build:FormatStat(sd, v, over, alerta and colorCodes.NEGATIVE or nil)
					if sd.suffix and (not sd.suffixCondFunc or sd.suffixCondFunc(v, o)) then
						-- Igual ao PoB: a função pode devolver nil (sem sufixo)
						local suf = sd.suffix
						if type(suf) == "function" then
							suf = suf(v, o)
						end
						if suf then
							txt = txt .. "^x808080 (" .. suf .. ")"
						end
					end
					local casas, suf = formato(sd.fmt)
					t_insert(r, {
						k = prefixo .. sd.stat .. (sd.childStat and ("." .. sd.childStat) or "") .. "|" .. (sd.label or ""),
						r = (sd.color or "^7") .. (sd.label or sd.stat) .. ":",
						v = txt,
						n = v * ((sd.pc or sd.mod) and 100 or 1) - (sd.mod and 100 or 0),
						p = sd.compPercent and true or nil,
						m = sd.lowerIsBetter and true or nil,
						d = casas,
						s = suf,
					})
				end
			elseif sd.label and sd.labelStat and sd.condFunc and sd.condFunc(o) then
				t_insert(r, { k = prefixo .. "lbl|" .. sd.label, r = (sd.color or "^7") .. sd.label .. ":",
					v = "^7" .. tostring(o[sd.labelStat]) .. "%^x808080 (" .. tostring(sd.val) .. ")", n = o[sd.labelStat] })
			elseif #r > 0 and not r[#r].sep then
				t_insert(r, { sep = true })
			end
		end
	end
end

-- A barra lateral de stats do PoB (jogador e, se houver, lacaio), com os avisos dele
function M.stats(build)
	local env = build.calcsTab.mainEnv
	local r = { }
	if not env or not env.player then
		return r
	end
	-- Mensagens da skill principal, como no topo da barra do PoB (linha longa quebrada nos dois-pontos)
	local function mensagens(skill)
		if not skill or not skill.infoMessage then
			return
		end
		if #skill.infoMessage > 40 then
			for parte in string.gmatch(skill.infoMessage, "([^:]+)") do
				t_insert(r, { nota = colorCodes.CUSTOM .. parte })
			end
		else
			t_insert(r, { nota = colorCodes.CUSTOM .. skill.infoMessage })
		end
		if skill.infoMessage2 then
			t_insert(r, { nota = "^8" .. skill.infoMessage2 })
		end
	end
	mensagens(env.player.mainSkill)
	if env.minion then
		t_insert(r, { titulo = "minion" })
		mensagens(env.minion.mainSkill)
		listaDeStats(build, build.minionDisplayStats, env.minion, "Minion:", r)
		t_insert(r, { titulo = "player" })
	end
	local principal = env.player.mainSkill
	if principal and principal.skillFlags and principal.skillFlags.disable then
		t_insert(r, { nota = "^7Skill disabled:" })
		t_insert(r, { nota = "^7" .. tostring(principal.disableReason or "") })
	end
	listaDeStats(build, build.displayStats, env.player, "", r)
	while #r > 0 and r[#r].sep do
		r[#r] = nil
	end
	return r
end

-- Condição do PoB -> opção da aba Configuration que a liga (lida rodando o apply de cada opção numa lista vazia)
local mapaCondicoes

local function mapear()
	if mapaCondicoes then
		return mapaCondicoes
	end
	mapaCondicoes = { jogador = { }, inimigo = { } }
	for _, vd in ipairs(opcoesDeConfig()) do
		if vd.var and vd.apply and (vd.type == "check" or vd.type == "count" or vd.type == "integer" or vd.type == "countAllowZero") then
			local ml, eml = new("ModList"), new("ModList")
			if pcall(vd.apply, vd.type == "check" and true or 1, ml, eml) then
				for _, mod in ipairs(ml) do
					local c = mod.name and mod.name:match("^Condition:(.+)$")
					if c and not mapaCondicoes.jogador[c] then
						mapaCondicoes.jogador[c] = vd
					end
				end
				for _, mod in ipairs(eml) do
					local c = mod.name and mod.name:match("^Condition:(.+)$")
					if c and not mapaCondicoes.inimigo[c] then
						mapaCondicoes.inimigo[c] = vd
					end
				end
			end
		end
		if vd.var and type(vd.ifCond) == "string" and not mapaCondicoes.jogador[vd.ifCond] then
			mapaCondicoes.jogador[vd.ifCond] = vd
		end
		if vd.var and type(vd.ifEnemyCond) == "string" and not mapaCondicoes.inimigo[vd.ifEnemyCond] then
			mapaCondicoes.inimigo[vd.ifEnemyCond] = vd
		end
	end
	return mapaCondicoes
end

M.mapaCondicoes = mapear
M.opcoesDeConfig = opcoesDeConfig

local function semCores(s)
	return (tostring(s or ""):gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""))
end

-- Mods que só valem com Fortify mesmo sem a tag de condição: máximo, duração e efeito de Fortification,
-- "per Fortification" e "while you have at least N Fortification" (MinimumFortification gera Fortify, não depende)
local function dependeDeFortify(mod)
	local nome = mod.name or ""
	if nome:find("Fortif") and nome ~= "MinimumFortification" and nome ~= "Condition:Fortified" then
		return true
	end
	for _, tag in ipairs(mod) do
		if (tag.type == "PerStat" or tag.type == "StatThreshold") and tostring(tag.stat):find("Fortification") then
			return true
		end
		if tag.type == "Condition" and (tag.var == "HaveMaximumFortification" or tag.var == "Fortified") and not tag.neg then
			return true
		end
	end
	return false
end

-- Para cada nodo alocado, as opções da Configuration que algum mod dele usa. Vem das listas que o próprio PoB
-- preenche no cálculo (conditionsUsed, multipliersUsed, perStatsUsed, tagTypesUsed...), as mesmas que decidem
-- quais opções a aba Configuration mostra; cobre condições, cargas, multiplicadores e limites de stat
local camposDeUso = {
	{ campo = "ifCond", lista = "conditionsUsed", estado = function(env, v) return env.player.modDB:GetCondition(v) end },
	{ campo = "ifCondTrue", lista = "conditionsUsed", estado = function(env, v) return env.player.modDB:GetCondition(v) end },
	{ campo = "ifMult", lista = "multipliersUsed", estado = function(env, v) return env.player.modDB:GetMultiplier(v) > 0 end },
	{ campo = "ifStat", lista = "perStatsUsed", estado = function(env, v) return (tonumber(env.player.output[v]) or 0) > 0 end },
	{ campo = "ifTagType", lista = "tagTypesUsed" },
	{ campo = "ifEnemyCond", lista = "enemyConditionsUsed", estado = function(env, v) return env.enemy and env.enemy.modDB:GetCondition(v) end },
	{ campo = "ifEnemyMult", lista = "enemyMultipliersUsed", estado = function(env, v) return env.enemy and env.enemy.modDB:GetMultiplier(v) > 0 end },
	{ campo = "ifEnemyStat", lista = "enemyPerStatsUsed" },
	{ campo = "ifMinionCond", lista = "minionConditionsUsed" },
}

local cacheUso = setmetatable({ }, { __mode = "k" })

local function opcaoLigada(vd, input)
	local v = input[vd.var]
	if v == nil or v == false or v == "" then
		return false
	end
	if vd.type == "list" then
		local item = vd.list and vd.list[vd.defaultIndex or 1]
		return not (item and item.val == v)
	end
	return v ~= 0 or vd.type == "countAllowZero"
end

function M.usoDaConfig(build)
	local env = build.calcsTab.mainEnv
	if not env then
		return { }
	end
	if cacheUso[env] then
		return cacheUso[env]
	end
	local input = build.configTab.input or { }
	local porNodo = { }
	for _, vd in ipairs(opcoesDeConfig()) do
		if vd.var and vd.label and vd.type ~= "text" then
			for _, c in ipairs(camposDeUso) do
				local alvo = vd[c.campo]
				if alvo and env[c.lista] then
					for _, nome in ipairs(type(alvo) == "table" and alvo or { alvo }) do
						local mods = env[c.lista][nome]
						if type(mods) == "table" then
							-- Sem como ler o estado (distância, contagens), vale o padrão do PoB: conta como ligada
							local ok, estado = pcall(function() return c.estado == nil or c.estado(env, nome) end)
							local ativa = opcaoLigada(vd, input) or (ok and estado and true or false)
							for _, mod in ipairs(mods) do
								local id = type(mod) == "table" and tostring(mod.source or ""):match("^Tree:(%d+)")
								if id then
									id = tonumber(id)
									porNodo[id] = porNodo[id] or { }
									porNodo[id][vd.var] = porNodo[id][vd.var] or { var = vd.var, rotulo = semCores(vd.label):gsub(":$", ""), ativa = ativa, condicao = nome }
								end
							end
						end
					end
				end
			end
		end
	end
	cacheUso[env] = porNodo
	return porNodo
end

-- Efeitos do nodo que dependem de uma condição ("while Fortified", "against Chilled enemies"...) e se ela vale agora
function M.condicoesDoNodo(node, build)
	local env = build.calcsTab.mainEnv
	if not env or not node or not node.modList then
		return nil
	end
	local mapa = mapear()
	local r, vistos = { }, { }
	local function adicionar(chave, var, inimigo, negada, ativa, vd)
		if vistos[chave] or (vd and vd.var and vistos["cfg:" .. vd.var]) then
			return
		end
		vistos[chave] = true
		if vd and vd.var then
			vistos["cfg:" .. vd.var] = true
		end
		t_insert(r, {
			condicao = var,
			inimigo = inimigo or nil,
			negada = negada or nil,
			ativa = ativa,
			config = vd and vd.var or nil,
			rotulo = vd and semCores(vd.label) or nil,
		})
	end
	local fortificado = (env.player.output.FortificationStacks or 0) > 0
	-- Primeiro o que o cálculo do PoB registrou para este nodo (vale para qualquer opção da Configuration)
	for _, u in pairs(M.usoDaConfig(build)[node.id] or { }) do
		adicionar("cfg:" .. u.var, u.condicao, false, false, u.ativa, { var = u.var, label = u.rotulo })
	end
	for _, mod in ipairs(node.modList) do
		if dependeDeFortify(mod) then
			adicionar("p:Fortified", "Fortified", false, false, fortificado, mapa.jogador.Fortified)
		end
		for _, tag in ipairs(mod) do
			local inimigo = tag.type == "ActorCondition" and tag.actor == "enemy"
			if (tag.type == "Condition" or inimigo) and not (tag.var == "Fortified" or tag.var == "HaveMaximumFortification") then
				local alvo = inimigo and env.enemy or env.player
				for _, var in ipairs(tag.varList or { tag.var }) do
					local vd = var and (inimigo and mapa.inimigo or mapa.jogador)[var]
					-- Só condições que o usuário controla na aba Configuration (as internas, como "MainHandAttack", confundem)
					if vd and alvo and alvo.modDB then
						local ativa = alvo.modDB:GetCondition(var) and true or false
						if tag.neg then
							ativa = not ativa
						end
						adicionar((inimigo and "e:" or "p:") .. tostring(var) .. (tag.neg and "!" or ""), var, inimigo, tag.neg, ativa, vd)
					end
				end
			end
		end
	end
	return #r > 0 and r or nil
end

-- Linhas do nodo que o PoB não sabe calcular (ele mesmo as marca: sem mods ou com parte não entendida)
function M.naoCalculadas(node)
	local r
	for i, m in ipairs(node and node.mods or { }) do
		-- Linha em branco (separador do PoB) não é efeito
		local texto = node.sd and node.sd[i] and semCores(node.sd[i]):match("^%s*(.-)%s*$")
		if (not m.list or m.extra) and texto and texto ~= "" then
			r = r or { }
			t_insert(r, texto)
		end
	end
	return r
end

-- O que faz a build gerar Fortify: gemas (Fortify Support, "chance to Fortify"...), itens e nodos alocados
local padroesFortify = { "chance to [Ff]ortify", "[Hh]its [Ff]ortify", "[Ff]ortify on", "[Gg]ain [Ff]ortif", "[Yy]ou have [Ff]ortify",
	"[Gg]rants? [Ff]ortify", "[Ff]ortify [Bb]uff", "have %d+ [Ff]ortification" }

local function textoGeraFortify(linha)
	for _, p in ipairs(padroesFortify) do
		if linha:find(p) then
			return true
		end
	end
	return false
end

local function efeitoGeraFortify(ge)
	if not ge then
		return false
	end
	if tostring(ge.id or ""):lower():find("fortify") then
		return true
	end
	for _, s in ipairs(ge.stats or { }) do
		local id = type(s) == "table" and s[1] or s
		if type(id) == "string" and (id:find("to_fortify") or id:find("gain_fortify")) then
			return true
		end
	end
	for _, s in ipairs(ge.constantStats or { }) do
		if type(s[1]) == "string" and (s[1]:find("to_fortify") or s[1]:find("gain_fortify")) then
			return true
		end
	end
	return false
end

function M.fontesFortify(build)
	local r, vistos = { }, { }
	local function add(t)
		if not vistos[t] and #r < 6 then
			vistos[t] = true
			t_insert(r, t)
		end
	end
	for _, grupo in ipairs(build.skillsTab.socketGroupList or { }) do
		if grupo.enabled ~= false then
			for _, gem in ipairs(grupo.gemList or { }) do
				if gem.enabled ~= false and gem.gemData and (efeitoGeraFortify(gem.gemData.grantedEffect) or efeitoGeraFortify(gem.gemData.secondaryGrantedEffect)) then
					add(gem.nameSpec or gem.gemData.name)
				end
			end
		end
	end
	for _, slot in pairs(build.itemsTab.slots or { }) do
		local item = slot.selItemId and slot.selItemId ~= 0 and build.itemsTab.items[slot.selItemId]
		if item and not slot.inactive then
			for _, lista in ipairs({ item.implicitModLines or { }, item.explicitModLines or { } }) do
				for _, l in ipairs(lista) do
					if l.line and textoGeraFortify(semCores(l.line)) then
						add(semCores(item.name))
					end
				end
			end
		end
	end
	for _, node in pairs(build.spec.allocNodes) do
		for _, l in ipairs(node.sd or { }) do
			if textoGeraFortify(l) then
				add(node.dn or node.name)
			end
		end
	end
	return r
end

local function textoDica(vd, tab, build)
	local partes = { }
	if type(vd.tooltip) == "string" then
		t_insert(partes, vd.tooltip)
	elseif type(vd.tooltip) == "function" then
		local ok, t = pcall(vd.tooltip, tab.modList, build)
		if ok and type(t) == "string" then
			t_insert(partes, t)
		end
	end
	return #partes > 0 and semCores(table.concat(partes, "\n")) or nil
end

local function padrao(vd)
	if vd.type == "check" then
		return vd.defaultState or false
	elseif vd.type == "list" then
		local item = vd.list and vd.list[vd.defaultIndex or 1]
		return item and item.val
	end
	return vd.defaultState
end

-- Aba Configuration do PoB: seções e opções visíveis para esta build, com o valor atual
function M.config(build)
	local tab = build.configTab
	local input = tab.input or { }
	local env = build.calcsTab.mainEnv
	local secoes, atual = { }, nil
	local alterados = 0
	for _, vd in ipairs(opcoesDeConfig()) do
		if vd.section then
			atual = { nome = vd.section, opcoes = { } }
			t_insert(secoes, atual)
		elseif vd.var and atual and vd.type ~= "text" then
			local controle = tab.varControls and tab.varControls[vd.var]
			local visivel = true
			if controle then
				local ok, v = pcall(function() return controle:IsShown() end)
				visivel = ok and v and true or false
			end
			local valor = input[vd.var]
			local pad = padrao(vd)
			if valor ~= nil and valor ~= pad and valor ~= false then
				alterados = alterados + 1
			end
			-- Condições que algum item, nodo ou skill da build usa: a opção importa para o cálculo
			local usada = false
			if env then
				for _, campo in ipairs({ { vd.ifCond, env.conditionsUsed }, { vd.ifEnemyCond, env.enemyConditionsUsed }, { vd.ifMinionCond, env.minionConditionsUsed } }) do
					local cond, usados = campo[1], campo[2]
					if cond and usados then
						for _, c in ipairs(type(cond) == "table" and cond or { cond }) do
							if usados[c] then
								usada = true
							end
						end
					end
				end
			end
			local lista
			if vd.type == "list" and vd.list then
				lista = { }
				for _, item in ipairs(vd.list) do
					t_insert(lista, { val = item.val, rotulo = semCores(item.label) })
				end
			end
			t_insert(atual.opcoes, {
				var = vd.var,
				tipo = vd.type,
				rotulo = vd.label or vd.var,
				valor = valor,
				padrao = pad,
				placeholder = tab.placeholder and tab.placeholder[vd.var] or nil,
				lista = lista,
				dica = textoDica(vd, tab, build),
				visivel = visivel,
				usada = usada or nil,
			})
		end
	end
	-- Condições usadas pela build que estão desligadas e têm opção na configuração
	local desligadas, jaListada = { }, { }
	if env then
		local mapa = mapear()
		for _, par in ipairs({ { env.conditionsUsed, env.player, mapa.jogador }, { env.enemyConditionsUsed, env.enemy, mapa.inimigo } }) do
			local usados, ator, m = par[1], par[2], par[3]
			for cond, mods in pairs(usados or { }) do
				local vd = m[cond]
				if vd and ator and ator.modDB and not ator.modDB:GetCondition(cond) then
					local fontes, ja = { }, { }
					for _, mod in ipairs(type(mods) == "table" and mods or { }) do
						local f = mod.source and semCores(mod.source)
						local idArvore = f and tonumber(f:match("^Tree:(%d+)"))
						if idArvore and build.spec.nodes[idArvore] then
							f = build.spec.nodes[idArvore].dn
						elseif f then
							f = f:gsub("^Item:%d+:", ""):gsub("^Skill:", "")
						end
						if f and not ja[f] and #fontes < 3 then
							ja[f] = true
							t_insert(fontes, f)
						end
					end
					if not jaListada[vd.var] then
						jaListada[vd.var] = true
						t_insert(desligadas, { condicao = cond, config = vd.var, tipo = vd.type, rotulo = semCores(vd.label), fontes = fontes })
					end
				end
			end
		end
		-- As outras opções (cargas, multiplicadores...) que algum nodo alocado usa e estão desligadas
		local tiposPorVar = { }
		for _, vd in ipairs(opcoesDeConfig()) do
			if vd.var then
				tiposPorVar[vd.var] = vd.type
			end
		end
		for id, usos in pairs(M.usoDaConfig(build)) do
			local node = build.spec.allocNodes[id]
			if node then
				for var, u in pairs(usos) do
					if not u.ativa then
						local item
						for _, d in ipairs(desligadas) do
							if d.config == var then
								item = d
							end
						end
						if not item then
							item = { condicao = u.condicao, config = var, tipo = tiposPorVar[var], rotulo = u.rotulo, fontes = { } }
							jaListada[var] = true
							t_insert(desligadas, item)
						end
						local nome = tostring(node.dn)
						if #item.fontes < 3 and not table.concat(item.fontes, "|"):find(nome, 1, true) then
							t_insert(item.fontes, nome)
						end
					end
				end
			end
		end
		table.sort(desligadas, function(a, b) return a.rotulo < b.rotulo end)
	end
	-- A build gera Fortify mas a opção está desligada: o PoB não liga sozinho, e tudo que depende dele vale zero
	local ligado = input.buffFortification == true or (env and (env.player.output.FortificationStacks or 0) > 0) or false
	local fontesFortify = M.fontesFortify(build)
	if not ligado and #fontesFortify > 0 and not jaListada.buffFortification then
		t_insert(desligadas, 1, { condicao = "Fortified", config = "buffFortification", tipo = "check", rotulo = "Are you Fortified?", fontes = fontesFortify })
	end
	return { secoes = secoes, alterados = alterados, desligadas = desligadas,
		fortify = { fontes = fontesFortify, ligado = ligado } }
end

-- Muda uma opção como o controle da aba Configuration faz
function M.definirConfig(build, var, valor)
	local tab = build.configTab
	local set = tab.configSets and tab.configSets[tab.activeConfigSetId]
	local input = set and set.input or tab.input
	if valor == "" then
		valor = nil
	end
	input[var] = valor
	tab:BuildModList()
	build.buildFlag = true
end

-- Aba Calcs do PoB: cada seção visível, com as linhas e células formatadas pelo próprio PoB
function M.calculos(build)
	local tab = build.calcsTab
	local r = { }
	if not tab.sectionList then
		return r
	end
	-- A aba Calcs do PoB segue o grupo escolhido nela; aqui vale a skill principal da barra lateral.
	-- A escolha salva na build volta ao que era logo depois do cálculo.
	local antes = tab.input.skill_number
	tab.input.skill_number = build.mainSocketGroup or antes
	local ok, env = pcall(tab.calcs.buildOutput, build, "CALCS")
	tab.input.skill_number = antes
	if not ok or not env then
		env = tab.calcsEnv
	end
	if not env then
		return r
	end
	local actor = env.player
	for _, sec in ipairs(tab.sectionList) do
		if tab:CheckFlag(sec, actor, actor) then
			local s = { id = sec.id, grupo = sec.group, cor = type(sec.colour) == "string" and sec.colour or nil, largura = sec.widthCols, partes = { } }
			for _, sub in ipairs(sec.subSection) do
				local parte = { rotulo = sub.label, linhas = { } }
				if sub.data.extra then
					local ok, t = pcall(formatCalcStr, sub.data.extra, actor)
					parte.extra = ok and t or nil
				end
				for _, row in ipairs(sub.data) do
					if tab:CheckFlag(row, actor, actor) then
						local linha = { rotulo = row.label, cor = row.color, celulas = { } }
						for _, col in ipairs(row) do
							local txt = ""
							if col.format and tab:CheckFlag(col, actor, actor) then
								local ok, t = pcall(formatCalcStr, col.format, actor, col)
								txt = ok and t or ""
							end
							t_insert(linha.celulas, txt)
						end
						local cheia = false
						for _, c in ipairs(linha.celulas) do
							if c:gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", ""):match("%S") then
								cheia = true
							end
						end
						if cheia then
							t_insert(parte.linhas, linha)
						end
					end
				end
				if #parte.linhas > 0 or (parte.extra and parte.extra ~= "") then
					t_insert(s.partes, parte)
				end
			end
			if #s.partes > 0 then
				t_insert(r, s)
			end
		end
	end
	return r
end

return M
