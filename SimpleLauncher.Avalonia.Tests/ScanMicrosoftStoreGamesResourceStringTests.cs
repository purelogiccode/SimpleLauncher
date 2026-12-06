using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the Microsoft Store <c>ms-resource:</c> indirect-string builder used to
///     resolve package display names without a Start Menu entry.
/// </summary>
public class ScanMicrosoftStoreGamesResourceStringTests
{
    private const string FullName = "Microsoft.Game_1.0.0.0_x64__8wekyb3d8bbwe";
    private const string PackageName = "Microsoft.Game";

    /// <summary>
    ///     A full <c>ms-resource://</c> URI is passed through unchanged inside the package scope.
    /// </summary>
    [Fact]
    public void BuildIndirectResourceStringKeepsFullResourceUri()
    {
        var result = ScanMicrosoftStoreGames.BuildIndirectResourceString(FullName, PackageName,
            "ms-resource://Microsoft.Game/Resources/AppDisplayName");

        Assert.Equal($"@{{{FullName}? ms-resource://Microsoft.Game/Resources/AppDisplayName}}", result);
    }

    /// <summary>
    ///     A bare <c>ms-resource:AppName</c> must lose the scheme prefix before it is placed
    ///     in the resource path (otherwise SHLoadIndirectString cannot resolve it and the
    ///     scanner falls back to the internal package name).
    /// </summary>
    [Fact]
    public void BuildIndirectResourceStringStripsPrefixFromSimpleName()
    {
        var result = ScanMicrosoftStoreGames.BuildIndirectResourceString(FullName, PackageName,
            "ms-resource:AppName");

        Assert.Equal($"@{{{FullName}? ms-resource://{PackageName}/resources/AppName}}", result);
        Assert.DoesNotContain("resources/ms-resource", result, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     A relative resource path keeps its folder and loses only the scheme prefix.
    /// </summary>
    [Fact]
    public void BuildIndirectResourceStringKeepsRelativeFolder()
    {
        var result = ScanMicrosoftStoreGames.BuildIndirectResourceString(FullName, PackageName,
            "ms-resource:Resources/AppDisplayName");

        Assert.Equal($"@{{{FullName}? ms-resource://{PackageName}/Resources/AppDisplayName}}", result);
    }
}
