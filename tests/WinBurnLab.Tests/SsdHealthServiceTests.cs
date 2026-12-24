using LibreHardwareMonitor.Hardware;
using WinBurnLab.Models;
using WinBurnLab.Services;
using Xunit;

namespace WinBurnLab.Tests;

public sealed class SsdHealthServiceTests
{
    private const ulong GiB = 1024UL * 1024 * 1024;

    [Fact]
    public void EvaluateHealth_HealthyAndUnknownCases()
    {
        var (status1, summary1, crit1) = SsdHealthService.EvaluateHealth(
            wmiHealthStatus: 0,
            temperatureC: 38.0,
            remainingLifePercent: 98.0,
            availableSparePercent: 100.0,
            mediaOrIoErrors: 0,
            smartCriticalWarning: false);
        Assert.Equal(SsdHealthStatus.Healthy, status1);
        Assert.Equal("健康良好", summary1);
        Assert.False(crit1);

        // No WMI health, but at least one healthy SMART metric -> Healthy
        var (status2, summary2, _) = SsdHealthService.EvaluateHealth(
            wmiHealthStatus: null,
            temperatureC: 42.0,
            remainingLifePercent: null,
            availableSparePercent: null,
            mediaOrIoErrors: null,
            smartCriticalWarning: false);
        Assert.Equal(SsdHealthStatus.Healthy, status2);
        Assert.Equal("健康良好", summary2);

        // Neither WMI health nor SMART metrics -> Unknown
        var (status3, summary3, crit3) = SsdHealthService.EvaluateHealth(
            wmiHealthStatus: null,
            temperatureC: null,
            remainingLifePercent: null,
            availableSparePercent: null,
            mediaOrIoErrors: null,
            smartCriticalWarning: false);
        Assert.Equal(SsdHealthStatus.Unknown, status3);
        Assert.Equal("無法讀取完整健康資訊", summary3);
        Assert.False(crit3);
    }

    [Fact]
    public void EvaluateHealth_SsdWarningConditions()
    {
        var (sWmi, msgWmi, _) = SsdHealthService.EvaluateHealth(1, 40.0, 90.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Warning, sWmi);
        Assert.Contains("警告", msgWmi);

        var (sLife, msgLife, _) = SsdHealthService.EvaluateHealth(0, 40.0, 20.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Warning, sLife);
        Assert.Contains("20%", msgLife);

        var (sSpare, msgSpare, _) = SsdHealthService.EvaluateHealth(0, 40.0, 80.0, 20.0, 0, false);
        Assert.Equal(SsdHealthStatus.Warning, sSpare);
        Assert.Contains("20%", msgSpare);

        var (sTemp, msgTemp, _) = SsdHealthService.EvaluateHealth(0, 65.0, 90.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Warning, sTemp);
        Assert.Contains("65°C", msgTemp);
    }

    [Fact]
    public void EvaluateHealth_SsdCriticalConditions()
    {
        var (sWmi, msgWmi, _) = SsdHealthService.EvaluateHealth(2, 40.0, 90.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Critical, sWmi);
        Assert.Contains("異常", msgWmi);

        var (sCritWarn, msgCritWarn, hasCrit) = SsdHealthService.EvaluateHealth(0, 40.0, 90.0, 100.0, 0, true);
        Assert.Equal(SsdHealthStatus.Critical, sCritWarn);
        Assert.Contains("SMART", msgCritWarn);
        Assert.True(hasCrit);

        var (sLife, msgLife, _) = SsdHealthService.EvaluateHealth(0, 40.0, 10.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Critical, sLife);
        Assert.Contains("10%", msgLife);

        var (sSpare, msgSpare, _) = SsdHealthService.EvaluateHealth(0, 40.0, 80.0, 9.0, 0, false);
        Assert.Equal(SsdHealthStatus.Critical, sSpare);
        Assert.Contains("9%", msgSpare);

        var (sTemp, msgTemp, _) = SsdHealthService.EvaluateHealth(0, 80.0, 90.0, 100.0, 0, false);
        Assert.Equal(SsdHealthStatus.Critical, sTemp);
        Assert.Contains("80°C", msgTemp);

        var (sErr, msgErr, _) = SsdHealthService.EvaluateHealth(0, 40.0, 90.0, 100.0, 3, false);
        Assert.Equal(SsdHealthStatus.Critical, sErr);
        Assert.Contains("3", msgErr);
    }

    [Fact]
    public void EvaluateHealth_HddRules_ThresholdsBadSectorsAndSpinRetry()
    {
        // Healthy HDD: 40°C + 0 bad sectors
        var (sOk, msgOk, critOk) = SsdHealthService.EvaluateHealth(
            0, 40.0, null, null, 0, false,
            StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 0, uncorrectableSectors: 0, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Healthy, sOk);
        Assert.Equal("健康良好", msgOk);
        Assert.False(critOk);

        // HDD temperature Warning (>= 50°C) & Critical (>= 60°C)
        var (sWarnTemp, msgWarnTemp, critWarnTemp) = SsdHealthService.EvaluateHealth(
            0, 50.0, null, null, 0, false, StorageMediaKind.Hdd);
        Assert.Equal(SsdHealthStatus.Warning, sWarnTemp);
        Assert.Contains("HDD", msgWarnTemp);
        Assert.Contains("50°C", msgWarnTemp);
        Assert.False(critWarnTemp);

        var (sCritTemp, msgCritTemp, critCritTemp) = SsdHealthService.EvaluateHealth(
            0, 60.0, null, null, 0, false, StorageMediaKind.Hdd);
        Assert.Equal(SsdHealthStatus.Critical, sCritTemp);
        Assert.Contains("HDD", msgCritTemp);
        Assert.Contains("60°C", msgCritTemp);
        Assert.False(critCritTemp);

        // 2 reallocated sectors (with mediaOrIoErrors == 2) -> Warning (1..9 stays Warning)
        var (sReallocWarn, msgReallocWarn, critReallocWarn) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 2, false,
            StorageMediaKind.Hdd, reallocatedSectors: 2, pendingSectors: 0, uncorrectableSectors: 0, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Warning, sReallocWarn);
        Assert.Contains("2", msgReallocWarn);
        Assert.False(critReallocWarn);

        // 10 reallocated sectors -> Critical
        var (sReallocCrit, msgReallocCrit, critReallocCrit) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 10, false,
            StorageMediaKind.Hdd, reallocatedSectors: 10, pendingSectors: 0, uncorrectableSectors: 0, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Critical, sReallocCrit);
        Assert.Contains("10", msgReallocCrit);
        Assert.False(critReallocCrit);

        // 1 pending sector (with mediaOrIoErrors == 1) -> Warning (1..4 stays Warning)
        var (sPendWarn, msgPendWarn, critPendWarn) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 1, false,
            StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 1, uncorrectableSectors: 0, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Warning, sPendWarn);
        Assert.Contains("1", msgPendWarn);
        Assert.False(critPendWarn);

        // 5 pending sectors -> Critical
        var (sPendCrit, msgPendCrit, critPendCrit) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 5, false,
            StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 5, uncorrectableSectors: 0, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Critical, sPendCrit);
        Assert.Contains("5", msgPendCrit);
        Assert.False(critPendCrit);

        // 1 uncorrectable sector -> Critical
        var (sUncorr, msgUncorr, critUncorr) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 1, false,
            StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 0, uncorrectableSectors: 1, spinRetryCount: 0);
        Assert.Equal(SsdHealthStatus.Critical, sUncorr);
        Assert.Contains("1", msgUncorr);
        Assert.False(critUncorr);

        // 1 spin retry -> Critical
        var (sSpin, msgSpin, critSpin) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, mediaOrIoErrors: 0, false,
            StorageMediaKind.Hdd, reallocatedSectors: 0, pendingSectors: 0, uncorrectableSectors: 0, spinRetryCount: 1);
        Assert.Equal(SsdHealthStatus.Critical, sSpin);
        Assert.Contains("1", msgSpin);
        Assert.False(critSpin);

        // smartCriticalWarning == true -> HasCriticalWarning == true
        var (sSmartCrit, _, critSmart) = SsdHealthService.EvaluateHealth(
            0, 38.0, null, null, 0, smartCriticalWarning: true, StorageMediaKind.Hdd);
        Assert.Equal(SsdHealthStatus.Critical, sSmartCrit);
        Assert.True(critSmart);
    }

    [Fact]
    public void ParseLhmStorageSensors_SataNvmeAndHddMetrics_ParsedAccurately()
    {
        DateTime now = new(2026, 6, 1, 12, 0, 0);

        // NVMe drive using Percentage Used (inverted to Remaining Life = 100 - 12 = 88)
        var nvmeSensors = new (string Name, SensorType Type, float? Value)[]
        {
            ("Temperature 2", SensorType.Temperature, 55f),
            ("Composite Temperature", SensorType.Temperature, 46.5f),
            ("Percentage Used", SensorType.Level, 12f),
            ("Available Spare Threshold", SensorType.Level, 10f),
            ("Available Spare", SensorType.Level, 100f),
            ("Data Written", SensorType.Data, 14500.5f),
            ("Data Read", SensorType.Data, 8200.25f),
            ("Power On Hours", SensorType.Factor, 1234f),
            ("Media and Data Integrity Errors", SensorType.Factor, 0f),
            ("Critical Warning", SensorType.Factor, 0f)
        };

        SsdHealthInfo nvme = SsdHealthService.ParseLhmStorageSensors("/nvme/0", "Samsung 980 PRO 1TB", nvmeSensors, now);
        Assert.Equal(StorageMediaKind.Ssd, nvme.MediaKind);
        Assert.Equal(46.5, nvme.TemperatureC);
        Assert.Equal(88.0, nvme.RemainingLifePercent);
        Assert.Equal(100.0, nvme.AvailableSparePercent); // Must NOT pick Available Spare Threshold (10)
        Assert.Equal(14500.5, nvme.TotalDataWrittenGb);
        Assert.Equal(8200.25, nvme.TotalDataReadGb);
        Assert.Equal(1234, nvme.PowerOnHours);
        Assert.Equal(0, nvme.MediaOrIoErrors);
        Assert.False(nvme.HasCriticalWarning);
        Assert.Equal(SsdHealthStatus.Healthy, nvme.HealthStatus);

        // SATA SSD using direct Remaining Life + Media Errors + Critical Warning
        var sataSensors = new (string Name, SensorType Type, float? Value)[]
        {
            ("Temperature", SensorType.Temperature, 39f),
            ("Remaining Life", SensorType.Level, 76f),
            ("Host Writes", SensorType.Data, 512f),
            ("Host Reads", SensorType.Data, 300f),
            ("Power-On Hours", SensorType.Factor, 4500f),
            ("Reallocated Sectors Count", SensorType.Factor, 2f),
            ("Current Pending Sector Count", SensorType.Factor, 1f),
            ("Critical Warning", SensorType.Factor, 1f)
        };

        SsdHealthInfo sata = SsdHealthService.ParseLhmStorageSensors("/hdd/0", "ADATA SU650", sataSensors, now);
        Assert.Equal(StorageMediaKind.Ssd, sata.MediaKind);
        Assert.Equal(39.0, sata.TemperatureC);
        Assert.Equal(76.0, sata.RemainingLifePercent);
        Assert.Equal(512.0, sata.TotalDataWrittenGb);
        Assert.Equal(300.0, sata.TotalDataReadGb);
        Assert.Equal(4500, sata.PowerOnHours);
        Assert.Equal(3, sata.MediaOrIoErrors);
        Assert.True(sata.HasCriticalWarning);
        Assert.Equal(SsdHealthStatus.Critical, sata.HealthStatus);

        // HDD SMART sensors (Reallocated, Pending, Uncorrectable, Spin Retry, Power Cycle / Start-Stop)
        var hddSensors = new (string Name, SensorType Type, float? Value)[]
        {
            ("Temperature", SensorType.Temperature, 37f),
            ("Reallocated Sectors Count", SensorType.Factor, 2f),
            ("Current Pending Sector Count", SensorType.Factor, 1f),
            ("Uncorrectable Sector Count", SensorType.Factor, 0f),
            ("Spin Retry Count", SensorType.Factor, 0f),
            ("Power Cycle Count", SensorType.Factor, 845f),
            ("Power On Hours", SensorType.Factor, 6200f)
        };

        SsdHealthInfo hdd = SsdHealthService.ParseLhmStorageSensors("/hdd/1", "WD Blue 2TB HDD", hddSensors, now);
        Assert.Equal(StorageMediaKind.Hdd, hdd.MediaKind);
        Assert.Equal(37.0, hdd.TemperatureC);
        Assert.Equal(2, hdd.ReallocatedSectors);
        Assert.Equal(1, hdd.PendingSectors);
        Assert.Equal(0, hdd.UncorrectableSectors);
        Assert.Equal(0, hdd.SpinRetryCount);
        Assert.Equal(845, hdd.StartStopOrPowerCycles);
        Assert.Equal(3, hdd.TotalBadSectorIndicators);
        Assert.Equal(SsdHealthStatus.Warning, hdd.HealthStatus); // 2 reallocated + 1 pending + 0 uncorrectable -> Warning

        // Start-Stop Count fallback when Power Cycle Count absent
        var hddStartStop = new (string Name, SensorType Type, float? Value)[]
        {
            ("Temperature", SensorType.Temperature, 35f),
            ("Start-Stop Count", SensorType.Factor, 1230f),
            ("Spin Retry Count", SensorType.Factor, 0f)
        };
        SsdHealthInfo hdd2 = SsdHealthService.ParseLhmStorageSensors("/hdd/2", "Seagate Barracuda", hddStartStop, now);
        Assert.Equal(StorageMediaKind.Hdd, hdd2.MediaKind);
        Assert.Equal(1230, hdd2.StartStopOrPowerCycles);
        Assert.Equal(SsdHealthStatus.Healthy, hdd2.HealthStatus);
    }

    [Fact]
    public void MergeDriveTelemetry_ReturnsBothSsdAndHddSorted_SkipsHddWearAndMergesStartStop()
    {
        DateTime now = new(2026, 6, 1, 12, 0, 0);

        var wmiDisks = new WmiDiskSnapshot[]
        {
            new(
                DeviceId: "2",
                FriendlyName: "WDC WD20EZBX-00AYRA0",
                Model: "WDC WD20EZBX-00AYRA0",
                MediaType: 3, // HDD -> must now be INCLUDED and sorted after SSDs
                BusType: "SATA",
                HealthStatus: 0,
                SizeBytes: 2000UL * GiB,
                TemperatureC: 35.0,
                WearPercent: 0.0, // Windows often reports 0 wear on HDD -> must NOT become RemainingLifePercent = 100
                ReadErrorsTotal: 0,
                WriteErrorsTotal: 0,
                ReadErrorsUncorrected: 0,
                WriteErrorsUncorrected: 0,
                PowerOnHours: 5000,
                StartStopCycleCount: 1420),
            new(
                DeviceId: "1",
                FriendlyName: "Crucial MX500 SSD",
                Model: "CT500MX500SSD1",
                MediaType: 4, // SSD
                BusType: "SATA",
                HealthStatus: 0,
                SizeBytes: 500UL * GiB,
                TemperatureC: 36.0,
                WearPercent: 15.0, // fallback life = 85%
                ReadErrorsTotal: 0,
                WriteErrorsTotal: 0,
                ReadErrorsUncorrected: 0,
                WriteErrorsUncorrected: 0,
                PowerOnHours: 2100),
            new(
                DeviceId: "0",
                FriendlyName: "Samsung SSD 980 PRO 1TB",
                Model: "Samsung SSD 980 PRO 1TB",
                MediaType: 4, // SSD
                BusType: "NVMe",
                HealthStatus: 0,
                SizeBytes: 1000UL * GiB,
                TemperatureC: 44.0,
                WearPercent: 5.0,
                ReadErrorsTotal: 0,
                WriteErrorsTotal: 0,
                ReadErrorsUncorrected: 0,
                WriteErrorsUncorrected: 0,
                PowerOnHours: 900)
        };

        // LHM has live temp (82°C -> critical overheat without SMART Critical Warning bit!) and TBW for Samsung NVMe
        SsdHealthInfo lhmNvme = SsdHealthService.ParseLhmStorageSensors(
            "/nvme/0",
            "Samsung SSD 980 PRO 1TB",
            new (string, SensorType, float?)[]
            {
                ("Temperature", SensorType.Temperature, 82f),
                ("Percentage Used", SensorType.Level, 4f),
                ("Data Written", SensorType.Data, 12345f)
            },
            now);

        IReadOnlyList<SsdHealthInfo> merged = SsdHealthService.MergeDriveTelemetry(wmiDisks, [lhmNvme], now);

        // Both SSDs and HDD returned; sorted SSD (NVMe -> SATA) before HDD
        Assert.Equal(3, merged.Count);

        Assert.Equal("Samsung SSD 980 PRO 1TB", merged[0].ModelName);
        Assert.Equal(StorageMediaKind.Ssd, merged[0].MediaKind);
        Assert.Equal("NVMe", merged[0].BusType);
        Assert.Equal(1000.0, merged[0].CapacityGb!.Value, precision: 1);
        Assert.Equal(82.0, merged[0].TemperatureC);
        Assert.Equal(96.0, merged[0].RemainingLifePercent);
        Assert.Equal(12345.0, merged[0].TotalDataWrittenGb);
        Assert.Equal(900, merged[0].PowerOnHours);
        Assert.Equal(SsdHealthStatus.Critical, merged[0].HealthStatus);
        Assert.Contains("82°C", merged[0].HealthSummary);
        Assert.False(merged[0].HasCriticalWarning);

        Assert.Equal("Crucial MX500 SSD", merged[1].ModelName);
        Assert.Equal(StorageMediaKind.Ssd, merged[1].MediaKind);
        Assert.Equal("SATA", merged[1].BusType);
        Assert.Equal(85.0, merged[1].RemainingLifePercent);
        Assert.Equal(36.0, merged[1].TemperatureC);
        Assert.Equal(2100, merged[1].PowerOnHours);
        Assert.Equal(SsdHealthStatus.Healthy, merged[1].HealthStatus);

        Assert.Equal("WDC WD20EZBX-00AYRA0", merged[2].ModelName);
        Assert.Equal(StorageMediaKind.Hdd, merged[2].MediaKind);
        Assert.Equal("SATA", merged[2].BusType);
        Assert.Null(merged[2].RemainingLifePercent); // Must NOT fabricate life from WMI 0 wear on HDD!
        Assert.Equal(1420, merged[2].StartStopOrPowerCycles);
        Assert.Equal(35.0, merged[2].TemperatureC);
        Assert.Equal(5000, merged[2].PowerOnHours);
        Assert.Equal(SsdHealthStatus.Healthy, merged[2].HealthStatus);
    }

    [Fact]
    public void MergeDriveTelemetry_UnspecifiedAndHddBothIncludedSortedHddBeforeUnknown()
    {
        DateTime now = new(2026, 6, 1, 12, 0, 0);

        var wmiDisks = new WmiDiskSnapshot[]
        {
            new("0", "Generic USB Enclosure", "Generic USB", MediaType: 0, BusType: "USB", HealthStatus: 0, SizeBytes: 512UL * GiB,
                TemperatureC: 40.0, WearPercent: 10.0, ReadErrorsTotal: null, WriteErrorsTotal: null,
                ReadErrorsUncorrected: null, WriteErrorsUncorrected: null, PowerOnHours: 100),
            new("1", "Legacy Spinning Disk", "Legacy Disk", MediaType: 3, BusType: "SATA", HealthStatus: 0, SizeBytes: 1000UL * GiB,
                TemperatureC: 34.0, WearPercent: 0.0, ReadErrorsTotal: null, WriteErrorsTotal: null,
                ReadErrorsUncorrected: null, WriteErrorsUncorrected: null, PowerOnHours: 8000, StartStopCycleCount: 777)
        };

        IReadOnlyList<SsdHealthInfo> merged = SsdHealthService.MergeDriveTelemetry(wmiDisks, Array.Empty<SsdHealthInfo>(), now);

        Assert.Equal(2, merged.Count);
        Assert.Equal(StorageMediaKind.Hdd, merged[0].MediaKind);
        Assert.Equal("Legacy Spinning Disk", merged[0].ModelName);
        Assert.Null(merged[0].RemainingLifePercent);
        Assert.Equal(777, merged[0].StartStopOrPowerCycles);

        Assert.Equal(StorageMediaKind.Unknown, merged[1].MediaKind);
        Assert.Equal("Generic USB Enclosure", merged[1].ModelName);
        Assert.Equal(90.0, merged[1].RemainingLifePercent);
    }
}
