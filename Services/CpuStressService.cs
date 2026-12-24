namespace WinBurnLab.Services;

public sealed class CpuStressService : ICpuStressService
{
    private const int FloatBatchIterations = 4096;
    private const int PrimeBatchCandidates = 200;
    private const int MaxPrimeCandidate = 10_000_000;

    // Written via Volatile.Write so the JIT cannot eliminate stress computations.
    private static double _sink;
    private static volatile int _primeSink;

    public Task RunAsync(int threadCount, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        int maxThreads = Math.Max(1, Environment.ProcessorCount);
        int effectiveThreads = Math.Clamp(threadCount, 1, maxThreads);

        Task[] tasks = new Task[effectiveThreads];
        for (int i = 0; i < effectiveThreads; i++)
        {
            int workerIndex = i;
            // Do not pass cancellationToken to StartNew so each dedicated thread exits cleanly via its loop and finally block.
            tasks[i] = Task.Factory.StartNew(
                () => RunWorker(workerIndex, cancellationToken),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        return Task.WhenAll(tasks);
    }

    private static void RunWorker(int workerIndex, CancellationToken cancellationToken)
    {
        ThreadPriority previousPriority = Thread.CurrentThread.Priority;
        bool priorityChanged = false;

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

            double x = 1.0001 + (workerIndex * 0.01731);
            double y = 0.5003 + (workerIndex * 0.02917);
            int candidate = 100_001 + (workerIndex * 1000) | 1;
            int primeCount = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                for (int i = 0; i < FloatBatchIterations; i++)
                {
                    double s = Math.Sin(x + (i * 0.0001));
                    double c = Math.Cos(y - (i * 0.0001));
                    double r = Math.Sqrt(Math.Abs((s * c) + (x * 0.1)) + 1.0);
                    x = (s * 0.9997) + (r * 0.5003);
                    y = (c * 0.9991) + (x * 0.4997);
                }

                for (int i = 0; i < PrimeBatchCandidates; i++)
                {
                    if (IsPrime(candidate))
                    {
                        primeCount++;
                    }

                    candidate += 2;
                    if (candidate >= MaxPrimeCandidate)
                    {
                        candidate = 100_001 + ((workerIndex * 1000) & 0x7FFF) | 1;
                    }
                }

                Volatile.Write(ref _sink, x + y);
                _primeSink = primeCount;
            }
        }
        finally
        {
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

    private static bool IsPrime(int number)
    {
        if (number < 2)
        {
            return false;
        }

        if ((number & 1) == 0)
        {
            return number == 2;
        }

        int limit = (int)Math.Sqrt(number);
        for (int divisor = 3; divisor <= limit; divisor += 2)
        {
            if (number % divisor == 0)
            {
                return false;
            }
        }

        return true;
    }
}
