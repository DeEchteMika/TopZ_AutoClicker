using System.Windows;
using System.Windows.Threading;
using TopZ_AutoClicker.Core;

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
        // WPF wraps errors in general ones ("Exception has been thrown by the target of an
        // invocation"), so show the error that started it.
        var cause = e.Exception.GetBaseException();
        var details = $"{cause.Message}\n({cause.GetType().Name} in {cause.TargetSite?.DeclaringType?.Name}.{cause.TargetSite?.Name}, {AppInfo.VersionText})";
        e.Handled = true;

        if (Current.MainWindow is not { IsLoaded: true })
        {
            // Without a window the app would keep running invisibly: close it instead.
            MessageBox.Show(
                "TopZ AutoClicker couldn't start:\n\n" + details + "\n\nPlease report this on GitHub.",
                "TopZ AutoClicker", MessageBoxButton.OK, MessageBoxImage.Error);
            Environment.Exit(1);
        }

        MessageBox.Show(
            "Something went wrong:\n\n" + details +
            "\n\nThe app keeps running. If this happens again, please report it on GitHub.",
            "TopZ AutoClicker", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
