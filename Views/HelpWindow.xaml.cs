using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using WinBurnLab.Models;

namespace WinBurnLab.Views;

public partial class HelpWindow : Window
{
    private readonly Action<string> _openUrl;
    private readonly DispatcherTimer _copyResetTimer;

    public HelpWindow()
        : this(null)
    {
    }

    public HelpWindow(Action<string>? openUrl)
    {
        InitializeComponent();

        _openUrl = openUrl ?? OpenExternalUrl;
        SubtitleTextBlock.Text = $"v{AppInfo.Version}  ·  {AppInfo.AuthorCredit}";
        AuthorCreditTextBlock.Text = AppInfo.AuthorCredit;
        GitHubLinkButton.Content = AppInfo.GitHubUrl;

        _copyResetTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _copyResetTimer.Tick += (_, _) =>
        {
            _copyResetTimer.Stop();
            CopyUrlButton.Content = "複製網址";
        };

        Closed += (_, _) => _copyResetTimer.Stop();
    }

    private void OnOpenGitHubClick(object sender, RoutedEventArgs e)
    {
        _openUrl(AppInfo.GitHubUrl);
    }

    private void OnCopyUrlClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(AppInfo.GitHubUrl);
            CopyUrlButton.Content = "已複製！";
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"無法複製網址到剪貼簿：{ex.Message}",
                "複製失敗",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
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
