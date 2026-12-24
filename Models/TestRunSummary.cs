namespace WinBurnLab.Models;

public sealed record TestRunSummary(
    TimeSpan Elapsed,
    string StopReason,
    double? PeakCpuTempC,
    double? PeakGpuTempC,
    double? PeakCpuPowerW,
    double? PeakGpuPowerW,
    long RamErrors,
    bool RanCpu,
    bool RanGpu,
    bool RanRam,
    double? PeakSsdTempC = null,
    string? SsdHealthSummaryText = null,
    double? PeakHddTempC = null);
