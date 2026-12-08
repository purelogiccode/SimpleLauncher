namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     BUG-70967 regression tests: an unobserved task exception thrown inside Avalonia's
///     compositor (a NullReferenceException from <c>Compositor.RequestCommitAsync</c> while a
///     popup was being created) was reported as an application bug even though the application
///     cannot observe or recover the framework-internal task.
/// </summary>
public class UnobservedFrameworkExceptionTests
{
    /// <summary>
    ///     Verifies that an Avalonia-sourced exception wrapped in an AggregateException is
    ///     classified as framework-internal.
    /// </summary>
    [Fact]
    public void IsFrameworkInternalException_DetectsAvaloniaSourceWrappedInAggregate()
    {
        var inner = new NullReferenceException("compositor") { Source = "Avalonia.Base" };

        Assert.True(App.IsFrameworkInternalException(new AggregateException(inner)));
    }

    /// <summary>
    ///     Verifies that an exception sourced in application code is not classified as framework-internal.
    /// </summary>
    [Fact]
    public void IsFrameworkInternalException_ReturnsFalseForApplicationExceptions()
    {
        var exception = new InvalidOperationException("application failure") { Source = "SimpleLauncher.Core" };

        Assert.False(App.IsFrameworkInternalException(exception));
    }

    /// <summary>
    ///     Verifies that an Avalonia-sourced exception whose stack crosses application code is
    ///     still treated as an application problem.
    /// </summary>
    [Fact]
    public void IsFrameworkInternalException_ReturnsFalseWhenStackCrossesApplicationCode()
    {
        Exception caught;
        try
        {
            ThrowFromApplicationCode();
            throw new InvalidOperationException("unreachable");
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        // Simulate the framework source the runtime would have assigned.
        caught.Source = "Avalonia.Base";

        Assert.False(App.IsFrameworkInternalException(caught));
    }

    private static void ThrowFromApplicationCode()
    {
        throw new InvalidOperationException("thrown from SimpleLauncher test code");
    }
}
