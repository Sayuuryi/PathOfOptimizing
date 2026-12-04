-- Roda o desenho da árvore do próprio PoB (PassiveTreeView:Draw) e grava as chamadas para o app repetir
---@diagnostic disable: lowercase-global

local t_insert = table.insert

local M = { }

local gravacao
local cor = { 1, 1, 1, 1 }
local camada, subCamada = 0, 0

-- Mesmas cores de ^0..^9 do SimpleGraphic
local CORES_DIGITO = {
	["0"] = { 0, 0, 0 }, ["1"] = { 1, 0, 0 }, ["2"] = { 0, 1, 0 }, ["3"] = { 0, 0, 1 }, ["4"] = { 1, 1, 0 },
	["5"] = { 1, 0, 1 }, ["6"] = { 0, 1, 1 }, ["7"] = { 1, 1, 1 }, ["8"] = { 0.7, 0.7, 0.7 }, ["9"] = { 0.4, 0.4, 0.4 },
}

local function corDeTexto(s)
	local hex = s:match("^%^x(%x%x%x%x%x%x)")
	if hex then
		return { tonumber(hex:sub(1, 2), 16) / 255, tonumber(hex:sub(3, 4), 16) / 255, tonumber(hex:sub(5, 6), 16) / 255, 1 }
	end
	local d = CORES_DIGITO[s:match("^%^(%d)") or ""]
	if d then
		return { d[1], d[2], d[3], 1 }
	end
end

local function indiceImagem(h)
	if not h or not h.caminho then
		return 0
	end
	local i = gravacao.indices[h.caminho]
	if not i then
		t_insert(gravacao.imagens, h.caminho)
		i = #gravacao.imagens
		gravacao.indices[h.caminho] = i
	end
	return i
end

local function registrar(cmd)
	cmd.c = { cor[1], cor[2], cor[3], cor[4] }
	cmd.k = camada
	cmd.s = subCamada
	cmd.n = #gravacao.cmds + 1
	t_insert(gravacao.cmds, cmd)
end

function SetDrawLayer(l, s)
	if l ~= nil then
		camada = l
	end
	subCamada = s or 0
end

function SetDrawColor(r, g, b, a)
	if type(r) == "string" then
		cor = corDeTexto(r) or cor
	else
		cor = { r or 1, g or 1, b or 1, a or 1 }
	end
end

function DrawImage(h, x, y, w, hh, u1, v1, u2, v2)
	if not gravacao then return end
	registrar({ t = "i", i = indiceImagem(h), p = { x, y, w, hh }, uv = { u1 or 0, v1 or 0, u2 or 1, v2 or 1 } })
end

function DrawImageQuad(h, x1, y1, x2, y2, x3, y3, x4, y4, s1, t1, s2, t2, s3, t3, s4, t4)
	if not gravacao then return end
	if type(s1) ~= "number" then
		s1, t1, s2, t2, s3, t3, s4, t4 = 0, 0, 1, 0, 1, 1, 0, 1
	end
	registrar({ t = "q", i = indiceImagem(h), p = { x1, y1, x2, y2, x3, y3, x4, y4 }, uv = { s1, t1, s2, t2, s3, t3, s4, t4 } })
end

function DrawString(x, y, align, altura, fonte, texto)
	if not gravacao then return end
	registrar({ t = "s", p = { x, y }, a = align, h = altura, f = fonte, x = tostring(texto) })
end

-- Desenha a árvore inteira em escala 1 (1 unidade da árvore = 1 unidade de tela), sem mouse em cima
function M.desenhar(build, comparar)
	local viewer = build.treeTab.viewer
	local tree = build.spec.tree
	local lado = tree.size
	local zoomLevel, zoom, zoomX, zoomY = viewer.zoomLevel, viewer.zoom, viewer.zoomX, viewer.zoomY
	local compareAntes = viewer.compareSpec
	local cursorOriginal = GetCursorPos
	viewer.zoomLevel, viewer.zoom, viewer.zoomX, viewer.zoomY = 0, 1, 0, 0
	viewer.compareSpec = comparar
	GetCursorPos = function() return -1e7, -1e7 end
	gravacao = { cmds = { }, imagens = { }, indices = { } }
	cor, camada, subCamada = { 1, 1, 1, 1 }, 0, 0
	local ok, erro = pcall(viewer.Draw, viewer, build, { x = 0, y = 0, width = lado, height = lado }, { })
	local resultado = gravacao
	gravacao = nil
	GetCursorPos = cursorOriginal
	viewer.zoomLevel, viewer.zoom, viewer.zoomX, viewer.zoomY = zoomLevel, zoom, zoomX, zoomY
	viewer.compareSpec = compareAntes
	if not ok then
		error(erro, 0)
	end
	-- O SimpleGraphic desenha por camada e subcamada, mantendo a ordem dentro de cada uma
	table.sort(resultado.cmds, function(a, b)
		if a.k ~= b.k then return a.k < b.k end
		if a.s ~= b.s then return a.s < b.s end
		return a.n < b.n
	end)
	-- L = número da camada (k, s) em ordem; o app separa por região sem trocar a ordem entre camadas
	local camadaAtual, l = nil, 0
	for _, c in ipairs(resultado.cmds) do
		local chave = c.k * 1000 + c.s
		if chave ~= camadaAtual then
			camadaAtual, l = chave, l + 1
		end
		c.L = l
		c.n, c.k, c.s = nil, nil, nil
	end
	return { lado = lado, imagens = resultado.imagens, cmds = resultado.cmds }
end

return M
