using System.Windows;
using System.Windows.Threading;

namespace WinBurnLab;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"應用程式發生未預期的錯誤：\n\n{e.Exception.Message}",
            "WinBurnLab 錯誤",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        string detail = e.ExceptionObject is Exception ex
            ? ex.Message
            : e.ExceptionObject?.ToString() ?? "未知錯誤";

        MessageBox.Show(
            $"背景執行緒發生未預期的嚴重錯誤：\n\n{detail}",
            "WinBurnLab 嚴重錯誤",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
