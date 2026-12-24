namespace WinBurnLab.Models;

public sealed record GpuAdapterInfo(
    string DisplayName,
    string RawName,
    long Luid,
    ulong DedicatedMemoryBytes,
    bool IsHardwareAccelerated,
    bool IsDiscrete);
