using System.Runtime;
using WinBurnLab.Models;

namespace WinBurnLab.Services;

public sealed class RamStressService : IRamStressService
{
    internal const ulong MinOsReserveBytes = 2UL * 1024 * 1024 * 1024;
    internal const ulong ChunkSizeBytes = 64UL * 1024 * 1024;
    internal const int ChunkElementCount = (int)(ChunkSizeBytes / sizeof(ulong));
    internal const int MinTargetPercent = 10;
    internal const int MaxTargetPercent = 85;
    internal const int DefaultTargetPercent = 75;

    private const ulong PatternA = 0x5555555555555555UL;
    private const ulong PatternB = 0xAAAAAAAAAAAAAAAAUL;
    private const int CancelCheckMask = 0xFFFF;

    internal static int CalculateTargetChunkCount(ulong availPhysBytes, int targetPercent)
    {
        int clampedPercent = Math.Clamp(targetPercent, MinTargetPercent, MaxTargetPercent);
        ulong usable = availPhysBytes > MinOsReserveBytes ? availPhysBytes - MinOsReserveBytes : 0UL;
        ulong targetBytes = (usable / 100UL) * (ulong)clampedPercent + ((usable % 100UL) * (ulong)clampedPercent) / 100UL;
        return (int)Math.Min(targetBytes / ChunkSizeBytes, int.MaxValue);
    }

    public Task RunAsync(
        int targetPercent,
        CancellationToken cancellationToken,
        Action<long>? onErrorDetected = null,
        Action<string>? onStatusChanged = null,
        Action<RamTestProgress>? onProgress = null)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        return Task.Factory.StartNew(
            () => RunWorker(targetPercent, cancellationToken, onErrorDetected, onStatusChanged, onProgress),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    private static void RunWorker(
        int targetPercent,
        CancellationToken cancellationToken,
        Action<long>? onErrorDetected,
        Action<string>? onStatusChanged,
        Action<RamTestProgress>? onProgress)
    {
        ThreadPriority previousPriority = Thread.CurrentThread.Priority;
        bool priorityChanged = false;
        List<ulong[]> chunks = [];
        int passIndex = 0;
        bool insufficientMemory = false;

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

            MemoryStatusSnapshot initialStatus = NativeMemoryHelper.QueryPhysicalMemory();
            int targetChunks = CalculateTargetChunkCount(initialStatus.AvailablePhysicalBytes, targetPercent);
            if (targetChunks <= 0)
            {
                insufficientMemory = true;
                const string msg = "可用記憶體不足（保留 2 GB 系統空間後無可測試空間）";
                onStatusChanged?.Invoke(msg);
                onProgress?.Invoke(new RamTestProgress(
                    IsActive: false,
                    PhaseText: "待機",
                    ProgressPercent: 0.0,
                    CompletedPasses: 0,
                    AllocatedGb: 0.0,
                    StatusText: msg));
                return;
            }

            ulong targetMb = (ulong)targetChunks * ChunkSizeBytes / (1024UL * 1024UL);
            string initStatus = $"正在配置測試記憶體（目標約 {targetMb} MB）...";
            onStatusChanged?.Invoke(initStatus);
            onProgress?.Invoke(new RamTestProgress(
                IsActive: true,
                PhaseText: $"配置記憶體 (0/{targetChunks})",
                ProgressPercent: 0.0,
                CompletedPasses: 0,
                AllocatedGb: 0.0,
                StatusText: initStatus));

            for (int i = 0; i < targetChunks; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (!NativeMemoryHelper.TryQueryPhysicalMemory(out MemoryStatusSnapshot status) ||
                    status.AvailablePhysicalBytes <= MinOsReserveBytes + ChunkSizeBytes)
                {
                    onStatusChanged?.Invoke($"已達系統保留空間上限，停止配置（已配置 {chunks.Count * 64} MB）");
                    break;
                }

                try
                {
                    ulong[] chunk = new ulong[ChunkElementCount];
                    // Touch every page immediately so Windows commits physical RAM.
                    Array.Fill(chunk, PatternA);
                    chunks.Add(chunk);

                    double allocatedChunkGb = chunks.Count * 64.0 / 1024.0;
                    double allocPercent = targetChunks > 0 ? (chunks.Count * 100.0) / targetChunks : 0.0;
                    onProgress?.Invoke(new RamTestProgress(
                        IsActive: true,
                        PhaseText: $"配置記憶體 ({chunks.Count}/{targetChunks})",
                        ProgressPercent: allocPercent,
                        CompletedPasses: 0,
                        AllocatedGb: allocatedChunkGb,
                        StatusText: $"正在配置測試記憶體 ({chunks.Count}/{targetChunks}，{allocatedChunkGb:F2} GB)"));
                }
                catch (OutOfMemoryException)
                {
                    onStatusChanged?.Invoke($"記憶體配置達上限，改以已配置空間進行測試（{chunks.Count * 64} MB）");
                    break;
                }

                Thread.Yield();
            }

            if (cancellationToken.IsCancellationRequested || chunks.Count == 0)
            {
                return;
            }

            long allocatedMb = chunks.Count * 64L;
            double allocatedGb = chunks.Count * 64.0 / 1024.0;
            string testingStatus = $"正在進行記憶體壓力與位元驗證（已配置 {allocatedMb} MB）";
            onStatusChanged?.Invoke(testingStatus);

            long errorCount = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                ulong pattern = (passIndex & 1) == 0 ? PatternB : PatternA;
                string patternTag = pattern == PatternA ? "0x5555" : "0xAAAA";

                // Write pass
                for (int c = 0; c < chunks.Count; c++)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    Array.Fill(chunks[c], pattern);
                    onProgress?.Invoke(new RamTestProgress(
                        IsActive: true,
                        PhaseText: $"寫入 {patternTag}",
                        ProgressPercent: ((c + 1) * 100.0) / chunks.Count,
                        CompletedPasses: passIndex,
                        AllocatedGb: allocatedGb,
                        StatusText: testingStatus));
                    Thread.Yield();
                }

                // Verify pass
                for (int c = 0; c < chunks.Count; c++)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    ulong[] chunk = chunks[c];
                    long chunkErrors = 0;

                    for (int i = 0; i < chunk.Length; i++)
                    {
                        if ((i & CancelCheckMask) == 0 && cancellationToken.IsCancellationRequested)
                        {
                            return;
                        }

                        if (chunk[i] != pattern)
                        {
                            errorCount++;
                            chunkErrors++;

                            if (errorCount <= 10 || errorCount % 100 == 0)
                            {
                                onErrorDetected?.Invoke(errorCount);
                            }
                        }
                    }

                    if (chunkErrors > 0 && errorCount > 10 && errorCount % 100 != 0)
                    {
                        onErrorDetected?.Invoke(errorCount);
                    }

                    onProgress?.Invoke(new RamTestProgress(
                        IsActive: true,
                        PhaseText: $"校驗 {patternTag}",
                        ProgressPercent: ((c + 1) * 100.0) / chunks.Count,
                        CompletedPasses: passIndex,
                        AllocatedGb: allocatedGb,
                        StatusText: testingStatus));
                    Thread.Yield();
                }

                passIndex++;
            }
        }
        catch (Exception ex)
        {
            onStatusChanged?.Invoke($"記憶體壓力測試發生錯誤：{ex.Message}");
        }
        finally
        {
            if (chunks.Count > 0)
            {
                double releasingGb = chunks.Count * 64.0 / 1024.0;
                onProgress?.Invoke(new RamTestProgress(
                    IsActive: true,
                    PhaseText: "釋放記憶體中...",
                    ProgressPercent: 100.0,
                    CompletedPasses: passIndex,
                    AllocatedGb: releasingGb,
                    StatusText: "正在釋放測試記憶體..."));

                chunks.Clear();
                chunks.TrimExcess();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect();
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

            if (!insufficientMemory)
            {
                onStatusChanged?.Invoke("已釋放測試記憶體");
                onProgress?.Invoke(new RamTestProgress(
                    IsActive: false,
                    PhaseText: "待機",
                    ProgressPercent: 0.0,
                    CompletedPasses: passIndex,
                    AllocatedGb: 0.0,
                    StatusText: "已釋放測試記憶體"));
            }
        }
    }
}
