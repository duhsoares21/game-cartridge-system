using GameCartridge.Core.Config;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Audio;

/// <summary>Plays one audio file at a time. Implementations must be callable from any thread.</summary>
public interface ISoundPlayer : IDisposable
{
    void Play(string path, bool loop, double volume);

    void Stop();
}

public sealed class NullSoundPlayer : ISoundPlayer
{
    public void Play(string path, bool loop, double volume) { }

    public void Stop() { }

    public void Dispose() { }
}

/// <summary>
/// Cartridge audio rules:
/// <list type="bullet">
/// <item><c>sfx</c> plays once when a newly inserted cartridge is presented.</item>
/// <item><c>bgm</c> loops while the presented cartridge stays inserted.</item>
/// <item>Silence while a game is launching or running; <c>bgm</c> resumes after the game exits.</item>
/// </list>
/// Audio is always played from the local cache, never from the floppy.
/// </summary>
public sealed class CartridgeAudioController(ISoundPlayer player, Func<AudioConfig> config, ILog log)
{
    private const string Category = "Audio";

    private string? _playingCartridgeId;
    private AudioMode? _playingMode;
    private bool _suspended;

    /// <param name="cartridge">The cartridge on screen, or null.</param>
    /// <param name="inserted">Whether that cartridge is physically in a drive.</param>
    /// <param name="newInsertion">True right after the cartridge was inserted (plays <c>sfx</c>).</param>
    public void Present(CachedCartridge? cartridge, bool inserted, bool newInsertion)
    {
        if (cartridge is null || !inserted || cartridge.AudioPath is null || cartridge.Cartridge.Audio is null || !config().Enabled)
        {
            Stop();
            return;
        }

        if (_suspended)
            return;

        var audio = cartridge.Cartridge.Audio;
        if (_playingCartridgeId == cartridge.CartridgeId && _playingMode == audio.Mode && (audio.Mode == AudioMode.Bgm || !newInsertion))
            return; // Already looping this cartridge's music, or its insertion sound is still playing out.

        if (audio.Mode == AudioMode.Sfx && !newInsertion)
        {
            Stop();
            return;
        }

        var volume = Math.Clamp(config().Volume * audio.Volume, 0, 1);
        log.Debug(Category, "Playing cartridge audio", ("cartridgeId", cartridge.CartridgeId), ("mode", audio.Mode), ("volume", volume));
        player.Play(cartridge.AudioPath, loop: audio.Mode == AudioMode.Bgm, volume);
        _playingCartridgeId = cartridge.CartridgeId;
        _playingMode = audio.Mode;
    }

    /// <summary>A game is launching: no cartridge sound until <see cref="Resume"/>.</summary>
    public void Suspend()
    {
        _suspended = true;
        Stop();
    }

    /// <summary>The game exited: background music comes back if its cartridge is still inserted.</summary>
    public void Resume(CachedCartridge? cartridge, bool inserted)
    {
        _suspended = false;
        if (cartridge?.Cartridge.Audio?.Mode == AudioMode.Bgm)
            Present(cartridge, inserted, newInsertion: false);
    }

    /// <summary>Stops the sound if it belongs to <paramref name="cartridgeId"/> (e.g. on removal).</summary>
    public void StopFor(string cartridgeId)
    {
        if (string.Equals(_playingCartridgeId, cartridgeId, StringComparison.OrdinalIgnoreCase))
            Stop();
    }

    public void Stop()
    {
        if (_playingCartridgeId is null)
            return;

        player.Stop();
        _playingCartridgeId = null;
        _playingMode = null;
    }
}
