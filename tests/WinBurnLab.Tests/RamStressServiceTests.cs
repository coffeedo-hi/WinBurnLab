using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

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
}
