using System.Diagnostics;
using NAudio.Wave;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager;
using NAudio.SoundFile;
using NLayer.NAudioSupport;
// ReSharper disable once RedundantUsingDirective
using NAudio.Wave.Alsa;

namespace SimpleLauncher.Core.Services.PlaySound;

/// <summary>
///     Plays UI sound effects such as click, shutter, and trash sounds using NAudio 3.
///     Decoding and output are platform-specific (Windows: Media Foundation + WaveOut;
///     Linux: managed WAV/MP3 decoders or libsndfile via NAudio.SoundFile, plus ALSA via
///     NAudio.Alsa; macOS: the system <c>afplay</c> command, which decodes through
///     CoreAudio). The Windows/Linux pipeline is built on <see cref="IWavePlayer" />;
///     macOS starts/kills an <c>afplay</c> process on the same audio thread.
///     Playback runs on a dedicated background thread: callers only validate and enqueue
///     the request. A wedged audio backend (e.g. the PipeWire ALSA plugin blocking inside
///     <c>snd_pcm_mmap_writei</c>) can therefore silence sound effects but can never freeze
///     the UI or block shutdown. The previous design called <c>Stop()</c>/<c>Dispose()</c>
///     (which join the playback thread) synchronously on the UI thread, so a single wedged
///     stop froze the whole application (rapid aspect-ratio clicks reproduced it).
/// </summary>
public class PlaySoundEffects : IPlaySoundEffects, IDisposable
{
    private const string ClickSoundFile = "click.mp3";
    private const string ShutterSoundFile = "shutter.mp3";
    private const string TrashSoundFile = "trash.mp3";

    // Repeated requests for the same sound within this window are coalesced: a rapid
    // click storm must not restart the ALSA stream dozens of times per second (that
    // churn is what wedges the PipeWire backend in the first place).
    private static readonly TimeSpan DuplicateSoundThrottle = TimeSpan.FromMilliseconds(250);

    private readonly ILogger _logger;
    private readonly SettingsManagerService _settingsManager;

    // Playback state is owned exclusively by the audio thread; the request handoff is
    // guarded by this lock. The newest pending request wins (bursts coalesce).
    private readonly Lock _stateLock = new();
    private readonly SemaphoreSlim _requestSignal = new(0, 1);
    private Thread? _audioThread;
    private string? _pendingSoundPath;
    private string? _lastStartedSoundPath;
    private DateTime _lastStartedUtc;
    private volatile bool _disposed;

    private IWavePlayer? _player;
    private WaveStream? _reader;

    // macOS has no NAudio output backend; the system afplay command (CoreAudio) plays the
    // file. The process is owned by the audio thread and killed when a newer sound arrives.
    private Process? _macPlaybackProcess;

    /// <summary>
    ///     Test seam: creates the output device. Production uses <see cref="CreatePlayer" />;
    ///     tests substitute a fake whose Stop() blocks to prove that the playback lifecycle
    ///     never runs on the caller's thread.
    /// </summary>
    internal Func<IWavePlayer> PlayerFactory { get; set; } = CreatePlayer;

    /// <summary>
    ///     Test seam: creates the sound decoder. Production uses <see cref="CreateReader" />;
    ///     tests substitute a reader whose Dispose() throws to prove that a failing NAudio
    ///     cleanup (e.g. acmStreamClose) is swallowed instead of escaping to the dispatcher.
    /// </summary>
    internal Func<string, WaveStream> ReaderFactory { get; set; }

    /// <summary>
    ///     Test seam: when false, the NAudio <see cref="PlayerFactory" />/<see cref="ReaderFactory" />
    ///     pipeline runs even on macOS. Production macOS uses the system <c>afplay</c> backend;
    ///     the NAudio fake-backend tests set this to false so they behave the same on every OS.
    /// </summary>
    internal bool UseMacSystemPlayer { get; set; } = OperatingSystem.IsMacOS();

    /// <summary>
    ///     Initializes a new instance of the <see cref="PlaySoundEffects" /> class.
    /// </summary>
    public PlaySoundEffects(SettingsManagerService settings, ILogger logger)
    {
        _settingsManager = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        ReaderFactory = soundPath => CreateReader(soundPath, _logger);
    }

    /// <summary>
    ///     Stops playback and releases audio resources. Never joins the audio thread:
    ///     a wedged audio backend must not block application shutdown (the thread is a
    ///     background thread, so it cannot keep the process alive either).
    /// </summary>
    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        // Wake the audio thread so it can stop playback and exit.
        try
        {
            _requestSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A request is already pending; the wake-up is already guaranteed.
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     Plays the configured notification sound if notifications are enabled.
    /// </summary>
    public void PlayNotificationSound()
    {
        if (!_settingsManager.EnableNotificationSound) return;

        PlaySound(_settingsManager.CustomNotificationSoundFile ?? ClickSoundFile);
    }

    /// <summary>
    ///     Plays the shutter sound effect.
    /// </summary>
    public void PlayShutterSound()
    {
        PlaySound(ShutterSoundFile);
    }

    /// <summary>
    ///     Plays the trash/delete sound effect.
    /// </summary>
    public void PlayTrashSound()
    {
        PlaySound(TrashSoundFile);
    }

    /// <summary>
    ///     Plays a sound file by name from the audio directory.
    /// </summary>
    public void PlayConfiguredSound(string soundFileName)
    {
        if (string.IsNullOrWhiteSpace(soundFileName))
        {
            lock (_stateLock)
            {
                // Empty/missing sound configuration is a user-configuration condition.
                _logger.Information(
                    new ArgumentNullException(nameof(soundFileName),
                        "PlayConfiguredSound called with null or empty soundFileName."),
                    "Attempted to play sound with an empty filename");
            }

            return;
        }

        PlaySound(soundFileName);
    }

    private void PlaySound(string soundFileName)
    {
        if (string.IsNullOrWhiteSpace(soundFileName))
        {
            // Empty sound configuration is a user-configuration condition, not a bug.
            _logger.Information(
                new ArgumentNullException(nameof(soundFileName), "Attempted to play sound with an empty filename."),
                "Attempted to play sound with an empty filename.");
            return;
        }

        var soundPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audio", soundFileName);
        if (!File.Exists(soundPath))
        {
            // A missing optional sound asset must not spam the bug-report API. The required-
            // files check already reports a genuinely incomplete release to the user.
            var contextMessageMissing = $"Sound file not found: {soundPath}";
            _logger.Information(
                new FileNotFoundException(contextMessageMissing, soundPath),
                contextMessageMissing);
            return;
        }

        lock (_stateLock)
        {
            if (_disposed) return;
            _pendingSoundPath = soundPath;
        }

        EnsureAudioThread();

        try
        {
            _requestSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // A request is already pending; the newest path wins.
        }
    }

    private void EnsureAudioThread()
    {
        if (_audioThread is not null) return;

        lock (_stateLock)
        {
            if (_audioThread is not null) return;

            var thread = new Thread(AudioLoop)
            {
                IsBackground = true,
                Name = "SimpleLauncher Audio"
            };
            _audioThread = thread;
            thread.Start();
        }
    }

    /// <summary>
    ///     Audio worker: consumes the latest pending request, stops the previous playback
    ///     and starts the new one. Every NAudio/ALSA call happens here — including the
    ///     stop/dispose that joins the playback thread — so a wedged backend only stalls
    ///     this background thread.
    /// </summary>
    private void AudioLoop()
    {
        while (true)
        {
            try
            {
                _requestSignal.Wait();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            bool disposed;
            string? soundPath;
            lock (_stateLock)
            {
                disposed = _disposed;
                soundPath = _pendingSoundPath;
                _pendingSoundPath = null;
            }

            if (disposed)
            {
                // Best effort: stop the current sound before the thread exits. If the
                // backend is wedged this hangs only this background thread.
                StopCurrentPlayback();
                return;
            }

            if (soundPath is null) continue;

            try
            {
                if (IsDuplicateWithinThrottle(soundPath)) continue;

                StopCurrentPlayback();

                if (UseMacSystemPlayer)
                {
                    StartMacPlayback(soundPath);
                }
                else
                {
                    _reader = ReaderFactory(soundPath);
                    _player = PlayerFactory();
                    _player.Init(_reader);
                    _player.Play();
                }

                lock (_stateLock)
                {
                    _lastStartedSoundPath = soundPath;
                    _lastStartedUtc = DateTime.UtcNow;
                }
            }
            catch (Exception ex)
            {
                // Missing native dependency (libsndfile/libasound), no audio device (WSL2, CI,
                // containers, headless) or an unsupported/corrupt sound file — expected
                // environment/user conditions, not bugs, so they are logged at Information
                // level to avoid being reported to the bug-report API. Anything else is a
                // real defect and stays at Error.
                if (IsExpectedPlaybackFailure(ex))
                {
                    _logger.Information(ex, $"Failed to play sound: {soundPath}");
                }
                else
                {
                    _logger.Error(ex, $"Failed to play sound: {soundPath}");
                }

                StopCurrentPlayback();
            }
        }
    }

    private bool IsDuplicateWithinThrottle(string soundPath)
    {
        lock (_stateLock)
        {
            return string.Equals(_lastStartedSoundPath, soundPath, StringComparison.Ordinal) &&
                   DateTime.UtcNow - _lastStartedUtc < DuplicateSoundThrottle;
        }
    }

    /// <summary>
    ///     Whether a sound playback failure is an expected environment/user condition rather
    ///     than a defect: a missing native decoder/output library, no usable audio device, or an
    ///     unsupported/corrupt sound file. Inner exceptions are inspected too, because
    ///     P/Invoke failures are often wrapped (e.g. <see cref="TypeInitializationException" />):
    ///     such a wrapper only counts when one of its inner exceptions does, so a genuine
    ///     static-initializer defect is still reported as a bug.
    /// </summary>
    internal static bool IsExpectedPlaybackFailure(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (IsExpectedPlaybackFailureType(current)) return true;
        }

        return false;
    }

    private static bool IsExpectedPlaybackFailureType(Exception exception)
    {
#if WINDOWS
        if (exception is NAudio.MmException) return true; // BadDeviceId — no wave device
#else
        if (exception is AlsaException) return true; // no ALSA device, or the device is busy
#endif
        return exception
            is DllNotFoundException // native libsndfile/libasound is not installed
            or FileNotFoundException // a native library file could not be resolved
            or PlatformNotSupportedException // no usable audio output backend
            or SoundFileException // libsndfile rejected the file (unsupported/truncated)
            or InvalidDataException // a managed decoder rejected the file
            or EndOfStreamException // the file ends mid-frame
            or FormatException; // malformed audio data
    }

    /// <summary>
    ///     Creates the sound decoder. Windows uses Media Foundation (built into most Windows
    ///     installs) and falls back to the fully managed MP3/WAV decoders when Media
    ///     Foundation is unavailable (Windows N/KN editions without the Media Feature Pack,
    ///     stripped images: bugs 67862-67879), so the built-in UI sounds still play. On
    ///     Linux/macOS, WAV and MP3 use the managed decoders directly, so the built-in UI
    ///     sounds play without any system packages; other formats use the system libsndfile
    ///     through <see cref="SoundFileReader" />.
    /// </summary>
    internal static WaveStream CreateReader(string soundPath, ILogger? logger = null)
    {
#if WINDOWS
        try
        {
            return new MediaFoundationReader(soundPath);
        }
        catch (Exception ex) when (IsMediaFoundationUnavailable(ex))
        {
            var extension = Path.GetExtension(soundPath);
            if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                logger?.Debug(
                    $"[PlaySoundEffects] Media Foundation is unavailable ({ex.Message}); falling back to the managed '{extension}' decoder.");
                return CreateManagedReader(soundPath);
            }

            // No managed decoder exists for this format on Windows: rethrow the Media
            // Foundation failure so the playback loop reports an expected environment
            // condition instead of a decoder error.
            throw;
        }
#else
        return CreateManagedReader(soundPath);
#endif
    }

    /// <summary>
    ///     Creates a decoder that needs no OS codec: MP3 through NLayer and WAV through
    ///     <see cref="WaveFileReader" />. Used directly on Linux/macOS and as the Windows
    ///     Media Foundation fallback; on Linux/macOS, other formats use the system
    ///     libsndfile through <see cref="SoundFileReader" />.
    /// </summary>
    internal static WaveStream CreateManagedReader(string soundPath)
    {
        var extension = Path.GetExtension(soundPath);

        if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            return new Mp3FileReaderBase(soundPath, waveFormat => new Mp3FrameDecompressor(waveFormat));

        if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
            return new WaveFileReader(soundPath);

        return new SoundFileReader(soundPath);
    }

    /// <summary>
    ///     Whether the exception (or one of its inner exceptions) reports that the native
    ///     Media Foundation runtime could not be loaded — e.g. <c>DllNotFoundException:
    ///     Unable to load DLL 'mfplat.dll' or one of its dependencies</c>. This is an
    ///     environment condition on Windows images without the media feature set (N/KN
    ///     editions, bugs 67862-67879). Only consulted around Media Foundation
    ///     construction, where a missing native module can only be a Media Foundation
    ///     component.
    /// </summary>
    internal static bool IsMediaFoundationUnavailable(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is DllNotFoundException or FileNotFoundException) return true;
        }

        return false;
    }

    /// <summary>
    ///     Creates the output device: WaveOut (winmm) on Windows, ALSA on Linux. macOS does
    ///     not use an <see cref="IWavePlayer" /> at all; <see cref="StartMacPlayback" /> runs
    ///     the system <c>afplay</c> command instead.
    /// </summary>
    private static IWavePlayer CreatePlayer()
    {
#if WINDOWS
        return new WaveOut();
#else
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("Audio playback is only supported on Windows and Linux.");

        return new AlsaOut();
#endif
    }

    /// <summary>
    ///     Starts a sound on macOS through the system <c>afplay</c> command, which decodes
    ///     the file with CoreAudio and plays it without an NAudio output device. The process
    ///     is reaped in the background so it cannot leave a zombie; <see cref="StopCurrentPlayback" />
    ///     kills it when a newer sound arrives.
    /// </summary>
    private void StartMacPlayback(string soundPath)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "/usr/bin/afplay",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(soundPath);

            var process = Process.Start(startInfo);
            if (process == null) return;

            _macPlaybackProcess = process;

            // Reap the short-lived child on a worker thread; Dispose never joins it.
            _ = Task.Run(async () =>
            {
                try
                {
                    await process.WaitForExitAsync();
                }
                catch (Exception ex)
                {
                    _logger.Debug($"[PlaySoundEffects] afplay wait failed: {ex.Message}");
                }
                finally
                {
                    process.Dispose();
                }
            });
        }
        catch (Exception ex)
        {
            // afplay missing or unusable is an environment condition, not a bug.
            _logger.Information(ex, $"[PlaySoundEffects] Could not start afplay for {soundPath}");
        }
    }

    private void StopCurrentPlayback()
    {
        var macProcess = _macPlaybackProcess;
        _macPlaybackProcess = null;
        if (macProcess != null)
        {
            try
            {
                if (!macProcess.HasExited) macProcess.Kill();
            }
            catch (Exception ex)
            {
                _logger.Debug($"[PlaySoundEffects] Error stopping afplay: {ex.Message}");
            }
        }

        var player = _player;
        if (player != null)
        {
            _player = null;
            try
            {
                player.Stop();
            }
            catch (Exception ex)
            {
                _logger.Debug($"[PlaySoundEffects] Error stopping player: {ex.Message}");
            }
        }

        var reader = _reader;
        if (reader != null)
        {
            _reader = null;
            try
            {
                reader.Dispose();
            }
            catch (Exception ex)
            {
                _logger.Debug($"[PlaySoundEffects] Error disposing reader: {ex.Message}");
            }
        }

        if (player != null)
        {
            try
            {
                player.Dispose();
            }
            catch (Exception ex)
            {
                _logger.Debug($"[PlaySoundEffects] Error disposing player: {ex.Message}");
            }
        }
    }
}