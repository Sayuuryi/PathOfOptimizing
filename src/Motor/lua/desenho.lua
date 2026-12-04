-- Roda o desenho da árvore do próprio PoB (PassiveTreeView:Draw) e grava as chamadas para o app repetir
---@diagnostic disable: lowercase-global

local t_insert = table.insert
local t_concat = table.concat
local m_floor = math.floor

local M = { }

local gravacao
-- Índice de cada imagem fixo entre desenhos: linha que não mudou sai igual e o app reaproveita o pedaço
local imagens, indices = { }, { }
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
	local i = indices[h.caminho]
	if not i then
		t_insert(imagens, h.caminho)
		i = #imagens
		indices[h.caminho] = i
	end
	return i
end

-- Lado da região em que o app separa o desenho (o mesmo LadoRegiao do ArvoreView)
local LADO_REGIAO = 2048
local s_format = string.format

-- Uma linha "rx ry tipo imagem r g b a números..." por chamada, guardada na lista da camada e subcamada
-- (o SimpleGraphic desenha por camada e, dentro dela, na ordem das chamadas); rx ry = região do centro
local function registrar(linha)
	local chave = camada * 1000 + subCamada
	local lista = gravacao[chave]
	if not lista then
		lista = { }
		gravacao[chave] = lista
	end
	lista[#lista + 1] = linha
end

-- Um string.format por chamada: posição com 7 dígitos, textura com 6 e cor com 4
local FMT_I = "%d %d i %d %.4g %.4g %.4g %.4g %.7g %.7g %.7g %.7g %.6g %.6g %.6g %.6g"
local FMT_Q = "%d %d q %d %.4g %.4g %.4g %.4g %.7g %.7g %.7g %.7g %.7g %.7g %.7g %.7g %.6g %.6g %.6g %.6g %.6g %.6g %.6g %.6g"
local FMT_S = "%d %d s 0 %.4g %.4g %.4g %.4g %.7g %.7g %.7g %s %s %s"

local function regiao(v)
	return m_floor(v / LADO_REGIAO)
end

-- Texto já escapado para JSON: a lista de linhas vai pronta, sem o dkjson percorrer tudo de novo
local ESCAPES = { ['"'] = '\\"', ['\\'] = '\\\\' }
local function textoJson(texto)
	return (tostring(texto):gsub('[%c"\\]', function(ch)
		return ESCAPES[ch] or " "
	end))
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
	x, y, w, hh = x or 0, y or 0, w or 0, hh or 0
	registrar(s_format(FMT_I, regiao(x + w / 2), regiao(y + hh / 2), indiceImagem(h), cor[1], cor[2], cor[3], cor[4],
		x, y, w, hh, u1 or 0, v1 or 0, u2 or 1, v2 or 1))
end

function DrawImageQuad(h, x1, y1, x2, y2, x3, y3, x4, y4, s1, t1, s2, t2, s3, t3, s4, t4)
	if not gravacao then return end
	if type(s1) ~= "number" then
		s1, t1, s2, t2, s3, t3, s4, t4 = 0, 0, 1, 0, 1, 1, 0, 1
	end
	registrar(s_format(FMT_Q, regiao((x1 + x2 + x3 + x4) / 4), regiao((y1 + y2 + y3 + y4) / 4), indiceImagem(h), cor[1], cor[2], cor[3], cor[4],
		x1, y1, x2, y2, x3, y3, x4, y4, s1, t1, s2, t2, s3, t3, s4, t4))
end

function DrawString(x, y, align, altura, fonte, texto)
	if not gravacao then return end
	-- Texto por último na linha, sem quebras (pode ter espaços)
	x, y = x or 0, y or 0
	registrar(s_format(FMT_S, regiao(x), regiao(y), cor[1], cor[2], cor[3], cor[4], x, y, altura or 16,
		tostring(align or "LEFT"), tostring(fonte or "VAR"), textoJson(texto)))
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
	gravacao = { }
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
	-- L = número da camada (k, s) em ordem, no começo da linha; o app separa por região sem trocar a ordem entre camadas
	local chaves = { }
	for chave in pairs(resultado) do
		chaves[#chaves + 1] = chave
	end
	table.sort(chaves)
	local linhas = { }
	for l, chave in ipairs(chaves) do
		local prefixo = l .. " "
		for _, linha in ipairs(resultado[chave]) do
			linhas[#linhas + 1] = prefixo .. linha
		end
	end
	return { lado = lado, imagens = imagens, linhas = setmetatable({ }, { __tojson = function()
		return '"' .. t_concat(linhas, "\\n") .. '"'
	end }) }
end

return M
