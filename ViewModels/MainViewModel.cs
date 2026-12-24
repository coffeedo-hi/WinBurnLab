using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using WinBurnLab.Models;
using WinBurnLab.Services;

namespace WinBurnLab.ViewModels;

public enum StatusTone
{
    Idle,
    Running,
    Success,
    Warning,
    Danger
}

public enum ChartDisplayMode
{
    Temperature,
    Usage
}

public sealed class MainViewModel : ObservableObject
{
    public const int RollingWindowSeconds = 60;
    public const int MinRamTargetPercent = 10;
    public const int MaxRamTargetPercent = 85;
    public const double MinMaxTempC = 50.0;
    public const double MaxMaxTempC = 115.0;
    public const double MinSsdMaxTempC = 40.0;
    public const double MaxSsdMaxTempC = 95.0;
    public const double MinHddMaxTempC = 35.0;
    public const double MaxHddMaxTempC = 80.0;

    private static readonly SKColor CpuColor = new(0x38, 0xBD, 0xF8);
    private static readonly SKColor CpuFillColor = new(0x38, 0xBD, 0xF8, 0x26);
    private static readonly SKColor GpuColor = new(0xFB, 0x92, 0x3C);
    private static readonly SKColor GpuFillColor = new(0xFB, 0x92, 0x3C, 0x26);
    private static readonly SKColor AxisLabelColor = new(0x8B, 0x94, 0x9E);
    private static readonly SKColor AxisSeparatorColor = new(0x2A, 0x31, 0x3C);

    private readonly IHardwareMonitorService _monitorService;
    private readonly ICpuStressService _cpuStressService;
    private readonly IGpuStressService _gpuStressService;
    private readonly IRamStressService _ramStressService;
    private readonly Action<Action> _uiDispatcher;
    private readonly Func<string, string, bool> _confirmDialog;
    private readonly Action<string, string> _alertDialog;
    private readonly Action<TestRunSummary> _showSummary;
    private readonly Action? _openHelp;
    private readonly Action<string>? _openUrl;

    private readonly object _stateLock = new();
    private CancellationTokenSource? _stressCts;
    private Task? _activeRunTask;
    private int _isShutdown;
    private long _runGeneration;

    private bool _hasReceivedSnapshot;
    private volatile bool _isRunningFlag;
    private string? _stopReason;
    private string? _stopAlertTitle;
    private string? _stopAlertMessage;
    private bool _stopOnRamErrorSnapshot = true;
    private double _cpuMaxTempSnapshot = 95.0;
    private double _gpuMaxTempSnapshot = 90.0;
    private double _ssdMaxTempSnapshot = 70.0;
    private double _hddMaxTempSnapshot = 55.0;
    private bool _protectSsdSnapshot = true;
    private bool _ssdWasCriticalAtStart;
    private HardwareSnapshot? _lastRunSnapshot;

    private double? _peakCpuTempC;
    private double? _peakGpuTempC;
    private double? _peakSsdTempC;
    private double? _peakHddTempC;
    private readonly Dictionary<string, double> _peakDriveTempsById = new(StringComparer.OrdinalIgnoreCase);
    private double? _peakCpuPowerW;
    private double? _peakGpuPowerW;
    private long _ramErrorCountInternal;

    // Backing chart collections (ONLY mutate inside _uiDispatcher)
    private readonly ObservableCollection<DateTimePoint> _cpuTempPoints = [];
    private readonly ObservableCollection<DateTimePoint> _gpuTempPoints = [];
    private readonly ObservableCollection<DateTimePoint> _cpuUsagePoints = [];
    private readonly ObservableCollection<DateTimePoint> _gpuUsagePoints = [];
    private readonly LineSeries<DateTimePoint> _cpuTempSeries;
    private readonly LineSeries<DateTimePoint> _gpuTempSeries;
    private readonly LineSeries<DateTimePoint> _cpuUsageSeries;
    private readonly LineSeries<DateTimePoint> _gpuUsageSeries;
    private readonly DateTimeAxis _xAxis;
    private readonly Axis _yAxis;

    // UI-bound fields
    private string _statusText = "待機";
    private StatusTone _statusTone = StatusTone.Idle;
    private string _remainingTimeText = "10:00";
    private bool _isRunning;

    private bool _runCpu = true;
    private bool _runGpu;
    private bool _runRam = true;
    private bool _isRamStressActive;
    private double _ramTestProgressPercent;
    private string _ramTestPhaseText = "待機";
    private string _ramTestPassDisplay = "未執行";
    private GpuAdapterInfo? _selectedGpu;
    private int _cpuThreadCount;
    private int _ramTargetPercent = 75;
    private bool _stopOnRamError = true;
    private int _durationMinutes = 10;
    private bool _infiniteLoop;
    private double _cpuMaxTempC = 95.0;
    private double _gpuMaxTempC = 90.0;
    private double _ssdMaxTempC = 70.0;
    private double _hddMaxTempC = 55.0;
    private bool _protectSsd = true;
    private string _ramStatusText = string.Empty;

    private bool _showTempWarningBanner;
    private string _tempWarningMessage = string.Empty;

    private string _cpuName = "偵測中...";
    private string _cpuTempDisplay = "N/A";
    private double? _cpuTempValue;
    private bool _cpuTempAvailable;
    private string _cpuPeakTempDisplay = "Peak N/A";
    private double _cpuUsagePercent;
    private string _cpuUsageDisplay = "N/A";
    private string _cpuClockDisplay = "N/A";
    private string _cpuPowerDisplay = "N/A";

    private string _gpuName = "偵測中...";
    private string _gpuTempDisplay = "N/A";
    private double? _gpuTempValue;
    private bool _gpuTempAvailable;
    private string _gpuPeakTempDisplay = "Peak N/A";
    private double _gpuUsagePercent;
    private string _gpuUsageDisplay = "N/A";
    private string _gpuClockDisplay = "N/A";
    private string _gpuPowerDisplay = "N/A";

    private double _ramUsedGb;
    private double _ramAvailableGb;
    private double _ramTotalGb;
    private double _ramUsagePercent;
    private string _ramUsageDisplay = "0.0 / 0.0 GB";
    private string _ramAvailableDisplay = "可用 0.0 GB";
    private string _ramUsagePercentDisplay = "0.0%";
    private long _ramErrorCount;

    private bool _isUpdatingSsds;
    private SsdHealthInfo? _selectedSsd;
    private bool _hasSsds;
    private bool _hasAnySsdWarning;
    private string _ssdGlobalWarningText = string.Empty;
    private string _ssdModelDisplay = "未偵測到磁碟";
    private string _ssdBusCapacityDisplay = "N/A";
    private StorageMediaKind _selectedDriveMediaKind = StorageMediaKind.Unknown;
    private string _selectedDriveTypeBadge = "磁碟";
    private bool _isSelectedDriveHdd;
    private string _driveMetric2Label = "剩餘壽命";
    private string _driveMetric2Value = "N/A";
    private bool _driveMetric2IsAlert;
    private string _driveMetric3Label = "總寫入量 (TBW)";
    private string _driveMetric3Value = "N/A";
    private SsdHealthStatus _ssdHealthStatus = SsdHealthStatus.Unknown;
    private string _ssdHealthBadgeText = "未知";
    private string _ssdHealthSummary = "等待檢測...";
    private string _ssdTempDisplay = "N/A";
    private bool _ssdTempAvailable;
    private string _ssdPeakTempDisplay = "Peak N/A";
    private double _ssdRemainingLifePercent;
    private string _ssdRemainingLifeDisplay = "N/A";
    private string _ssdDataWrittenDisplay = "N/A";
    private string _ssdPowerOnHoursDisplay = "N/A";
    private long? _ssdErrorCount;
    private string _ssdErrorCountDisplay = "N/A";

    private ChartDisplayMode _chartMode = ChartDisplayMode.Temperature;
    private Axis[] _yAxes;

    public MainViewModel(
        IHardwareMonitorService monitorService,
        ICpuStressService cpuStressService,
        IGpuStressService gpuStressService,
        IRamStressService ramStressService,
        Action<Action>? uiDispatcher = null,
        Func<string, string, bool>? confirmDialog = null,
        Action<string, string>? alertDialog = null,
        Action<TestRunSummary>? showSummary = null,
        Action? openHelp = null,
        Action<string>? openUrl = null)
    {
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _cpuStressService = cpuStressService ?? throw new ArgumentNullException(nameof(cpuStressService));
        _gpuStressService = gpuStressService ?? throw new ArgumentNullException(nameof(gpuStressService));
        _ramStressService = ramStressService ?? throw new ArgumentNullException(nameof(ramStressService));
        _uiDispatcher = uiDispatcher ?? (a => a());
        _confirmDialog = confirmDialog ?? ((_, _) => true);
        _alertDialog = alertDialog ?? ((_, _) => { });
        _showSummary = showSummary ?? (_ => { });
        _openHelp = openHelp;
        _openUrl = openUrl;

        MaxCpuThreads = Math.Max(1, Environment.ProcessorCount);
        _cpuThreadCount = MaxCpuThreads;
        _remainingTimeText = FormatMinutesSeconds(TimeSpan.FromMinutes(_durationMinutes));

        // Populate GPUs (discrete-first ordering is provided by IGpuStressService.EnumerateGpus)
        AvailableGpus = new ObservableCollection<GpuAdapterInfo>();
        try
        {
            foreach (var gpu in _gpuStressService.EnumerateGpus())
            {
                AvailableGpus.Add(gpu);
            }
        }
        catch
        {
            // Keep UI alive even if GPU enumeration fails in restricted environments
        }

        if (AvailableGpus.Count > 0)
        {
            _runGpu = true;
            _selectedGpu = AvailableGpus[0];
            _monitorService.SetSelectedGpu(_selectedGpu.RawName);
        }
        else
        {
            _runGpu = false;
        }

        // Configure LiveCharts2 series and axes
        _cpuTempSeries = CreateLineSeries("CPU 溫度", _cpuTempPoints, CpuColor, CpuFillColor);
        _gpuTempSeries = CreateLineSeries("GPU 溫度", _gpuTempPoints, GpuColor, GpuFillColor);
        _cpuUsageSeries = CreateLineSeries("CPU 使用率", _cpuUsagePoints, CpuColor, CpuFillColor);
        _gpuUsageSeries = CreateLineSeries("GPU 使用率", _gpuUsagePoints, GpuColor, GpuFillColor);

        ChartSeries = new ObservableCollection<ISeries> { _cpuTempSeries, _gpuTempSeries };

        _xAxis = new DateTimeAxis(TimeSpan.FromSeconds(1), date => date.ToString("HH:mm:ss"))
        {
            LabelsPaint = new SolidColorPaint(AxisLabelColor),
            SeparatorsPaint = new SolidColorPaint(AxisSeparatorColor) { StrokeThickness = 1f },
            TextSize = 11
        };
        XAxes = [_xAxis];

        _yAxis = new Axis
        {
            MinLimit = 0,
            MaxLimit = 110,
            Labeler = value => $"{value:0}°C",
            LabelsPaint = new SolidColorPaint(AxisLabelColor),
            SeparatorsPaint = new SolidColorPaint(AxisSeparatorColor) { StrokeThickness = 1f },
            TextSize = 11
        };
        _yAxes = [_yAxis];

        AvailableSsds = new ObservableCollection<SsdHealthInfo>();

        StartStopCommand = new RelayCommand(ExecuteStartStop);
        EmergencyStopCommand = new RelayCommand(EmergencyStop, () => IsRunning);
        SelectTemperatureChartCommand = new RelayCommand(() => ChartMode = ChartDisplayMode.Temperature);
        SelectUsageChartCommand = new RelayCommand(() => ChartMode = ChartDisplayMode.Usage);
        RefreshSsdHealthCommand = new RelayCommand(() => _monitorService.RefreshSsdHealthNow());
        OpenHelpCommand = new RelayCommand(() => _openHelp?.Invoke());
        OpenGitHubCommand = new RelayCommand(() => _openUrl?.Invoke(AppInfo.GitHubUrl));

        _monitorService.OnSnapshotUpdated += OnMonitorSnapshotUpdated;
        if (_monitorService.LatestSnapshot is { } latest)
        {
            HandleSnapshot(latest);
        }
    }

    // Internal test hooks for verifier unit tests
    internal Task? ActiveRunTask => _activeRunTask;
    internal int CpuTempPointCount => _cpuTempPoints.Count;
    internal int GpuTempPointCount => _gpuTempPoints.Count;
    internal int CpuUsagePointCount => _cpuUsagePoints.Count;
    internal int GpuUsagePointCount => _gpuUsagePoints.Count;
    internal IReadOnlyList<DateTimePoint> CpuTempPoints => _cpuTempPoints;
    internal TimeSpan? CountdownDurationOverride { get; set; }
    internal TimeSpan CountdownTickInterval { get; set; } = TimeSpan.FromSeconds(1);

    // Commands
    public IRelayCommand StartStopCommand { get; }
    public IRelayCommand EmergencyStopCommand { get; }
    public IRelayCommand SelectTemperatureChartCommand { get; }
    public IRelayCommand SelectUsageChartCommand { get; }
    public IRelayCommand RefreshSsdHealthCommand { get; }
    public IRelayCommand OpenHelpCommand { get; }
    public IRelayCommand OpenGitHubCommand { get; }

    // App Metadata
    public string AuthorCredit => AppInfo.AuthorCredit;
    public string GitHubUrl => AppInfo.GitHubUrl;
    public string AppVersionText => $"v{AppInfo.Version}";

    // Top Status Bar Properties
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public StatusTone StatusTone
    {
        get => _statusTone;
        private set => SetProperty(ref _statusTone, value);
    }

    public string RemainingTimeText
    {
        get => _remainingTimeText;
        private set => SetProperty(ref _remainingTimeText, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanEditConfig));
                OnPropertyChanged(nameof(CanEditDuration));
                OnPropertyChanged(nameof(StartStopButtonText));
                EmergencyStopCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool CanEditConfig => !IsRunning;

    public bool CanEditDuration => CanEditConfig && !InfiniteLoop;

    public string TimerHeaderLabel => InfiniteLoop ? "已執行時間" : "剩餘時間";

    public string StartStopButtonText => IsRunning ? "停止測試" : "開始測試";

    // Left Control Panel Properties
    public bool RunCpu
    {
        get => _runCpu;
        set => SetProperty(ref _runCpu, value);
    }

    public bool RunGpu
    {
        get => _runGpu;
        set => SetProperty(ref _runGpu, value);
    }

    public bool RunRam
    {
        get => _runRam;
        set => SetProperty(ref _runRam, value);
    }

    public ObservableCollection<GpuAdapterInfo> AvailableGpus { get; }

    public bool HasHardwareGpu => AvailableGpus.Count > 0;

    public GpuAdapterInfo? SelectedGpu
    {
        get => _selectedGpu;
        set
        {
            if (SetProperty(ref _selectedGpu, value))
            {
                _monitorService.SetSelectedGpu(value?.RawName);
            }
        }
    }

    public int MaxCpuThreads { get; }

    public int CpuThreadCount
    {
        get => _cpuThreadCount;
        set => SetProperty(ref _cpuThreadCount, Math.Clamp(value, 1, MaxCpuThreads));
    }

    public int RamTargetPercent
    {
        get => _ramTargetPercent;
        set => SetProperty(ref _ramTargetPercent, Math.Clamp(value, MinRamTargetPercent, MaxRamTargetPercent));
    }

    public bool StopOnRamError
    {
        get => _stopOnRamError;
        set => SetProperty(ref _stopOnRamError, value);
    }

    public int DurationMinutes
    {
        get => _durationMinutes;
        set
        {
            int clamped = Math.Max(1, value);
            if (SetProperty(ref _durationMinutes, clamped) && !IsRunning && !InfiniteLoop)
            {
                RemainingTimeText = FormatMinutesSeconds(TimeSpan.FromMinutes(clamped));
            }
        }
    }

    public bool InfiniteLoop
    {
        get => _infiniteLoop;
        set
        {
            if (SetProperty(ref _infiniteLoop, value))
            {
                OnPropertyChanged(nameof(CanEditDuration));
                OnPropertyChanged(nameof(TimerHeaderLabel));
                if (!IsRunning)
                {
                    RemainingTimeText = value
                        ? "00:00"
                        : FormatMinutesSeconds(TimeSpan.FromMinutes(DurationMinutes));
                }
            }
        }
    }

    public double CpuMaxTempC
    {
        get => _cpuMaxTempC;
        set => SetProperty(ref _cpuMaxTempC, Math.Clamp(value, MinMaxTempC, MaxMaxTempC));
    }

    public double GpuMaxTempC
    {
        get => _gpuMaxTempC;
        set => SetProperty(ref _gpuMaxTempC, Math.Clamp(value, MinMaxTempC, MaxMaxTempC));
    }

    public double SsdMaxTempC
    {
        get => _ssdMaxTempC;
        set => SetProperty(ref _ssdMaxTempC, Math.Clamp(value, MinSsdMaxTempC, MaxSsdMaxTempC));
    }

    public double HddMaxTempC
    {
        get => _hddMaxTempC;
        set => SetProperty(ref _hddMaxTempC, Math.Clamp(value, MinHddMaxTempC, MaxHddMaxTempC));
    }

    public bool ProtectSsd
    {
        get => _protectSsd;
        set => SetProperty(ref _protectSsd, value);
    }

    public ObservableCollection<SsdHealthInfo> AvailableSsds { get; }

    public SsdHealthInfo? SelectedSsd
    {
        get => _selectedSsd;
        set
        {
            if (SetProperty(ref _selectedSsd, value) && !_isUpdatingSsds)
            {
                ApplySelectedSsdMetrics(value, GetPeakTempForDrive(value?.DeviceId));
                UpdateSsdWarningBanner();
            }
        }
    }

    public bool HasSsds
    {
        get => _hasSsds;
        private set => SetProperty(ref _hasSsds, value);
    }

    public bool HasAnySsdWarning
    {
        get => _hasAnySsdWarning;
        private set => SetProperty(ref _hasAnySsdWarning, value);
    }

    public string SsdGlobalWarningText
    {
        get => _ssdGlobalWarningText;
        private set => SetProperty(ref _ssdGlobalWarningText, value);
    }

    public string SsdModelDisplay
    {
        get => _ssdModelDisplay;
        private set => SetProperty(ref _ssdModelDisplay, value);
    }

    public string SsdBusCapacityDisplay
    {
        get => _ssdBusCapacityDisplay;
        private set => SetProperty(ref _ssdBusCapacityDisplay, value);
    }

    public SsdHealthStatus SsdHealthStatus
    {
        get => _ssdHealthStatus;
        private set => SetProperty(ref _ssdHealthStatus, value);
    }

    public string SsdHealthBadgeText
    {
        get => _ssdHealthBadgeText;
        private set => SetProperty(ref _ssdHealthBadgeText, value);
    }

    public string SsdHealthSummary
    {
        get => _ssdHealthSummary;
        private set => SetProperty(ref _ssdHealthSummary, value);
    }

    public string SsdTempDisplay
    {
        get => _ssdTempDisplay;
        private set => SetProperty(ref _ssdTempDisplay, value);
    }

    public bool SsdTempAvailable
    {
        get => _ssdTempAvailable;
        private set => SetProperty(ref _ssdTempAvailable, value);
    }

    public string SsdPeakTempDisplay
    {
        get => _ssdPeakTempDisplay;
        private set => SetProperty(ref _ssdPeakTempDisplay, value);
    }

    public double SsdRemainingLifePercent
    {
        get => _ssdRemainingLifePercent;
        private set => SetProperty(ref _ssdRemainingLifePercent, value);
    }

    public string SsdRemainingLifeDisplay
    {
        get => _ssdRemainingLifeDisplay;
        private set => SetProperty(ref _ssdRemainingLifeDisplay, value);
    }

    public string SsdDataWrittenDisplay
    {
        get => _ssdDataWrittenDisplay;
        private set => SetProperty(ref _ssdDataWrittenDisplay, value);
    }

    public string SsdPowerOnHoursDisplay
    {
        get => _ssdPowerOnHoursDisplay;
        private set => SetProperty(ref _ssdPowerOnHoursDisplay, value);
    }

    public long? SsdErrorCount
    {
        get => _ssdErrorCount;
        private set
        {
            if (SetProperty(ref _ssdErrorCount, value))
            {
                OnPropertyChanged(nameof(HasSsdErrors));
            }
        }
    }

    public string SsdErrorCountDisplay
    {
        get => _ssdErrorCountDisplay;
        private set => SetProperty(ref _ssdErrorCountDisplay, value);
    }

    public bool HasSsdErrors => SsdErrorCount is > 0;

    public StorageMediaKind SelectedDriveMediaKind
    {
        get => _selectedDriveMediaKind;
        private set => SetProperty(ref _selectedDriveMediaKind, value);
    }

    public string SelectedDriveTypeBadge
    {
        get => _selectedDriveTypeBadge;
        private set => SetProperty(ref _selectedDriveTypeBadge, value);
    }

    public bool IsSelectedDriveHdd
    {
        get => _isSelectedDriveHdd;
        private set
        {
            if (SetProperty(ref _isSelectedDriveHdd, value))
            {
                OnPropertyChanged(nameof(ShowLifeProgressBar));
            }
        }
    }

    public bool ShowLifeProgressBar => HasSsds && !IsSelectedDriveHdd;

    public string DriveMetric2Label
    {
        get => _driveMetric2Label;
        private set => SetProperty(ref _driveMetric2Label, value);
    }

    public string DriveMetric2Value
    {
        get => _driveMetric2Value;
        private set => SetProperty(ref _driveMetric2Value, value);
    }

    public bool DriveMetric2IsAlert
    {
        get => _driveMetric2IsAlert;
        private set => SetProperty(ref _driveMetric2IsAlert, value);
    }

    public string DriveMetric3Label
    {
        get => _driveMetric3Label;
        private set => SetProperty(ref _driveMetric3Label, value);
    }

    public string DriveMetric3Value
    {
        get => _driveMetric3Value;
        private set => SetProperty(ref _driveMetric3Value, value);
    }

    public string RamStatusText
    {
        get => _ramStatusText;
        private set => SetProperty(ref _ramStatusText, value);
    }

    public bool IsRamStressActive
    {
        get => _isRamStressActive;
        private set => SetProperty(ref _isRamStressActive, value);
    }

    public double RamTestProgressPercent
    {
        get => _ramTestProgressPercent;
        private set => SetProperty(ref _ramTestProgressPercent, value);
    }

    public string RamTestPhaseText
    {
        get => _ramTestPhaseText;
        private set => SetProperty(ref _ramTestPhaseText, value);
    }

    public string RamTestPassDisplay
    {
        get => _ramTestPassDisplay;
        private set => SetProperty(ref _ramTestPassDisplay, value);
    }

    // Sensor Warning Banner
    public bool ShowTempWarningBanner
    {
        get => _showTempWarningBanner;
        private set => SetProperty(ref _showTempWarningBanner, value);
    }

    public string TempWarningMessage
    {
        get => _tempWarningMessage;
        private set => SetProperty(ref _tempWarningMessage, value);
    }

    // CPU Card Properties
    public string CpuName
    {
        get => _cpuName;
        private set => SetProperty(ref _cpuName, value);
    }

    public string CpuTempDisplay
    {
        get => _cpuTempDisplay;
        private set => SetProperty(ref _cpuTempDisplay, value);
    }

    public double? CpuTempValue
    {
        get => _cpuTempValue;
        private set => SetProperty(ref _cpuTempValue, value);
    }

    public bool CpuTempAvailable
    {
        get => _cpuTempAvailable;
        private set => SetProperty(ref _cpuTempAvailable, value);
    }

    public string CpuPeakTempDisplay
    {
        get => _cpuPeakTempDisplay;
        private set => SetProperty(ref _cpuPeakTempDisplay, value);
    }

    public double CpuUsagePercent
    {
        get => _cpuUsagePercent;
        private set => SetProperty(ref _cpuUsagePercent, value);
    }

    public string CpuUsageDisplay
    {
        get => _cpuUsageDisplay;
        private set => SetProperty(ref _cpuUsageDisplay, value);
    }

    public string CpuClockDisplay
    {
        get => _cpuClockDisplay;
        private set => SetProperty(ref _cpuClockDisplay, value);
    }

    public string CpuPowerDisplay
    {
        get => _cpuPowerDisplay;
        private set => SetProperty(ref _cpuPowerDisplay, value);
    }

    // GPU Card Properties
    public string GpuName
    {
        get => _gpuName;
        private set => SetProperty(ref _gpuName, value);
    }

    public string GpuTempDisplay
    {
        get => _gpuTempDisplay;
        private set => SetProperty(ref _gpuTempDisplay, value);
    }

    public double? GpuTempValue
    {
        get => _gpuTempValue;
        private set => SetProperty(ref _gpuTempValue, value);
    }

    public bool GpuTempAvailable
    {
        get => _gpuTempAvailable;
        private set => SetProperty(ref _gpuTempAvailable, value);
    }

    public string GpuPeakTempDisplay
    {
        get => _gpuPeakTempDisplay;
        private set => SetProperty(ref _gpuPeakTempDisplay, value);
    }

    public double GpuUsagePercent
    {
        get => _gpuUsagePercent;
        private set => SetProperty(ref _gpuUsagePercent, value);
    }

    public string GpuUsageDisplay
    {
        get => _gpuUsageDisplay;
        private set => SetProperty(ref _gpuUsageDisplay, value);
    }

    public string GpuClockDisplay
    {
        get => _gpuClockDisplay;
        private set => SetProperty(ref _gpuClockDisplay, value);
    }

    public string GpuPowerDisplay
    {
        get => _gpuPowerDisplay;
        private set => SetProperty(ref _gpuPowerDisplay, value);
    }

    // RAM Card Properties
    public double RamUsedGb
    {
        get => _ramUsedGb;
        private set => SetProperty(ref _ramUsedGb, value);
    }

    public double RamAvailableGb
    {
        get => _ramAvailableGb;
        private set => SetProperty(ref _ramAvailableGb, value);
    }

    public double RamTotalGb
    {
        get => _ramTotalGb;
        private set => SetProperty(ref _ramTotalGb, value);
    }

    public double RamUsagePercent
    {
        get => _ramUsagePercent;
        private set => SetProperty(ref _ramUsagePercent, value);
    }

    public string RamUsageDisplay
    {
        get => _ramUsageDisplay;
        private set => SetProperty(ref _ramUsageDisplay, value);
    }

    public string RamAvailableDisplay
    {
        get => _ramAvailableDisplay;
        private set => SetProperty(ref _ramAvailableDisplay, value);
    }

    public string RamUsagePercentDisplay
    {
        get => _ramUsagePercentDisplay;
        private set => SetProperty(ref _ramUsagePercentDisplay, value);
    }

    public long RamErrorCount
    {
        get => _ramErrorCount;
        private set
        {
            if (SetProperty(ref _ramErrorCount, value))
            {
                OnPropertyChanged(nameof(HasRamErrors));
            }
        }
    }

    public bool HasRamErrors => RamErrorCount > 0;

    // Chart Properties
    public ChartDisplayMode ChartMode
    {
        get => _chartMode;
        set
        {
            if (SetProperty(ref _chartMode, value))
            {
                OnPropertyChanged(nameof(IsTemperatureChart));
                OnPropertyChanged(nameof(IsUsageChart));
                ApplyChartMode();
            }
        }
    }

    public bool IsTemperatureChart
    {
        get => _chartMode == ChartDisplayMode.Temperature;
        set
        {
            if (value)
            {
                ChartMode = ChartDisplayMode.Temperature;
            }
        }
    }

    public bool IsUsageChart
    {
        get => _chartMode == ChartDisplayMode.Usage;
        set
        {
            if (value)
            {
                ChartMode = ChartDisplayMode.Usage;
            }
        }
    }

    public ObservableCollection<ISeries> ChartSeries { get; }

    public Axis[] XAxes { get; }

    public Axis[] YAxes
    {
        get => _yAxes;
        private set => SetProperty(ref _yAxes, value);
    }

    public void EmergencyStop()
    {
        TriggerStop(
            reason: "已緊急停止",
            alertTitle: null,
            alertMessage: null);
    }

    public void StopByUser()
    {
        TriggerStop(
            reason: "使用者停止",
            alertTitle: null,
            alertMessage: null);
    }

    public Task StartAsync()
    {
        ExecuteStartStop();
        return _activeRunTask ?? Task.CompletedTask;
    }

    public bool Shutdown()
    {
        if (Interlocked.Exchange(ref _isShutdown, 1) != 0)
        {
            return true;
        }

        _monitorService.OnSnapshotUpdated -= OnMonitorSnapshotUpdated;

        Task? runTask;
        CancellationTokenSource? ctsToCancel = null;
        lock (_stateLock)
        {
            runTask = _activeRunTask;
            if (_stressCts != null)
            {
                _stopReason ??= "已緊急停止";
                ctsToCancel = _stressCts;
            }
        }

        try
        {
            ctsToCancel?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        bool completed = true;
        if (runTask is { IsCompleted: false })
        {
            try
            {
                completed = runTask.Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                // Best-effort cleanup on shutdown
            }
        }

        try
        {
            _monitorService.Dispose();
        }
        catch
        {
            // Swallow disposal failures during app close
        }

        return completed;
    }

    private void ExecuteStartStop()
    {
        if (_isRunningFlag)
        {
            StopByUser();
            return;
        }

        // Guard against clicking Start in the brief BeginInvoke window while previous run's finally UI update is still queued
        if (IsRunning)
        {
            return;
        }

        if (!RunCpu && !RunGpu && !RunRam)
        {
            _alertDialog("無法開始測試", "請至少勾選一項壓力測試（CPU、GPU 或 RAM）。");
            return;
        }

        // Check missing temperature sensors on selected CPU / GPU targets
        var latest = _monitorService.LatestSnapshot;
        var missingSensors = new List<string>();
        if (RunCpu && latest?.CpuTemperatureC == null)
        {
            missingSensors.Add("CPU 溫度感測器");
        }
        if (RunGpu && latest?.GpuTemperatureC == null)
        {
            missingSensors.Add("GPU 溫度感測器");
        }

        if (missingSensors.Count > 0)
        {
            string sensorsText = string.Join("、", missingSensors);
            bool proceed = _confirmDialog(
                "溫度感測器無法偵測",
                $"目前無法讀取 {sensorsText}（可能受核心隔離/HVCI、權限或虛擬機限制）。\n確定要在沒有對應過熱保護的情況下繼續測試嗎？");
            if (!proceed)
            {
                return;
            }
        }

        if (ProtectSsd && latest?.HasCriticalSsd == true)
        {
            string criticalDetails = string.Join(
                "、",
                latest.SsdList
                    .Where(s => s.HealthStatus == SsdHealthStatus.Critical)
                    .Select(s => $"[{FormatMediaKindTag(s.MediaKind)}] {s.ModelName}（{s.HealthSummary}）"));
            bool proceedSsd = _confirmDialog(
                "磁碟健康狀態異常",
                $"偵測到儲存裝置處於危險狀態（{criticalDetails}）。確定仍要啟動燒機測試嗎？");
            if (!proceedSsd)
            {
                return;
            }
        }

        var config = new StressConfig(
            RunCpu: RunCpu,
            RunGpu: RunGpu,
            RunRam: RunRam,
            DurationMinutes: Math.Max(1, DurationMinutes),
            CpuMaxTempC: Math.Clamp(CpuMaxTempC, MinMaxTempC, MaxMaxTempC),
            GpuMaxTempC: Math.Clamp(GpuMaxTempC, MinMaxTempC, MaxMaxTempC),
            CpuThreadCount: Math.Clamp(CpuThreadCount, 1, MaxCpuThreads),
            RamTargetPercent: Math.Clamp(RamTargetPercent, MinRamTargetPercent, MaxRamTargetPercent),
            StopOnRamError: StopOnRamError,
            SelectedGpu: SelectedGpu,
            SsdMaxTempC: Math.Clamp(SsdMaxTempC, MinSsdMaxTempC, MaxSsdMaxTempC),
            ProtectSsd: ProtectSsd,
            HddMaxTempC: Math.Clamp(HddMaxTempC, MinHddMaxTempC, MaxHddMaxTempC),
            InfiniteLoop: InfiniteLoop);

        var cts = new CancellationTokenSource();
        long runId;
        lock (_stateLock)
        {
            if (_isRunningFlag)
            {
                cts.Dispose();
                return;
            }

            runId = ++_runGeneration;
            _isRunningFlag = true;
            _stressCts = cts;
            _stopReason = null;
            _stopAlertTitle = null;
            _stopAlertMessage = null;
            _peakCpuTempC = latest?.CpuTemperatureC;
            _peakGpuTempC = latest?.GpuTemperatureC;
            _peakSsdTempC = null;
            _peakHddTempC = null;
            _peakDriveTempsById.Clear();
            _peakCpuPowerW = latest?.CpuPowerWatts;
            _peakGpuPowerW = latest?.GpuPowerWatts;
            _ramErrorCountInternal = 0;
            _stopOnRamErrorSnapshot = config.StopOnRamError;
            _cpuMaxTempSnapshot = config.CpuMaxTempC;
            _gpuMaxTempSnapshot = config.GpuMaxTempC;
            _ssdMaxTempSnapshot = config.SsdMaxTempC;
            _hddMaxTempSnapshot = config.HddMaxTempC;
            _protectSsdSnapshot = config.ProtectSsd;
            _ssdWasCriticalAtStart = latest?.HasCriticalSsd == true;
            _lastRunSnapshot = latest;
        }

        var initialDuration = CountdownDurationOverride ?? TimeSpan.FromMinutes(config.DurationMinutes);
        DispatchToUi(() =>
        {
            if (runId != Volatile.Read(ref _runGeneration))
            {
                return;
            }

            RamErrorCount = 0;
            RamStatusText = string.Empty;
            IsRamStressActive = config.RunRam;
            RamTestProgressPercent = 0;
            RamTestPhaseText = config.RunRam ? "準備配置..." : "待機";
            RamTestPassDisplay = config.RunRam ? "第 1 輪 · 0%" : "未執行";
            CpuPeakTempDisplay = latest?.CpuTemperatureC is double ct ? $"Peak {ct:F1}°C" : "Peak N/A";
            GpuPeakTempDisplay = latest?.GpuTemperatureC is double gt ? $"Peak {gt:F1}°C" : "Peak N/A";
            SsdPeakTempDisplay = "Peak N/A";
            RemainingTimeText = config.InfiniteLoop ? "00:00" : FormatMinutesSeconds(initialDuration);
            StatusText = "測試中";
            StatusTone = StatusTone.Running;
            IsRunning = true;
        });

        _activeRunTask = RunSessionAsync(config, cts, runId, initialDuration);
    }

    private async Task RunSessionAsync(StressConfig config, CancellationTokenSource cts, long runId, TimeSpan totalDuration)
    {
        var stopwatch = Stopwatch.StartNew();
        var stressTasks = new List<Task>();
        Task timerTask = Task.CompletedTask;
        string? gpuErrorMessage = null;

        try
        {
            var token = cts.Token;

            timerTask = config.InfiniteLoop
                ? RunElapsedTimerAsync(stopwatch, token)
                : RunCountdownAsync(totalDuration, stopwatch, token);

            if (config.RunCpu)
            {
                stressTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        await _cpuStressService.RunAsync(config.CpuThreadCount, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }));
            }

            if (config.RunGpu)
            {
                stressTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        await _gpuStressService.RunAsync(
                            config.SelectedGpu,
                            token,
                            err =>
                            {
                                Volatile.Write(ref gpuErrorMessage, err);
                                DispatchToUi(() =>
                                {
                                    if (Interlocked.CompareExchange(ref _isShutdown, 0, 0) == 0)
                                    {
                                        _alertDialog("GPU 壓力測試警告", err);
                                    }
                                });
                            }).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }));
            }

            if (config.RunRam)
            {
                stressTasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        await _ramStressService.RunAsync(
                            config.RamTargetPercent,
                            token,
                            onErrorDetected: count => HandleRamError(count),
                            onStatusChanged: status => DispatchToUi(() =>
                            {
                                if (runId == Volatile.Read(ref _runGeneration))
                                {
                                    RamStatusText = status;
                                }
                            }),
                            onProgress: progress => DispatchToUi(() =>
                            {
                                if (runId != Volatile.Read(ref _runGeneration))
                                {
                                    return;
                                }
                                IsRamStressActive = progress.IsActive;
                                RamTestProgressPercent = Math.Clamp(progress.ProgressPercent, 0, 100);
                                RamTestPhaseText = progress.PhaseText;
                                RamTestPassDisplay = progress.IsActive
                                    ? $"第 {progress.CompletedPasses + 1} 輪 · {RamTestProgressPercent:F0}%"
                                    : (progress.CompletedPasses > 0 ? $"已完成 {progress.CompletedPasses} 輪" : "待機");
                                if (!string.IsNullOrEmpty(progress.StatusText))
                                {
                                    RamStatusText = progress.StatusText;
                                }
                            }))
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }));
            }

            if (stressTasks.Count > 0)
            {
                await Task.WhenAll(stressTasks).ConfigureAwait(false);

                // If all selected stress tasks exited early (e.g., WARP GPU rejected or OOM/error), stop timer immediately
                if (!cts.Token.IsCancellationRequested)
                {
                    CancellationTokenSource? ctsToCancel = null;
                    lock (_stateLock)
                    {
                        if (_stopReason == null)
                        {
                            _stopReason = Volatile.Read(ref gpuErrorMessage) != null
                                ? "GPU 測試中止"
                                : "測試已結束";
                        }
                        ctsToCancel = _stressCts;
                    }
                    try
                    {
                        ctsToCancel?.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }

            await timerTask.ConfigureAwait(false);
        }
        catch
        {
            // Individual service errors are handled via callbacks; never crash teardown
        }
        finally
        {
            stopwatch.Stop();

            string finalReason;
            string? alertTitle;
            string? alertMessage;
            TestRunSummary summary;

            lock (_stateLock)
            {
                finalReason = _stopReason ?? "測試完成";
                alertTitle = _stopAlertTitle;
                alertMessage = _stopAlertMessage;

                summary = new TestRunSummary(
                    Elapsed: stopwatch.Elapsed,
                    StopReason: finalReason,
                    PeakCpuTempC: _peakCpuTempC,
                    PeakGpuTempC: _peakGpuTempC,
                    PeakCpuPowerW: _peakCpuPowerW,
                    PeakGpuPowerW: _peakGpuPowerW,
                    RamErrors: _ramErrorCountInternal,
                    RanCpu: config.RunCpu,
                    RanGpu: config.RunGpu,
                    RanRam: config.RunRam,
                    PeakSsdTempC: _peakSsdTempC,
                    SsdHealthSummaryText: BuildSsdSummaryText(_lastRunSnapshot ?? _monitorService.LatestSnapshot),
                    PeakHddTempC: _peakHddTempC);

                _isRunningFlag = false;
                if (ReferenceEquals(_stressCts, cts))
                {
                    _stressCts = null;
                }
            }

            cts.Dispose();

            StatusTone finalTone = MapStopReasonToTone(finalReason);

            bool isShuttingDown = Interlocked.CompareExchange(ref _isShutdown, 0, 0) != 0;
            if (!isShuttingDown)
            {
                DispatchToUi(() =>
                {
                    if (runId != Volatile.Read(ref _runGeneration))
                    {
                        return;
                    }

                    IsRunning = false;
                    IsRamStressActive = false;
                    RamTestProgressPercent = 0;
                    RamTestPhaseText = "待機";
                    RamTestPassDisplay = "未執行";
                    StatusText = finalReason;
                    StatusTone = finalTone;

                    if (finalReason == "測試完成")
                    {
                        RemainingTimeText = "00:00";
                    }

                    if (!string.IsNullOrEmpty(alertMessage))
                    {
                        _alertDialog(alertTitle ?? "測試已自動停止", alertMessage);
                    }

                    _showSummary(summary);
                });
            }
            else
            {
                _ = gpuErrorMessage;
            }
        }
    }

    private async Task RunElapsedTimerAsync(Stopwatch stopwatch, CancellationToken token)
    {
        try
        {
            var tickInterval = CountdownTickInterval > TimeSpan.Zero ? CountdownTickInterval : TimeSpan.FromSeconds(1);
            using var timer = new PeriodicTimer(tickInterval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                string formatted = FormatElapsedTime(stopwatch.Elapsed);
                DispatchToUi(() => RemainingTimeText = formatted);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunCountdownAsync(TimeSpan totalDuration, Stopwatch stopwatch, CancellationToken token)
    {
        try
        {
            var tickInterval = CountdownTickInterval > TimeSpan.Zero ? CountdownTickInterval : TimeSpan.FromSeconds(1);
            using var timer = new PeriodicTimer(tickInterval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                var remaining = totalDuration - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    DispatchToUi(() => RemainingTimeText = "00:00");
                    TriggerStop("測試完成", null, null);
                    return;
                }

                string formatted = FormatMinutesSeconds(remaining);
                DispatchToUi(() => RemainingTimeText = formatted);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HandleRamError(long errorCount)
    {
        bool shouldStop;
        lock (_stateLock)
        {
            if (errorCount > _ramErrorCountInternal)
            {
                _ramErrorCountInternal = errorCount;
            }
            shouldStop = _isRunningFlag && _stopOnRamErrorSnapshot;
        }

        DispatchToUi(() => RamErrorCount = errorCount);

        if (shouldStop)
        {
            TriggerStop(
                reason: "已觸發記憶體錯誤停止",
                alertTitle: "記憶體錯誤保護觸發",
                alertMessage: $"RAM 壓力驗證偵測到錯誤位元（累計 {errorCount} 次錯誤），已立即停止所有壓力測試。");
        }
    }

    private void TriggerStop(string reason, string? alertTitle, string? alertMessage)
    {
        CancellationTokenSource? ctsToCancel = null;
        long runId;
        lock (_stateLock)
        {
            if (!_isRunningFlag)
            {
                return;
            }

            runId = _runGeneration;
            if (_stopReason == null)
            {
                _stopReason = reason;
                _stopAlertTitle = alertTitle;
                _stopAlertMessage = alertMessage;
            }
            else if (_stopReason == "使用者停止" && reason == "已緊急停止")
            {
                _stopReason = "已緊急停止";
            }

            // Always capture and cancel CTS defensively even if _stopReason was already set
            ctsToCancel = _stressCts;
        }

        if (ctsToCancel != null)
        {
            try
            {
                ctsToCancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (reason != "測試完成")
        {
            DispatchToUi(() =>
            {
                if (_isRunningFlag && runId == Volatile.Read(ref _runGeneration))
                {
                    StatusText = "正在停止並釋放資源...";
                    StatusTone = StatusTone.Warning;
                }
            });
        }
    }

    private void OnMonitorSnapshotUpdated(object? sender, HardwareSnapshot snapshot)
    {
        HandleSnapshot(snapshot);
    }

    private void HandleSnapshot(HardwareSnapshot snapshot)
    {
        double? peakCpuTemp = null;
        double? peakGpuTemp = null;
        Dictionary<string, double>? peakDriveTempsCopy = null;
        string? stopReason = null;
        string? stopAlertTitle = null;
        string? stopAlertMessage = null;

        lock (_stateLock)
        {
            if (_isRunningFlag)
            {
                _lastRunSnapshot = snapshot;

                if (snapshot.CpuTemperatureC.HasValue)
                {
                    _peakCpuTempC = _peakCpuTempC.HasValue
                        ? Math.Max(_peakCpuTempC.Value, snapshot.CpuTemperatureC.Value)
                        : snapshot.CpuTemperatureC.Value;
                }

                if (snapshot.GpuTemperatureC.HasValue)
                {
                    _peakGpuTempC = _peakGpuTempC.HasValue
                        ? Math.Max(_peakGpuTempC.Value, snapshot.GpuTemperatureC.Value)
                        : snapshot.GpuTemperatureC.Value;
                }

                if (snapshot.MaxSsdTemperatureC is double maxSsdTemp)
                {
                    _peakSsdTempC = _peakSsdTempC.HasValue
                        ? Math.Max(_peakSsdTempC.Value, maxSsdTemp)
                        : maxSsdTemp;
                }

                if (snapshot.MaxHddTemperatureC is double maxHddTemp)
                {
                    _peakHddTempC = _peakHddTempC.HasValue
                        ? Math.Max(_peakHddTempC.Value, maxHddTemp)
                        : maxHddTemp;
                }

                foreach (var drive in snapshot.SsdList)
                {
                    if (drive.TemperatureC is double driveTemp && !string.IsNullOrEmpty(drive.DeviceId))
                    {
                        if (_peakDriveTempsById.TryGetValue(drive.DeviceId, out double prev))
                        {
                            if (driveTemp > prev)
                            {
                                _peakDriveTempsById[drive.DeviceId] = driveTemp;
                            }
                        }
                        else
                        {
                            _peakDriveTempsById[drive.DeviceId] = driveTemp;
                        }
                    }
                }

                if (snapshot.CpuPowerWatts.HasValue)
                {
                    _peakCpuPowerW = _peakCpuPowerW.HasValue
                        ? Math.Max(_peakCpuPowerW.Value, snapshot.CpuPowerWatts.Value)
                        : snapshot.CpuPowerWatts.Value;
                }

                if (snapshot.GpuPowerWatts.HasValue)
                {
                    _peakGpuPowerW = _peakGpuPowerW.HasValue
                        ? Math.Max(_peakGpuPowerW.Value, snapshot.GpuPowerWatts.Value)
                        : snapshot.GpuPowerWatts.Value;
                }

                peakCpuTemp = _peakCpuTempC;
                peakGpuTemp = _peakGpuTempC;

                if (snapshot.CpuTemperatureC.HasValue && snapshot.CpuTemperatureC.Value >= _cpuMaxTempSnapshot)
                {
                    stopReason = "已觸發過熱保護";
                    stopAlertTitle = "過熱保護觸發";
                    stopAlertMessage = $"CPU 溫度達到 {snapshot.CpuTemperatureC.Value:F1}°C（上限 {_cpuMaxTempSnapshot:F0}°C），已立即停止所有壓力測試以保護硬體。";
                }
                else if (snapshot.GpuTemperatureC.HasValue && snapshot.GpuTemperatureC.Value >= _gpuMaxTempSnapshot)
                {
                    stopReason = "已觸發過熱保護";
                    stopAlertTitle = "過熱保護觸發";
                    stopAlertMessage = $"GPU 溫度達到 {snapshot.GpuTemperatureC.Value:F1}°C（上限 {_gpuMaxTempSnapshot:F0}°C），已立即停止所有壓力測試以保護硬體。";
                }
                else if (_protectSsdSnapshot)
                {
                    foreach (var drive in snapshot.SsdList)
                    {
                        if (!drive.TemperatureC.HasValue)
                        {
                            continue;
                        }
                        double limit = drive.MediaKind == StorageMediaKind.Hdd ? _hddMaxTempSnapshot : _ssdMaxTempSnapshot;
                        if (drive.TemperatureC.Value >= limit)
                        {
                            string kindLabel = drive.MediaKind == StorageMediaKind.Hdd ? "HDD" : "SSD";
                            stopReason = "已觸發過熱保護";
                            stopAlertTitle = $"{kindLabel} 過熱保護";
                            stopAlertMessage = $"{drive.ModelName} ({kindLabel}) 溫度已達 {drive.TemperatureC.Value:F1}°C（上限 {limit:F0}°C），已自動停止所有壓力測試。";
                            break;
                        }
                    }

                    if (stopReason == null && !_ssdWasCriticalAtStart && snapshot.HasCriticalSsd)
                    {
                        var criticalDrive = snapshot.SsdList
                            .First(s => s.HealthStatus == SsdHealthStatus.Critical);
                        if (criticalDrive.MediaKind == StorageMediaKind.Hdd)
                        {
                            stopReason = "已觸發 HDD 健康異常停止";
                            stopAlertTitle = "HDD 健康異常停止";
                        }
                        else
                        {
                            stopReason = "已觸發 SSD 健康異常停止";
                            stopAlertTitle = "SSD 健康異常停止";
                        }
                        stopAlertMessage = $"{criticalDrive.ModelName} 進入危險狀態（{criticalDrive.HealthSummary}），已自動停止所有壓力測試。";
                    }
                }
            }
            else
            {
                peakCpuTemp = _peakCpuTempC;
                peakGpuTemp = _peakGpuTempC;
            }

            if (_peakDriveTempsById.Count > 0)
            {
                peakDriveTempsCopy = new Dictionary<string, double>(_peakDriveTempsById, StringComparer.OrdinalIgnoreCase);
            }
        }

        // Fire protection immediately on the monitor thread before waiting on UI dispatcher
        if (stopReason != null)
        {
            TriggerStop(stopReason, stopAlertTitle, stopAlertMessage);
        }

        DispatchToUi(() => ApplySnapshotToUi(snapshot, peakCpuTemp, peakGpuTemp, peakDriveTempsCopy));
    }

    private void ApplySnapshotToUi(
        HardwareSnapshot snapshot,
        double? peakCpuTemp,
        double? peakGpuTemp,
        Dictionary<string, double>? peakDriveTemps)
    {
        _hasReceivedSnapshot = true;

        // Warning banner when either CPU or GPU temperature cannot be read
        var missing = new List<string>(2);
        if (!snapshot.IsCpuTempAvailable)
        {
            missing.Add("CPU 溫度感測器");
        }
        if (!snapshot.IsGpuTempAvailable)
        {
            missing.Add("GPU 溫度感測器");
        }

        if (_hasReceivedSnapshot && missing.Count > 0)
        {
            ShowTempWarningBanner = true;
            TempWarningMessage = $"過熱保護無法偵測此裝置：{string.Join("、", missing)}（可能因核心隔離/HVCI 或虛擬機限制）。";
        }
        else
        {
            ShowTempWarningBanner = false;
            TempWarningMessage = string.Empty;
        }

        // CPU metrics
        CpuName = string.IsNullOrWhiteSpace(snapshot.CpuName) ? "未知處理器" : snapshot.CpuName;
        CpuTempValue = snapshot.CpuTemperatureC;
        CpuTempAvailable = snapshot.IsCpuTempAvailable;
        CpuTempDisplay = snapshot.CpuTemperatureC.HasValue ? $"{snapshot.CpuTemperatureC.Value:F1}°C" : "N/A";
        CpuPeakTempDisplay = peakCpuTemp.HasValue ? $"Peak {peakCpuTemp.Value:F1}°C" : "Peak N/A";
        CpuUsagePercent = snapshot.CpuUsagePercent.HasValue ? Math.Clamp(snapshot.CpuUsagePercent.Value, 0, 100) : 0;
        CpuUsageDisplay = snapshot.CpuUsagePercent.HasValue ? $"{snapshot.CpuUsagePercent.Value:F1}%" : "N/A";
        CpuClockDisplay = snapshot.CpuClockMhz.HasValue ? $"{snapshot.CpuClockMhz.Value:F0} MHz" : "N/A";
        CpuPowerDisplay = snapshot.CpuPowerWatts.HasValue ? $"{snapshot.CpuPowerWatts.Value:F1} W" : "N/A";

        // GPU metrics
        GpuName = string.IsNullOrWhiteSpace(snapshot.GpuName) ? "未知顯示卡" : snapshot.GpuName;
        GpuTempValue = snapshot.GpuTemperatureC;
        GpuTempAvailable = snapshot.IsGpuTempAvailable;
        GpuTempDisplay = snapshot.GpuTemperatureC.HasValue ? $"{snapshot.GpuTemperatureC.Value:F1}°C" : "N/A";
        GpuPeakTempDisplay = peakGpuTemp.HasValue ? $"Peak {peakGpuTemp.Value:F1}°C" : "Peak N/A";
        GpuUsagePercent = snapshot.GpuUsagePercent.HasValue ? Math.Clamp(snapshot.GpuUsagePercent.Value, 0, 100) : 0;
        GpuUsageDisplay = snapshot.GpuUsagePercent.HasValue ? $"{snapshot.GpuUsagePercent.Value:F1}%" : "N/A";
        GpuClockDisplay = snapshot.GpuClockMhz.HasValue ? $"{snapshot.GpuClockMhz.Value:F0} MHz" : "N/A";
        GpuPowerDisplay = snapshot.GpuPowerWatts.HasValue ? $"{snapshot.GpuPowerWatts.Value:F1} W" : "N/A";

        // RAM metrics
        RamUsedGb = snapshot.RamUsedGb;
        RamAvailableGb = snapshot.RamAvailableGb;
        RamTotalGb = snapshot.RamTotalGb;
        RamUsagePercent = Math.Clamp(snapshot.RamUsagePercent, 0, 100);
        RamUsageDisplay = $"{snapshot.RamUsedGb:F1} / {snapshot.RamTotalGb:F1} GB";
        RamAvailableDisplay = $"可用 {snapshot.RamAvailableGb:F1} GB";
        RamUsagePercentDisplay = $"{RamUsagePercent:F1}%";

        // SSD/HDD storage metrics (preserve selected DeviceId across 1s refreshes)
        UpdateSsdsInUi(snapshot.SsdList, peakDriveTemps);

        // Rolling 60s LiveCharts2 point append + pruning
        DateTime ts = snapshot.Timestamp;
        DateTime cutoff = ts.AddSeconds(-RollingWindowSeconds);

        if (snapshot.CpuTemperatureC.HasValue)
        {
            _cpuTempPoints.Add(new DateTimePoint(ts, snapshot.CpuTemperatureC.Value));
        }
        if (snapshot.GpuTemperatureC.HasValue)
        {
            _gpuTempPoints.Add(new DateTimePoint(ts, snapshot.GpuTemperatureC.Value));
        }
        if (snapshot.CpuUsagePercent.HasValue)
        {
            _cpuUsagePoints.Add(new DateTimePoint(ts, Math.Clamp(snapshot.CpuUsagePercent.Value, 0, 100)));
        }
        if (snapshot.GpuUsagePercent.HasValue)
        {
            _gpuUsagePoints.Add(new DateTimePoint(ts, Math.Clamp(snapshot.GpuUsagePercent.Value, 0, 100)));
        }

        PruneOldPoints(_cpuTempPoints, cutoff);
        PruneOldPoints(_gpuTempPoints, cutoff);
        PruneOldPoints(_cpuUsagePoints, cutoff);
        PruneOldPoints(_gpuUsagePoints, cutoff);
    }

    private void ApplyChartMode()
    {
        DispatchToUi(() =>
        {
            ChartSeries.Clear();
            if (_chartMode == ChartDisplayMode.Temperature)
            {
                ChartSeries.Add(_cpuTempSeries);
                ChartSeries.Add(_gpuTempSeries);
                _yAxis.MaxLimit = 110;
                _yAxis.Labeler = value => $"{value:0}°C";
            }
            else
            {
                ChartSeries.Add(_cpuUsageSeries);
                ChartSeries.Add(_gpuUsageSeries);
                _yAxis.MaxLimit = 100;
                _yAxis.Labeler = value => $"{value:0}%";
            }

            // Re-assign array reference so LiveCharts2 reliably refreshes axis limit/labeler
            YAxes = [_yAxis];
        });
    }

    private void DispatchToUi(Action action)
    {
        if (Interlocked.CompareExchange(ref _isShutdown, 0, 0) != 0)
        {
            return;
        }

        try
        {
            _uiDispatcher(() =>
            {
                if (Interlocked.CompareExchange(ref _isShutdown, 0, 0) != 0)
                {
                    return;
                }
                action();
            });
        }
        catch (TaskCanceledException)
        {
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void PruneOldPoints(ObservableCollection<DateTimePoint> points, DateTime cutoff)
    {
        while (points.Count > 0 && points[0].DateTime < cutoff)
        {
            points.RemoveAt(0);
        }
    }

    private static LineSeries<DateTimePoint> CreateLineSeries(
        string name,
        ObservableCollection<DateTimePoint> points,
        SKColor strokeColor,
        SKColor fillColor) =>
        new()
        {
            Name = name,
            Values = points,
            GeometrySize = 0,
            GeometryFill = null,
            GeometryStroke = null,
            LineSmoothness = 0.2,
            Stroke = new SolidColorPaint(strokeColor) { StrokeThickness = 2.5f },
            Fill = new SolidColorPaint(fillColor)
        };

    private double? GetPeakTempForDrive(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return null;
        }
        lock (_stateLock)
        {
            return _peakDriveTempsById.TryGetValue(deviceId, out double temp) ? temp : null;
        }
    }

    private void UpdateSsdsInUi(IReadOnlyList<SsdHealthInfo> ssds, Dictionary<string, double>? peakDriveTemps)
    {
        string? desiredDeviceId = _selectedSsd?.DeviceId;
        _isUpdatingSsds = true;
        try
        {
            // Mutate in place where possible so open ComboBox dropdowns do not flicker/close
            for (int i = 0; i < ssds.Count; i++)
            {
                if (i < AvailableSsds.Count)
                {
                    AvailableSsds[i] = ssds[i];
                }
                else
                {
                    AvailableSsds.Add(ssds[i]);
                }
            }

            while (AvailableSsds.Count > ssds.Count)
            {
                AvailableSsds.RemoveAt(AvailableSsds.Count - 1);
            }

            HasSsds = AvailableSsds.Count > 0;
            OnPropertyChanged(nameof(ShowLifeProgressBar));

            SsdHealthInfo? nextSelected = null;
            if (AvailableSsds.Count > 0)
            {
                if (!string.IsNullOrEmpty(desiredDeviceId))
                {
                    nextSelected = AvailableSsds.FirstOrDefault(s =>
                        string.Equals(s.DeviceId, desiredDeviceId, StringComparison.OrdinalIgnoreCase));
                }
                nextSelected ??= AvailableSsds[0];
            }

            _selectedSsd = nextSelected;
            OnPropertyChanged(nameof(SelectedSsd));
        }
        finally
        {
            _isUpdatingSsds = false;
        }

        double? selectedPeakTemp = null;
        if (_selectedSsd != null &&
            !string.IsNullOrEmpty(_selectedSsd.DeviceId) &&
            peakDriveTemps != null &&
            peakDriveTemps.TryGetValue(_selectedSsd.DeviceId, out double pt))
        {
            selectedPeakTemp = pt;
        }

        ApplySelectedSsdMetrics(_selectedSsd, selectedPeakTemp);
        UpdateSsdWarningBanner();
    }

    private void ApplySelectedSsdMetrics(SsdHealthInfo? drive, double? peakDriveTemp)
    {
        SsdPeakTempDisplay = peakDriveTemp.HasValue ? $"Peak {peakDriveTemp.Value:F1}°C" : "Peak N/A";

        if (drive == null)
        {
            SelectedDriveMediaKind = StorageMediaKind.Unknown;
            SelectedDriveTypeBadge = "磁碟";
            IsSelectedDriveHdd = false;
            SsdModelDisplay = "未偵測到磁碟";
            SsdBusCapacityDisplay = "N/A";
            SsdHealthStatus = SsdHealthStatus.Unknown;
            SsdHealthBadgeText = "未知";
            SsdHealthSummary = "等待檢測...";
            SsdTempDisplay = "N/A";
            SsdTempAvailable = false;
            SsdRemainingLifePercent = 0;
            SsdRemainingLifeDisplay = "N/A";
            SsdDataWrittenDisplay = "N/A";
            SsdPowerOnHoursDisplay = "N/A";
            SsdErrorCount = null;
            SsdErrorCountDisplay = "N/A";
            DriveMetric2Label = "剩餘壽命";
            DriveMetric2Value = "N/A";
            DriveMetric2IsAlert = false;
            DriveMetric3Label = "總寫入量 (TBW)";
            DriveMetric3Value = "N/A";
            return;
        }

        SelectedDriveMediaKind = drive.MediaKind;
        SelectedDriveTypeBadge = FormatMediaKindTag(drive.MediaKind);
        IsSelectedDriveHdd = drive.MediaKind == StorageMediaKind.Hdd;

        SsdModelDisplay = string.IsNullOrWhiteSpace(drive.ModelName) ? "未知磁碟" : drive.ModelName;
        SsdBusCapacityDisplay = drive.CapacityGb is > 0
            ? $"{drive.BusType} · {drive.CapacityGb.Value:F0} GB"
            : drive.BusType;
        SsdHealthStatus = drive.HealthStatus;
        SsdHealthBadgeText = drive.HealthStatus switch
        {
            SsdHealthStatus.Healthy => "良好",
            SsdHealthStatus.Warning => "警告",
            SsdHealthStatus.Critical => "危險",
            _ => "未知"
        };
        SsdHealthSummary = string.IsNullOrWhiteSpace(drive.HealthSummary) ? "無法讀取完整健康資訊" : drive.HealthSummary;
        SsdTempAvailable = drive.TemperatureC.HasValue;
        SsdTempDisplay = drive.TemperatureC.HasValue ? $"{drive.TemperatureC.Value:F1}°C" : "N/A";

        if (drive.RemainingLifePercent.HasValue)
        {
            double life = Math.Clamp(drive.RemainingLifePercent.Value, 0, 100);
            SsdRemainingLifePercent = life;
            SsdRemainingLifeDisplay = $"{life:F0}%";
        }
        else
        {
            SsdRemainingLifePercent = 0;
            SsdRemainingLifeDisplay = "N/A";
        }

        SsdDataWrittenDisplay = drive.TotalDataWrittenGb.HasValue
            ? FormatDataSize(drive.TotalDataWrittenGb.Value)
            : "N/A";

        if (drive.MediaKind == StorageMediaKind.Hdd)
        {
            DriveMetric2Label = "壞軌 / 重配置";
            if (drive.ReallocatedSectors.HasValue || drive.PendingSectors.HasValue || drive.UncorrectableSectors.HasValue)
            {
                var nonZero = new List<string>(3);
                if (drive.ReallocatedSectors is > 0)
                {
                    nonZero.Add($"重配 {drive.ReallocatedSectors.Value}");
                }
                if (drive.PendingSectors is > 0)
                {
                    nonZero.Add($"待處 {drive.PendingSectors.Value}");
                }
                if (drive.UncorrectableSectors is > 0)
                {
                    nonZero.Add($"無法修 {drive.UncorrectableSectors.Value}");
                }
                DriveMetric2Value = nonZero.Count == 0 ? "0 (正常)" : string.Join(" / ", nonZero);
            }
            else
            {
                DriveMetric2Value = "N/A";
            }

            DriveMetric2IsAlert =
                drive.ReallocatedSectors is > 0 ||
                drive.PendingSectors is > 0 ||
                drive.UncorrectableSectors is > 0 ||
                drive.SpinRetryCount is > 0;

            DriveMetric3Label = "啟停次數";
            DriveMetric3Value = drive.StartStopOrPowerCycles.HasValue
                ? $"{drive.StartStopOrPowerCycles.Value:N0} 次"
                : drive.TotalDataWrittenGb.HasValue
                    ? FormatDataSize(drive.TotalDataWrittenGb.Value)
                    : "N/A";
        }
        else
        {
            DriveMetric2Label = "剩餘壽命";
            DriveMetric2Value = SsdRemainingLifeDisplay;
            DriveMetric2IsAlert = drive.RemainingLifePercent is <= 20.0;
            DriveMetric3Label = "總寫入量 (TBW)";
            DriveMetric3Value = SsdDataWrittenDisplay;
        }

        SsdPowerOnHoursDisplay = drive.PowerOnHours.HasValue
            ? $"{drive.PowerOnHours.Value:N0} 小時"
            : "N/A";

        SsdErrorCount = drive.MediaOrIoErrors;
        SsdErrorCountDisplay = drive.MediaOrIoErrors.HasValue
            ? $"{drive.MediaOrIoErrors.Value:N0}"
            : "N/A";
    }

    private void UpdateSsdWarningBanner()
    {
        var warnings = AvailableSsds
            .Where(s => s.HealthStatus is SsdHealthStatus.Warning or SsdHealthStatus.Critical)
            .ToList();

        if (warnings.Count == 0)
        {
            HasAnySsdWarning = false;
            SsdGlobalWarningText = string.Empty;
            return;
        }

        var others = _selectedSsd == null
            ? warnings
            : warnings
                .Where(s => !string.Equals(s.DeviceId, _selectedSsd.DeviceId, StringComparison.OrdinalIgnoreCase))
                .ToList();

        string text = others.Count > 0
            ? $"其他磁碟狀態異常：{string.Join("、", others.Select(s => $"[{FormatMediaKindTag(s.MediaKind)}] {s.ModelName}（{s.HealthSummary}）"))}"
            : $"磁碟狀態警示：{string.Join("、", warnings.Select(s => $"[{FormatMediaKindTag(s.MediaKind)}] {s.ModelName}（{s.HealthSummary}）"))}";

        HasAnySsdWarning = true;
        SsdGlobalWarningText = text;
    }

    private static string BuildSsdSummaryText(HardwareSnapshot? snapshot)
    {
        if (snapshot == null || snapshot.SsdList.Count == 0)
        {
            return "無磁碟資訊";
        }

        var ordered = snapshot.SsdList
            .OrderByDescending(s => s.HealthStatus switch
            {
                SsdHealthStatus.Critical => 3,
                SsdHealthStatus.Warning => 2,
                SsdHealthStatus.Healthy => 1,
                _ => 0
            })
            .ToList();

        var parts = ordered.Take(3).Select(s =>
        {
            string tag = FormatMediaKindTag(s.MediaKind);
            string life = s.MediaKind != StorageMediaKind.Hdd && s.RemainingLifePercent.HasValue
                ? $"（剩餘 {s.RemainingLifePercent.Value:F0}%）"
                : string.Empty;
            return $"[{tag}] {s.ModelName}：{s.HealthSummary}{life}";
        });

        string joined = string.Join("；", parts);
        if (ordered.Count > 3)
        {
            joined += $"（共 {ordered.Count} 顆）";
        }
        return joined;
    }

    private static string FormatMediaKindTag(StorageMediaKind kind) =>
        kind switch
        {
            StorageMediaKind.Ssd => "SSD",
            StorageMediaKind.Hdd => "HDD",
            _ => "磁碟"
        };

    private static string FormatDataSize(double gb) =>
        gb >= 1024.0
            ? $"{gb / 1024.0:F1} TB"
            : $"{gb:F1} GB";

    private static StatusTone MapStopReasonToTone(string stopReason) =>
        stopReason switch
        {
            "測試完成" => StatusTone.Success,
            "已觸發過熱保護" or "已觸發記憶體錯誤停止" or "已觸發 SSD 健康異常停止" or "已觸發 HDD 健康異常停止" or "已緊急停止" => StatusTone.Danger,
            "使用者停止" or "GPU 測試中止" or "測試已結束" => StatusTone.Warning,
            _ => StatusTone.Idle
        };

    private static string FormatMinutesSeconds(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }
        int totalMinutes = (int)Math.Floor(span.TotalMinutes);
        return $"{totalMinutes:00}:{span.Seconds:00}";
    }

    internal static string FormatElapsedTime(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }
        return elapsed.TotalHours >= 1.0
            ? $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}"
            : $"{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
    }
}
