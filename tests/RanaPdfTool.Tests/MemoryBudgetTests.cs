using RanaPdfTool.Errors;
using RanaPdfTool.Services;

namespace RanaPdfTool.Tests;

public sealed class MemoryBudgetTests
{
    [Fact]
    public async Task ConcurrentLeases_NeverExceedCapacity()
    {
        var budget = new MemoryBudget(10);
        var active = 0;
        var peak = 0;
        var tasks = Enumerable.Range(0, 40).Select(async _ =>
        {
            using IDisposable lease = await budget.AcquireAsync(4, CancellationToken.None);
            int current = Interlocked.Increment(ref active);
            UpdateMax(ref peak, current);
            await Task.Delay(2);
            _ = Interlocked.Decrement(ref active);
        });

        await Task.WhenAll(tasks);

        Assert.True(peak <= 2);
        Assert.Equal(0, budget.ReservedBytes);
        Assert.True(budget.PeakReservedBytes <= 10);
    }

    [Fact]
    public async Task OversizedRequest_FailsBeforeWaiting()
    {
        var budget = new MemoryBudget(10);
        await Assert.ThrowsAsync<MemoryBudgetExceededException>(async () => await budget.AcquireAsync(11, CancellationToken.None));
        Assert.Equal(0, budget.ReservedBytes);
    }

    [Fact]
    public async Task CanceledWaiter_DoesNotConsumeBudget()
    {
        var budget = new MemoryBudget(10);
        using IDisposable first = await budget.AcquireAsync(10, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        Task waiting = Task.Run(async () => await budget.AcquireAsync(5, cts.Token));
        await Task.Delay(20);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        first.Dispose();
        Assert.Equal(0, budget.ReservedBytes);
        using IDisposable second = await budget.AcquireAsync(10, CancellationToken.None);
        Assert.Equal(10, budget.ReservedBytes);
    }

    private static void UpdateMax(ref int peak, int value)
    {
        int current;
        do
        {
            current = peak;
            if (current >= value)
                return;
        }
        while (Interlocked.CompareExchange(ref peak, value, current) != current);
    }
}
