using Xunit;
using Xunit.Sdk;

namespace IndustrialParkTest.TestInfrastructure;

public class AllocationAssertTests
{
    private static volatile object _sink;

    [Fact]
    public void ZeroBytes_PassesForZeroAllocationAction()
    {
        int total = 0;
        AllocationAssert.ZeroBytes(() =>
        {
            for (int i = 0; i < 64; i++)
                total += i;
        });

        Assert.True(total > 0);
    }

    [Fact]
    public void ZeroBytes_FailsWhenActionAllocatesEveryTrial()
    {
        Assert.Throws<EqualException>(() =>
            AllocationAssert.ZeroBytes(
                () => _sink = new object(),
                warmupIterations: 2,
                measuredTrials: 4));
    }

    [Fact]
    public void ZeroBytes_ToleratesOneTimeTransientSpikeOnFirstMeasuredTrial()
    {
        int calls = 0;
        AllocationAssert.ZeroBytes(
            () =>
            {
                calls++;
                if (calls == 3) // First measured trial after 2 warmup iterations
                    _sink = new byte[1024];
            },
            warmupIterations: 2,
            measuredTrials: 4);

        Assert.Equal(4, calls);
    }
}
