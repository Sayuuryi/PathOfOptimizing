using System.Windows;
using System.Windows.Threading;

namespace Otimizador.App;

public partial class App : Application
{
    // Último recurso: um erro não previsto vira aviso em vez de fechar o app
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += ErroNaoTratado;
        base.OnStartup(e);
    }

    private static void ErroNaoTratado(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Erro inesperado", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
