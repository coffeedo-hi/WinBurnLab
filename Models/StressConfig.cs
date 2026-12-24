namespace WinBurnLab.Models;

public sealed record StressConfig(
    bool RunCpu,
    bool RunGpu,
    bool RunRam,
    int DurationMinutes,
    double CpuMaxTempC,
    double GpuMaxTempC,
    int CpuThreadCount,
    int RamTargetPercent,
    bool StopOnRamError,
    GpuAdapterInfo? SelectedGpu,
    double SsdMaxTempC = 70.0,
    bool ProtectSsd = true,
    double HddMaxTempC = 55.0,
    bool InfiniteLoop = false);
