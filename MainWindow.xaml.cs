using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using WinBurnLab.Models;
using WinBurnLab.Services;
using WinBurnLab.ViewModels;
using WinBurnLab.Views;

namespace WinBurnLab;

public partial class MainWindow : Window
{
    private readonly IHardwareMonitorService? _monitorService;
    private readonly MainViewModel _viewModel;
    private readonly bool _manageMonitorLifecycle;
    private bool _shutdownTimedOut;

    public MainWindow()
    {
        InitializeComponent();

        _manageMonitorLifecycle = true;
        _monitorService = new HardwareMonitorService();
        ICpuStressService cpuStressService = new CpuStressService();
        IGpuStressService gpuStressService = new GpuStressService();
        IRamStressService ramStressService = new RamStressService();

        _viewModel = new MainViewModel(
            _monitorService,
            cpuStressService,
            gpuStressService,
            ramStressService,
            uiDispatcher: RunOnUiThread,
            confirmDialog: ShowConfirmDialog,
            alertDialog: ShowAlertDialog,
            showSummary: ShowSummaryDialog,
            openHelp: ShowHelpDialog,
            openUrl: OpenExternalUrl);

        DataContext = _viewModel;
        _monitorService.Start();
    }

    internal MainWindow(MainViewModel viewModel, bool manageMonitorLifecycle = false)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _manageMonitorLifecycle = manageMonitorLifecycle;
        DataContext = _viewModel;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_manageMonitorLifecycle)
        {
            _shutdownTimedOut = !_viewModel.Shutdown();
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (_manageMonitorLifecycle && _shutdownTimedOut)
        {
            Environment.Exit(0);
        }
    }

    private void RunOnUiThread(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.BeginInvoke(action);
        }
    }

    private bool ShowConfirmDialog(string title, string message)
    {
        var result = MessageBox.Show(
            this,
            message,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    private void ShowAlertDialog(string title, string message)
    {
        MessageBox.Show(
            this,
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void ShowSummaryDialog(TestRunSummary summary)
    {
        var dialog = new SummaryWindow(summary)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void ShowHelpDialog()
    {
        var dialog = new HelpWindow(OpenExternalUrl)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"無法開啟外部連結，請手動前往：\n{url}\n\n錯誤訊息：{ex.Message}",
                "開啟連結失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
