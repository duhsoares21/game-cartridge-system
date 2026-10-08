using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Session;
using GameCartridge.Core.Tests.Support;
using GameCartridge.Core.Theming;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class LaunchSessionTests
{
    private sealed class TrackingLauncher : IGameLauncher, IGameRunTracker
    {
        public readonly TaskCompletionSource<bool> Started = new();
        public readonly TaskCompletionSource Exited = new();
        public int Launches;
        public LaunchResult Result { get; set; } = LaunchResult.Ok();

        public string OriginType => "steam";

        public GameAvailability CheckAvailability(GameOrigin origin) => GameAvailability.Installed;

        public Task<LaunchResult> LaunchAsync(GameOrigin origin, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Launches);
            return Task.FromResult(Result);
        }

        public Task<bool> WaitForStartAsync(GameOrigin origin, TimeSpan timeout, CancellationToken cancellationToken) => Started.Task;

        public Task WaitForExitAsync(GameOrigin origin, CancellationToken cancellationToken) => Exited.Task;
    }

    private static readonly GameOrigin Steam = new("steam", "1091500");

    private static async Task<(LaunchSession Session, TrackingLauncher Launcher, CachedCartridge Cartridge, CartridgeLibrary Library, List<LaunchState> States)> CreateAsync(
        TimeSpan countdown, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var paths = new AppPaths(TestPaths.NewTempFolder());
        var library = new CartridgeLibrary(paths, IO.PhysicalFileSystem.Instance, NullLog.Instance);
        using var virtualCartridge = VirtualCartridge.CreateValid();
        var read = await new Reading.CartridgeReader(IO.PhysicalFileSystem.Instance, NullLog.Instance).ReadAsync(virtualCartridge.RootPath, CancellationToken.None);
        var cached = await library.ImportAsync(read, null, CancellationToken.None);

        var launcher = new TrackingLauncher();
        var session = new LaunchSession(new GameLauncherRegistry([launcher]), library, InlineDispatcher.Instance, NullLog.Instance,
            () => countdown, () => TimeSpan.FromSeconds(30), delay);
        var states = new List<LaunchState>();
        session.StateChanged += (_, s) => { lock (states) states.Add(s.State); };
        return (session, launcher, cached, library, states);
    }

    [TestMethod]
    public async Task Launch_GoesThroughCountdown_ToRunning_AndBackToIdleOnExit()
    {
        var (session, launcher, cartridge, library, states) = await CreateAsync(TimeSpan.FromSeconds(3), (_, _) => Task.CompletedTask);

        var result = await session.StartAsync(cartridge, Steam);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(LaunchState.Running, session.Current.State);
        Assert.AreEqual(1, library.Find(cartridge.CartridgeId)!.PlayCount);

        launcher.Started.SetResult(true);
        launcher.Exited.SetResult();
        await WaitUntilAsync(() => session.Current.State == LaunchState.Idle);

        CollectionAssert.AreEqual(new[] { LaunchState.Countdown, LaunchState.Dispatching, LaunchState.Running, LaunchState.Idle }, states);
    }

    [TestMethod]
    public async Task Cancel_DuringCountdown_NeverCallsTheStore()
    {
        var (session, launcher, cartridge, _, states) = await CreateAsync(TimeSpan.FromSeconds(30));

        var launch = session.StartAsync(cartridge, Steam);
        await WaitUntilAsync(() => session.Current.State == LaunchState.Countdown);
        Assert.IsTrue(session.Current.CanCancel);
        Assert.IsTrue(session.Cancel());
        var result = await launch;

        Assert.AreEqual(LaunchErrorCode.Cancelled, result.ErrorCode);
        Assert.AreEqual(0, launcher.Launches);
        Assert.AreEqual(LaunchState.Idle, session.Current.State);
    }

    [TestMethod]
    public async Task Cancel_AfterGameStarted_HasNoEffect()
    {
        var (session, launcher, cartridge, _, _) = await CreateAsync(TimeSpan.Zero);

        await session.StartAsync(cartridge, Steam);

        Assert.IsFalse(session.Cancel());
        Assert.AreEqual(LaunchState.Running, session.Current.State);
        Assert.AreEqual(1, launcher.Launches);
    }

    [TestMethod]
    public async Task SecondLaunch_WhileActive_IsRejected()
    {
        var (session, launcher, cartridge, _, _) = await CreateAsync(TimeSpan.Zero);
        await session.StartAsync(cartridge, Steam);

        var second = await session.StartAsync(cartridge, Steam);

        Assert.IsFalse(second.Success);
        Assert.AreEqual(1, launcher.Launches);
    }

    [TestMethod]
    public async Task StoreFailure_ReturnsToIdle_AndIsReported()
    {
        var (session, launcher, cartridge, _, _) = await CreateAsync(TimeSpan.Zero);
        launcher.Result = LaunchResult.Fail(LaunchErrorCode.GameNotFound, "not installed");
        LaunchResult? reported = null;
        session.LaunchFailed += (_, r) => reported = r;

        var result = await session.StartAsync(cartridge, Steam);

        Assert.AreEqual(LaunchErrorCode.GameNotFound, result.ErrorCode);
        Assert.AreEqual(LaunchErrorCode.GameNotFound, reported?.ErrorCode);
        Assert.AreEqual(LaunchState.Idle, session.Current.State);
    }

    [TestMethod]
    public async Task UnknownPlatform_IsReportedAsUnavailable()
    {
        var (session, _, cartridge, _, _) = await CreateAsync(TimeSpan.Zero);

        var result = await session.StartAsync(cartridge, new GameOrigin("epic", "Fortnite"));

        Assert.AreEqual(LaunchErrorCode.ProviderNotInstalled, result.ErrorCode);
    }

    [TestMethod]
    [DataRow("#FCEE0A")]
    [DataRow("#111111")]
    [DataRow("#0000FF")]
    [DataRow("#4EA1FF")]
    public void AccentColours_AreAlwaysReadable(string hex)
    {
        var accent = AccentPalette.ResolveAccent(hex);

        Assert.IsGreaterThanOrEqualTo(AccentPalette.MinimumContrast, Rgb.ContrastRatio(accent, AccentPalette.Background));
    }

    [TestMethod]
    public void ReadableAccent_IsKeptAsIs()
    {
        Assert.AreEqual("#FCEE0A", AccentPalette.ResolveAccent("#FCEE0A").ToHex());
        Assert.AreEqual(AccentPalette.DefaultAccent, AccentPalette.ResolveAccent(null));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail("Condition not reached in time.");
            await Task.Delay(5);
        }
    }
}
