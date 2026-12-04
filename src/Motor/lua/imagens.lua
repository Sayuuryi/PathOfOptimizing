-- Handles de imagem do SimpleGraphic: guardam o arquivo e leem largura e altura do cabeçalho (só leitura)
---@diagnostic disable: lowercase-global

local function u16be(s, i) return s:byte(i) * 256 + s:byte(i + 1) end
local function u32be(s, i) return ((s:byte(i) * 256 + s:byte(i + 1)) * 256 + s:byte(i + 2)) * 256 + s:byte(i + 3) end
local function u24le(s, i) return s:byte(i) + s:byte(i + 1) * 256 + s:byte(i + 2) * 65536 end

local function tamanhoImagem(caminho)
	local f = io.open(caminho, "rb")
	if not f then
		return nil
	end
	local cab = f:read(64) or ""
	if cab:sub(1, 8) == "\137PNG\r\n\26\n" then
		f:close()
		return u32be(cab, 17), u32be(cab, 21)
	end
	if cab:sub(1, 4) == "RIFF" and cab:sub(9, 12) == "WEBP" then
		f:close()
		local tipo = cab:sub(13, 16)
		if tipo == "VP8X" then
			return u24le(cab, 25) + 1, u24le(cab, 28) + 1
		elseif tipo == "VP8 " then
			return (cab:byte(27) + cab:byte(28) * 256) % 16384, (cab:byte(29) + cab:byte(30) * 256) % 16384
		elseif tipo == "VP8L" then
			local b1, b2, b3, b4 = cab:byte(22, 25)
			return 1 + b1 + (b2 % 64) * 256, 1 + math.floor(b2 / 64) + b3 * 4 + (b4 % 16) * 1024
		end
		return nil
	end
	if cab:sub(1, 2) == "\255\216" then
		f:seek("set", 2)
		while true do
			local m = f:read(4)
			if not m or #m < 4 or m:byte(1) ~= 255 then break end
			local marca, tam = m:byte(2), u16be(m, 3)
			if marca >= 0xC0 and marca <= 0xCF and marca ~= 0xC4 and marca ~= 0xC8 and marca ~= 0xCC then
				local d = f:read(5)
				f:close()
				return u16be(d, 4), u16be(d, 2)
			end
			f:seek("cur", tam - 2)
		end
	end
	f:close()
	return nil
end

local classeImagem = { }
classeImagem.__index = classeImagem

imagensCarregadas = { }

function NewImageHandle()
	return setmetatable({ }, classeImagem)
end

function classeImagem:Load(arquivo, ...)
	local caminho = tostring(arquivo):gsub("\\", "/")
	if not caminho:match("^%a:/") and not caminho:match("^/") then
		caminho = POB_DIR .. "/" .. caminho
	end
	self.caminho = caminho
	self.largura, self.altura = tamanhoImagem(caminho)
	self.valid = self.largura ~= nil
	if self.valid and not imagensCarregadas[caminho] then
		imagensCarregadas[caminho] = true
	end
end

function classeImagem:LoadArtRectangle() end
function classeImagem:LoadArtArcBand() end
function classeImagem:Unload() self.valid = false end
function classeImagem:IsValid() return self.valid end
function classeImagem:IsLoading() return false end
function classeImagem:SetLoadingPriority() end
function classeImagem:ImageSize()
	return self.largura or 1, self.altura or 1
end
