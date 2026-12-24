using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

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
}
