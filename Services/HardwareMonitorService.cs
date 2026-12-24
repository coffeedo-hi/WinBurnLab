using System.Diagnostics;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using WinBurnLab.Models;

namespace WinBurnLab.Services;

public sealed class HardwareMonitorService : IHardwareMonitorService
{
    private const double BytesPerGiB = 1024.0 * 1024.0 * 1024.0;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DisposeWaitTimeout = TimeSpan.FromSeconds(2);

    private static readonly string[] CpuTempPriority =
    [
        "Core (Tctl/Tdie)",
        "CPU Package",
        "Package",
        "Core Average",
        "Core Max",
        "Tdie"
    ];

    private static readonly string[] CpuUsagePriority = ["CPU Total"];
    private static readonly string[] CpuClockPriority = ["Core Average"];
    private static readonly string[] CpuPowerPriority = ["CPU Package", "Package", "CPU Cores"];

    private static readonly string[] GpuTempPriority = ["GPU Core", "GPU Hot Spot", "GPU Temperature"];
    private static readonly string[] GpuUsagePriority = ["GPU Core", "D3D 3D"];
    private static readonly string[] GpuClockPriority = ["GPU Core"];
    private static readonly string[] GpuPowerPriority = ["GPU Package", "GPU Power", "GPU Total"];

    private static readonly HashSet<string> NoiseGpuTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "tm",
        "r",
        "gpu",
        "graphics",
        "series",
        "edition",
        "corporation",
        "corp",
        "inc",
        "co",
        "ltd",
        "adapter",
        "display"
    };

    private static readonly Regex TokenSplitRegex = new(@"[^a-zA-Z0-9]+", RegexOptions.Compiled);

    private readonly object _syncLock = new();
    private readonly Computer _computer;
    private readonly SsdHealthService _ssdHealthService = new();

    private bool _openAttempted;
    private bool _isComputerOpen;
    private string? _selectedGpuName;
    private HardwareSnapshot? _latestSnapshot;

    private CancellationTokenSource? _pollCts;
    private PeriodicTimer? _pollTimer;
    private Task? _pollTask;
    private int _started;
    private int _disposed;
    private int _forceNextSsdRefresh;

    public event EventHandler<HardwareSnapshot>? OnSnapshotUpdated;

    public HardwareSnapshot? LatestSnapshot => Volatile.Read(ref _latestSnapshot);

    public HardwareMonitorService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsStorageEnabled = true,
            IsPsuEnabled = false,
            IsBatteryEnabled = false,
            IsPowerMonitorEnabled = false
        };
    }

    public void Start()
    {
        lock (_syncLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _started != 0)
            {
                return;
            }

            _started = 1;
            var cts = new CancellationTokenSource();
            var timer = new PeriodicTimer(PollInterval);
            _pollCts = cts;
            _pollTimer = timer;
            _pollTask = Task.Run(() => PollLoopAsync(timer, cts.Token), CancellationToken.None);
        }
    }

    public void SetSelectedGpu(string? gpuName)
    {
        lock (_syncLock)
        {
            _selectedGpuName = string.IsNullOrWhiteSpace(gpuName) ? null : gpuName.Trim();
        }
    }

    public void RefreshSsdHealthNow()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _forceNextSsdRefresh, 1);
        _ = Task.Run(() =>
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            CaptureAndPublishSnapshot();
        }, CancellationToken.None);
    }

    public IReadOnlyList<string> GetMonitoredGpuNames()
    {
        lock (_syncLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return Array.Empty<string>();
            }

            EnsureComputerOpenedLocked();
            if (!_isComputerOpen)
            {
                return Array.Empty<string>();
            }

            var names = new List<string>();
            foreach (IHardware hardware in _computer.Hardware)
            {
                if (IsGpuHardware(hardware.HardwareType) && !string.IsNullOrWhiteSpace(hardware.Name))
                {
                    names.Add(hardware.Name);
                }
            }

            return names;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancellationTokenSource? pollCts;
        PeriodicTimer? pollTimer;
        Task? pollTask;

        lock (_syncLock)
        {
            pollCts = _pollCts;
            pollTimer = _pollTimer;
            pollTask = _pollTask;
            _pollCts = null;
            _pollTimer = null;
            _pollTask = null;
        }

        try
        {
            pollCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            pollTimer?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        if (pollTask is not null && pollTask.Id != Task.CurrentId)
        {
            try
            {
                pollTask.Wait(DisposeWaitTimeout);
            }
            catch (AggregateException ex)
            {
                ex.Handle(inner => inner is OperationCanceledException or ObjectDisposedException);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        try
        {
            pollCts?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        lock (_syncLock)
        {
            if (_isComputerOpen)
            {
                try
                {
                    _computer.Close();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"LibreHardwareMonitor Computer.Close() failed: {ex.Message}");
                }
                finally
                {
                    _isComputerOpen = false;
                }
            }
        }
    }

    private async Task PollLoopAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                CaptureAndPublishSnapshot();
            }

            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                CaptureAndPublishSnapshot();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Timer disposed concurrently during shutdown.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"HardwareMonitorService poll loop terminated: {ex}");
        }
    }

    private void CaptureAndPublishSnapshot()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        HardwareSnapshot snapshot;
        lock (_syncLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            snapshot = CaptureSnapshotLocked();
        }

        Volatile.Write(ref _latestSnapshot, snapshot);

        try
        {
            OnSnapshotUpdated?.Invoke(this, snapshot);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"OnSnapshotUpdated subscriber threw an exception: {ex}");
        }
    }

    private void EnsureComputerOpenedLocked()
    {
        if (_openAttempted || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _openAttempted = true;
        try
        {
            _computer.Open();
            _isComputerOpen = true;
        }
        catch (Exception ex)
        {
            // Gracefully degrade when running without elevation, under Win11 HVCI, or with blocked WinRing0.
            _isComputerOpen = false;
            Debug.WriteLine($"LibreHardwareMonitor Computer.Open() failed: {ex.Message}");
        }
    }

    private HardwareSnapshot CaptureSnapshotLocked()
    {
        EnsureComputerOpenedLocked();

        string cpuName = "Unknown CPU";
        double? cpuTempC = null;
        double? cpuUsagePct = null;
        double? cpuClockMhz = null;
        double? cpuPowerW = null;

        string gpuName = "Unknown GPU";
        double? gpuTempC = null;
        double? gpuUsagePct = null;
        double? gpuClockMhz = null;
        double? gpuPowerW = null;

        double? memUsedGb = null;
        double? memAvailGb = null;

        DateTime now = DateTime.Now;
        var lhmDrives = new List<SsdHealthInfo>();

        if (_isComputerOpen)
        {
            IHardware? cpuHardware = null;
            var gpuHardwares = new List<IHardware>();
            var memorySensors = new List<ISensor>();
            var storageHardwares = new List<IHardware>();

            foreach (IHardware hardware in _computer.Hardware)
            {
                UpdateHardwareRecursively(hardware);

                if (hardware.HardwareType == HardwareType.Cpu && cpuHardware is null)
                {
                    cpuHardware = hardware;
                }
                else if (IsGpuHardware(hardware.HardwareType))
                {
                    gpuHardwares.Add(hardware);
                }
                else if (hardware.HardwareType == HardwareType.Memory)
                {
                    CollectSensorsRecursively(hardware, memorySensors);
                }
                else if (hardware.HardwareType == HardwareType.Storage)
                {
                    storageHardwares.Add(hardware);
                }
            }

            if (cpuHardware is not null)
            {
                if (!string.IsNullOrWhiteSpace(cpuHardware.Name))
                {
                    cpuName = cpuHardware.Name;
                }

                var cpuSensors = new List<ISensor>();
                CollectSensorsRecursively(cpuHardware, cpuSensors);

                cpuTempC = SelectCpuTemperature(ExtractSensors(cpuSensors, SensorType.Temperature));
                cpuUsagePct = SelectCpuUsage(ExtractSensors(cpuSensors, SensorType.Load));
                cpuClockMhz = SelectCpuClock(ExtractSensors(cpuSensors, SensorType.Clock));
                cpuPowerW = SelectCpuPower(ExtractSensors(cpuSensors, SensorType.Power));
            }

            if (gpuHardwares.Count > 0)
            {
                var gpuEntries = gpuHardwares
                    .Select(hw => (Name: hw.Name ?? string.Empty, IsDiscrete: IsDiscreteGpu(hw.HardwareType)))
                    .ToList();

                int selectedIndex = SelectGpuIndex(gpuEntries, _selectedGpuName);
                if (selectedIndex >= 0 && selectedIndex < gpuHardwares.Count)
                {
                    IHardware selectedGpu = gpuHardwares[selectedIndex];
                    if (!string.IsNullOrWhiteSpace(selectedGpu.Name))
                    {
                        gpuName = selectedGpu.Name;
                    }

                    var gpuSensors = new List<ISensor>();
                    CollectSensorsRecursively(selectedGpu, gpuSensors);

                    gpuTempC = SelectGpuTemperature(ExtractSensors(gpuSensors, SensorType.Temperature));
                    gpuUsagePct = SelectGpuUsage(ExtractSensors(gpuSensors, SensorType.Load));
                    gpuClockMhz = SelectGpuClock(ExtractSensors(gpuSensors, SensorType.Clock));
                    gpuPowerW = SelectGpuPower(ExtractSensors(gpuSensors, SensorType.Power));
                }
            }

            foreach (ISensor sensor in memorySensors)
            {
                if (sensor.SensorType != SensorType.Data || !sensor.Value.HasValue || !float.IsFinite(sensor.Value.Value))
                {
                    continue;
                }

                float value = sensor.Value.Value;
                if (value < 0f)
                {
                    continue;
                }

                if (string.Equals(sensor.Name?.Trim(), "Memory Used", StringComparison.OrdinalIgnoreCase))
                {
                    memUsedGb = value;
                }
                else if (string.Equals(sensor.Name?.Trim(), "Memory Available", StringComparison.OrdinalIgnoreCase))
                {
                    memAvailGb = value;
                }
            }

            foreach (IHardware storage in storageHardwares)
            {
                var storageSensors = new List<ISensor>();
                CollectSensorsRecursively(storage, storageSensors);

                var sensorTuples = new List<(string Name, SensorType Type, float? Value)>(storageSensors.Count);
                foreach (ISensor sensor in storageSensors)
                {
                    sensorTuples.Add((sensor.Name ?? string.Empty, sensor.SensorType, sensor.Value));
                }

                string driveId = storage.Identifier?.ToString() ?? storage.Name ?? string.Empty;
                string driveName = string.IsNullOrWhiteSpace(storage.Name) ? "Unknown Drive" : storage.Name;
                lhmDrives.Add(SsdHealthService.ParseLhmStorageSensors(driveId, driveName, sensorTuples, now));
            }
        }

        bool forceSsdRefresh = Interlocked.Exchange(ref _forceNextSsdRefresh, 0) != 0;
        IReadOnlyList<WmiDiskSnapshot> wmiDisks = _ssdHealthService.GetWmiDisks(forceSsdRefresh);
        IReadOnlyList<SsdHealthInfo> ssds = SsdHealthService.MergeDriveTelemetry(wmiDisks, lhmDrives, now);

        double ramUsedGb = 0.0;
        double ramAvailableGb = 0.0;

        if (memUsedGb.HasValue && memAvailGb.HasValue && (memUsedGb.Value + memAvailGb.Value) > 0.0)
        {
            ramUsedGb = memUsedGb.Value;
            ramAvailableGb = memAvailGb.Value;
        }
        else if (NativeMemoryHelper.TryQueryPhysicalMemory(out MemoryStatusSnapshot mem))
        {
            double totalFromNative = mem.TotalPhysicalBytes / BytesPerGiB;
            double availFromNative = mem.AvailablePhysicalBytes / BytesPerGiB;
            ramAvailableGb = Math.Max(0.0, availFromNative);
            ramUsedGb = Math.Max(0.0, totalFromNative - ramAvailableGb);
        }

        double ramTotalGb = ramUsedGb + ramAvailableGb;
        double ramUsagePercent = ramTotalGb > 0.0
            ? Math.Clamp(ramUsedGb / ramTotalGb * 100.0, 0.0, 100.0)
            : 0.0;

        return new HardwareSnapshot(
            Timestamp: now,
            CpuName: cpuName,
            CpuTemperatureC: cpuTempC,
            CpuUsagePercent: cpuUsagePct,
            CpuClockMhz: cpuClockMhz,
            CpuPowerWatts: cpuPowerW,
            GpuName: gpuName,
            GpuTemperatureC: gpuTempC,
            GpuUsagePercent: gpuUsagePct,
            GpuClockMhz: gpuClockMhz,
            GpuPowerWatts: gpuPowerW,
            RamUsedGb: ramUsedGb,
            RamAvailableGb: ramAvailableGb,
            RamTotalGb: ramTotalGb,
            RamUsagePercent: ramUsagePercent,
            Ssds: ssds);
    }

    private static void UpdateHardwareRecursively(IHardware hardware)
    {
        try
        {
            hardware.Update();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Hardware.Update() failed for '{hardware.Name}': {ex.Message}");
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            UpdateHardwareRecursively(sub);
        }
    }

    private static void CollectSensorsRecursively(IHardware hardware, List<ISensor> destination)
    {
        foreach (ISensor sensor in hardware.Sensors)
        {
            destination.Add(sensor);
        }

        foreach (IHardware sub in hardware.SubHardware)
        {
            CollectSensorsRecursively(sub, destination);
        }
    }

    private static IEnumerable<(string Name, float? Value)> ExtractSensors(
        List<ISensor> sensors,
        SensorType sensorType)
    {
        var result = new List<(string Name, float? Value)>();
        foreach (ISensor sensor in sensors)
        {
            if (sensor.SensorType == sensorType)
            {
                result.Add((sensor.Name ?? string.Empty, sensor.Value));
            }
        }

        return result;
    }

    private static bool IsGpuHardware(HardwareType type) =>
        type is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    private static bool IsDiscreteGpu(HardwareType type) =>
        type is HardwareType.GpuNvidia or HardwareType.GpuAmd;

    internal static double? SelectCpuTemperature(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, CpuTempPriority, IsValidTemperature);

    internal static double? SelectCpuUsage(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, CpuUsagePriority, IsValidUsage);

    internal static double? SelectCpuClock(IEnumerable<(string Name, float? Value)> sensors)
    {
        List<(string Name, float Value)> valid = FilterValid(sensors, IsPositiveFinite);
        if (valid.Count == 0)
        {
            return null;
        }

        double? preferred = FindByPriority(valid, CpuClockPriority);
        if (preferred.HasValue)
        {
            return preferred.Value;
        }

        double coreSum = 0.0;
        int coreCount = 0;
        foreach ((string name, float value) in valid)
        {
            bool isCore = name.Contains("CPU Core", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Core #", StringComparison.OrdinalIgnoreCase);
            bool isExcluded = name.Contains("Bus Speed", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Effective", StringComparison.OrdinalIgnoreCase);

            if (isCore && !isExcluded)
            {
                coreSum += value;
                coreCount++;
            }
        }

        if (coreCount > 0)
        {
            return coreSum / coreCount;
        }

        return valid[0].Value;
    }

    internal static double? SelectCpuPower(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, CpuPowerPriority, IsNonNegativeFinite);

    internal static int SelectGpuIndex(
        IReadOnlyList<(string Name, bool IsDiscrete)> gpus,
        string? selectedGpuName)
    {
        if (gpus.Count == 0)
        {
            return -1;
        }

        if (!string.IsNullOrWhiteSpace(selectedGpuName))
        {
            string target = selectedGpuName.Trim();

            // 1. Exact match (case-insensitive)
            for (int i = 0; i < gpus.Count; i++)
            {
                string candidate = (gpus[i].Name ?? string.Empty).Trim();
                if (string.Equals(candidate, target, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            // 2. Substring match in either direction (case-insensitive)
            for (int i = 0; i < gpus.Count; i++)
            {
                string candidate = (gpus[i].Name ?? string.Empty).Trim();
                if (candidate.Length == 0)
                {
                    continue;
                }

                if (candidate.Contains(target, StringComparison.OrdinalIgnoreCase)
                    || target.Contains(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            // 3. Normalized token overlap match
            HashSet<string> targetTokens = TokenizeGpuName(target);
            if (targetTokens.Count > 0)
            {
                int bestIndex = -1;
                int bestOverlap = 0;
                double bestJaccard = 0.0;
                bool bestDiscrete = false;

                for (int i = 0; i < gpus.Count; i++)
                {
                    HashSet<string> candidateTokens = TokenizeGpuName(gpus[i].Name ?? string.Empty);
                    if (candidateTokens.Count == 0)
                    {
                        continue;
                    }

                    int overlap = 0;
                    foreach (string token in targetTokens)
                    {
                        if (candidateTokens.Contains(token))
                        {
                            overlap++;
                        }
                    }

                    if (overlap == 0)
                    {
                        continue;
                    }

                    int union = targetTokens.Count + candidateTokens.Count - overlap;
                    double jaccard = union > 0 ? (double)overlap / union : 0.0;
                    bool isDiscrete = gpus[i].IsDiscrete;

                    bool isBetter = overlap > bestOverlap
                        || (overlap == bestOverlap && jaccard > bestJaccard)
                        || (overlap == bestOverlap && Math.Abs(jaccard - bestJaccard) < 1e-9 && isDiscrete && !bestDiscrete);

                    if (isBetter)
                    {
                        bestIndex = i;
                        bestOverlap = overlap;
                        bestJaccard = jaccard;
                        bestDiscrete = isDiscrete;
                    }
                }

                if (bestIndex >= 0)
                {
                    return bestIndex;
                }
            }
        }

        // Default: prefer first discrete GPU (NVIDIA/AMD before Intel), else index 0.
        for (int i = 0; i < gpus.Count; i++)
        {
            if (gpus[i].IsDiscrete)
            {
                return i;
            }
        }

        return 0;
    }

    internal static double? SelectGpuTemperature(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, GpuTempPriority, IsValidTemperature);

    internal static double? SelectGpuUsage(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, GpuUsagePriority, IsValidUsage);

    internal static double? SelectGpuClock(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, GpuClockPriority, IsPositiveFinite);

    internal static double? SelectGpuPower(IEnumerable<(string Name, float? Value)> sensors) =>
        SelectByPriority(sensors, GpuPowerPriority, IsNonNegativeFinite);

    private static double? SelectByPriority(
        IEnumerable<(string Name, float? Value)> sensors,
        IReadOnlyList<string> priorityNames,
        Func<float, bool> isValid)
    {
        List<(string Name, float Value)> valid = FilterValid(sensors, isValid);
        if (valid.Count == 0)
        {
            return null;
        }

        return FindByPriority(valid, priorityNames) ?? valid[0].Value;
    }

    private static List<(string Name, float Value)> FilterValid(
        IEnumerable<(string Name, float? Value)> sensors,
        Func<float, bool> isValid)
    {
        var valid = new List<(string Name, float Value)>();
        foreach ((string name, float? value) in sensors)
        {
            if (value.HasValue && float.IsFinite(value.Value) && isValid(value.Value))
            {
                valid.Add((name ?? string.Empty, value.Value));
            }
        }

        return valid;
    }

    private static double? FindByPriority(
        List<(string Name, float Value)> valid,
        IReadOnlyList<string> priorityNames)
    {
        foreach (string pattern in priorityNames)
        {
            for (int i = 0; i < valid.Count; i++)
            {
                if (string.Equals(valid[i].Name.Trim(), pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return valid[i].Value;
                }
            }

            for (int i = 0; i < valid.Count; i++)
            {
                if (valid[i].Name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return valid[i].Value;
                }
            }
        }

        return null;
    }

    private static HashSet<string> TokenizeGpuName(string name)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(name))
        {
            return tokens;
        }

        foreach (string part in TokenSplitRegex.Split(name))
        {
            if (part.Length == 0 || NoiseGpuTokens.Contains(part))
            {
                continue;
            }

            tokens.Add(part);
        }

        return tokens;
    }

    private static bool IsValidTemperature(float value) => value > 0f && value < 150f;

    private static bool IsValidUsage(float value) => value >= 0f && value <= 100f;

    private static bool IsPositiveFinite(float value) => value > 0f;

    private static bool IsNonNegativeFinite(float value) => value >= 0f;
}
