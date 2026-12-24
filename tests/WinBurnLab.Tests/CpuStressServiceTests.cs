using System.Diagnostics;
using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

[Collection("HardwareSmoke")]
public sealed class CpuStressServiceTests
{
    [Fact]
    public async Task RunAsync_AlreadyCancelled_CompletesImmediately()
    {
        var service = new CpuStressService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Task task = service.RunAsync(2, cts.Token);
        Assert.True(task.IsCompletedSuccessfully);
        await task;
    }

    [Fact]
    public async Task RunAsync_ShortSmokeTest_CancelsCleanlyWithoutHanging()
    {
        var service = new CpuStressService();
        using var cts = new CancellationTokenSource();

        var sw = Stopwatch.StartNew();
        Task runTask = service.RunAsync(threadCount: 2, cts.Token);

        await Task.Delay(500);
        cts.Cancel();

        Task completed = await Task.WhenAny(runTask, Task.Delay(TimeSpan.FromSeconds(5)));
        sw.Stop();

        Assert.Same(runTask, completed);
        await runTask; // Must not fault
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }
}
