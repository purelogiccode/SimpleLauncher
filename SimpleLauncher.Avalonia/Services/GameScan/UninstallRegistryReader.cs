using System.Runtime.Versioning;
using System.Security;
using Microsoft.Win32;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     A single entry from the Windows "Programs and Features" uninstall registry keys.
///     Mirrors Playnite's <c>UninstallProgram</c> model (Common/Programs.cs) so the
///     storefront scanners see the same entries as the reference implementation.
/// </summary>
internal sealed class UninstallProgram
{
    /// <summary>Gets the value of the <c>DisplayName</c> registry value.</summary>
    public string? DisplayName { get; init; }

    /// <summary>Gets the value of the <c>Publisher</c> registry value.</summary>
    public string? Publisher { get; init; }

    /// <summary>Gets the value of the <c>InstallLocation</c> registry value.</summary>
    public string? InstallLocation { get; init; }

    /// <summary>Gets the value of the <c>UninstallString</c> registry value.</summary>
    public string? UninstallString { get; init; }

    /// <summary>Gets the value of the <c>DisplayIcon</c> registry value.</summary>
    public string? DisplayIcon { get; init; }

    /// <summary>Gets the value of the <c>Path</c> registry value when present.</summary>
    public string? Path { get; init; }

    /// <summary>Gets the uninstall subkey name (for example <c>123456_is1</c>).</summary>
    public string RegistryKeyName { get; init; } = string.Empty;
}

/// <summary>
///     Enumerates installed programs from the Windows uninstall registry keys. Playnite's
///     <c>Programs.GetUnistallProgramsList</c> reads both the 64-bit and 32-bit registry views
///     and both the machine (HKLM) and per-user (HKCU) hives; reading only
///     <c>HKLM\SOFTWARE\WOW6432Node</c> misses per-user and 64-bit-only installs.
/// </summary>
internal static class UninstallRegistryReader
{
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <summary>
    ///     Returns every uninstall entry visible to the current user. Returns an empty list on
    ///     non-Windows platforms and never throws for inaccessible keys.
    /// </summary>
    /// <param name="logger">Logger used for expected registry-access failures.</param>
    [SupportedOSPlatform("windows")]
    public static List<UninstallProgram> GetUninstallPrograms(ILogger logger)
    {
        var programs = new List<UninstallProgram>();
        if (!OperatingSystem.IsWindows()) return programs;

        var views = Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
            : [RegistryView.Registry32];

        foreach (var view in views)
        {
            ReadHive(RegistryHive.LocalMachine, view, programs, logger);
            ReadHive(RegistryHive.CurrentUser, view, programs, logger);
        }

        return programs;
    }

    [SupportedOSPlatform("windows")]
    private static void ReadHive(RegistryHive hive, RegistryView view, List<UninstallProgram> programs, ILogger logger)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(UninstallKeyPath);
            if (uninstallKey == null) return;

            foreach (var subKeyName in uninstallKey.GetSubKeyNames())
            {
                try
                {
                    using var subKey = uninstallKey.OpenSubKey(subKeyName);
                    if (subKey == null) continue;

                    programs.Add(new UninstallProgram
                    {
                        DisplayName = subKey.GetValue("DisplayName") as string,
                        Publisher = subKey.GetValue("Publisher") as string,
                        InstallLocation = subKey.GetValue("InstallLocation") as string,
                        UninstallString = subKey.GetValue("UninstallString") as string,
                        DisplayIcon = subKey.GetValue("DisplayIcon") as string,
                        Path = subKey.GetValue("Path") as string,
                        RegistryKeyName = subKeyName
                    });
                }
                catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
                {
                    // Expected: some uninstall keys are ACL-protected. Playnite logs the same
                    // condition as a warning; keep it out of the bug-report sink.
                    logger.Debug($"Cannot read uninstall registry key {hive}\\{view}\\{subKeyName}: {ex.Message}");
                }
                catch (IOException ex)
                {
                    logger.Debug($"Cannot read uninstall registry key {hive}\\{view}\\{subKeyName}: {ex.Message}");
                }
            }
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            logger.Debug($"Cannot enumerate {hive} uninstall registry keys in {view}: {ex.Message}");
        }
    }
}
