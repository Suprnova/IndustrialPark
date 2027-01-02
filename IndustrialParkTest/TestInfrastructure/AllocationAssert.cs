using System;
using Xunit;

namespace IndustrialParkTest.TestInfrastructure;

/// <summary>
/// Helper for asserting strict zero managed heap allocations in steady-state hot-path tests.
/// </summary>
internal static class AllocationAssert
{
    /// <summary>
    /// Asserts that <paramref name="action"/> allocates 0 managed bytes on the current thread in steady state.
    /// </summary>
    /// <remarks>
    /// Runs <paramref name="warmupIterations"/> unmeasured calls first so TieredCompilation / JIT / caches
    /// settle, then measures up to <paramref name="measuredTrials"/> independent trials using
    /// <see cref="GC.GetAllocatedBytesForCurrentThread()"/>. A real allocation regression allocates on every
    /// trial (so the minimum across trials stays &gt; 0), while a one-time runtime/JIT/GC blip during a single
    /// trial cannot trigger a false failure.
    /// </remarks>
    public static void ZeroBytes(
        Action action,
        Action beforeEach = null,
        int warmupIterations = 32,
        int measuredTrials = 8)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfNegative(warmupIterations);
        ArgumentOutOfRangeException.ThrowIfLessThan(measuredTrials, 1);

        for (int i = 0; i < warmupIterations; i++)
        {
            beforeEach?.Invoke();
            action();
        }

        long minAllocated = long.MaxValue;
        for (int trial = 0; trial < measuredTrials; trial++)
        {
            beforeEach?.Invoke();
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            if (allocated == 0L)
                return;

            if (allocated < minAllocated)
                minAllocated = allocated;
        }

        Assert.Equal(0L, minAllocated);
    }
}
