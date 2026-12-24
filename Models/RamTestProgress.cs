namespace WinBurnLab.Models;

public sealed record RamTestProgress(
    bool IsActive,
    string PhaseText,
    double ProgressPercent,
    int CompletedPasses,
    double AllocatedGb,
    string StatusText);
