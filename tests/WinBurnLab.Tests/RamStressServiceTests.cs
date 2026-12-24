using System.Collections.Concurrent;
using System.Diagnostics;
using WinBurnLab.Models;
using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

[Collection("HardwareSmoke")]
public sealed class RamStressServiceTests
{
    private const ulong GiB = 1024UL * 1024 * 1024;

    [Theory]
    [InlineData(0UL, 75)]
    [InlineData(512UL * 1024 * 1024, 75)]
    [InlineData(1UL * 1024 * 1024 * 1024, 75)]
    [InlineData(2UL * 1024 * 1024 * 1024 - 1UL, 85)]
    public void CalculateTargetChunkCount_BelowTwoGb_ReturnsZero(ulong availBytes, int targetPercent)
    {
        int chunks = RamStressService.CalculateTargetChunkCount(availBytes, targetPercent);
        Assert.Equal(0, chunks);
    }

    [Fact]
    public void CalculateTargetChunkCount_ExactTwoGb_ReturnsZero()
    {
        int chunks = RamStressService.CalculateTargetChunkCount(2UL * GiB, 75);
        Assert.Equal(0, chunks);
    }

    [Fact]
    public void CalculateTargetChunkCount_16GbAt75Percent_ReturnsExpectedChunks()
    {
        // Usable = 16 GiB - 2 GiB = 14 GiB = 14 * 1024 MiB = 14336 MiB
        // 75% of 14336 MiB = 10752 MiB; 10752 / 64 = 168 chunks
        int chunks = RamStressService.CalculateTargetChunkCount(16UL * GiB, 75);
        Assert.Equal(168, chunks);
    }

    [Fact]
    public void CalculateTargetChunkCount_Above85Percent_ClampsTo85Percent()
    {
        int at85 = RamStressService.CalculateTargetChunkCount(16UL * GiB, 85);
        int at100 = RamStressService.CalculateTargetChunkCount(16UL * GiB, 100);
        int at150 = RamStressService.CalculateTargetChunkCount(16UL * GiB, 150);

        // Usable = 14 GiB = 14336 MiB; 85% = 12185.6 MiB -> floor(12185.6 / 64) = 190
        Assert.Equal(190, at85);
        Assert.Equal(at85, at100);
        Assert.Equal(at85, at150);
    }

    [Fact]
    public void CalculateTargetChunkCount_Below10Percent_ClampsTo10Percent()
    {
        int at10 = RamStressService.CalculateTargetChunkCount(16UL * GiB, 10);
        int at1 = RamStressService.CalculateTargetChunkCount(16UL * GiB, 1);
        int atZero = RamStressService.CalculateTargetChunkCount(16UL * GiB, 0);
        int atNegative = RamStressService.CalculateTargetChunkCount(16UL * GiB, -20);

        // Usable = 14 GiB = 14336 MiB; 10% = 1433.6 MiB -> floor(1433.6 / 64) = 22
        Assert.Equal(22, at10);
        Assert.Equal(at10, at1);
        Assert.Equal(at10, atZero);
        Assert.Equal(at10, atNegative);
    }

    [Fact]
    public void CalculateTargetChunkCount_LargeMemory_DoesNotOverflow()
    {
        // 1 TiB available RAM
        int chunks = RamStressService.CalculateTargetChunkCount(1024UL * GiB, 85);
        // Usable = 1022 GiB; 85% = 868.7 GiB -> floor(868.7 * 16) = 13899 chunks
        Assert.Equal(13899, chunks);
    }

    [Fact]
    public async Task RunAsync_RealShortSmokeTest_EmitsLiveProgressAndReleasesCleanly()
    {
        var mem = NativeMemoryHelper.QueryPhysicalMemory();
        var service = new RamStressService();
        var progressEvents = new ConcurrentQueue<RamTestProgress>();
        using var cts = new CancellationTokenSource();
        var firstActiveTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var sw = Stopwatch.StartNew();
        Task runTask = service.RunAsync(
            targetPercent: 10,
            cts.Token,
            onErrorDetected: null,
            onStatusChanged: null,
            onProgress: p =>
            {
                progressEvents.Enqueue(p);
                if (p.IsActive && p.ProgressPercent > 0)
                {
                    firstActiveTcs.TrySetResult();
                }
            });

        if (RamStressService.CalculateTargetChunkCount(mem.AvailablePhysicalBytes, 10) <= 0)
        {
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEmpty(progressEvents);
            Assert.False(progressEvents.Last().IsActive);
            return;
        }

        // Wait for first active progress event (or 400ms), then cancel cleanly
        await Task.WhenAny(firstActiveTcs.Task, Task.Delay(400));
        cts.Cancel();

        await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        sw.Stop();

        var events = progressEvents.ToArray();
        Assert.NotEmpty(events);
        Assert.Contains(events, p => p.IsActive && !string.IsNullOrWhiteSpace(p.PhaseText));
        Assert.All(events, p => Assert.InRange(p.ProgressPercent, 0.0, 100.0));

        var final = events[^1];
        Assert.False(final.IsActive);
        Assert.Equal(0.0, final.ProgressPercent);
        Assert.Equal("已釋放測試記憶體", final.StatusText);
    }
}
