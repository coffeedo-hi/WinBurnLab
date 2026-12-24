namespace WinBurnLab.Models;

public sealed record HardwareSnapshot(
    DateTime Timestamp,
    string CpuName,
    double? CpuTemperatureC,
    double? CpuUsagePercent,
    double? CpuClockMhz,
    double? CpuPowerWatts,
    string GpuName,
    double? GpuTemperatureC,
    double? GpuUsagePercent,
    double? GpuClockMhz,
    double? GpuPowerWatts,
    double RamUsedGb,
    double RamAvailableGb,
    double RamTotalGb,
    double RamUsagePercent,
    IReadOnlyList<SsdHealthInfo>? Ssds = null)
{
    public bool IsCpuTempAvailable => CpuTemperatureC.HasValue;
    public bool IsGpuTempAvailable => GpuTemperatureC.HasValue;
    public IReadOnlyList<SsdHealthInfo> SsdList => Ssds ?? Array.Empty<SsdHealthInfo>();
    public IReadOnlyList<SsdHealthInfo> StorageDrives => SsdList;
    public double? MaxSsdTemperatureC => SsdList.Any(s => s.MediaKind != StorageMediaKind.Hdd && s.TemperatureC.HasValue)
        ? SsdList.Where(s => s.MediaKind != StorageMediaKind.Hdd && s.TemperatureC.HasValue).Max(s => s.TemperatureC!.Value)
        : null;
    public double? MaxHddTemperatureC => SsdList.Any(s => s.MediaKind == StorageMediaKind.Hdd && s.TemperatureC.HasValue)
        ? SsdList.Where(s => s.MediaKind == StorageMediaKind.Hdd && s.TemperatureC.HasValue).Max(s => s.TemperatureC!.Value)
        : null;
    public double? MaxStorageTemperatureC => SsdList.Any(s => s.TemperatureC.HasValue)
        ? SsdList.Where(s => s.TemperatureC.HasValue).Max(s => s.TemperatureC!.Value)
        : null;
    public bool HasCriticalSsd => SsdList.Any(s => s.HealthStatus == SsdHealthStatus.Critical);
    public bool HasWarningOrCriticalSsd => SsdList.Any(s => s.HealthStatus is SsdHealthStatus.Warning or SsdHealthStatus.Critical);
}
