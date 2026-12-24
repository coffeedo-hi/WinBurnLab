using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

public sealed class HardwareMonitorServiceTests
{
    [Fact]
    public void SelectCpuTemperature_RespectsPriorityOrder()
    {
        var allSensors = new (string Name, float? Value)[]
        {
            ("Core #1", 55f),
            ("Tdie", 60f),
            ("Core Max", 62f),
            ("Core Average", 61f),
            ("Package", 63f),
            ("CPU Package", 64f),
            ("Core (Tctl/Tdie)", 68.5f)
        };

        Assert.Equal(68.5, HardwareMonitorService.SelectCpuTemperature(allSensors));

        var withoutTctl = allSensors.Where(s => s.Name != "Core (Tctl/Tdie)").ToArray();
        Assert.Equal(64.0, HardwareMonitorService.SelectCpuTemperature(withoutTctl));

        var withoutCpuPackage = withoutTctl.Where(s => s.Name != "CPU Package").ToArray();
        Assert.Equal(63.0, HardwareMonitorService.SelectCpuTemperature(withoutCpuPackage));

        var withoutPackage = withoutCpuPackage.Where(s => s.Name != "Package").ToArray();
        Assert.Equal(61.0, HardwareMonitorService.SelectCpuTemperature(withoutPackage));

        var withoutCoreAvg = withoutPackage.Where(s => s.Name != "Core Average").ToArray();
        Assert.Equal(62.0, HardwareMonitorService.SelectCpuTemperature(withoutCoreAvg));

        var withoutCoreMax = withoutCoreAvg.Where(s => s.Name != "Core Max").ToArray();
        Assert.Equal(60.0, HardwareMonitorService.SelectCpuTemperature(withoutCoreMax));

        var fallbackOnly = withoutCoreMax.Where(s => s.Name != "Tdie").ToArray();
        Assert.Equal(55.0, HardwareMonitorService.SelectCpuTemperature(fallbackOnly));
    }

    [Fact]
    public void SelectCpuTemperature_IgnoresInvalidValues()
    {
        var sensors = new (string Name, float? Value)[]
        {
            ("Core (Tctl/Tdie)", 0f),
            ("CPU Package", -5f),
            ("Package", 150f),
            ("Core Average", 200f),
            ("Core Max", float.NaN),
            ("Tdie", float.PositiveInfinity),
            ("Core #0", null),
            ("Core #1", 72.5f)
        };

        Assert.Equal(72.5, HardwareMonitorService.SelectCpuTemperature(sensors));

        var allInvalid = sensors.Where(s => s.Name != "Core #1").ToArray();
        Assert.Null(HardwareMonitorService.SelectCpuTemperature(allInvalid));
    }

    [Fact]
    public void SelectGpuTemperature_PrefersCoreOverHotSpotAndIgnoresInvalid()
    {
        var sensors = new (string Name, float? Value)[]
        {
            ("GPU Memory Junction", 78f),
            ("GPU Hot Spot", 82f),
            ("GPU Core", 71.5f)
        };

        Assert.Equal(71.5, HardwareMonitorService.SelectGpuTemperature(sensors));

        var withoutCore = new (string Name, float? Value)[]
        {
            ("GPU Core", 0f),
            ("GPU Memory Junction", 78f),
            ("GPU Hot Spot", 82.5f)
        };

        Assert.Equal(82.5, HardwareMonitorService.SelectGpuTemperature(withoutCore));

        var invalidOnly = new (string Name, float? Value)[]
        {
            ("GPU Core", float.NaN),
            ("GPU Hot Spot", 155f),
            ("GPU Temperature", -1f)
        };
        Assert.Null(HardwareMonitorService.SelectGpuTemperature(invalidOnly));
    }

    [Fact]
    public void SelectGpuIndex_MatchesExactSubstringDiscreteFallbackAndEmpty()
    {
        Assert.Equal(-1, HardwareMonitorService.SelectGpuIndex(Array.Empty<(string, bool)>(), null));
        Assert.Equal(-1, HardwareMonitorService.SelectGpuIndex(Array.Empty<(string, bool)>(), "RTX 4070"));

        var gpus = new (string Name, bool IsDiscrete)[]
        {
            ("Intel(R) UHD Graphics 770", false),
            ("NVIDIA GeForce RTX 4070 Ti", true),
            ("AMD Radeon RX 7800 XT", true)
        };

        // Exact match (case-insensitive)
        Assert.Equal(2, HardwareMonitorService.SelectGpuIndex(gpus, "amd radeon rx 7800 xt"));

        // Substring match
        Assert.Equal(1, HardwareMonitorService.SelectGpuIndex(gpus, "RTX 4070"));
        Assert.Equal(0, HardwareMonitorService.SelectGpuIndex(gpus, "UHD Graphics"));

        // Discrete-first fallback when selected is null or unmatched
        Assert.Equal(1, HardwareMonitorService.SelectGpuIndex(gpus, null));
        Assert.Equal(1, HardwareMonitorService.SelectGpuIndex(gpus, "NonExistent GPU"));

        // Integrated-only fallback returns index 0
        var integratedOnly = new (string Name, bool IsDiscrete)[]
        {
            ("Intel(R) UHD Graphics 770", false),
            ("AMD Radeon(TM) Graphics", false)
        };
        Assert.Equal(0, HardwareMonitorService.SelectGpuIndex(integratedOnly, null));
    }

    [Fact]
    public void SelectCpuClock_PrefersCoreAverageAndExcludesBusSpeedAndEffective()
    {
        var withCoreAverage = new (string Name, float? Value)[]
        {
            ("Bus Speed", 100f),
            ("Core #1", 4600f),
            ("Core #1 Effective", 3100f),
            ("Core Average", 4850f)
        };
        Assert.Equal(4850.0, HardwareMonitorService.SelectCpuClock(withCoreAverage));

        var withoutCoreAverage = new (string Name, float? Value)[]
        {
            ("Bus Speed", 100f),
            ("Core #1", 4400f),
            ("Core #1 Effective", 2200f),
            ("CPU Core #2", 4600f),
            ("CPU Core #2 Effective", 2100f)
        };
        Assert.Equal(4500.0, HardwareMonitorService.SelectCpuClock(withoutCoreAverage));
    }

    [Fact]
    public void SelectOtherTelemetryHelpers_WorkAsExpected()
    {
        var cpuLoads = new (string Name, float? Value)[]
        {
            ("Core #1", 80f),
            ("CPU Total", 65.5f)
        };
        Assert.Equal(65.5, HardwareMonitorService.SelectCpuUsage(cpuLoads));

        var cpuPowers = new (string Name, float? Value)[]
        {
            ("CPU Cores", 45f),
            ("CPU Package", 68.5f)
        };
        Assert.Equal(68.5, HardwareMonitorService.SelectCpuPower(cpuPowers));

        var gpuLoads = new (string Name, float? Value)[]
        {
            ("D3D 3D", 50f),
            ("GPU Core", 99f)
        };
        Assert.Equal(99.0, HardwareMonitorService.SelectGpuUsage(gpuLoads));

        var gpuPowers = new (string Name, float? Value)[]
        {
            ("GPU Total", 200f),
            ("GPU Package", 220f)
        };
        Assert.Equal(220.0, HardwareMonitorService.SelectGpuPower(gpuPowers));
    }
}
