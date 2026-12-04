-- PoB sem interface, no esquema do HeadlessWrapper.lua; MOTOR_DIR, POB_DIR e USER_DIR vêm do C#
---@diagnostic disable: lowercase-global

package.path = POB_DIR .. "/lua/?.lua;" .. POB_DIR .. "/lua/?/init.lua;" .. MOTOR_DIR .. "/?.lua;" .. package.path
package.cpath = POB_DIR .. "/?.dll;" .. package.cpath

__callbackTable__ = { }
arg = { }
dofile(MOTOR_DIR .. "/_SimpleGraphic.def.lua")

function runCallback(name, ...)
	if __callbackTable__[name] then
		return __callbackTable__[name](...)
	elseif __mainObject__ and __mainObject__[name] then
		return __mainObject__[name](__mainObject__, ...)
	end
end

-- O SimpleGraphic implementa estas em C; aqui ficam com o C#
function Inflate(data) return __host_inflate(data) end
function Deflate(data, isGzip) return __host_deflate(data, isGzip) end
function GetTime() return __host_tempo() end
function GetScriptPath() return POB_DIR end
function GetRuntimePath() return POB_DIR end
function GetUserPath() return USER_DIR end
function GetWorkDir() return POB_DIR end
function GetScreenSize() return 1920, 1080 end
function ConPrintf(fmt, ...) __host_log(string.format(fmt, ...)) end
function print(...)
	local partes = { }
	for i = 1, select("#", ...) do
		partes[i] = tostring((select(i, ...)))
	end
	__host_log(table.concat(partes, "\t"))
end

-- A instalação do PoB é só leitura: o motor nunca grava, apaga ou renomeia fora de USER_DIR
local function normalizar(caminho)
	local c = tostring(caminho):gsub("\\", "/"):lower()
	if not c:match("^%a:/") and not c:match("^/") then
		c = POB_DIR:gsub("\\", "/"):lower() .. "/" .. c
	end
	c = c:gsub("/%./", "/"):gsub("//+", "/")
	return c
end
local raizUsuario = normalizar(USER_DIR):gsub("/$", "") .. "/"
local function podeGravar(caminho)
	local c = normalizar(caminho)
	return not c:find("/%.%./") and c:sub(1, #raizUsuario) == raizUsuario
end

gravacoesBloqueadas = { }
local function bloquear(acao, caminho)
	table.insert(gravacoesBloqueadas, acao .. ": " .. tostring(caminho))
	__host_log("Bloqueado (" .. acao .. ") na pasta do PoB: " .. tostring(caminho))
end

-- Arquivo falso que aceita tudo e não grava nada
local descarte = { }
descarte.__index = descarte
function descarte:write() return self end
function descarte:flush() return self end
function descarte:close() return true end
function descarte:seek() return 0 end
function descarte:setvbuf() return true end
function descarte:read() return nil end
function descarte:lines() return function() end end

local ioOpenOriginal = io.open
function io.open(caminho, modo)
	if modo and modo:find("[wa+]") and not podeGravar(caminho) then
		bloquear("gravar", caminho)
		return setmetatable({ }, descarte)
	end
	return ioOpenOriginal(caminho, modo)
end
local osRemoveOriginal, osRenameOriginal = os.remove, os.rename
function os.remove(caminho)
	if not podeGravar(caminho) then
		bloquear("apagar", caminho)
		return nil, "bloqueado"
	end
	return osRemoveOriginal(caminho)
end
function os.rename(de, para)
	if not podeGravar(de) or not podeGravar(para) then
		bloquear("renomear", de)
		return nil, "bloqueado"
	end
	return osRenameOriginal(de, para)
end
io.output = function() error("io.output não é permitido no motor", 2) end

-- Imagens com o tamanho real do arquivo, para o PoB calcular os recortes como na janela dele
dofile(MOTOR_DIR .. "/imagens.lua")

local requireOriginal = require
function require(name)
	-- O motor não baixa nada pelo PoB; downloads ficam com o app.
	if name == "lcurl.safe" then
		return
	end
	return requireOriginal(name)
end

dofile("Launch.lua")

-- Nunca procurar atualização nem gravar configurações na instalação do usuário.
launch.CheckForUpdate = function() end

runCallback("OnInit")
if launch.promptMsg then
	error(launch.promptMsg)
end

-- O PoB carrega a base de itens únicos ao longo de vários quadros.
local quadros = 0
repeat
	runCallback("OnFrame")
	quadros = quadros + 1
until (not next(launch.main.onFrameFuncs or { })) or quadros > 500
if launch.promptMsg then
	error(launch.promptMsg)
end

-- Impede que o PoB grave Settings.xml ao sair.
launch.main.SaveSettings = function() end

dofile(MOTOR_DIR .. "/api.lua")
