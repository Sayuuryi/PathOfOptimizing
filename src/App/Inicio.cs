using System.Globalization;
using System.IO;
using System.Reflection;

namespace Otimizador.App;

// Entrada do .exe único: sem argumento abre a janela; com --motor roda o motor de cálculo (Motor.dll embutido)
public static class Inicio
{
    public const string ArgMotor = "--motor";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == ArgMotor)
        {
            // Mesmo comportamento do Motor.exe sozinho (InvariantGlobalization)
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var entrada = Assembly.Load("Motor").EntryPoint ?? throw new InvalidOperationException("Motor sem ponto de entrada.");
            return entrada.Invoke(null, [args[1..]]) is int codigo ? codigo : 0;
        }
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    // Copia os scripts do motor embutidos no .exe; só reescreve o que mudou
    public static string ExtrairScripts()
    {
        var pasta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OtimizadorArvorePoE", "motor");
        Directory.CreateDirectory(pasta);
        var asm = typeof(Inicio).Assembly;
        foreach (var nome in asm.GetManifestResourceNames().Where(n => n.StartsWith("lua/", StringComparison.Ordinal)))
        {
            using var fonte = asm.GetManifestResourceStream(nome)!;
            using var mem = new MemoryStream();
            fonte.CopyTo(mem);
            var bytes = mem.ToArray();
            var destino = Path.Combine(pasta, nome[4..]);
            if (File.Exists(destino) && File.ReadAllBytes(destino).AsSpan().SequenceEqual(bytes)) continue;
            File.WriteAllBytes(destino, bytes);
        }
        return pasta;
    }
}
