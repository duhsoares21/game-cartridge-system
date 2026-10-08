using GameCartridge.Core.Audio;
using GameCartridge.Core.Logging;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace GameCartridge.Windows.Audio;

/// <summary>
/// Plays WAV, MP3, AAC/M4A and WMA through the Windows media stack (Media Foundation);
/// no third-party audio library is needed.
/// </summary>
public sealed class WindowsSoundPlayer(ILog log) : ISoundPlayer
{
    private const string Category = "Sound";
    private readonly object _gate = new();
    private MediaPlayer? _player;

    public void Play(string path, bool loop, double volume)
    {
        lock (_gate)
        {
            StopCore();

            try
            {
                var player = new MediaPlayer
                {
                    AutoPlay = false,
                    IsLoopingEnabled = loop,
                    Volume = Math.Clamp(volume, 0, 1),
                    AudioCategory = MediaPlayerAudioCategory.GameEffects
                };

                // Keep the cartridge sound out of the Windows media overlay / media keys.
                player.CommandManager.IsEnabled = false;
                player.MediaFailed += (_, e) =>
                    log.Warn(Category, "Audio playback failed", ("path", path), ("error", e.Error), ("message", e.ErrorMessage));

                player.Source = MediaSource.CreateFromUri(new Uri(path));
                player.Play();
                _player = player;
            }
            catch (Exception ex)
            {
                log.Warn(Category, "Audio could not be started", ("path", path), ("error", ex.Message));
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
            StopCore();
    }

    public void Dispose() => Stop();

    private void StopCore()
    {
        if (_player is null)
            return;

        try
        {
            _player.Pause();
            _player.Source = null;
            _player.Dispose();
        }
        catch (Exception ex)
        {
            log.Debug(Category, "Error while stopping audio", ("error", ex.Message));
        }

        _player = null;
    }
}
