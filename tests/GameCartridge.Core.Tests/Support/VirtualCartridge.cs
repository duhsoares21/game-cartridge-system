using System.Text.Json.Nodes;

namespace GameCartridge.Core.Tests.Support;

/// <summary>
/// Builds a virtual cartridge directory (<c>&lt;root&gt;\GCART\...</c>) in a temp folder.
/// Asset files contain only a valid signature; they are never decoded.
/// </summary>
public sealed class VirtualCartridge : IDisposable
{
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00];
    public static readonly byte[] Wav = "RIFF\0\0\0\0WAVE"u8.ToArray();

    public VirtualCartridge()
    {
        RootPath = Path.Combine(Path.GetTempPath(), "gcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(GcartPath);
    }

    public string RootPath { get; }

    public string GcartPath => Path.Combine(RootPath, "GCART");

    public static JsonObject ValidJson(string cartridgeId = "CP2077-001", string platform = "steam", string id = "1091500") => new()
    {
        ["formatVersion"] = 1,
        ["cartridgeId"] = cartridgeId,
        ["game"] = new JsonObject
        {
            ["name"] = "Cyberpunk 2077",
            ["description"] = "Welcome to Night City.",
            ["releaseDate"] = "2020-12-10"
        },
        ["origin"] = new JsonObject
        {
            ["platforms"] = new JsonArray(platform),
            ["ids"] = new JsonArray(id)
        },
        ["artwork"] = new JsonObject
        {
            ["banner"] = "banner.jpg",
            ["label"] = "label.jpg",
            ["logo"] = "logo.png"
        }
    };

    /// <summary>A complete, valid Steam cartridge.</summary>
    public static VirtualCartridge CreateValid(Action<JsonObject>? edit = null)
    {
        var cartridge = new VirtualCartridge();
        var json = ValidJson();
        edit?.Invoke(json);
        cartridge.WriteJson(json);
        cartridge.WriteFile("banner.jpg", Jpeg);
        cartridge.WriteFile("label.jpg", Jpeg);
        cartridge.WriteFile("logo.png", Png);
        return cartridge;
    }

    public VirtualCartridge WriteJson(JsonNode json) => WriteText("cartridge.json", json.ToJsonString());

    public VirtualCartridge WriteText(string name, string text)
    {
        File.WriteAllText(Path.Combine(GcartPath, name), text);
        return this;
    }

    public VirtualCartridge WriteFile(string name, byte[] content)
    {
        var path = Path.Combine(GcartPath, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return this;
    }

    public VirtualCartridge Delete(string name)
    {
        File.Delete(Path.Combine(GcartPath, name));
        return this;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(RootPath, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
