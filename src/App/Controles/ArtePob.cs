using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Otimizador.App.Controles;

// Imagens originais do PoB instalado (só leitura): recorte e cor iguais aos pedidos pelo desenho do PoB
internal static class ArtePob
{
    private static readonly Dictionary<string, BitmapSource?> Arquivos = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(string, Int32Rect, uint), BitmapSource?> Recortes = new();
    // A árvore é montada fora da thread da tela; os caches são compartilhados
    private static readonly object Trava = new();

    public static BitmapSource? Arquivo(string caminho)
    {
        lock (Trava) return ArquivoSemTrava(caminho);
    }

    private static BitmapSource? ArquivoSemTrava(string caminho)
    {
        if (Arquivos.TryGetValue(caminho, out var pronto)) return pronto;
        BitmapSource? bmp = null;
        try
        {
            // FileShare.ReadWrite para não atrapalhar o PoB se ele estiver aberto
            using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.None);
            // Uma cópia só, já no formato de desenho: o decodificador e o arquivo são soltos aqui
            var conv = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Pbgra32, null, 0);
            var passo = conv.PixelWidth * 4;
            var px = new byte[passo * conv.PixelHeight];
            conv.CopyPixels(px, passo, 0);
            bmp = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, passo);
            bmp.Freeze();
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or ArgumentException)
        {
            // Sem codec (ex.: WebP) ou arquivo faltando: esse pedaço não aparece
        }
        Arquivos[caminho] = bmp;
        return bmp;
    }

    // Pedaço da imagem com a cor do SetDrawColor do PoB multiplicada, como o SimpleGraphic faz
    public static BitmapSource? Recorte(string caminho, Int32Rect r, Color cor)
    {
        lock (Trava) return RecorteSemTrava(caminho, r, cor);
    }

    private static BitmapSource? RecorteSemTrava(string caminho, Int32Rect r, Color cor)
    {
        var chave = (caminho, r, (uint)(cor.R << 16 | cor.G << 8 | cor.B));
        if (Recortes.TryGetValue(chave, out var pronto)) return pronto;
        BitmapSource? img = null;
        var fonte = ArquivoSemTrava(caminho);
        if (fonte is not null && r.Width > 0 && r.Height > 0 && r.X >= 0 && r.Y >= 0
            && r.X + r.Width <= fonte.PixelWidth && r.Y + r.Height <= fonte.PixelHeight)
        {
            BitmapSource b = new CroppedBitmap(fonte, r);
            if (cor.R != 255 || cor.G != 255 || cor.B != 255)
                b = Tingir(b, cor);
            b.Freeze();
            img = b;
        }
        Recortes[chave] = img;
        return img;
    }

    private static BitmapSource Tingir(BitmapSource b, Color cor)
    {
        var passo = b.PixelWidth * 4;
        var px = new byte[passo * b.PixelHeight];
        b.CopyPixels(px, passo, 0);
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = (byte)(px[i] * cor.B / 255);
            px[i + 1] = (byte)(px[i + 1] * cor.G / 255);
            px[i + 2] = (byte)(px[i + 2] * cor.R / 255);
        }
        return BitmapSource.Create(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, passo);
    }
}
