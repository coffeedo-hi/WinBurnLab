namespace WinBurnLab.Models;

public enum SsdHealthStatus
{
    Healthy,
    Warning,
    Critical,
    Unknown
}

public enum StorageMediaKind
{
    Ssd,
    Hdd,
    Unknown
}

public sealed record SsdHealthInfo(
    string DeviceId,
    string ModelName,
    string BusType,
    double? CapacityGb,
    SsdHealthStatus HealthStatus,
    string HealthSummary,
    double? TemperatureC,
    double? RemainingLifePercent,
    double? AvailableSparePercent,
    double? TotalDataWrittenGb,
    double? TotalDataReadGb,
    long? PowerOnHours,
    long? MediaOrIoErrors,
    bool HasCriticalWarning,
    DateTime LastCheckedAt,
    StorageMediaKind MediaKind = StorageMediaKind.Ssd,
    long? ReallocatedSectors = null,
    long? PendingSectors = null,
    long? UncorrectableSectors = null,
    long? SpinRetryCount = null,
    long? StartStopOrPowerCycles = null)
{
    public string DisplayName
    {
        get
        {
            string mediaTag = MediaKind switch
            {
                StorageMediaKind.Ssd => "SSD",
                StorageMediaKind.Hdd => "HDD",
                _ => "磁碟"
            };
            return CapacityGb is > 0
                ? $"{ModelName} ({mediaTag} · {BusType} · {CapacityGb.Value:F0} GB)"
                : $"{ModelName} ({mediaTag} · {BusType})";
        }
    }

    public bool IsHdd => MediaKind == StorageMediaKind.Hdd;
    public bool IsSsd => MediaKind == StorageMediaKind.Ssd;
    public long? TotalBadSectorIndicators =>
        (ReallocatedSectors.HasValue || PendingSectors.HasValue || UncorrectableSectors.HasValue)
            ? (ReallocatedSectors ?? 0) + (PendingSectors ?? 0) + (UncorrectableSectors ?? 0)
            : null;
}
