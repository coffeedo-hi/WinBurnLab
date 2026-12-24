using System.Diagnostics;
using System.Management;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using WinBurnLab.Models;

namespace WinBurnLab.Services;

internal sealed record WmiDiskSnapshot(
    string DeviceId,
    string FriendlyName,
    string Model,
    int? MediaType,
    string BusType,
    int? HealthStatus,
    ulong? SizeBytes,
    double? TemperatureC,
    double? WearPercent,
    long? ReadErrorsTotal,
    long? WriteErrorsTotal,
    long? ReadErrorsUncorrected,
    long? WriteErrorsUncorrected,
    long? PowerOnHours,
    long? StartStopCycleCount = null);

internal sealed class SsdHealthService
{
    private const double BytesPerGiB = 1024.0 * 1024.0 * 1024.0;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);

    private static readonly string[] TempPriority =
    [
        "Temperature",
        "Composite Temperature",
        "Temperature 1"
    ];

    private static readonly string[] RemainingLifePriority =
    [
        "Remaining Life",
        "Life"
    ];

    private static readonly string[] WearPriority =
    [
        "Percentage Used",
        "Wear"
    ];

    private static readonly string[] DataWrittenPriority =
    [
        "Data Written",
        "Host Writes",
        "Total Bytes Written",
        "NAND Writes"
    ];

    private static readonly string[] DataReadPriority =
    [
        "Data Read",
        "Host Reads",
        "Total Bytes Read"
    ];

    private static readonly string[] ErrorSensorKeywords =
    [
        "Media and Data Integrity Errors",
        "Media Errors",
        "Uncorrectable",
        "Reallocated Sectors Count",
        "Current Pending Sector Count"
    ];

    private static readonly string[] ReallocatedSectorKeywords =
    [
        "Reallocated Sectors Count",
        "Reallocated Sector"
    ];

    private static readonly string[] PendingSectorKeywords =
    [
        "Current Pending Sector",
        "Pending Sector"
    ];

    private static readonly string[] UncorrectableSectorKeywords =
    [
        "Uncorrectable Sector",
        "Offline Uncorrectable",
        "Reported Uncorrectable"
    ];

    private static readonly string[] SpinRetryKeywords =
    [
        "Spin Retry Count"
    ];

    private static readonly string[] StartStopOrPowerCycleKeywords =
    [
        "Power Cycle Count",
        "Start-Stop Count",
        "Start/Stop Count"
    ];

    private static readonly HashSet<string> NoiseDriveTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "ssd",
        "nvme",
        "sata",
        "pcie",
        "m2",
        "m",
        "2",
        "disk",
        "drive",
        "device",
        "scsi",
        "ata",
        "usb",
        "gen3",
        "gen4",
        "gen5"
    };

    private static readonly Regex TokenSplitRegex = new(@"[^a-zA-Z0-9]+", RegexOptions.Compiled);

    private readonly object _cacheLock = new();
    private IReadOnlyList<WmiDiskSnapshot> _cachedDisks = Array.Empty<WmiDiskSnapshot>();
    private DateTime _lastQueryUtc = DateTime.MinValue;

    public IReadOnlyList<WmiDiskSnapshot> GetWmiDisks(bool forceRefresh = false)
    {
        lock (_cacheLock)
        {
            DateTime utcNow = DateTime.UtcNow;
            if (!forceRefresh && _lastQueryUtc != DateTime.MinValue && (utcNow - _lastQueryUtc) < CacheDuration)
            {
                return _cachedDisks;
            }

            _cachedDisks = QueryWindowsStorageWmi();
            _lastQueryUtc = utcNow;
            return _cachedDisks;
        }
    }

    private static IReadOnlyList<WmiDiskSnapshot> QueryWindowsStorageWmi()
    {
        var results = new List<WmiDiskSnapshot>();

        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            scope.Connect();

            // Pre-load reliability counters by DeviceId as a fallback when associator traversal returns empty.
            Dictionary<string, ReliabilityCounterValues> fallbackCounters = QueryReliabilityCountersByDeviceId(scope);

            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
            using ManagementObjectCollection disks = searcher.Get();

            foreach (ManagementBaseObject item in disks)
            {
                using var disk = item as ManagementObject;
                if (disk is null)
                {
                    continue;
                }

                string deviceId = ReadString(disk, "DeviceId");
                string friendlyName = ReadString(disk, "FriendlyName");
                string model = ReadString(disk, "Model");
                int? mediaType = ReadInt32(disk, "MediaType");
                int? busTypeCode = ReadInt32(disk, "BusType");
                string busType = MapBusType(busTypeCode);
                int? healthStatus = ReadInt32(disk, "HealthStatus");
                ulong? sizeBytes = ReadUInt64(disk, "Size");

                ReliabilityCounterValues? counter = TryReadRelatedReliabilityCounter(disk);
                if (counter is null && !string.IsNullOrWhiteSpace(deviceId))
                {
                    fallbackCounters.TryGetValue(deviceId.Trim(), out counter);
                }

                results.Add(new WmiDiskSnapshot(
                    DeviceId: deviceId,
                    FriendlyName: friendlyName,
                    Model: model,
                    MediaType: mediaType,
                    BusType: busType,
                    HealthStatus: healthStatus,
                    SizeBytes: sizeBytes,
                    TemperatureC: counter?.TemperatureC,
                    WearPercent: counter?.WearPercent,
                    ReadErrorsTotal: counter?.ReadErrorsTotal,
                    WriteErrorsTotal: counter?.WriteErrorsTotal,
                    ReadErrorsUncorrected: counter?.ReadErrorsUncorrected,
                    WriteErrorsUncorrected: counter?.WriteErrorsUncorrected,
                    PowerOnHours: counter?.PowerOnHours,
                    StartStopCycleCount: counter?.StartStopCycleCount));
            }
        }
        catch (Exception ex)
        {
            // Gracefully degrade if non-elevated, CIM is blocked, or Storage namespace is unavailable.
            Debug.WriteLine($"WMI Storage query failed (degrading gracefully): {ex.Message}");
            return Array.Empty<WmiDiskSnapshot>();
        }

        return results;
    }

    private static ReliabilityCounterValues? TryReadRelatedReliabilityCounter(ManagementObject disk)
    {
        try
        {
            using ManagementObjectCollection related = disk.GetRelated(
                "MSFT_StorageReliabilityCounter",
                "MSFT_PhysicalDiskToStorageReliabilityCounter",
                null,
                null,
                null,
                null,
                false,
                null);

            foreach (ManagementBaseObject rel in related)
            {
                using var counterObj = rel as ManagementObject;
                if (counterObj is not null)
                {
                    return ReadReliabilityCounter(counterObj);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"MSFT_PhysicalDiskToStorageReliabilityCounter query failed: {ex.Message}");
        }

        return null;
    }

    private static Dictionary<string, ReliabilityCounterValues> QueryReliabilityCountersByDeviceId(ManagementScope scope)
    {
        var map = new Dictionary<string, ReliabilityCounterValues>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                scope,
                new ObjectQuery("SELECT * FROM MSFT_StorageReliabilityCounter"));
            using ManagementObjectCollection counters = searcher.Get();

            foreach (ManagementBaseObject item in counters)
            {
                using var counterObj = item as ManagementObject;
                if (counterObj is null)
                {
                    continue;
                }

                string deviceId = ReadString(counterObj, "DeviceId");
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    continue;
                }

                map[deviceId.Trim()] = ReadReliabilityCounter(counterObj);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"MSFT_StorageReliabilityCounter query failed: {ex.Message}");
        }

        return map;
    }

    private static ReliabilityCounterValues ReadReliabilityCounter(ManagementObject obj)
    {
        double? temp = ReadDouble(obj, "Temperature");
        if (temp is not (> 0.0 and < 120.0))
        {
            temp = null;
        }

        double? wear = ReadDouble(obj, "Wear");
        if (wear is not (>= 0.0 and <= 100.0))
        {
            wear = null;
        }

        return new ReliabilityCounterValues(
            TemperatureC: temp,
            WearPercent: wear,
            ReadErrorsTotal: ReadNonNegativeInt64(obj, "ReadErrorsTotal"),
            WriteErrorsTotal: ReadNonNegativeInt64(obj, "WriteErrorsTotal"),
            ReadErrorsUncorrected: ReadNonNegativeInt64(obj, "ReadErrorsUncorrected"),
            WriteErrorsUncorrected: ReadNonNegativeInt64(obj, "WriteErrorsUncorrected"),
            PowerOnHours: ReadNonNegativeInt64(obj, "PowerOnHours"),
            StartStopCycleCount: ReadNonNegativeInt64(obj, "StartStopCycleCount"));
    }

    internal static SsdHealthInfo ParseLhmStorageSensors(
        string deviceId,
        string modelName,
        IEnumerable<(string Name, SensorType Type, float? Value)> sensors,
        DateTime timestamp)
    {
        var valid = new List<(string Name, SensorType Type, float Value)>();
        foreach ((string name, SensorType type, float? value) in sensors)
        {
            if (value.HasValue && float.IsFinite(value.Value))
            {
                valid.Add(((name ?? string.Empty).Trim(), type, value.Value));
            }
        }

        double? temperatureC = SelectByPriority(
            valid,
            SensorType.Temperature,
            TempPriority,
            v => v > 0f && v < 120f);

        double? remainingLifePercent = SelectRemainingLife(valid);
        double? availableSparePercent = SelectAvailableSpare(valid);
        double? totalDataWrittenGb = SelectByPriority(
            valid,
            SensorType.Data,
            DataWrittenPriority,
            v => v >= 0f);
        double? totalDataReadGb = SelectByPriority(
            valid,
            SensorType.Data,
            DataReadPriority,
            v => v >= 0f);
        long? powerOnHours = SelectPowerOnHours(valid);
        long? mediaOrIoErrors = SelectMediaOrIoErrors(valid);
        bool smartCriticalWarning = DetectSmartCriticalWarning(valid);

        long? reallocatedSectors = SelectFirstLongByKeywords(valid, ReallocatedSectorKeywords);
        long? pendingSectors = SelectFirstLongByKeywords(valid, PendingSectorKeywords);
        long? uncorrectableSectors = SelectFirstLongByKeywords(valid, UncorrectableSectorKeywords);
        long? spinRetryCount = SelectFirstLongByKeywords(valid, SpinRetryKeywords);
        long? startStopOrPowerCycles = SelectFirstLongByKeywords(valid, StartStopOrPowerCycleKeywords);

        string resolvedModelName = string.IsNullOrWhiteSpace(modelName) ? "Unknown Drive" : modelName.Trim();
        StorageMediaKind mediaKind = ClassifyTentativeMediaKind(
            resolvedModelName,
            remainingLifePercent,
            availableSparePercent,
            spinRetryCount);

        (SsdHealthStatus status, string summary, bool hasCriticalWarning) = EvaluateHealth(
            wmiHealthStatus: null,
            temperatureC: temperatureC,
            remainingLifePercent: remainingLifePercent,
            availableSparePercent: availableSparePercent,
            mediaOrIoErrors: mediaOrIoErrors,
            smartCriticalWarning: smartCriticalWarning,
            mediaKind: mediaKind,
            reallocatedSectors: reallocatedSectors,
            pendingSectors: pendingSectors,
            uncorrectableSectors: uncorrectableSectors,
            spinRetryCount: spinRetryCount);

        return new SsdHealthInfo(
            DeviceId: string.IsNullOrWhiteSpace(deviceId) ? resolvedModelName : deviceId,
            ModelName: resolvedModelName,
            BusType: "未知",
            CapacityGb: null,
            HealthStatus: status,
            HealthSummary: summary,
            TemperatureC: temperatureC,
            RemainingLifePercent: remainingLifePercent,
            AvailableSparePercent: availableSparePercent,
            TotalDataWrittenGb: totalDataWrittenGb,
            TotalDataReadGb: totalDataReadGb,
            PowerOnHours: powerOnHours,
            MediaOrIoErrors: mediaOrIoErrors,
            HasCriticalWarning: hasCriticalWarning,
            LastCheckedAt: timestamp,
            MediaKind: mediaKind,
            ReallocatedSectors: reallocatedSectors,
            PendingSectors: pendingSectors,
            UncorrectableSectors: uncorrectableSectors,
            SpinRetryCount: spinRetryCount,
            StartStopOrPowerCycles: startStopOrPowerCycles);
    }

    internal static (SsdHealthStatus Status, string Summary, bool HasCriticalWarning) EvaluateHealth(
        int? wmiHealthStatus,
        double? temperatureC,
        double? remainingLifePercent,
        double? availableSparePercent,
        long? mediaOrIoErrors,
        bool smartCriticalWarning,
        StorageMediaKind mediaKind = StorageMediaKind.Ssd,
        long? reallocatedSectors = null,
        long? pendingSectors = null,
        long? uncorrectableSectors = null,
        long? spinRetryCount = null)
    {
        bool isHdd = mediaKind == StorageMediaKind.Hdd;
        double criticalTemp = isHdd ? 60.0 : 80.0;
        double warningTemp = isHdd ? 50.0 : 65.0;
        string mediaLabel = isHdd ? "HDD" : "SSD";

        // Critical conditions
        if (wmiHealthStatus == 2)
        {
            return (SsdHealthStatus.Critical, "Windows 回報硬碟異常", smartCriticalWarning);
        }

        if (smartCriticalWarning)
        {
            return (SsdHealthStatus.Critical, "SMART 嚴重警告", true);
        }

        if (temperatureC.HasValue && temperatureC.Value >= criticalTemp)
        {
            return (SsdHealthStatus.Critical, $"{mediaLabel} 溫度過高 ({temperatureC.Value:F0}°C)", false);
        }

        if (uncorrectableSectors is > 0)
        {
            return (SsdHealthStatus.Critical, $"偵測到無法修正壞軌 ({uncorrectableSectors.Value})", false);
        }

        if (reallocatedSectors is >= 10)
        {
            return (SsdHealthStatus.Critical, $"重配置磁區過多 ({reallocatedSectors.Value})", false);
        }

        if (pendingSectors is >= 5)
        {
            return (SsdHealthStatus.Critical, $"待處理壞軌過多 ({pendingSectors.Value})", false);
        }

        if (spinRetryCount is > 0)
        {
            return (SsdHealthStatus.Critical, $"馬達起轉重試異常 ({spinRetryCount.Value})", false);
        }

        if (!isHdd && remainingLifePercent is <= 10.0)
        {
            return (SsdHealthStatus.Critical, $"剩餘壽命危急 ({remainingLifePercent.Value:F0}%)", false);
        }

        if (!isHdd && availableSparePercent is < 10.0)
        {
            return (SsdHealthStatus.Critical, $"備用區塊不足 ({availableSparePercent.Value:F0}%)", false);
        }

        if (mediaOrIoErrors is > 0)
        {
            if (isHdd)
            {
                long accountedSectors = (reallocatedSectors ?? 0L) + (pendingSectors ?? 0L);
                if (mediaOrIoErrors.Value > accountedSectors)
                {
                    return (SsdHealthStatus.Critical, $"偵測到媒體/讀寫錯誤 ({mediaOrIoErrors.Value})", false);
                }
            }
            else
            {
                return (SsdHealthStatus.Critical, $"偵測到媒體/讀寫錯誤 ({mediaOrIoErrors.Value})", false);
            }
        }

        // Warning conditions
        if (temperatureC.HasValue && temperatureC.Value >= warningTemp)
        {
            return (SsdHealthStatus.Warning, $"{mediaLabel} 溫度偏高 ({temperatureC.Value:F0}°C)", false);
        }

        if (reallocatedSectors is > 0)
        {
            return (SsdHealthStatus.Warning, $"偵測到重配置磁區 ({reallocatedSectors.Value})", false);
        }

        if (pendingSectors is > 0)
        {
            return (SsdHealthStatus.Warning, $"偵測到待處理磁區 ({pendingSectors.Value})", false);
        }

        if (!isHdd && remainingLifePercent is <= 20.0)
        {
            return (SsdHealthStatus.Warning, $"剩餘壽命偏低 ({remainingLifePercent.Value:F0}%)", false);
        }

        if (!isHdd && availableSparePercent is <= 20.0)
        {
            return (SsdHealthStatus.Warning, $"備用區塊偏低 ({availableSparePercent.Value:F0}%)", false);
        }

        if (wmiHealthStatus == 1)
        {
            return (SsdHealthStatus.Warning, "Windows 回報硬碟警告", false);
        }

        // Healthy if Windows reports healthy or at least one SMART metric is present with no issues.
        bool hasAnySmartMetric = temperatureC.HasValue
            || remainingLifePercent.HasValue
            || availableSparePercent.HasValue
            || mediaOrIoErrors.HasValue
            || reallocatedSectors.HasValue
            || pendingSectors.HasValue
            || uncorrectableSectors.HasValue
            || spinRetryCount.HasValue;

        if (wmiHealthStatus == 0 || hasAnySmartMetric)
        {
            return (SsdHealthStatus.Healthy, "健康良好", false);
        }

        return (SsdHealthStatus.Unknown, "無法讀取完整健康資訊", false);
    }

    internal static IReadOnlyList<SsdHealthInfo> MergeDriveTelemetry(
        IReadOnlyList<WmiDiskSnapshot> wmiDisks,
        IReadOnlyList<SsdHealthInfo> lhmDrives,
        DateTime now)
    {
        var matchedLhmIndices = new HashSet<int>();
        var pairs = new List<(WmiDiskSnapshot? Wmi, SsdHealthInfo? Lhm)>();

        for (int wi = 0; wi < wmiDisks.Count; wi++)
        {
            WmiDiskSnapshot wmi = wmiDisks[wi];
            int matchIdx = FindMatchingLhmIndex(wmi, lhmDrives, matchedLhmIndices);
            if (matchIdx >= 0)
            {
                matchedLhmIndices.Add(matchIdx);
                pairs.Add((wmi, lhmDrives[matchIdx]));
            }
            else
            {
                pairs.Add((wmi, null));
            }
        }

        for (int li = 0; li < lhmDrives.Count; li++)
        {
            if (!matchedLhmIndices.Contains(li))
            {
                pairs.Add((null, lhmDrives[li]));
            }
        }

        // Single-drive fallback when neither matched by name and both lists contain exactly 1 drive.
        if (wmiDisks.Count == 1 && lhmDrives.Count == 1 && matchedLhmIndices.Count == 0)
        {
            pairs.Clear();
            pairs.Add((wmiDisks[0], lhmDrives[0]));
        }

        var drives = new List<SsdHealthInfo>(pairs.Count);

        foreach ((WmiDiskSnapshot? wmi, SsdHealthInfo? lhm) in pairs)
        {
            string modelName = FirstNonEmpty(wmi?.FriendlyName, wmi?.Model, lhm?.ModelName) ?? "Unknown Drive";
            string deviceId = FirstNonEmpty(wmi?.DeviceId, lhm?.DeviceId) ?? modelName;

            string busType = !string.IsNullOrWhiteSpace(wmi?.BusType) && !string.Equals(wmi.BusType, "未知", StringComparison.Ordinal)
                ? wmi.BusType
                : (!string.IsNullOrWhiteSpace(lhm?.BusType) && !string.Equals(lhm.BusType, "未知", StringComparison.Ordinal)
                    ? lhm.BusType
                    : (modelName.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ? "NVMe" : "未知"));

            StorageMediaKind mediaKind = ClassifyMergedMediaKind(wmi, lhm, busType, modelName);

            double? capacityGb = wmi?.SizeBytes is > 0
                ? wmi.SizeBytes.Value / BytesPerGiB
                : null;

            double? temperatureC = lhm?.TemperatureC ?? wmi?.TemperatureC;
            if (temperatureC is not (> 0.0 and < 120.0))
            {
                temperatureC = null;
            }

            double? remainingLifePercent = lhm?.RemainingLifePercent;
            // Do not populate RemainingLifePercent from WMI WearPercent on HDDs (Windows may report 0 wear).
            if (mediaKind != StorageMediaKind.Hdd
                && !remainingLifePercent.HasValue
                && wmi?.WearPercent is double wear
                && double.IsFinite(wear))
            {
                remainingLifePercent = Math.Clamp(100.0 - wear, 0.0, 100.0);
            }

            double? availableSparePercent = lhm?.AvailableSparePercent;
            double? totalDataWrittenGb = lhm?.TotalDataWrittenGb;
            double? totalDataReadGb = lhm?.TotalDataReadGb;
            long? powerOnHours = lhm?.PowerOnHours ?? wmi?.PowerOnHours;
            long? mediaOrIoErrors = lhm?.MediaOrIoErrors ?? ComputeWmiErrors(wmi);
            bool smartCriticalWarning = lhm?.HasCriticalWarning ?? false;

            long? reallocatedSectors = lhm?.ReallocatedSectors;
            long? pendingSectors = lhm?.PendingSectors;
            long? uncorrectableSectors = lhm?.UncorrectableSectors;
            long? spinRetryCount = lhm?.SpinRetryCount;
            long? startStopOrPowerCycles = lhm?.StartStopOrPowerCycles ?? wmi?.StartStopCycleCount;

            (SsdHealthStatus status, string summary, bool hasCriticalWarning) = EvaluateHealth(
                wmiHealthStatus: wmi?.HealthStatus,
                temperatureC: temperatureC,
                remainingLifePercent: remainingLifePercent,
                availableSparePercent: availableSparePercent,
                mediaOrIoErrors: mediaOrIoErrors,
                smartCriticalWarning: smartCriticalWarning,
                mediaKind: mediaKind,
                reallocatedSectors: reallocatedSectors,
                pendingSectors: pendingSectors,
                uncorrectableSectors: uncorrectableSectors,
                spinRetryCount: spinRetryCount);

            drives.Add(new SsdHealthInfo(
                DeviceId: deviceId,
                ModelName: modelName,
                BusType: busType,
                CapacityGb: capacityGb,
                HealthStatus: status,
                HealthSummary: summary,
                TemperatureC: temperatureC,
                RemainingLifePercent: remainingLifePercent,
                AvailableSparePercent: availableSparePercent,
                TotalDataWrittenGb: totalDataWrittenGb,
                TotalDataReadGb: totalDataReadGb,
                PowerOnHours: powerOnHours,
                MediaOrIoErrors: mediaOrIoErrors,
                HasCriticalWarning: hasCriticalWarning,
                LastCheckedAt: now,
                MediaKind: mediaKind,
                ReallocatedSectors: reallocatedSectors,
                PendingSectors: pendingSectors,
                UncorrectableSectors: uncorrectableSectors,
                SpinRetryCount: spinRetryCount,
                StartStopOrPowerCycles: startStopOrPowerCycles));
        }

        return drives
            .OrderBy(d => GetMediaKindSortOrder(d.MediaKind))
            .ThenBy(GetBusSortOrder)
            .ThenBy(d => int.TryParse(d.DeviceId, out int n) ? n : int.MaxValue)
            .ThenBy(d => d.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.ModelName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int FindMatchingLhmIndex(
        WmiDiskSnapshot wmi,
        IReadOnlyList<SsdHealthInfo> lhmDrives,
        HashSet<int> alreadyMatched)
    {
        var wmiNames = new List<string>();
        if (!string.IsNullOrWhiteSpace(wmi.FriendlyName))
        {
            wmiNames.Add(NormalizeName(wmi.FriendlyName));
        }

        if (!string.IsNullOrWhiteSpace(wmi.Model))
        {
            string normModel = NormalizeName(wmi.Model);
            if (!wmiNames.Contains(normModel, StringComparer.OrdinalIgnoreCase))
            {
                wmiNames.Add(normModel);
            }
        }

        if (wmiNames.Count == 0)
        {
            return -1;
        }

        // 1. Exact normalized match
        for (int i = 0; i < lhmDrives.Count; i++)
        {
            if (alreadyMatched.Contains(i))
            {
                continue;
            }

            string candidate = NormalizeName(lhmDrives[i].ModelName);
            if (candidate.Length == 0)
            {
                continue;
            }

            foreach (string target in wmiNames)
            {
                if (string.Equals(candidate, target, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        // 2. Bidirectional substring match
        for (int i = 0; i < lhmDrives.Count; i++)
        {
            if (alreadyMatched.Contains(i))
            {
                continue;
            }

            string candidate = NormalizeName(lhmDrives[i].ModelName);
            if (candidate.Length == 0)
            {
                continue;
            }

            foreach (string target in wmiNames)
            {
                if (candidate.Contains(target, StringComparison.OrdinalIgnoreCase)
                    || target.Contains(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        // 3. Token overlap match
        var wmiTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawName in new[] { wmi.FriendlyName, wmi.Model })
        {
            foreach (string tok in TokenizeDriveName(rawName))
            {
                wmiTokens.Add(tok);
            }
        }

        if (wmiTokens.Count == 0)
        {
            return -1;
        }

        int bestIndex = -1;
        int bestOverlap = 0;
        double bestJaccard = 0.0;

        for (int i = 0; i < lhmDrives.Count; i++)
        {
            if (alreadyMatched.Contains(i))
            {
                continue;
            }

            HashSet<string> candidateTokens = TokenizeDriveName(lhmDrives[i].ModelName);
            if (candidateTokens.Count == 0)
            {
                continue;
            }

            int overlap = 0;
            foreach (string token in wmiTokens)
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

            int union = wmiTokens.Count + candidateTokens.Count - overlap;
            double jaccard = union > 0 ? (double)overlap / union : 0.0;

            if (overlap > bestOverlap || (overlap == bestOverlap && jaccard > bestJaccard))
            {
                bestIndex = i;
                bestOverlap = overlap;
                bestJaccard = jaccard;
            }
        }

        return bestIndex;
    }

    private static double? SelectRemainingLife(List<(string Name, SensorType Type, float Value)> valid)
    {
        var levelSensors = valid
            .Where(s => s.Type == SensorType.Level && s.Value >= 0f && s.Value <= 100f)
            .ToList();

        if (levelSensors.Count == 0)
        {
            return null;
        }

        foreach (string pattern in RemainingLifePriority)
        {
            foreach ((string name, _, float value) in levelSensors)
            {
                if (IsExcludedLifeSensor(name))
                {
                    continue;
                }

                if (string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Clamp(value, 0.0, 100.0);
                }
            }

            foreach ((string name, _, float value) in levelSensors)
            {
                if (IsExcludedLifeSensor(name))
                {
                    continue;
                }

                if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Clamp(value, 0.0, 100.0);
                }
            }
        }

        foreach (string pattern in WearPriority)
        {
            foreach ((string name, _, float value) in levelSensors)
            {
                if (string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Clamp(100.0 - value, 0.0, 100.0);
                }
            }

            foreach ((string name, _, float value) in levelSensors)
            {
                if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Clamp(100.0 - value, 0.0, 100.0);
                }
            }
        }

        return null;
    }

    private static bool IsExcludedLifeSensor(string name) =>
        name.Contains("Used", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Wear", StringComparison.OrdinalIgnoreCase);

    private static double? SelectAvailableSpare(List<(string Name, SensorType Type, float Value)> valid)
    {
        var spareSensors = valid
            .Where(s => s.Type == SensorType.Level
                && s.Value >= 0f
                && s.Value <= 100f
                && s.Name.Contains("Available Spare", StringComparison.OrdinalIgnoreCase)
                && !s.Name.Contains("Threshold", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (spareSensors.Count == 0)
        {
            return null;
        }

        foreach ((string name, _, float value) in spareSensors)
        {
            if (string.Equals(name, "Available Spare", StringComparison.OrdinalIgnoreCase))
            {
                return Math.Clamp(value, 0.0, 100.0);
            }
        }

        return Math.Clamp(spareSensors[0].Value, 0.0, 100.0);
    }

    private static long? SelectPowerOnHours(List<(string Name, SensorType Type, float Value)> valid)
    {
        foreach ((string name, _, float value) in valid)
        {
            if (value < 0f)
            {
                continue;
            }

            if (string.Equals(name, "Power On Hours", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Power-On Hours", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Power On Hours", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Power-On Hours", StringComparison.OrdinalIgnoreCase))
            {
                return (long)Math.Round(value, MidpointRounding.AwayFromZero);
            }
        }

        return null;
    }

    private static long? SelectMediaOrIoErrors(List<(string Name, SensorType Type, float Value)> valid)
    {
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long sum = 0;
        bool found = false;

        foreach ((string name, _, float value) in valid)
        {
            if (value < 0f)
            {
                continue;
            }

            bool matches = false;
            foreach (string keyword in ErrorSensorKeywords)
            {
                if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    matches = true;
                    break;
                }
            }

            if (!matches || !seenNames.Add(name))
            {
                continue;
            }

            found = true;
            sum += (long)Math.Round(value, MidpointRounding.AwayFromZero);
        }

        return found ? sum : null;
    }

    private static bool DetectSmartCriticalWarning(List<(string Name, SensorType Type, float Value)> valid)
    {
        foreach ((string name, _, float value) in valid)
        {
            if (value <= 0f)
            {
                continue;
            }

            if (name.Contains("Critical Warning", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Warning", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static double? SelectByPriority(
        List<(string Name, SensorType Type, float Value)> valid,
        SensorType targetType,
        IReadOnlyList<string> priorityNames,
        Func<float, bool> isValid)
    {
        var filtered = new List<(string Name, float Value)>();
        foreach ((string name, SensorType type, float value) in valid)
        {
            if (type == targetType && isValid(value))
            {
                filtered.Add((name, value));
            }
        }

        if (filtered.Count == 0)
        {
            return null;
        }

        foreach (string pattern in priorityNames)
        {
            for (int i = 0; i < filtered.Count; i++)
            {
                if (string.Equals(filtered[i].Name, pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return filtered[i].Value;
                }
            }
        }

        foreach (string pattern in priorityNames)
        {
            for (int i = 0; i < filtered.Count; i++)
            {
                if (filtered[i].Name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return filtered[i].Value;
                }
            }
        }

        return targetType == SensorType.Temperature ? filtered[0].Value : null;
    }

    private static long? ComputeWmiErrors(WmiDiskSnapshot? wmi)
    {
        if (wmi is null)
        {
            return null;
        }

        if (wmi.ReadErrorsUncorrected.HasValue || wmi.WriteErrorsUncorrected.HasValue)
        {
            return (wmi.ReadErrorsUncorrected ?? 0L) + (wmi.WriteErrorsUncorrected ?? 0L);
        }

        if (wmi.ReadErrorsTotal.HasValue || wmi.WriteErrorsTotal.HasValue)
        {
            return (wmi.ReadErrorsTotal ?? 0L) + (wmi.WriteErrorsTotal ?? 0L);
        }

        return null;
    }

    private static long? SelectFirstLongByKeywords(
        List<(string Name, SensorType Type, float Value)> valid,
        IReadOnlyList<string> keywords)
    {
        foreach (string keyword in keywords)
        {
            foreach ((string name, _, float value) in valid)
            {
                if (value >= 0f && string.Equals(name, keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return (long)Math.Round(value, MidpointRounding.AwayFromZero);
                }
            }
        }

        foreach (string keyword in keywords)
        {
            foreach ((string name, _, float value) in valid)
            {
                if (value >= 0f && name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return (long)Math.Round(value, MidpointRounding.AwayFromZero);
                }
            }
        }

        return null;
    }

    private static StorageMediaKind ClassifyTentativeMediaKind(
        string modelName,
        double? remainingLifePercent,
        double? availableSparePercent,
        long? spinRetryCount)
    {
        if (remainingLifePercent.HasValue
            || availableSparePercent.HasValue
            || modelName.Contains("SSD", StringComparison.OrdinalIgnoreCase)
            || modelName.Contains("NVMe", StringComparison.OrdinalIgnoreCase)
            || modelName.Contains("Solid State", StringComparison.OrdinalIgnoreCase))
        {
            return StorageMediaKind.Ssd;
        }

        if (spinRetryCount.HasValue || modelName.Contains("HDD", StringComparison.OrdinalIgnoreCase))
        {
            return StorageMediaKind.Hdd;
        }

        return StorageMediaKind.Unknown;
    }

    private static StorageMediaKind ClassifyMergedMediaKind(
        WmiDiskSnapshot? wmi,
        SsdHealthInfo? lhm,
        string busType,
        string modelName)
    {
        if (wmi?.MediaType == 4
            || string.Equals(busType, "NVMe", StringComparison.OrdinalIgnoreCase)
            || lhm?.RemainingLifePercent.HasValue == true
            || modelName.Contains("SSD", StringComparison.OrdinalIgnoreCase)
            || modelName.Contains("NVMe", StringComparison.OrdinalIgnoreCase)
            || modelName.Contains("Solid State", StringComparison.OrdinalIgnoreCase))
        {
            return StorageMediaKind.Ssd;
        }

        if (wmi?.MediaType == 3
            || lhm?.SpinRetryCount.HasValue == true
            || modelName.Contains("HDD", StringComparison.OrdinalIgnoreCase))
        {
            return StorageMediaKind.Hdd;
        }

        return StorageMediaKind.Unknown;
    }

    private static int GetMediaKindSortOrder(StorageMediaKind kind) => kind switch
    {
        StorageMediaKind.Ssd => 0,
        StorageMediaKind.Hdd => 1,
        _ => 2
    };

    private static int GetBusSortOrder(SsdHealthInfo drive) => drive.BusType.ToUpperInvariant() switch
    {
        "NVME" => 0,
        "SATA" => 1,
        "SAS" or "RAID" or "SCSI" => 2,
        "USB" => 4,
        _ => 3
    };

    private static string MapBusType(int? busType) => busType switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE 1394",
        5 => "SSA",
        6 => "FC",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "Virtual",
        16 => "Storage Spaces",
        17 => "NVMe",
        18 => "SCM",
        _ => "未知"
    };

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        return TokenSplitRegex.Replace(name.Trim(), " ").Trim();
    }

    private static HashSet<string> TokenizeDriveName(string? name)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(name))
        {
            return tokens;
        }

        foreach (string part in TokenSplitRegex.Split(name))
        {
            if (part.Length == 0 || NoiseDriveTokens.Contains(part))
            {
                continue;
            }

            tokens.Add(part);
        }

        return tokens;
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c))
            {
                return c.Trim();
            }
        }

        return null;
    }

    private static string ReadString(ManagementObject obj, string propertyName)
    {
        try
        {
            return obj[propertyName]?.ToString()?.Trim() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static int? ReadInt32(ManagementObject obj, string propertyName)
    {
        try
        {
            object? val = obj[propertyName];
            return val is null ? null : Convert.ToInt32(val);
        }
        catch
        {
            return null;
        }
    }

    private static ulong? ReadUInt64(ManagementObject obj, string propertyName)
    {
        try
        {
            object? val = obj[propertyName];
            return val is null ? null : Convert.ToUInt64(val);
        }
        catch
        {
            return null;
        }
    }

    private static long? ReadNonNegativeInt64(ManagementObject obj, string propertyName)
    {
        try
        {
            object? val = obj[propertyName];
            if (val is null)
            {
                return null;
            }

            double d = Convert.ToDouble(val);
            if (!double.IsFinite(d) || d < 0.0 || d >= 9223372036854775808.0)
            {
                return null;
            }

            return (long)Math.Round(d, MidpointRounding.AwayFromZero);
        }
        catch
        {
            return null;
        }
    }

    private static double? ReadDouble(ManagementObject obj, string propertyName)
    {
        try
        {
            object? val = obj[propertyName];
            if (val is null)
            {
                return null;
            }

            double d = Convert.ToDouble(val);
            return double.IsFinite(d) ? d : null;
        }
        catch
        {
            return null;
        }
    }

    private sealed record ReliabilityCounterValues(
        double? TemperatureC,
        double? WearPercent,
        long? ReadErrorsTotal,
        long? WriteErrorsTotal,
        long? ReadErrorsUncorrected,
        long? WriteErrorsUncorrected,
        long? PowerOnHours,
        long? StartStopCycleCount);
}
