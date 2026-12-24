using WinBurnLab.Models;

namespace WinBurnLab.Services;

public interface IHardwareMonitorService : IDisposable
{
    event EventHandler<HardwareSnapshot>? OnSnapshotUpdated;
    HardwareSnapshot? LatestSnapshot { get; }
    void Start();
    void SetSelectedGpu(string? gpuName);
    IReadOnlyList<string> GetMonitoredGpuNames();
    void RefreshSsdHealthNow();
}

public interface ICpuStressService
{
    Task RunAsync(int threadCount, CancellationToken cancellationToken);
}

public interface IGpuStressService
{
    IReadOnlyList<GpuAdapterInfo> EnumerateGpus();
    Task RunAsync(GpuAdapterInfo? adapter, CancellationToken cancellationToken, Action<string>? onError = null);
}

public interface IRamStressService
{
    Task RunAsync(
        int targetPercent,
        CancellationToken cancellationToken,
        Action<long>? onErrorDetected = null,
        Action<string>? onStatusChanged = null,
        Action<RamTestProgress>? onProgress = null);
}
