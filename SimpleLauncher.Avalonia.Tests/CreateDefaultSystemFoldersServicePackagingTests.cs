using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Diagnostics;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Serializes the tests that temporarily set the <c>APPIMAGE</c> environment variable.
/// </summary>
[CollectionDefinition("AppImageEnvironment", DisableParallelization = true)]
public sealed class AppImageEnvironmentCollection;

/// <summary>
///     Regression tests for bugs #70629-70637, #70681-70701 and #70708-70711: creating the
///     default system folders used the application directory as their base, which is a
///     read-only squashfs mount inside an AppImage. Every folder creation then failed with
///     "Read-only file system" and filed an Error bug report.
/// </summary>
[Collection("AppImageEnvironment")]
public class CreateDefaultSystemFoldersServicePackagingTests : IDisposable
{
    private readonly Mock<IMessageBoxLibraryService> _messageBoxMock = new();
    private readonly string _testRoot;

    public CreateDefaultSystemFoldersServicePackagingTests()
    {
        _testRoot = Path.Combine(Path.GetTempPath(), $"SL_AppImageFolders_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot)) Directory.Delete(_testRoot, true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private static IConfiguration ConfigWithAdditionalFolders(params string[] folders)
    {
        var dictionary = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < folders.Length; i++) dictionary[$"AdditionalFolders:{i}"] = folders[i];

        return new ConfigurationBuilder().AddInMemoryCollection(dictionary).Build();
    }

    /// <summary>
    ///     Inside an AppImage the additional folders must be created in the per-user data
    ///     folder, never next to the read-only executable.
    /// </summary>
    [Fact]
    public async Task AppImage_CreatesAdditionalFoldersInTheWritableUserDataFolder()
    {
        if (!OperatingSystem.IsLinux()) return;

        var previousAppImage = Environment.GetEnvironmentVariable("APPIMAGE");
        var systemName = $"SL_AppImage_{Guid.NewGuid():N}";
        var expectedFolder = Path.Combine(AppDataPaths.SimpleLauncherDataFolder, "roms", systemName);
        var readOnlyFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "roms", systemName);
        try
        {
            Environment.SetEnvironmentVariable("APPIMAGE", "/tmp/SimpleLauncher.AppImage");
            Assert.True(PackagingEnvironment.HasReadOnlyInstall);

            await CreateDefaultSystemFoldersService.CreateFoldersAsync(
                systemName,
                Path.Combine(_testRoot, "system"),
                Path.Combine(_testRoot, "images"),
                ConfigWithAdditionalFolders("roms"),
                new LoggerConfiguration().CreateLogger(),
                _messageBoxMock.Object);

            Assert.True(Directory.Exists(expectedFolder));
            Assert.False(Directory.Exists(readOnlyFolder));
            _messageBoxMock.Verify(x => x.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Never);
        }
        finally
        {
            Environment.SetEnvironmentVariable("APPIMAGE", previousAppImage);
            try
            {
                if (Directory.Exists(expectedFolder)) Directory.Delete(expectedFolder, true);
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }
}
