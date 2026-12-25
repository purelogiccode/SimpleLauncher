using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Composition;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Lightweight architecture fitness tests that keep the main project boundaries explicit.
/// </summary>
public class ArchitectureGuardTests
{
    private static string GetRepositoryFilePath(string relativePath)
    {
        var assemblyLocation = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        if (assemblyLocation == null)
            throw new InvalidOperationException("Could not determine executing assembly location.");

        var path = Path.Combine(assemblyLocation, "..", "..", "..", "..", relativePath);
        return Path.GetFullPath(path);
    }

    private static XDocument LoadProject(string relativePath)
    {
        var path = GetRepositoryFilePath(relativePath);
        Assert.True(File.Exists(path), $"{relativePath} not found at {path}");
        return XDocument.Load(path);
    }

    [Fact]
    public void CoreDoesNotReferenceUiProjectsOrFrameworks()
    {
        var project = LoadProject(Path.Combine("SimpleLauncher.Core", "SimpleLauncher.Core.csproj"));

        var projectReferences = project.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .ToList();
        Assert.DoesNotContain(projectReferences,
            reference => reference.Contains("Avalonia", StringComparison.OrdinalIgnoreCase) ||
                         reference.Contains("SimpleLauncher\\SimpleLauncher", StringComparison.OrdinalIgnoreCase));

        var packageReferences = project.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .ToList();
        Assert.DoesNotContain(packageReferences,
            package => package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase) ||
                       package.StartsWith("MahApps", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CoreSourcesDoNotImportUiFrameworks()
    {
        var coreRoot = GetRepositoryFilePath("SimpleLauncher.Core");
        var uiUsing = new Regex(@"^\s*using\s+(?:Avalonia|System\.Windows)\b", RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(coreRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .Where(path => uiUsing.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(coreRoot, path))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void DiagnosticsHasNoProjectReferences()
    {
        var project = LoadProject(Path.Combine("SimpleLauncher.Diagnostics", "SimpleLauncher.Diagnostics.csproj"));
        Assert.Empty(project.Descendants("ProjectReference"));
    }

    [Fact]
    public void WindowsConditionalCompilationInCoreIsConfinedToPlatformAdapters()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Services/GamePad/GamePadController.cs",
            "Services/GamePad/SdlGamepadBackend.cs",
            "Services/PlatformServices/WindowsCredentialProtector.cs",
            "Services/PlaySound/PlaySoundEffects.cs",
            "Services/TakeScreenshot/WindowManager.cs"
        };

        var coreRoot = GetRepositoryFilePath("SimpleLauncher.Core");
        var windowsIf = new Regex(@"^\s*#if\b[^\r\n]*\bWINDOWS\b", RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(coreRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .Where(path => windowsIf.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(coreRoot, path).Replace('\\', '/'))
            .Where(relativePath => !allowed.Contains(relativePath))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void MountServicesUsePlatformCapabilitiesInsteadOfDirectOsProbes()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var mountRoot = Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "GameLauncher");
        var files = new[]
        {
            Path.Combine(mountRoot, "MountFiles", "MountChdFiles.cs"),
            Path.Combine(mountRoot, "MountFiles", "MountZipFiles.cs"),
            Path.Combine(mountRoot, "MountFiles", "MountXisoFiles.cs"),
            Path.Combine(mountRoot, "MountFiles", "MountXisoDrive.cs"),
            Path.Combine(mountRoot, "MountFiles", "ZipArchiveInspector.cs"),
            Path.Combine(mountRoot, "Strategies", "XemuMountStrategy.cs"),
            Path.Combine(mountRoot, "Strategies", "XisoMountStrategy.cs")
        };
        var directProbe = new Regex(
            @"\bOperatingSystem\.Is(?:Windows|Linux|MacOS)\s*\(|\bDokanValidation\.IsDokanInstalled\s*\(|\bFuseValidation\.IsFuseAvailable\s*\(",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directProbe.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void AvaloniaWindowsConditionalCompilationIsConfinedToPlatformAdaptersAndComposition()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Composition/AvaloniaServiceRegistration.cs",
            "Services/GamePad/GamepadNavigationService.cs",
            "Services/GameScan/IconExtractor.cs",
            "Services/GameScan/SteamArtworkConverter.cs",
            "Services/TakeScreenshot/AvaloniaActiveWindowScreenshotService.cs",
            "Services/TakeScreenshot/AvaloniaGlobalHotkeyService.cs",
            "Services/TakeScreenshot/AvaloniaSelectedWindowScreenshotService.cs",
            "Services/TakeScreenshot/AvaloniaWindowCapture.cs",
            "Services/TakeScreenshot/WindowScreenshot.cs"
        };

        var appRoot = GetRepositoryFilePath("SimpleLauncher.Avalonia");
        var windowsIf = new Regex(@"^\s*#if\b[^\r\n]*\bWINDOWS\b", RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .Where(path => windowsIf.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(appRoot, path).Replace('\\', '/'))
            .Where(relativePath => !allowed.Contains(relativePath))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void AvaloniaServiceRegistration_BuildsAValidDependencyGraph()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        AvaloniaServiceRegistration.ConfigureServices(services, configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        Assert.NotNull(provider);
        Assert.NotNull(provider.GetRequiredService<SimpleLauncher.Core.Services.IApiKeyProvider>());
    }

    [Fact]
    public void CoreSourcesDoNotUseStaticSerilogLogger()
    {
        var coreRoot = GetRepositoryFilePath("SimpleLauncher.Core");
        var staticLog = new Regex(@"\bLog\.(?:Logger|Debug|Information|Warning|Error|Fatal)\b",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(coreRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (Path: path, LineNumber: index + 1, Line: line)))
            .Where(entry => staticLog.IsMatch(entry.Line))
            .Select(entry =>
                $"{Path.GetRelativePath(coreRoot, entry.Path).Replace('\\', '/')}:{entry.LineNumber}")
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void AvaloniaSourcesDoNotUseStaticSerilogLoggerOutsideCompositionAndStaticUiHelpers()
    {
        // Composition/bootstrap code configures Log.Logger and flushes it at shutdown.
        // Bitmap/theme conversion helpers are static XAML-boundary services that are not
        // constructed through DI; all windows, view models, and regular services take an
        // injected ILogger instead.
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "App.axaml.cs",
            "Composition/AppLogging.cs",
            "Composition/AvaloniaServiceRegistration.cs",
            "Composition/ShutdownCoordinator.cs",
            "Composition/StartupArguments.cs",
            "Controls/CoverImage.cs",
            "Controls/RemoteImage.cs",
            "Converters/PathToImageConverter.cs",
            "Services/CoverImageLoader.cs",
            "Services/Theme/AvaloniaThemeService.cs"
        };
        var appRoot = GetRepositoryFilePath("SimpleLauncher.Avalonia");
        var staticLog = new Regex(@"\bLog\.(?:Logger|Debug|Information|Warning|Error|Fatal)\b",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (Path: path, LineNumber: index + 1, Line: line)))
            .Where(entry => staticLog.IsMatch(entry.Line))
            .Select(entry =>
                $"{Path.GetRelativePath(appRoot, entry.Path).Replace('\\', '/')}:{entry.LineNumber}")
            .Where(entry => !allowed.Contains(entry.Split(':')[0]))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void UnifiedSettingsDatabaseCallsStayBehindIAppDataStore()
    {
        // The SQLite store implementation and its interface/records are the only places
        // allowed to call UnifiedSettingsDatabase directly; all production services and the
        // legacy migrator must go through IAppDataStore.
        var allowedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SimpleLauncher.Core/Services/UnifiedSettings/UnifiedSettingsDatabase.cs",
            "SimpleLauncher.Core/Services/UnifiedSettings/UnifiedSettingsDatabaseStore.cs",
            "SimpleLauncher.Core/Services/UnifiedSettings/UnifiedSettingsRecords.cs",
            "SimpleLauncher.Core/Services/UnifiedSettings/IAppDataStore.cs"
        };
        var staticCall = new Regex(@"\bUnifiedSettingsDatabase\.", RegexOptions.Compiled,
            TimeSpan.FromSeconds(1));
        var repositoryRoot = GetRepositoryFilePath(".");
        var violations = new List<string>();

        foreach (var rootName in new[] { "SimpleLauncher.Core", "SimpleLauncher.Avalonia" })
        {
            var root = GetRepositoryFilePath(rootName);
            foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal) ||
                    path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/');
                if (allowedFiles.Contains(relativePath)) continue;

                var lines = File.ReadAllLines(path);
                for (var index = 0; index < lines.Length; index++)
                {
                    var line = lines[index];
                    if (line.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                    if (staticCall.IsMatch(line))
                        violations.Add($"{relativePath}:{index + 1}");
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void AppServiceProviderLookupsAreLimitedToXamlBoundaries()
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Converters/BooleanToFavoriteStatusConverter.cs",
            "Converters/ConsoleToCardHeightConverter.cs",
            "Extensions/TranslateExtension.cs"
        };
        var appRoot = GetRepositoryFilePath("SimpleLauncher.Avalonia");
        var lookup = new Regex(@"\bApp\.ServiceProvider\b", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                               StringComparison.Ordinal))
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && lookup.IsMatch(line)))
            .Select(path => Path.GetRelativePath(appRoot, path).Replace('\\', '/'))
            .Where(relativePath => !allowed.Contains(relativePath))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void CoreEmulatorConfigWritersUseAtomicFileWriter()
    {
        var coreRoot = GetRepositoryFilePath("SimpleLauncher.Core");
        var injectRoot = Path.Combine(coreRoot, "Services", "InjectEmulatorConfig");
        var files = Directory.EnumerateFiles(injectRoot, "*.cs", SearchOption.AllDirectories)
            .Append(Path.Combine(coreRoot, "Services", "RetroAchievements",
                "RetroAchievementsEmulatorConfiguratorService.cs"));
        var directWrite = new Regex(@"\bFile\.WriteAll(?:Text|Lines|Bytes)\s*\(",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directWrite.IsMatch(line)))
            .Select(path => Path.GetRelativePath(coreRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void LegacyPersistenceWritersUseAtomicFileWriter()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var files = new[]
        {
            Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "Favorites", "FavoritesManager.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "PlayHistory", "PlayHistoryManager.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "SettingsManager",
                "SettingsManagerService.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "SettingsManager",
                "SettingsManagerService.Persistence.cs")
        };
        var directWrite = new Regex(@"\bFile\.WriteAll(?:Text|Lines|Bytes)\s*\(|\bFile\.Move\s*\(",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directWrite.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void LauncherAndPlayHistoryUseInjectedClockInsteadOfDateTimeNow()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var launcherDirectory = Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services",
            "GameLauncher");
        var files = Directory.EnumerateFiles(launcherDirectory, "LauncherService*.cs", SearchOption.TopDirectoryOnly)
            .Append(Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "PlayHistory",
                "PlayHistoryManager.cs"));
        var directClock = new Regex(@"\bDateTime(?:Offset)?\.(?:Now|UtcNow)\b", RegexOptions.Compiled,
            TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directClock.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void GamepadAndImageResolverUseInjectedClockInsteadOfAmbientTime()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var files = new[]
        {
            Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "GamePad", "GamePadController.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "GamePad", "SdlGamepadBackend.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "GamePad",
                "GamepadNavigationService.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "SystemImageResolver",
                "SystemImageResolverService.cs")
        };
        var directClock = new Regex(
            @"\bDateTime(?:Offset)?\.(?:Now|UtcNow)\b|\bEnvironment\.TickCount(?:64)?\b",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directClock.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void ViewModelsAndUiServicesUseDispatcherServiceInsteadOfDirectDispatcher()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var viewModelsDirectory = Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "ViewModels");
        var files = Directory.EnumerateFiles(viewModelsDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .Append(Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "LoadingOverlay",
                "AvaloniaLoadingOverlayService.cs"))
            .Append(Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "UpdateStatusBar",
                "AvaloniaUpdateStatusBarService.cs"))
            .Append(Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "GamePad",
                "GamepadNavigationService.cs"));
        var directDispatcher = new Regex(@"\bDispatcher\.UIThread\b", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directDispatcher.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void StoreScanningUsesAsyncProcessHandling()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var scanDirectory = Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "GameScan");
        var blockingWait = new Regex(
            @"\.GetAwaiter\(\)\.GetResult\(\)|\.Wait\(\)|\.Result\b|\.WaitForExit\(",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = Directory.EnumerateFiles(scanDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && blockingWait.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void StartupOrchestratorKeepsUiAffineStartupTasksOnTheUiThread()
    {
        var orchestratorPath = GetRepositoryFilePath(
            Path.Combine("SimpleLauncher.Avalonia", "Composition", "StartupOrchestrator.cs"));
        var source = File.ReadAllText(orchestratorPath);

        // The startup sequence touches UI state and the silent update check creates
        // dialogs/windows, so it must not be wrapped in BackgroundTaskTracker.Run (which
        // executes on the thread pool and makes shutdown block the UI thread waiting on it).
        Assert.Contains("_ = RunStartupTasksAsync(lifecycle);", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Run(\"Startup tasks\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SystemSelectionOrchestratorUsesAsyncSelectionHandling()
    {
        var orchestratorPath = GetRepositoryFilePath(
            Path.Combine("SimpleLauncher.Avalonia", "Services", "SystemSelectionOrchestrator",
                "AvaloniaSystemSelectionOrchestratorService.cs"));
        var blockingWait = new Regex(@"\.GetAwaiter\(\)\.GetResult\(\)|\.Wait\(\)|\.Result\b",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = File.ReadLines(orchestratorPath)
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal) &&
                           blockingWait.IsMatch(line))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void SystemXmlWritersUseAtomicFileWriter()
    {
        var repositoryRoot = GetRepositoryFilePath(".");
        var files = new[]
        {
            Path.Combine(repositoryRoot, "SimpleLauncher.Core", "Services", "SystemConfiguration",
                "SystemConfigurationWriterService.cs"),
            Path.Combine(repositoryRoot, "SimpleLauncher.Avalonia", "Services", "SystemManager",
                "SystemManagerService.cs")
        };
        var directWrite = new Regex(@"\bFile\.WriteAll(?:Text|Lines|Bytes)\s*\(|\bFile\.Move\s*\(",
            RegexOptions.Compiled, TimeSpan.FromSeconds(1));

        var violations = files
            .Where(path => File.ReadLines(path).Any(line =>
                !line.TrimStart().StartsWith("//", StringComparison.Ordinal) && directWrite.IsMatch(line)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .ToList();

        Assert.Empty(violations);
    }
}
