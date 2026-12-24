using System.Diagnostics;
using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

[Collection("HardwareSmoke")]
public sealed class GpuStressServiceTests
{
    private const ulong MiB = 1024UL * 1024;
    private const ulong GiB = 1024UL * 1024 * 1024;

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4090", 24UL * GiB, true)]
    [InlineData("NVIDIA GeForce GTX 1650", 4UL * GiB, true)]
    [InlineData("AMD Radeon RX 7800 XT", 16UL * GiB, true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", 16UL * GiB, true)]
    [InlineData("AMD Radeon Graphics", 4UL * GiB, true)]
    [InlineData("Intel(R) UHD Graphics 770", 128UL * MiB, false)]
    [InlineData("Intel(R) UHD Graphics 770", 1UL * GiB, false)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", 2UL * GiB, false)]
    [InlineData("AMD Radeon(TM) Graphics", 512UL * MiB, false)]
    [InlineData("AMD Radeon(TM) Graphics", 2UL * GiB, false)]
    [InlineData("Microsoft Basic Render Driver", 8UL * GiB, false)]
    [InlineData("", 8UL * GiB, false)]
    [InlineData("   ", 8UL * GiB, false)]
    public void GuessIsDiscrete_ClassifiesAdaptersCorrectly(string name, ulong dedicatedBytes, bool expected)
    {
        Assert.Equal(expected, GpuStressService.GuessIsDiscrete(name, dedicatedBytes));
    }

    [Theory]
    [InlineData(256, 10.0, 384)]            // < 25ms -> *1.5 (384 > 256+32)
    [InlineData(32, 5.0, 64)]               // < 25ms -> max(32+32=64, 48) = 64
    [InlineData(3500, 10.0, 4000)]          // < 25ms -> clamped at Max (4000)
    [InlineData(256, 25.0, 256)]            // in [25, 75] -> steady
    [InlineData(256, 50.0, 256)]            // in [25, 75] -> steady
    [InlineData(256, 75.0, 256)]            // in [25, 75] -> steady
    [InlineData(256, 120.0, 128)]           // > 75ms -> halved
    [InlineData(40, 120.0, 32)]             // > 75ms -> clamped at Min (32)
    [InlineData(10, 50.0, 32)]              // input below Min clamped to 32
    [InlineData(9999, 50.0, 4000)]          // input above Max clamped to 4000
    [InlineData(256, 0.0, 256)]             // <= 0 -> unchanged
    [InlineData(256, -10.0, 256)]           // <= 0 -> unchanged
    [InlineData(256, double.NaN, 256)]      // non-finite -> unchanged
    [InlineData(256, double.PositiveInfinity, 256)]
    public void AdjustIterations_AdaptsAndClampsCorrectly(int current, double elapsedMs, int expected)
    {
        Assert.Equal(expected, GpuStressService.AdjustIterations(current, elapsedMs));
    }

    [Fact]
    public async Task RunAsync_RealMachineSmokeTest_RejectsWarpOrCancelsQuicklyWithoutHanging()
    {
        var service = new GpuStressService();
        var hwGpus = service.EnumerateGpus();
        using var cts = new CancellationTokenSource();
        string? reportedError = null;

        var sw = Stopwatch.StartNew();
        Task runTask = service.RunAsync(null, cts.Token, err => reportedError = err);

        if (hwGpus.Count == 0)
        {
            // On WARP-only / headless machine, must reject WARP immediately (< 2s) with Traditional Chinese message
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"Expected WARP rejection in <2s, took {sw.Elapsed.TotalMilliseconds:F0}ms");
            Assert.NotNull(reportedError);
            Assert.Contains("WARP", reportedError);
        }
        else
        {
            // On a machine with hardware DX12 GPU, short slice must cancel quickly without hanging
            await Task.Delay(250);
            cts.Cancel();
            await runTask.WaitAsync(TimeSpan.FromSeconds(5));
            sw.Stop();
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
        }
    }
}
