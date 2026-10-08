using System.Text.Json.Nodes;
using GameCartridge.Core.Format;
using GameCartridge.Core.Model;
using GameCartridge.Core.Tests.Support;

namespace GameCartridge.Core.Tests;

[TestClass]
public sealed class CartridgeJsonParserTests
{
    private static CartridgeParseResult Parse(Action<JsonObject>? edit = null)
    {
        var json = VirtualCartridge.ValidJson();
        edit?.Invoke(json);
        return CartridgeJsonParser.Parse(json.ToJsonString());
    }

    private static CartridgeIssue SingleError(CartridgeParseResult result)
    {
        Assert.IsFalse(result.Success);
        return result.Issues.Single(i => i.Severity == IssueSeverity.Error);
    }

    [TestMethod]
    public void FullDocument_IsParsed()
    {
        const string json = """
            {
              "formatVersion": 1,
              "cartridgeId": "STARFIELD-001",
              "game": {
                "name": "Starfield",
                "description": "Beyond the reaches of known space.",
                "developer": "Bethesda Game Studios",
                "publisher": "Bethesda Softworks",
                "releaseDate": "2023-09-06",
                "genre": "Action / RPG"
              },
              "origin": {
                "platforms": ["steam", "xbox"],
                "ids": ["1716740", "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game"]
              },
              "artwork": { "banner": "banner.jpg", "label": "label.jpg", "logo": "logo.png", "background": "bg.jpg" },
              "audio": { "file": "theme.mp3", "mode": "bgm", "volume": 0.5 },
              "appearance": { "primaryColor": "#ffffff", "secondaryColor": "#0B1A33", "accentColor": "#4EA1FF" },
              "somethingFromTheFuture": { "ignored": true }
            }
            """;

        var result = CartridgeJsonParser.Parse(json);

        Assert.IsTrue(result.Success, string.Join(" | ", result.Issues));
        Assert.IsEmpty(result.Issues);
        var cartridge = result.Cartridge!;
        Assert.AreEqual("STARFIELD-001", cartridge.CartridgeId);
        Assert.AreEqual("Starfield", cartridge.Game.Name);
        Assert.AreEqual("SEP 06, 2023", cartridge.Game.ReleaseDate!.Value.ToDisplayString());
        Assert.HasCount(2, cartridge.Origins);
        Assert.AreEqual(new GameOrigin("xbox", "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game"), cartridge.Origins[1]);
        Assert.AreEqual("bg.jpg", cartridge.Artwork.Background);
        Assert.AreEqual(new AudioInfo("theme.mp3", AudioMode.Bgm, 0.5), cartridge.Audio);
        Assert.AreEqual("#FFFFFF", cartridge.Appearance!.PrimaryColor);
    }

    [TestMethod]
    public void PropertyNames_AreCaseInsensitive()
    {
        var result = CartridgeJsonParser.Parse("""
            { "FormatVersion": 1, "CartridgeID": "X-1", "Game": { "Name": "X" },
              "Origin": { "Platforms": ["STEAM"], "IDs": ["10"] },
              "Artwork": { "Banner": "b.jpg", "Label": "l.jpg", "Logo": "o.png" } }
            """);

        Assert.IsTrue(result.Success, string.Join(" | ", result.Issues));
        Assert.AreEqual("steam", result.Cartridge!.Origins.Single().Type);
    }

    [TestMethod]
    public void InvalidJson_IsReported()
    {
        var result = CartridgeJsonParser.Parse("{ \"formatVersion\": 1, ");

        Assert.AreEqual(CartridgeErrorCode.InvalidJson, SingleError(result).Code);
    }

    [TestMethod]
    public void NewerVersion_IsUnsupported_WithoutFieldNoise()
    {
        var result = CartridgeJsonParser.Parse("""{ "formatVersion": 2, "whatever": true }""");

        Assert.AreEqual(CartridgeErrorCode.UnsupportedVersion, SingleError(result).Code);
    }

    [TestMethod]
    public void MissingVersion_IsMissingField()
    {
        var result = Parse(j => j.Remove("formatVersion"));

        Assert.AreEqual(CartridgeErrorCode.MissingField, SingleError(result).Code);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("CP 2077")]
    [DataRow("../evil")]
    [DataRow("-starts-with-dash")]
    public void BadCartridgeId_IsRejected(string id)
    {
        var result = Parse(j => j["cartridgeId"] = id);

        Assert.IsFalse(result.Success);
    }

    [TestMethod]
    public void MissingGameName_IsRejected()
    {
        var result = Parse(j => j["game"]!.AsObject().Remove("name"));

        Assert.AreEqual(CartridgeErrorCode.MissingField, SingleError(result).Code);
    }

    [TestMethod]
    public void PlatformAndIdCountMismatch_IsRejected()
    {
        var result = Parse(j => j["origin"]!["ids"] = new JsonArray("1", "2"));

        Assert.AreEqual(CartridgeErrorCode.OriginMismatch, SingleError(result).Code);
    }

    [TestMethod]
    public void OnlyUnknownPlatforms_IsUnsupportedOrigin()
    {
        var result = Parse(j => j["origin"]!["platforms"] = new JsonArray("gog"));

        Assert.AreEqual(CartridgeErrorCode.UnsupportedOrigin, SingleError(result).Code);
    }

    [TestMethod]
    public void UnknownPlatform_NextToSupportedOne_IsSkippedWithWarning()
    {
        var result = Parse(j =>
        {
            j["origin"]!["platforms"] = new JsonArray("gog", "steam");
            j["origin"]!["ids"] = new JsonArray("anything", "1091500");
        });

        Assert.IsTrue(result.Success);
        Assert.AreEqual("steam", result.Cartridge!.Origins.Single().Type);
        Assert.IsTrue(result.Issues.Any(i => i is { Severity: IssueSeverity.Warning, Code: CartridgeErrorCode.UnsupportedOrigin }));
    }

    [TestMethod]
    [DataRow("steam", "abc")]
    [DataRow("steam", "steam://rungameid/10")]
    [DataRow("xbox", "Starfield")]
    [DataRow("epic", "has space")]
    [DataRow("direct", @"C:\Games\quake.exe")]
    [DataRow("direct", "../quake")]
    public void InvalidPlatformIds_AreRejected(string platform, string id)
    {
        var result = Parse(j =>
        {
            j["origin"]!["platforms"] = new JsonArray(platform);
            j["origin"]!["ids"] = new JsonArray(id);
        });

        Assert.AreEqual(CartridgeErrorCode.InvalidField, SingleError(result).Code);
    }

    [TestMethod]
    [DataRow("../../program.exe")]
    [DataRow("../../banner.jpg")]
    [DataRow(@"C:\banner.jpg")]
    [DataRow(@"\\server\share\banner.jpg")]
    [DataRow("/banner.jpg")]
    [DataRow("art/../../banner.jpg")]
    [DataRow("banner.jpg:stream")]
    public void TraversalPaths_AreRejected(string path)
    {
        var result = Parse(j => j["artwork"]!["banner"] = path);

        Assert.IsFalse(result.Success);
        Assert.IsTrue(result.Issues.Any(i => i.Code is CartridgeErrorCode.UnsafePath or CartridgeErrorCode.InvalidAsset));
    }

    [TestMethod]
    public void LogoMustBePng()
    {
        var result = Parse(j => j["artwork"]!["logo"] = "logo.jpg");

        Assert.AreEqual(CartridgeErrorCode.InvalidAsset, SingleError(result).Code);
    }

    [TestMethod]
    public void LabelIsRequired()
    {
        var result = Parse(j => j["artwork"]!.AsObject().Remove("label"));

        Assert.AreEqual(CartridgeErrorCode.MissingField, SingleError(result).Code);
    }

    [TestMethod]
    public void ExecutableAudio_IsRejected()
    {
        var result = Parse(j => j["audio"] = new JsonObject { ["file"] = "insert.exe" });

        Assert.AreEqual(CartridgeErrorCode.InvalidAsset, SingleError(result).Code);
    }

    [TestMethod]
    public void AudioMode_DefaultsToSfx()
    {
        var result = Parse(j => j["audio"] = new JsonObject { ["file"] = "insert.wav" });

        Assert.AreEqual(AudioMode.Sfx, result.Cartridge!.Audio!.Mode);
        Assert.AreEqual(1.0, result.Cartridge.Audio.Volume);
    }

    [TestMethod]
    public void InvalidAudioMode_IsRejected()
    {
        var result = Parse(j => j["audio"] = new JsonObject { ["file"] = "insert.wav", ["mode"] = "loop" });

        Assert.AreEqual(CartridgeErrorCode.InvalidField, SingleError(result).Code);
    }

    [TestMethod]
    public void InvalidOptionalValues_AreWarningsOnly()
    {
        var result = Parse(j =>
        {
            j["game"]!["releaseDate"] = "06/09/2023";
            j["appearance"] = new JsonObject { ["accentColor"] = "blue" };
            j["audio"] = new JsonObject { ["file"] = "a.wav", ["volume"] = 3 };
        });

        Assert.IsTrue(result.Success);
        Assert.IsNull(result.Cartridge!.Game.ReleaseDate);
        Assert.IsNull(result.Cartridge.Appearance);
        Assert.AreEqual(1.0, result.Cartridge.Audio!.Volume);
        Assert.HasCount(3, result.Issues);
    }

    [TestMethod]
    public void Utf8Bom_IsTolerated()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes(VirtualCartridge.ValidJson().ToJsonString())).ToArray();

        Assert.IsTrue(CartridgeJsonParser.Parse(bytes).Success);
    }

    [TestMethod]
    [DataRow("2023", "2023")]
    [DataRow("2023-09", "SEP 2023")]
    [DataRow("2023-09-06", "SEP 06, 2023")]
    public void ReleaseDate_SupportsPartialPrecision(string text, string display)
    {
        Assert.IsTrue(ReleaseDate.TryParse(text, out var date));
        Assert.AreEqual(display, date.ToDisplayString());
        Assert.AreEqual(text, date.ToString());
    }

    [TestMethod]
    [DataRow("2023-02-30")]
    [DataRow("2023-13")]
    [DataRow("23-01-01")]
    [DataRow("2023/01/01")]
    public void ReleaseDate_RejectsInvalidDates(string text)
    {
        Assert.IsFalse(ReleaseDate.TryParse(text, out _));
    }
}
