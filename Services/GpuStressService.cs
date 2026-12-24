using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ComputeSharp;
using WinBurnLab.Models;

namespace WinBurnLab.Services;

[ThreadGroupSize(DefaultThreadGroupSizes.X)]
[GeneratedComputeShaderDescriptor]
public readonly partial struct GpuBurnShader(ReadWriteBuffer<float> buffer, int iterations, uint seed) : IComputeShader
{
    public void Execute()
    {
        int idx = ThreadIds.X;
        float x = (idx * 0.000123f) + (seed * 0.01731f) + 1.0001f;
        float y = buffer[idx] + 0.5f;
        for (int i = 0; i < iterations; i++)
        {
            float s = Hlsl.Sin(x + i * 0.0001f);
            float c = Hlsl.Cos(y - i * 0.0001f);
            float r = Hlsl.Sqrt(Hlsl.Abs(Hlsl.Mad(s, c, x * 0.1f)) + 1.0f);
            x = Hlsl.Mad(s, 0.9997f, r * 0.5003f);
            y = Hlsl.Mad(c, 0.9991f, x * 0.4997f);
        }

        buffer[idx] = x + y;
    }
}

public sealed class GpuStressService : IGpuStressService
{
    public const int DefaultThreadCount = 256 * 1024;
    public const int InitialIterationsPerDispatch = 256;
    public const int MinIterationsPerDispatch = 32;
    public const int MaxIterationsPerDispatch = 4000;

    private const double TargetMinSliceMs = 25.0;
    private const double TargetMaxSliceMs = 75.0;
    private const int DispatchYieldMs = 8;
    private const ulong OneGiB = 1024UL * 1024 * 1024;
    private const ulong ThreeGiB = 3UL * 1024 * 1024 * 1024;

    private const int DxgiErrorDeviceRemoved = unchecked((int)0x887A0005);
    private const int DxgiErrorDeviceHung = unchecked((int)0x887A0006);
    private const int DxgiErrorDeviceReset = unchecked((int)0x887A0007);
    private const int DxgiErrorDriverInternalError = unchecked((int)0x887A0020);

    private static readonly string[] IntegratedNameMarkers =
    [
        "Intel(R) UHD",
        "Intel(R) HD",
        "Intel(R) Iris",
        "Radeon(TM) Graphics",
        "AMD Radeon Graphics"
    ];

    public IReadOnlyList<GpuAdapterInfo> EnumerateGpus()
    {
        try
        {
            List<GraphicsDeviceInfo> rawInfos = [];

            // Returning false collects adapter metadata without instantiating expensive DX12 devices.
            // QueryDevices is lazy, so we must iterate it to populate rawInfos.
            foreach (GraphicsDevice _ in GraphicsDevice.QueryDevices(info =>
            {
                rawInfos.Add(info);
                return false;
            }))
            {
            }

            HashSet<long> seenLuids = [];
            List<GpuAdapterInfo> adapters = [];

            foreach (GraphicsDeviceInfo info in rawInfos)
            {
                if (!info.IsHardwareAccelerated)
                {
                    continue;
                }

                long luid = Unsafe.BitCast<Luid, long>(info.Luid);
                if (!seenLuids.Add(luid))
                {
                    continue;
                }

                ulong dedicatedBytes = (ulong)info.DedicatedMemorySize;
                bool isDiscrete = GuessIsDiscrete(info.Name, dedicatedBytes);
                string displayName = FormatDisplayName(info.Name, dedicatedBytes, isDiscrete);

                adapters.Add(new GpuAdapterInfo(
                    DisplayName: displayName,
                    RawName: info.Name,
                    Luid: luid,
                    DedicatedMemoryBytes: dedicatedBytes,
                    IsHardwareAccelerated: info.IsHardwareAccelerated,
                    IsDiscrete: isDiscrete));
            }

            return adapters
                .OrderByDescending(a => a.IsDiscrete)
                .ThenByDescending(a => a.DedicatedMemoryBytes)
                .ThenBy(a => a.RawName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<GpuAdapterInfo>();
        }
    }

    public Task RunAsync(GpuAdapterInfo? adapter, CancellationToken cancellationToken, Action<string>? onError = null)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        return Task.Factory.StartNew(
            () => RunWorker(adapter, cancellationToken, onError),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    internal static int AdjustIterations(int currentIterations, double elapsedMs)
    {
        int clamped = Math.Clamp(currentIterations, MinIterationsPerDispatch, MaxIterationsPerDispatch);
        if (!double.IsFinite(elapsedMs) || elapsedMs <= 0)
        {
            return clamped;
        }

        if (elapsedMs < TargetMinSliceMs)
        {
            return Math.Min(MaxIterationsPerDispatch, Math.Max(clamped + 32, (int)(clamped * 1.5)));
        }

        if (elapsedMs > TargetMaxSliceMs)
        {
            return Math.Max(MinIterationsPerDispatch, clamped / 2);
        }

        return clamped;
    }

    internal static bool GuessIsDiscrete(string name, ulong dedicatedBytes)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            name.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (dedicatedBytes < OneGiB)
        {
            return false;
        }

        foreach (string marker in IntegratedNameMarkers)
        {
            if (name.Contains(marker, StringComparison.OrdinalIgnoreCase) && dedicatedBytes < ThreeGiB)
            {
                return false;
            }
        }

        return true;
    }

    private static string FormatDisplayName(string rawName, ulong dedicatedBytes, bool isDiscrete)
    {
        string kindLabel = isDiscrete ? "獨顯" : "內顯/整合";
        if (dedicatedBytes == 0)
        {
            return $"{rawName} ({kindLabel})";
        }

        double dedicatedGb = dedicatedBytes / (double)OneGiB;
        if (dedicatedGb >= 0.1)
        {
            return $"{rawName} ({dedicatedGb:F1} GB {kindLabel})";
        }

        double dedicatedMb = dedicatedBytes / (1024d * 1024d);
        return $"{rawName} ({dedicatedMb:F0} MB {kindLabel})";
    }

    private static void RunWorker(GpuAdapterInfo? adapter, CancellationToken cancellationToken, Action<string>? onError)
    {
        ThreadPriority previousPriority = Thread.CurrentThread.Priority;
        bool priorityChanged = false;
        GraphicsDevice? device = null;
        bool ownsDevice = false;
        ReadWriteBuffer<float>? buffer = null;

        try
        {
            try
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                priorityChanged = true;
            }
            catch
            {
                // Ignore if the runtime disallows adjusting thread priority.
            }

            (device, ownsDevice) = AcquireDevice(adapter);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (!device.IsHardwareAccelerated)
            {
                onError?.Invoke("未偵測到支援 DirectX 12 硬體加速的顯示卡（目前僅有 Microsoft 基本顯示卡／軟體 WARP 模擬器），已略過 GPU 壓力測試。");
                return;
            }

            buffer = device.AllocateReadWriteBuffer<float>(DefaultThreadCount);
            uint seed = 1;
            int iterations = InitialIterationsPerDispatch;
            Stopwatch sw = new();

            while (!cancellationToken.IsCancellationRequested)
            {
                sw.Restart();
                device.For(DefaultThreadCount, new GpuBurnShader(buffer, iterations, seed++));
                sw.Stop();

                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                iterations = AdjustIterations(iterations, sw.Elapsed.TotalMilliseconds);

                // Brief yield keeps the WDDM scheduler responsive and helps avoid TDR timeouts.
                if (cancellationToken.WaitHandle.WaitOne(DispatchYieldMs))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal cancellation exit.
        }
        catch (COMException ex)
        {
            onError?.Invoke(FormatComError(ex));
        }
        catch (NotSupportedException ex)
        {
            onError?.Invoke($"此裝置不支援 DirectX 12 GPU 壓力測試：{ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            onError?.Invoke($"GPU 壓力測試執行失敗：{ex.Message}");
        }
        catch (Exception ex)
        {
            onError?.Invoke($"GPU 壓力測試發生非預期錯誤：{ex.Message}");
        }
        finally
        {
            // Always release GPU resources before disposing a non-default device.
            if (buffer is not null)
            {
                try
                {
                    buffer.Dispose();
                }
                catch
                {
                    // Suppress cleanup errors after device loss.
                }
            }

            // Never dispose the cached singleton returned by GraphicsDevice.GetDefault().
            if (ownsDevice && device is not null)
            {
                try
                {
                    device.Dispose();
                }
                catch
                {
                    // Suppress cleanup errors after device loss.
                }
            }

            if (priorityChanged)
            {
                try
                {
                    Thread.CurrentThread.Priority = previousPriority;
                }
                catch
                {
                    // Ignore restore failures on thread teardown.
                }
            }
        }
    }

    private static (GraphicsDevice Device, bool OwnsDevice) AcquireDevice(GpuAdapterInfo? adapter)
    {
        if (adapter is not null)
        {
            GraphicsDevice? byLuid = GraphicsDevice
                .QueryDevices(info => info.IsHardwareAccelerated && Unsafe.BitCast<Luid, long>(info.Luid) == adapter.Luid)
                .FirstOrDefault();
            if (byLuid is not null)
            {
                return (byLuid, true);
            }

            GraphicsDevice? byName = GraphicsDevice
                .QueryDevices(info => info.IsHardwareAccelerated && string.Equals(info.Name, adapter.RawName, StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault();
            if (byName is not null)
            {
                return (byName, true);
            }
        }

        return (GraphicsDevice.GetDefault(), false);
    }

    private static string FormatComError(COMException ex) => ex.HResult switch
    {
        DxgiErrorDeviceRemoved => "GPU 裝置已移除或驅動程式重新啟動 (DXGI_ERROR_DEVICE_REMOVED)。",
        DxgiErrorDeviceHung => "GPU 裝置無回應，可能觸發 TDR 保護 (DXGI_ERROR_DEVICE_HUNG)。",
        DxgiErrorDeviceReset => "GPU 裝置已重設 (DXGI_ERROR_DEVICE_RESET)。",
        DxgiErrorDriverInternalError => "GPU 驅動程式發生內部錯誤 (DXGI_ERROR_DRIVER_INTERNAL_ERROR)。",
        _ => $"GPU 運算發生 DirectX 錯誤 (0x{ex.HResult:X8})：{ex.Message}"
    };
}
