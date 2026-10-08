using GameCartridge.Core.Audio;
using GameCartridge.Core.Config;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class AudioControllerTests
{
    private sealed class RecordingPlayer : ISoundPlayer
    {
        public List<string> Calls { get; } = [];

        public void Play(string path, bool loop, double volume) =>
            Calls.Add(FormattableString.Invariant($"play {Path.GetFileName(path)} loop={loop} vol={volume:0.00}"));

        public void Stop() => Calls.Add("stop");

        public void Dispose() { }
    }

    private static CachedCartridge Cartridge(string id, AudioMode? mode)
    {
        var audio = mode is null ? null : new AudioInfo("sound.wav", mode.Value, 0.5);
        var cartridge = new Cartridge(1, id, new GameInfo("Game", null, null, null, null, null),
            [new GameOrigin("steam", "10")], new ArtworkInfo("b.jpg", "l.jpg", "o.png", null), audio, null);
        return new CachedCartridge(cartridge, "c", "b", "l", "o", null, mode is null ? null : @"C:\cache\sound.wav",
            DateTime.UtcNow, DateTime.UtcNow, 0);
    }

    private static (CartridgeAudioController Controller, RecordingPlayer Player, AudioConfig Config) Create()
    {
        var player = new RecordingPlayer();
        var config = new AudioConfig { Volume = 0.8 };
        return (new CartridgeAudioController(player, () => config, NullLog.Instance), player, config);
    }

    [TestMethod]
    public void Sfx_PlaysOnce_OnNewInsertion()
    {
        var (controller, player, _) = Create();
        var cartridge = Cartridge("A-1", AudioMode.Sfx);

        controller.Present(cartridge, inserted: true, newInsertion: true);
        controller.Present(cartridge, inserted: true, newInsertion: false);

        Assert.AreEqual("play sound.wav loop=False vol=0.40", player.Calls[0]);
        Assert.AreEqual(1, player.Calls.Count(c => c.StartsWith("play")));
    }

    [TestMethod]
    public void Bgm_Loops_AndIsNotRestartedWhenPresentedAgain()
    {
        var (controller, player, _) = Create();
        var cartridge = Cartridge("A-1", AudioMode.Bgm);

        controller.Present(cartridge, true, true);
        controller.Present(cartridge, true, false);

        CollectionAssert.AreEqual(new[] { "play sound.wav loop=True vol=0.40" }, player.Calls);
    }

    [TestMethod]
    public void CachedCartridgeWithoutDisk_IsSilent()
    {
        var (controller, player, _) = Create();

        controller.Present(Cartridge("A-1", AudioMode.Bgm), inserted: false, newInsertion: false);

        Assert.IsFalse(player.Calls.Any(c => c.StartsWith("play")));
    }

    [TestMethod]
    public void Launch_SuspendsAudio_AndBgmResumesAfterExit()
    {
        var (controller, player, _) = Create();
        var cartridge = Cartridge("A-1", AudioMode.Bgm);
        controller.Present(cartridge, true, true);

        controller.Suspend();
        controller.Present(cartridge, true, false);
        controller.Resume(cartridge, inserted: true);

        CollectionAssert.AreEqual(new[] { "play sound.wav loop=True vol=0.40", "stop", "play sound.wav loop=True vol=0.40" }, player.Calls);
    }

    [TestMethod]
    public void Removal_StopsOnlyThatCartridge()
    {
        var (controller, player, _) = Create();
        controller.Present(Cartridge("A-1", AudioMode.Bgm), true, true);

        controller.StopFor("OTHER-1");
        controller.StopFor("A-1");

        Assert.AreEqual("stop", player.Calls.Last());
        Assert.HasCount(2, player.Calls);
    }

    [TestMethod]
    public void DisabledAudio_IsSilent()
    {
        var (controller, player, config) = Create();
        config.Enabled = false;

        controller.Present(Cartridge("A-1", AudioMode.Sfx), true, true);

        Assert.IsEmpty(player.Calls);
    }
}
