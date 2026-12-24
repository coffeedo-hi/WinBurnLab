using System.Windows;
using System.Windows.Media;
using WinBurnLab.Models;
using WinBurnLab.ViewModels;

namespace WinBurnLab.Views;

public partial class SummaryWindow : Window
{
    public SummaryWindow(TestRunSummary summary)
    {
        InitializeComponent();
        DataContext = new SummaryDisplayModel(summary);
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private sealed class SummaryDisplayModel
    {
        private static readonly SolidColorBrush InactiveBg = Freeze(new SolidColorBrush(Color.FromRgb(0x1C, 0x21, 0x28)));
        private static readonly SolidColorBrush InactiveBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x2A, 0x31, 0x3C)));
        private static readonly SolidColorBrush InactiveFg = Freeze(new SolidColorBrush(Color.FromRgb(0x6E, 0x76, 0x81)));

        private static readonly SolidColorBrush CpuBg = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0x38, 0xBD, 0xF8)));
        private static readonly SolidColorBrush CpuFg = Freeze(new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)));

        private static readonly SolidColorBrush GpuBg = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0xFB, 0x92, 0x3C)));
        private static readonly SolidColorBrush GpuFg = Freeze(new SolidColorBrush(Color.FromRgb(0xFB, 0x92, 0x3C)));

        private static readonly SolidColorBrush RamBg = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0xA7, 0x8B, 0xFA)));
        private static readonly SolidColorBrush RamFg = Freeze(new SolidColorBrush(Color.FromRgb(0xA7, 0x8B, 0xFA)));

        public SummaryDisplayModel(TestRunSummary summary)
        {
            StopReason = summary.StopReason;
            Tone = summary.StopReason switch
            {
                "測試完成" => StatusTone.Success,
                "已觸發過熱保護" or "已觸發記憶體錯誤停止" or "已觸發 SSD 健康異常停止" or "已觸發 HDD 健康異常停止" or "已緊急停止" => StatusTone.Danger,
                _ => StatusTone.Warning
            };

            ElapsedText = summary.Elapsed.TotalHours >= 1.0
                ? $"{(int)summary.Elapsed.TotalHours:D2}:{summary.Elapsed.Minutes:D2}:{summary.Elapsed.Seconds:D2}"
                : $"{summary.Elapsed.Minutes:D2}:{summary.Elapsed.Seconds:D2}";

            PeakCpuTempText = summary.PeakCpuTempC.HasValue ? $"{summary.PeakCpuTempC.Value:F1}°C" : "N/A";
            PeakCpuPowerText = summary.PeakCpuPowerW.HasValue ? $"{summary.PeakCpuPowerW.Value:F1} W" : "N/A";
            PeakGpuTempText = summary.PeakGpuTempC.HasValue ? $"{summary.PeakGpuTempC.Value:F1}°C" : "N/A";
            PeakGpuPowerText = summary.PeakGpuPowerW.HasValue ? $"{summary.PeakGpuPowerW.Value:F1} W" : "N/A";
            PeakSsdTempText = summary.PeakSsdTempC.HasValue ? $"{summary.PeakSsdTempC.Value:F1}°C" : "N/A";
            PeakHddTempText = summary.PeakHddTempC.HasValue ? $"{summary.PeakHddTempC.Value:F1}°C" : "N/A";
            SsdHealthSummaryText = string.IsNullOrWhiteSpace(summary.SsdHealthSummaryText)
                ? "無磁碟資訊"
                : summary.SsdHealthSummaryText;

            RamErrors = summary.RamErrors;
            RamResultText = !summary.RanRam
                ? "未執行記憶體測試"
                : summary.RamErrors > 0
                    ? "偵測到資料不一致，建議檢查記憶體超頻或硬體狀態"
                    : "驗證通過，無位元錯誤";

            CpuBadgeBg = summary.RanCpu ? CpuBg : InactiveBg;
            CpuBadgeBorder = summary.RanCpu ? CpuFg : InactiveBorder;
            CpuBadgeFg = summary.RanCpu ? CpuFg : InactiveFg;

            GpuBadgeBg = summary.RanGpu ? GpuBg : InactiveBg;
            GpuBadgeBorder = summary.RanGpu ? GpuFg : InactiveBorder;
            GpuBadgeFg = summary.RanGpu ? GpuFg : InactiveFg;

            RamBadgeBg = summary.RanRam ? RamBg : InactiveBg;
            RamBadgeBorder = summary.RanRam ? RamFg : InactiveBorder;
            RamBadgeFg = summary.RanRam ? RamFg : InactiveFg;

            StopReasonDetail = summary.StopReason switch
            {
                "測試完成" => "所有排定測試項目已順利完成，硬體已停止負載並釋放測試資源。",
                "已觸發過熱保護" => "監測到溫度達到設定上限，系統已強制中斷所有壓力測試以保護硬體。",
                "已觸發記憶體錯誤停止" => "RAM 壓力驗證偵測到錯誤位元，已立即停止所有測試以保留狀態。",
                "已觸發 SSD 健康異常停止" => "偵測到 SSD 進入危險健康狀態，系統已立即停止所有壓力測試以保護資料安全。",
                "已觸發 HDD 健康異常停止" => "偵測到 HDD 進入危險健康狀態，系統已立即停止所有壓力測試以保護資料安全。",
                "已緊急停止" => "使用者觸發緊急停止，已立即取消所有壓力執行緒並釋放資源。",
                _ => $"停止原因：{summary.StopReason}。所有測試工作已停止並釋放資源。"
            };
        }

        public string StopReason { get; }
        public StatusTone Tone { get; }
        public string ElapsedText { get; }
        public string PeakCpuTempText { get; }
        public string PeakCpuPowerText { get; }
        public string PeakGpuTempText { get; }
        public string PeakGpuPowerText { get; }
        public string PeakSsdTempText { get; }
        public string PeakHddTempText { get; }
        public string SsdHealthSummaryText { get; }
        public long RamErrors { get; }
        public string RamResultText { get; }
        public string StopReasonDetail { get; }

        public Brush CpuBadgeBg { get; }
        public Brush CpuBadgeBorder { get; }
        public Brush CpuBadgeFg { get; }

        public Brush GpuBadgeBg { get; }
        public Brush GpuBadgeBorder { get; }
        public Brush GpuBadgeFg { get; }

        public Brush RamBadgeBg { get; }
        public Brush RamBadgeBorder { get; }
        public Brush RamBadgeFg { get; }

        private static SolidColorBrush Freeze(SolidColorBrush brush)
        {
            brush.Freeze();
            return brush;
        }
    }
}
