using WinBurnLab.Models;
using WinBurnLab.Services;
using WinBurnLab.ViewModels;
using Xunit;

namespace WinBurnLab.Tests;

public sealed class MainViewModelTests
{
    private sealed class FakeHardwareMonitorService : IHardwareMonitorService
    {
        public event EventHandler<HardwareSnapshot>? OnSnapshotUpdated;
        public HardwareSnapshot? LatestSnapshot { get; private set; }
        public bool Started { get; private set; }
        public bool Disposed { get; private set; }
        public string? SelectedGpu { get; private set; }
        public int RefreshSsdCalls { get; private set; }

        public void Start() => Started = true;
        public void SetSelectedGpu(string? gpuName) => SelectedGpu = gpuName;
        public IReadOnlyList<string> GetMonitoredGpuNames() => Array.Empty<string>();
        public void RefreshSsdHealthNow() => RefreshSsdCalls++;

        public void Emit(HardwareSnapshot snapshot)
        {
            LatestSnapshot = snapshot;
            OnSnapshotUpdated?.Invoke(this, snapshot);
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeCpuStressService : ICpuStressService
    {
        public int RunCalls { get; private set; }
        public bool WasCancelled { get; private set; }
        public TaskCompletionSource StartedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(int threadCount, CancellationToken cancellationToken)
        {
            RunCalls++;
            StartedTcs.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
            }
        }
    }

    private sealed class FakeGpuStressService : IGpuStressService
    {
        private readonly IReadOnlyList<GpuAdapterInfo> _gpus;
        public int RunCalls { get; private set; }
        public bool WasCancelled { get; private set; }
        public TaskCompletionSource StartedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeGpuStressService(IReadOnlyList<GpuAdapterInfo>? gpus = null)
        {
            _gpus = gpus ??
            [
                new GpuAdapterInfo("NVIDIA RTX 4070 (12.0 GB 獨顯)", "NVIDIA RTX 4070", 1234L, 12UL * 1024 * 1024 * 1024, true, true)
            ];
        }

        public IReadOnlyList<GpuAdapterInfo> EnumerateGpus() => _gpus;

        public async Task RunAsync(GpuAdapterInfo? adapter, CancellationToken cancellationToken, Action<string>? onError = null)
        {
            RunCalls++;
            StartedTcs.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
            }
        }
    }

    private sealed class FakeRamStressService : IRamStressService
    {
        public int RunCalls { get; private set; }
        public bool WasCancelled { get; private set; }
        public Action<long>? ErrorCallback { get; private set; }
        public Action<string>? StatusCallback { get; private set; }
        public Action<RamTestProgress>? ProgressCallback { get; private set; }
        public TaskCompletionSource StartedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(
            int targetPercent,
            CancellationToken cancellationToken,
            Action<long>? onErrorDetected = null,
            Action<string>? onStatusChanged = null,
            Action<RamTestProgress>? onProgress = null)
        {
            RunCalls++;
            ErrorCallback = onErrorDetected;
            StatusCallback = onStatusChanged;
            ProgressCallback = onProgress;
            StartedTcs.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                WasCancelled = true;
            }
        }
    }

    private static HardwareSnapshot MakeSnapshot(
        DateTime? timestamp = null,
        double? cpuTemp = 55.0,
        double? cpuUsage = 25.0,
        double? cpuClock = 4200.0,
        double? cpuPower = 65.0,
        double? gpuTemp = 50.0,
        double? gpuUsage = 10.0,
        double? gpuClock = 1800.0,
        double? gpuPower = 35.0,
        IReadOnlyList<SsdHealthInfo>? ssds = null) =>
        new(
            Timestamp: timestamp ?? DateTime.Now,
            CpuName: "Test CPU",
            CpuTemperatureC: cpuTemp,
            CpuUsagePercent: cpuUsage,
            CpuClockMhz: cpuClock,
            CpuPowerWatts: cpuPower,
            GpuName: "NVIDIA RTX 4070",
            GpuTemperatureC: gpuTemp,
            GpuUsagePercent: gpuUsage,
            GpuClockMhz: gpuClock,
            GpuPowerWatts: gpuPower,
            RamUsedGb: 8.0,
            RamAvailableGb: 24.0,
            RamTotalGb: 32.0,
            RamUsagePercent: 25.0,
            Ssds: ssds);

    private static SsdHealthInfo MakeSsd(
        string deviceId = "0",
        string model = "Samsung 980 PRO",
        SsdHealthStatus status = SsdHealthStatus.Healthy,
        string summary = "健康良好",
        double? tempC = 42.0,
        double? remainingLife = 97.0,
        long? errors = 0,
        StorageMediaKind mediaKind = StorageMediaKind.Ssd,
        long? reallocatedSectors = null,
        long? pendingSectors = null,
        long? uncorrectableSectors = null,
        long? spinRetryCount = null,
        long? startStopOrPowerCycles = null) =>
        new(
            DeviceId: deviceId,
            ModelName: model,
            BusType: mediaKind == StorageMediaKind.Hdd ? "SATA" : "NVMe",
            CapacityGb: mediaKind == StorageMediaKind.Hdd ? 2000.0 : 1000.0,
            HealthStatus: status,
            HealthSummary: summary,
            TemperatureC: tempC,
            RemainingLifePercent: mediaKind == StorageMediaKind.Hdd ? null : remainingLife,
            AvailableSparePercent: mediaKind == StorageMediaKind.Hdd ? null : 100.0,
            TotalDataWrittenGb: mediaKind == StorageMediaKind.Hdd ? null : 2048.0,
            TotalDataReadGb: mediaKind == StorageMediaKind.Hdd ? null : 1024.0,
            PowerOnHours: 1200,
            MediaOrIoErrors: errors,
            HasCriticalWarning: false,
            LastCheckedAt: DateTime.Now,
            MediaKind: mediaKind,
            ReallocatedSectors: reallocatedSectors,
            PendingSectors: pendingSectors,
            UncorrectableSectors: uncorrectableSectors,
            SpinRetryCount: spinRetryCount,
            StartStopOrPowerCycles: startStopOrPowerCycles);

    [Fact]
    public async Task ThermalAutoStop_CpuExceedsLimit_CancelsAlertsAndShowsSummary()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertTitle = null;
        string? alertMsg = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (t, m) => { alertTitle = t; alertMsg = m; },
            showSummary: s => summary = s);

        vm.CpuMaxTempC = 85.0;
        vm.GpuMaxTempC = 90.0;
        monitor.Emit(MakeSnapshot(cpuTemp: 60.0, cpuPower: 80.0, gpuTemp: 55.0, gpuPower: 100.0));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);
        Assert.True(vm.IsRunning);

        // Emit snapshot crossing CPU threshold
        monitor.Emit(MakeSnapshot(cpuTemp: 86.5, cpuPower: 142.3, gpuTemp: 68.0, gpuPower: 195.5));

        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.True(cpu.WasCancelled);
        Assert.True(gpu.WasCancelled);
        Assert.True(ram.WasCancelled);
        Assert.Equal("已觸發過熱保護", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.NotNull(alertTitle);
        Assert.Contains("86.5", alertMsg);
        Assert.NotNull(summary);
        Assert.Equal("已觸發過熱保護", summary!.StopReason);
        Assert.Equal(86.5, summary.PeakCpuTempC);
        Assert.Equal(142.3, summary.PeakCpuPowerW);
        Assert.Equal(68.0, summary.PeakGpuTempC);
        Assert.Equal(195.5, summary.PeakGpuPowerW);
    }

    [Fact]
    public async Task ThermalAutoStop_GpuExceedsLimit_CancelsAlertsAndShowsSummary()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertMsg = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (_, m) => alertMsg = m,
            showSummary: s => summary = s);

        vm.CpuMaxTempC = 95.0;
        vm.GpuMaxTempC = 80.0;
        monitor.Emit(MakeSnapshot(cpuTemp: 65.0, cpuPower: 90.0, gpuTemp: 60.0, gpuPower: 150.0));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        // Emit snapshot crossing GPU threshold exactly at limit
        monitor.Emit(MakeSnapshot(cpuTemp: 70.0, cpuPower: 110.0, gpuTemp: 80.0, gpuPower: 265.0));

        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.True(gpu.WasCancelled);
        Assert.Equal("已觸發過熱保護", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.Contains("80.0", alertMsg);
        Assert.NotNull(summary);
        Assert.Equal("已觸發過熱保護", summary!.StopReason);
        Assert.Equal(80.0, summary.PeakGpuTempC);
        Assert.Equal(265.0, summary.PeakGpuPowerW);
    }

    [Fact]
    public async Task RamErrorAutoStop_WhenEnabled_StopsImmediatelyAndAlerts()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertMsg = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (_, m) => alertMsg = m,
            showSummary: s => summary = s);

        vm.StopOnRamError = true;
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await ram.StartedTcs.Task;

        ram.ErrorCallback!.Invoke(3);

        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal(3, vm.RamErrorCount);
        Assert.Equal("已觸發記憶體錯誤停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.NotNull(alertMsg);
        Assert.NotNull(summary);
        Assert.Equal("已觸發記憶體錯誤停止", summary!.StopReason);
        Assert.Equal(3, summary.RamErrors);
    }

    [Fact]
    public async Task RamErrorAutoStop_WhenDisabled_ContinuesRunningUntilStopped()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (_, _) => { },
            showSummary: s => summary = s);

        vm.StopOnRamError = false;
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await ram.StartedTcs.Task;

        ram.ErrorCallback!.Invoke(5);
        await Task.Delay(50);

        // Must still be running
        Assert.True(vm.IsRunning);
        Assert.False(runTask.IsCompleted);
        Assert.Equal(5, vm.RamErrorCount);

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已緊急停止", vm.StatusText);
        Assert.NotNull(summary);
        Assert.Equal(5, summary!.RamErrors);
    }

    [Fact]
    public async Task UnavailableTemperature_ShowsWarningBannerAndHonorsConfirmation()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        bool confirmResult = false;
        int confirmCalls = 0;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => { confirmCalls++; return confirmResult; });

        monitor.Emit(MakeSnapshot(cpuTemp: null, gpuTemp: 52.0));

        Assert.True(vm.ShowTempWarningBanner);
        Assert.Equal("N/A", vm.CpuTempDisplay);
        Assert.False(vm.CpuTempAvailable);

        // Confirmation returns false -> start aborted
        vm.StartStopCommand.Execute(null);
        Assert.Equal(1, confirmCalls);
        Assert.False(vm.IsRunning);
        Assert.Equal(0, cpu.RunCalls);

        // Confirmation returns true -> start proceeds
        confirmResult = true;
        Task runTask = vm.StartAsync();
        await cpu.StartedTcs.Task;
        Assert.Equal(2, confirmCalls);
        Assert.True(vm.IsRunning);
        Assert.Equal(1, cpu.RunCalls);

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void RollingChart_PrunesPointsOlderThan60SecondsAndSwitchesMode()
    {
        var monitor = new FakeHardwareMonitorService();
        var vm = new MainViewModel(
            monitor,
            new FakeCpuStressService(),
            new FakeGpuStressService(),
            new FakeRamStressService(),
            uiDispatcher: a => a());

        DateTime baseTime = new(2026, 1, 1, 12, 0, 0);

        // Emit 75 snapshots (t = 0..74s); only points in [14s..74s] (61 points) remain after pruning (< t - 60s)
        for (int s = 0; s < 75; s++)
        {
            monitor.Emit(MakeSnapshot(
                timestamp: baseTime.AddSeconds(s),
                cpuTemp: 50 + (s % 20),
                gpuTemp: 45 + (s % 15),
                cpuUsage: 30 + (s % 50),
                gpuUsage: 20 + (s % 40)));
        }

        DateTime expectedCutoff = baseTime.AddSeconds(74 - MainViewModel.RollingWindowSeconds);
        Assert.Equal(61, vm.CpuTempPointCount);
        Assert.Equal(61, vm.GpuTempPointCount);
        Assert.Equal(61, vm.CpuUsagePointCount);
        Assert.Equal(61, vm.GpuUsagePointCount);
        Assert.All(vm.CpuTempPoints, p => Assert.True(p.DateTime >= expectedCutoff));

        // Initial mode: Temperature
        Assert.Equal(ChartDisplayMode.Temperature, vm.ChartMode);
        Assert.True(vm.IsTemperatureChart);
        Assert.Equal(110, vm.YAxes[0].MaxLimit);
        Assert.Contains("溫度", vm.ChartSeries[0].Name);

        // Switch to Usage mode
        vm.SelectUsageChartCommand.Execute(null);
        Assert.Equal(ChartDisplayMode.Usage, vm.ChartMode);
        Assert.True(vm.IsUsageChart);
        Assert.Equal(100, vm.YAxes[0].MaxLimit);
        Assert.Contains("使用率", vm.ChartSeries[0].Name);

        // Switch back to Temperature mode
        vm.SelectTemperatureChartCommand.Execute(null);
        Assert.Equal(ChartDisplayMode.Temperature, vm.ChartMode);
        Assert.Equal(110, vm.YAxes[0].MaxLimit);
        Assert.Contains("溫度", vm.ChartSeries[0].Name);
    }

    [Fact]
    public async Task CountdownReachingZero_StopsWithCompletedStatus()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            showSummary: s => summary = s);

        vm.CountdownDurationOverride = TimeSpan.FromMilliseconds(120);
        vm.CountdownTickInterval = TimeSpan.FromMilliseconds(30);
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("測試完成", vm.StatusText);
        Assert.Equal(StatusTone.Success, vm.StatusTone);
        Assert.Equal("00:00", vm.RemainingTimeText);
        Assert.NotNull(summary);
        Assert.Equal("測試完成", summary!.StopReason);
    }

    [Fact]
    public async Task EmergencyStopCommand_CancelsActiveRunAndReportsEmergencyStop()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            showSummary: s => summary = s);

        monitor.Emit(MakeSnapshot());
        Assert.False(vm.EmergencyStopCommand.CanExecute(null));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);
        Assert.True(vm.EmergencyStopCommand.CanExecute(null));

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.False(vm.EmergencyStopCommand.CanExecute(null));
        Assert.Equal("已緊急停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.NotNull(summary);
        Assert.Equal("已緊急停止", summary!.StopReason);
    }

    [Fact]
    public async Task Shutdown_CancelsRunUnsubscribesDisposesAndSuppressesQueuedUiActions()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        var queuedActions = new List<Action>();
        bool deferUi = false;
        bool summaryShown = false;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a =>
            {
                if (deferUi)
                {
                    queuedActions.Add(a);
                }
                else
                {
                    a();
                }
            },
            confirmDialog: (_, _) => true,
            showSummary: _ => summaryShown = true);

        monitor.Emit(MakeSnapshot(cpuTemp: 55.0));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        // Simulate Dispatcher.BeginInvoke queueing a callback just before Shutdown() runs
        deferUi = true;
        monitor.Emit(MakeSnapshot(cpuTemp: 60.0));
        Assert.NotEmpty(queuedActions);

        vm.Shutdown();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(cpu.WasCancelled);
        Assert.True(gpu.WasCancelled);
        Assert.True(ram.WasCancelled);
        Assert.True(monitor.Disposed);

        // Flushing queued BeginInvoke actions after Shutdown must not update UI or show summary
        foreach (Action action in queuedActions)
        {
            action();
        }
        Assert.False(summaryShown);
        Assert.Equal("55.0°C", vm.CpuTempDisplay);

        // Emitting another snapshot after Shutdown must be ignored (event unsubscribed)
        deferUi = false;
        monitor.Emit(MakeSnapshot(cpuTemp: 99.0));
        Assert.Equal("55.0°C", vm.CpuTempDisplay);
    }

    [Fact]
    public async Task SsdOverheat_RespectsProtectSsdFlag()
    {
        // ProtectSsd = true -> stops with 已觸發過熱保護
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertTitle = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (t, _) => alertTitle = t,
            showSummary: s => summary = s);

        vm.ProtectSsd = true;
        vm.SsdMaxTempC = 68.0;
        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 45.0)]));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 70.0, status: SsdHealthStatus.Warning, summary: "SSD 溫度偏高 (70°C)")]));
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已觸發過熱保護", vm.StatusText);
        Assert.Equal("SSD 過熱保護", alertTitle);
        Assert.NotNull(summary);
        Assert.Equal(70.0, summary!.PeakSsdTempC);
        Assert.Contains("Samsung 980 PRO", summary.SsdHealthSummaryText);

        // ProtectSsd = false -> does NOT stop on SSD overheat
        var monitor2 = new FakeHardwareMonitorService();
        var cpu2 = new FakeCpuStressService();
        var gpu2 = new FakeGpuStressService();
        var ram2 = new FakeRamStressService();

        var vm2 = new MainViewModel(
            monitor2, cpu2, gpu2, ram2,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true);

        vm2.ProtectSsd = false;
        vm2.SsdMaxTempC = 68.0;
        monitor2.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 45.0)]));

        Task runTask2 = vm2.StartAsync();
        await Task.WhenAll(cpu2.StartedTcs.Task, gpu2.StartedTcs.Task, ram2.StartedTcs.Task);

        monitor2.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 75.0, status: SsdHealthStatus.Warning, summary: "SSD 溫度偏高 (75°C)")]));
        await Task.Delay(50);

        Assert.True(vm2.IsRunning);
        Assert.False(runTask2.IsCompleted);

        vm2.EmergencyStopCommand.Execute(null);
        await runTask2.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SsdNewlyCriticalDuringRun_TriggersSsdHealthStop()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertTitle = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (t, _) => alertTitle = t,
            showSummary: s => summary = s);

        vm.ProtectSsd = true;
        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 45.0, status: SsdHealthStatus.Healthy)]));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(tempC: 50.0, status: SsdHealthStatus.Critical, summary: "偵測到媒體/讀寫錯誤 (2)", errors: 2)]));
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已觸發 SSD 健康異常停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.Equal("SSD 健康異常停止", alertTitle);
        Assert.NotNull(summary);
        Assert.Equal("已觸發 SSD 健康異常停止", summary!.StopReason);
        Assert.Equal(50.0, summary.PeakSsdTempC);
        Assert.Contains("偵測到媒體/讀寫錯誤 (2)", summary.SsdHealthSummaryText);
    }

    [Fact]
    public async Task PreStartCriticalSsd_PromptsConfirmationAndAllowsProceedWithoutInstantAbort()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        bool confirmResult = false;
        int confirmCalls = 0;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => { confirmCalls++; return confirmResult; });

        vm.ProtectSsd = true;
        var criticalSsd = MakeSsd(tempC: 44.0, status: SsdHealthStatus.Critical, summary: "剩餘壽命危急 (8%)", remainingLife: 8.0);
        monitor.Emit(MakeSnapshot(ssds: [criticalSsd]));

        // Confirm returns false -> start aborted
        vm.StartStopCommand.Execute(null);
        Assert.Equal(1, confirmCalls);
        Assert.False(vm.IsRunning);
        Assert.Equal(0, cpu.RunCalls);

        // Confirm returns true -> starts and does NOT immediately abort on tick 1
        confirmResult = true;
        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);
        Assert.Equal(2, confirmCalls);
        Assert.True(vm.IsRunning);

        monitor.Emit(MakeSnapshot(ssds: [criticalSsd]));
        await Task.Delay(50);
        Assert.True(vm.IsRunning);
        Assert.False(runTask.IsCompleted);

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void SsdSelectionAndRefreshCommand_PreserveDeviceIdAndInvokeMonitor()
    {
        var monitor = new FakeHardwareMonitorService();
        var vm = new MainViewModel(
            monitor,
            new FakeCpuStressService(),
            new FakeGpuStressService(),
            new FakeRamStressService(),
            uiDispatcher: a => a());

        var ssd0 = MakeSsd(deviceId: "0", model: "Drive Zero", tempC: 40.0);
        var ssd1 = MakeSsd(deviceId: "1", model: "Drive One", tempC: 48.0);
        monitor.Emit(MakeSnapshot(ssds: [ssd0, ssd1]));

        Assert.Equal("0", vm.SelectedSsd?.DeviceId);
        vm.SelectedSsd = vm.AvailableSsds[1];
        Assert.Equal("1", vm.SelectedSsd?.DeviceId);
        Assert.Equal("Drive One", vm.SsdModelDisplay);

        // Next 1s snapshot with updated temps must preserve DeviceId == "1"
        var ssd0Next = MakeSsd(deviceId: "0", model: "Drive Zero", tempC: 41.0);
        var ssd1Next = MakeSsd(deviceId: "1", model: "Drive One", tempC: 51.5);
        monitor.Emit(MakeSnapshot(ssds: [ssd0Next, ssd1Next]));

        Assert.Equal("1", vm.SelectedSsd?.DeviceId);
        Assert.Equal("51.5°C", vm.SsdTempDisplay);

        // RefreshSsdHealthCommand calls monitor.RefreshSsdHealthNow()
        vm.RefreshSsdHealthCommand.Execute(null);
        Assert.Equal(1, monitor.RefreshSsdCalls);
    }

    [Fact]
    public async Task HddOverheat_UsesSeparateHddThresholdAndRespectsProtectFlag()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertTitle = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (t, _) => alertTitle = t,
            showSummary: s => summary = s);

        vm.ProtectSsd = true;
        vm.SsdMaxTempC = 70.0;
        vm.HddMaxTempC = 55.0;

        var ssdInit = MakeSsd(deviceId: "0", model: "Samsung 980 PRO", tempC: 45.0, mediaKind: StorageMediaKind.Ssd);
        var hddInit = MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 36.0, mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0, startStopOrPowerCycles: 500);
        monitor.Emit(MakeSnapshot(ssds: [ssdInit, hddInit]));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        // 58°C on SSD must NOT trigger SSD 70°C limit while HDD stays at 40°C
        monitor.Emit(MakeSnapshot(ssds:
        [
            MakeSsd(deviceId: "0", model: "Samsung 980 PRO", tempC: 58.0, mediaKind: StorageMediaKind.Ssd),
            MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 40.0, mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0, startStopOrPowerCycles: 500)
        ]));
        await Task.Delay(50);
        Assert.True(vm.IsRunning);
        Assert.False(runTask.IsCompleted);

        // 55°C on HDD MUST trigger HDD overheat stop
        monitor.Emit(MakeSnapshot(ssds:
        [
            MakeSsd(deviceId: "0", model: "Samsung 980 PRO", tempC: 58.0, mediaKind: StorageMediaKind.Ssd),
            MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 55.0, status: SsdHealthStatus.Warning, summary: "HDD 溫度偏高 (55°C)", mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0, startStopOrPowerCycles: 500)
        ]));
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已觸發過熱保護", vm.StatusText);
        Assert.Equal("HDD 過熱保護", alertTitle);
        Assert.NotNull(summary);
        Assert.Equal(58.0, summary!.PeakSsdTempC);
        Assert.Equal(55.0, summary.PeakHddTempC);

        // ProtectSsd = false -> HDD overheat does NOT stop
        var monitor2 = new FakeHardwareMonitorService();
        var cpu2 = new FakeCpuStressService();
        var gpu2 = new FakeGpuStressService();
        var ram2 = new FakeRamStressService();

        var vm2 = new MainViewModel(
            monitor2, cpu2, gpu2, ram2,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true);

        vm2.ProtectSsd = false;
        vm2.HddMaxTempC = 55.0;
        monitor2.Emit(MakeSnapshot(ssds: [hddInit]));

        Task runTask2 = vm2.StartAsync();
        await Task.WhenAll(cpu2.StartedTcs.Task, gpu2.StartedTcs.Task, ram2.StartedTcs.Task);

        monitor2.Emit(MakeSnapshot(ssds: [MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 59.0, status: SsdHealthStatus.Warning, mediaKind: StorageMediaKind.Hdd)]));
        await Task.Delay(50);
        Assert.True(vm2.IsRunning);
        Assert.False(runTask2.IsCompleted);

        vm2.EmergencyStopCommand.Execute(null);
        await runTask2.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HddNewlyCriticalDuringRun_TriggersHddHealthStop()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        string? alertTitle = null;
        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (t, _) => alertTitle = t,
            showSummary: s => summary = s);

        vm.ProtectSsd = true;
        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 36.0, status: SsdHealthStatus.Healthy, mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0)]));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        monitor.Emit(MakeSnapshot(ssds: [MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 41.0, status: SsdHealthStatus.Critical, summary: "偵測到無法修正壞軌 (1)", mediaKind: StorageMediaKind.Hdd, uncorrectableSectors: 1, errors: 1)]));
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已觸發 HDD 健康異常停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.Equal("HDD 健康異常停止", alertTitle);
        Assert.NotNull(summary);
        Assert.Equal("已觸發 HDD 健康異常停止", summary!.StopReason);
        Assert.Equal(41.0, summary.PeakHddTempC);
        Assert.Contains("[HDD] WD Blue 2TB", summary.SsdHealthSummaryText);
    }

    [Fact]
    public async Task AdaptiveStorageCard_SwitchesBetweenSsdAndHddWithPerDrivePeakTemps()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true);

        var ssd = MakeSsd(deviceId: "0", model: "Samsung 980 PRO", tempC: 46.0, remainingLife: 95.0, mediaKind: StorageMediaKind.Ssd);
        var hdd = MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 35.0, mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 0, uncorrectableSectors: 0, startStopOrPowerCycles: 1234);
        monitor.Emit(MakeSnapshot(ssds: [ssd, hdd]));

        // Default selection is SSD (index 0)
        Assert.Equal("SSD", vm.SelectedDriveTypeBadge);
        Assert.True(vm.ShowLifeProgressBar);
        Assert.Equal("剩餘壽命", vm.DriveMetric2Label);
        Assert.Equal("95%", vm.DriveMetric2Value);
        Assert.Equal("總寫入量 (TBW)", vm.DriveMetric3Label);

        // Start a run and feed distinct temperatures for SSD (62.5°C) vs HDD (43.0°C)
        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        monitor.Emit(MakeSnapshot(ssds:
        [
            MakeSsd(deviceId: "0", model: "Samsung 980 PRO", tempC: 62.5, remainingLife: 95.0, mediaKind: StorageMediaKind.Ssd),
            MakeSsd(deviceId: "1", model: "WD Blue 2TB", tempC: 43.0, mediaKind: StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 0, uncorrectableSectors: 0, startStopOrPowerCycles: 1234)
        ]));

        Assert.Equal("Peak 62.5°C", vm.SsdPeakTempDisplay);

        // Switch to HDD -> adaptive labels & HDD's own peak temperature
        vm.SelectedSsd = vm.AvailableSsds[1];
        Assert.Equal("HDD", vm.SelectedDriveTypeBadge);
        Assert.False(vm.ShowLifeProgressBar);
        Assert.Equal("壞軌 / 重配置", vm.DriveMetric2Label);
        Assert.Equal("0 (正常)", vm.DriveMetric2Value);
        Assert.False(vm.DriveMetric2IsAlert);
        Assert.Equal("啟停次數", vm.DriveMetric3Label);
        Assert.Equal("1,234 次", vm.DriveMetric3Value);
        Assert.Equal("Peak 43.0°C", vm.SsdPeakTempDisplay);

        // Switch back to SSD -> SSD's own peak temperature restored
        vm.SelectedSsd = vm.AvailableSsds[0];
        Assert.Equal("Peak 62.5°C", vm.SsdPeakTempDisplay);

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void InfiniteLoopToggle_UpdatesCanEditDurationHeaderAndIdleTimer()
    {
        var vm = new MainViewModel(
            new FakeHardwareMonitorService(),
            new FakeCpuStressService(),
            new FakeGpuStressService(),
            new FakeRamStressService(),
            uiDispatcher: a => a());

        Assert.False(vm.InfiniteLoop);
        Assert.True(vm.CanEditDuration);
        Assert.Equal("剩餘時間", vm.TimerHeaderLabel);
        Assert.Equal("10:00", vm.RemainingTimeText);

        vm.InfiniteLoop = true;
        Assert.False(vm.CanEditDuration);
        Assert.Equal("已執行時間", vm.TimerHeaderLabel);
        Assert.Equal("00:00", vm.RemainingTimeText);

        // Changing DurationMinutes while InfiniteLoop is true must keep RemainingTimeText at 00:00
        vm.DurationMinutes = 15;
        Assert.Equal("00:00", vm.RemainingTimeText);

        // Turning InfiniteLoop off restores DurationMinutes display
        vm.InfiniteLoop = false;
        Assert.True(vm.CanEditDuration);
        Assert.Equal("剩餘時間", vm.TimerHeaderLabel);
        Assert.Equal("15:00", vm.RemainingTimeText);
    }

    [Theory]
    [InlineData(-5, "00:00")]
    [InlineData(0, "00:00")]
    [InlineData(309, "05:09")]
    [InlineData(3723, "01:02:03")]
    [InlineData(90000, "25:00:00")]
    public void FormatElapsedTime_FormatsUnderAndOverOneHourCorrectly(int totalSeconds, string expected)
    {
        string formatted = MainViewModel.FormatElapsedTime(TimeSpan.FromSeconds(totalSeconds));
        Assert.Equal(expected, formatted);
    }

    [Fact]
    public async Task InfiniteLoopRun_DoesNotAutoStopOnDuration_TicksAndStopsOnEmergencyOrThermal()
    {
        // Part 1: Does NOT stop after 100ms CountdownDurationOverride, ticks elapsed timer, stops cleanly on EmergencyStopCommand
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        TestRunSummary? emergencySummary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            showSummary: s => emergencySummary = s);

        vm.InfiniteLoop = true;
        vm.CountdownDurationOverride = TimeSpan.FromMilliseconds(100);
        vm.CountdownTickInterval = TimeSpan.FromMilliseconds(30);
        monitor.Emit(MakeSnapshot(cpuTemp: 55.0, gpuTemp: 50.0));

        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);
        Assert.True(vm.IsRunning);
        Assert.False(vm.CanEditDuration);

        // Wait ~1.15s (well past 100ms CountdownDurationOverride) so elapsed timer ticks visibly to >= 00:01
        await Task.Delay(1150);
        Assert.True(vm.IsRunning);
        Assert.False(runTask.IsCompleted);
        Assert.Equal("測試中", vm.StatusText);
        Assert.NotEqual("00:00", vm.RemainingTimeText);
        Assert.Matches(@"^\d{2}:\d{2}(:\d{2})?$", vm.RemainingTimeText);

        vm.EmergencyStopCommand.Execute(null);
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.True(cpu.WasCancelled);
        Assert.True(gpu.WasCancelled);
        Assert.True(ram.WasCancelled);
        Assert.Equal("已緊急停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.NotNull(emergencySummary);
        Assert.Equal("已緊急停止", emergencySummary!.StopReason);
        Assert.True(emergencySummary.Elapsed >= TimeSpan.FromMilliseconds(150));

        // Part 2: InfiniteLoop still stops immediately on thermal protection and emits TestRunSummary
        var monitor2 = new FakeHardwareMonitorService();
        var cpu2 = new FakeCpuStressService();
        var gpu2 = new FakeGpuStressService();
        var ram2 = new FakeRamStressService();

        TestRunSummary? thermalSummary = null;
        string? alertMsg = null;

        var vm2 = new MainViewModel(
            monitor2, cpu2, gpu2, ram2,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (_, m) => alertMsg = m,
            showSummary: s => thermalSummary = s);

        vm2.InfiniteLoop = true;
        vm2.CpuMaxTempC = 85.0;
        vm2.CountdownDurationOverride = TimeSpan.FromMilliseconds(100);
        vm2.CountdownTickInterval = TimeSpan.FromMilliseconds(30);
        monitor2.Emit(MakeSnapshot(cpuTemp: 60.0, gpuTemp: 50.0));

        Task runTask2 = vm2.StartAsync();
        await Task.WhenAll(cpu2.StartedTcs.Task, gpu2.StartedTcs.Task, ram2.StartedTcs.Task);

        // Wait past 100ms to confirm still running, then emit overheat
        await Task.Delay(150);
        Assert.True(vm2.IsRunning);

        monitor2.Emit(MakeSnapshot(cpuTemp: 88.0, cpuPower: 135.0, gpuTemp: 55.0));
        await runTask2.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm2.IsRunning);
        Assert.Equal("已觸發過熱保護", vm2.StatusText);
        Assert.Equal(StatusTone.Danger, vm2.StatusTone);
        Assert.NotNull(alertMsg);
        Assert.NotNull(thermalSummary);
        Assert.Equal("已觸發過熱保護", thermalSummary!.StopReason);
        Assert.Equal(88.0, thermalSummary.PeakCpuTempC);
        Assert.Equal(135.0, thermalSummary.PeakCpuPowerW);
    }

    [Fact]
    public void AppInfoAndHelpGitHubCommands_ExposeMetadataAndInvokeCallbacks()
    {
        int helpCalls = 0;
        string? openedUrl = null;

        var vm = new MainViewModel(
            new FakeHardwareMonitorService(),
            new FakeCpuStressService(),
            new FakeGpuStressService(),
            new FakeRamStressService(),
            uiDispatcher: a => a(),
            openHelp: () => helpCalls++,
            openUrl: url => openedUrl = url);

        Assert.Equal("by ㄚ龍ㄟ唉製作", vm.AuthorCredit);
        Assert.Equal("https://github.com/coffeedo-hi/WinBurnLab", vm.GitHubUrl);
        Assert.Equal($"v{AppInfo.Version}", vm.AppVersionText);

        vm.OpenHelpCommand.Execute(null);
        Assert.Equal(1, helpCalls);

        vm.OpenGitHubCommand.Execute(null);
        Assert.Equal(AppInfo.GitHubUrl, openedUrl);
    }

    private sealed class ImmediateErrorGpuStressService : IGpuStressService
    {
        private readonly string _error;
        public ImmediateErrorGpuStressService(string error) => _error = error;
        public IReadOnlyList<GpuAdapterInfo> EnumerateGpus() => Array.Empty<GpuAdapterInfo>();

        public Task RunAsync(GpuAdapterInfo? adapter, CancellationToken cancellationToken, Action<string>? onError = null)
        {
            onError?.Invoke(_error);
            return Task.CompletedTask;
        }
    }

    private sealed class GatedStopCpuStressService : ICpuStressService
    {
        public TaskCompletionSource StartedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseAfterCancelTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(int threadCount, CancellationToken cancellationToken)
        {
            StartedTcs.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                await ReleaseAfterCancelTcs.Task;
            }
        }
    }

    [Fact]
    public void NoHardwareGpu_DefaultsRunGpuToFalse()
    {
        var vm = new MainViewModel(
            new FakeHardwareMonitorService(),
            new FakeCpuStressService(),
            new FakeGpuStressService(Array.Empty<GpuAdapterInfo>()),
            new FakeRamStressService(),
            uiDispatcher: a => a());

        Assert.False(vm.HasHardwareGpu);
        Assert.False(vm.RunGpu);
        Assert.Empty(vm.AvailableGpus);
    }

    [Fact]
    public async Task EarlyExitOfAllStressTasks_CancelsTimerImmediatelyAndSetsGpuAbortedReason()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new ImmediateErrorGpuStressService("WARP rejected");
        var ram = new FakeRamStressService();

        TestRunSummary? summary = null;
        string? alertMsg = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            alertDialog: (_, m) => alertMsg = m,
            showSummary: s => summary = s);

        vm.RunCpu = false;
        vm.RunRam = false;
        vm.RunGpu = true;
        vm.InfiniteLoop = true; // Would hang forever if timer weren't cancelled on early stress exit!
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await runTask.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(vm.IsRunning);
        Assert.Equal("GPU 測試中止", vm.StatusText);
        Assert.Equal(StatusTone.Warning, vm.StatusTone);
        Assert.Equal("WARP rejected", alertMsg);
        Assert.NotNull(summary);
        Assert.Equal("GPU 測試中止", summary!.StopReason);
    }

    [Fact]
    public async Task TriggerStop_ShowsStoppingFeedbackImmediatelyAndUpgradesUserStopToEmergencyStop()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new GatedStopCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        TestRunSummary? summary = null;

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true,
            showSummary: s => summary = s);

        vm.RunCpu = true;
        vm.RunGpu = false;
        vm.RunRam = false;
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await cpu.StartedTcs.Task;

        // First trigger normal user stop -> immediately displays 正在停止並釋放資源...
        vm.StopByUser();
        Assert.Equal("正在停止並釋放資源...", vm.StatusText);
        Assert.Equal(StatusTone.Warning, vm.StatusTone);

        // Pressing EmergencyStop while stopping upgrades reason to 已緊急停止
        vm.EmergencyStop();

        // Allow worker to finish cleanup
        cpu.ReleaseAfterCancelTcs.TrySetResult();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRunning);
        Assert.Equal("已緊急停止", vm.StatusText);
        Assert.Equal(StatusTone.Danger, vm.StatusTone);
        Assert.NotNull(summary);
        Assert.Equal("已緊急停止", summary!.StopReason);
    }

    [Fact]
    public async Task RamProgressCallback_UpdatesUiPropertiesAndResetsInFinally()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true);

        vm.RunCpu = false;
        vm.RunGpu = false;
        vm.RunRam = true;
        monitor.Emit(MakeSnapshot());

        Task runTask = vm.StartAsync();
        await ram.StartedTcs.Task;

        Assert.True(vm.IsRamStressActive);
        ram.ProgressCallback!.Invoke(new RamTestProgress(
            IsActive: true,
            PhaseText: "校驗 0xAAAA",
            ProgressPercent: 68.0,
            CompletedPasses: 1,
            AllocatedGb: 18.0,
            StatusText: "正在進行記憶體壓力與位元驗證（已配置 18432 MB）"));

        Assert.True(vm.IsRamStressActive);
        Assert.Equal(68.0, vm.RamTestProgressPercent);
        Assert.Equal("校驗 0xAAAA", vm.RamTestPhaseText);
        Assert.Equal("第 2 輪 · 68%", vm.RamTestPassDisplay);
        Assert.Contains("18432 MB", vm.RamStatusText);

        vm.EmergencyStop();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(vm.IsRamStressActive);
        Assert.Equal(0.0, vm.RamTestProgressPercent);
        Assert.Equal("待機", vm.RamTestPhaseText);
        Assert.Equal("未執行", vm.RamTestPassDisplay);
    }

    [Fact]
    public async Task Shutdown_ReturnsTrueOnCleanCancellation()
    {
        var monitor = new FakeHardwareMonitorService();
        var cpu = new FakeCpuStressService();
        var gpu = new FakeGpuStressService();
        var ram = new FakeRamStressService();

        var vm = new MainViewModel(
            monitor, cpu, gpu, ram,
            uiDispatcher: a => a(),
            confirmDialog: (_, _) => true);

        monitor.Emit(MakeSnapshot());
        Task runTask = vm.StartAsync();
        await Task.WhenAll(cpu.StartedTcs.Task, gpu.StartedTcs.Task, ram.StartedTcs.Task);

        bool clean = vm.Shutdown();
        await runTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(clean);
        Assert.True(monitor.Disposed);
    }
}
