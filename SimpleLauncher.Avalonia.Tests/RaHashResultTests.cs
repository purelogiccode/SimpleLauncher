using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the immutable RetroAchievements hash result carrier defaults and constructor
///     semantics.
/// </summary>
public class RaHashResultTests
{
    [Fact]
    public void DefaultStruct_HasNoHashAndNoExtraction()
    {
        var result = default(RaHashResult);

        Assert.Null(result.Hash);
        Assert.Null(result.TempExtractionPath);
        Assert.False(result.IsExtractionSuccessful);
        Assert.Null(result.ExtractionErrorMessage);
    }

    [Fact]
    public void Constructor_DefaultsToSuccessfulExtraction()
    {
        var result = new RaHashResult("abc123", null);

        Assert.Equal("abc123", result.Hash);
        Assert.Null(result.TempExtractionPath);
        Assert.True(result.IsExtractionSuccessful);
        Assert.Null(result.ExtractionErrorMessage);
    }

    [Fact]
    public void Constructor_KeepsAFailedExtractionMessage()
    {
        var result = new RaHashResult(null, "/tmp/extracted", false, "archive was corrupt");

        Assert.Null(result.Hash);
        Assert.Equal("/tmp/extracted", result.TempExtractionPath);
        Assert.False(result.IsExtractionSuccessful);
        Assert.Equal("archive was corrupt", result.ExtractionErrorMessage);
    }

    [Fact]
    public void Constructor_KeepsTheTemporaryExtractionPath()
    {
        var result = new RaHashResult("deadbeef", "/tmp/sl-extract/42", true, null);

        Assert.Equal("deadbeef", result.Hash);
        Assert.Equal("/tmp/sl-extract/42", result.TempExtractionPath);
        Assert.True(result.IsExtractionSuccessful);
    }
}
