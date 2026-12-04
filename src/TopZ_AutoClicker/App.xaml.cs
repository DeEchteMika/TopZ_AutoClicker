using System.Windows;
using System.Windows.Threading;

namespace TopZ_AutoClicker;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            "Something went wrong:\n\n" + e.Exception.Message +
            "\n\nThe app keeps running. If this happens again, please report it on GitHub.",
            "TopZ AutoClicker", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
