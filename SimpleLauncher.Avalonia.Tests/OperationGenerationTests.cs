using SimpleLauncher.Core.Services.Lifecycle;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Contract tests for the shared stale-async-work generation token.
/// </summary>
public class OperationGenerationTests
{
    [Fact]
    public void FirstGeneration_IsCurrent_AndInitialValueIsNot()
    {
        var generation = new OperationGeneration();

        Assert.Equal(0, generation.Current);
        var first = generation.Next();

        Assert.Equal(1, first);
        Assert.Equal(1, generation.Current);
        Assert.True(generation.IsCurrent(first));
        Assert.False(generation.IsCurrent(0));
    }

    [Fact]
    public void Next_InvalidatesPreviousGenerations()
    {
        var generation = new OperationGeneration();
        var first = generation.Next();
        var second = generation.Next();

        Assert.True(second > first);
        Assert.False(generation.IsCurrent(first));
        Assert.True(generation.IsCurrent(second));
    }

    [Fact]
    public void Invalidate_MakesCurrentGenerationStale()
    {
        var generation = new OperationGeneration();
        var current = generation.Next();

        generation.Invalidate();

        Assert.False(generation.IsCurrent(current));
        Assert.Equal(current + 1, generation.Current);
    }

    [Fact]
    public void ConcurrentNext_CreatesUniqueTokens_AndOnlyLatestIsCurrent()
    {
        var generation = new OperationGeneration();
        const int count = 1000;
        var tokens = new long[count];

        Parallel.For(0, count, index => tokens[index] = generation.Next());

        Assert.Equal(count, tokens.Distinct().Count());
        Assert.Equal(count, tokens.Max());
        Assert.Equal(count, generation.Current);
        Assert.True(generation.IsCurrent(count));
        Assert.False(generation.IsCurrent(count - 1));
    }
}
