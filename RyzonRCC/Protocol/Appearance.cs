using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

/// <summary>What a player's character wears, read from the website: body colours, clothing, face and accessories (on the R6 rig).</summary>
public sealed class Appearance
{
    public Dictionary<string, Color3u8Val> Colors { get; } = new(StringComparer.Ordinal);
    public string? Shirt, Pants, TShirt, Face;
    /// <summary>The avatar type the player picked on the website ("playerAvatarType").</summary>
    public bool R15;
    public List<WorldInstance> Accessories { get; } = new();
    /// <summary>Worn R15 body meshes (and a dynamic head), by part name.</summary>
    public Dictionary<string, WorldInstance> Body { get; } = new(StringComparer.Ordinal);
    public float WidthScale = 1, HeightScale = 1, DepthScale = 1, HeadScale = 1;

    /// <summary>The website's base address, set at start-up.</summary>
    public static string Api = "http://127.0.0.1:12000";

    static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    static readonly System.Collections.Concurrent.ConcurrentDictionary<long, byte[]> Assets = new();

    static readonly (string Part, string Key, int Default)[] Parts =
    [
        ("Head", "headColorId", 24), ("Torso", "torsoColorId", 23), ("Left Arm", "leftArmColorId", 24),
        ("Right Arm", "rightArmColorId", 24), ("Left Leg", "leftLegColorId", 119), ("Right Leg", "rightLegColorId", 119),
    ];

    public Color3u8Val ColorOf(string part) => Colors.TryGetValue(part, out var c) ? c : Rgb(Parts.FirstOrDefault(p => p.Part == part).Default);

    static Color3u8Val Rgb(int brickColor)
    {
        var (r, g, b) = BrickColors.ToRgb(brickColor == 0 ? 194 : brickColor);
        return new Color3u8Val(r, g, b);
    }

    /// <summary>The user's avatar; whatever cannot be read keeps its default, so a join never fails over it.</summary>
    public static async Task<Appearance> LoadAsync(string api, long userId)
    {
        var look = new Appearance();
        api = api.TrimEnd('/');
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{api}/_h/avatar/v1/users/{userId}/avatar"));
            look.R15 = doc.RootElement.TryGetProperty("playerAvatarType", out var kind) && kind.GetString() == "R15";
            if (doc.RootElement.TryGetProperty("bodyColors", out var colors))
                foreach (var (part, key, def) in Parts)
                    look.Colors[part] = Rgb(colors.TryGetProperty(key, out var v) ? v.GetInt32() : def);
            if (doc.RootElement.TryGetProperty("scales", out var scales))
            {
                float Scale(string key) => scales.TryGetProperty(key, out var v) && v.GetSingle() is var f && f is >= 0.5f and <= 2f ? f : 1f;
                (look.WidthScale, look.HeightScale, look.DepthScale, look.HeadScale) = (Scale("width"), Scale("height"), Scale("depth"), Scale("head"));
            }
            if (!doc.RootElement.TryGetProperty("assets", out var assets)) return look;
            var wanted = assets.EnumerateArray()
                .Select(a => (Id: a.GetProperty("id").GetInt64(), Type: a.GetProperty("assetType").GetProperty("id").GetInt32()))
                .Where(a => a.Type is 2 or 8 or 11 or 12 or 17 or 18 or >= 27 and <= 31 or >= 41 and <= 47 or >= 64 and <= 72 or 79)
                .Take(20).ToList();
            // a dynamic head has to be asked for as one, or the website answers with its old-style mesh
            var files = await Task.WhenAll(wanted.Select(a => AssetAsync(api, a.Id,
                a.Type is 17 or 79 ? "&assetResolutionMode=MPHA&expectedAssetType=DynamicHead" : "")));
            for (int i = 0; i < wanted.Count; i++)
            {
                if (files[i] is not { } file) continue;
                try { look.Add(wanted[i].Type, file); }
                catch (Exception e) { Log.Warn($"avatar asset {wanted[i].Id} of user {userId}: {e.Message}"); }
            }
        }
        catch (Exception e) { Log.Warn($"avatar of user {userId}: {e.Message}"); }
        return look;
    }

    static async Task<byte[]?> AssetAsync(string api, long id, string query = "")
    {
        if (Assets.TryGetValue(id, out var cached)) return cached;
        try
        {
            var bytes = await Http.GetByteArrayAsync($"{api}/_h/assetdelivery/v1/asset?id={id}&dontRedirect=true{query}");
            if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
            {
                using var unpacked = new MemoryStream();
                using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress)) gzip.CopyTo(unpacked);
                bytes = unpacked.ToArray();
            }
            if (Assets.Count < 500) Assets[id] = bytes;
            return bytes;
        }
        catch (Exception e) { Log.Warn($"avatar asset {id}: {e.Message}"); return null; }
    }

    void Add(int type, byte[] file)
    {
        var items = Read(file);
        WorldInstance? Find(IEnumerable<WorldInstance> list, params string[] classes)
        {
            foreach (var x in list)
            {
                if (classes.Contains(x.ClassName)) return x;
                if (Find(x.Children, classes) is { } deeper) return deeper;
            }
            return null;
        }
        string? Content(string cls, string prop) =>
            Find(items, cls) is { } x && x.Props.GetValueOrDefault(prop) is string url && url.Length > 0 ? Normalise(url) : null;

        WorldInstance? Part(IEnumerable<WorldInstance> list, string name)
        {
            foreach (var x in list)
            {
                if (x.ClassName == "MeshPart" && x.Props.GetValueOrDefault("Name") as string == name) return x;
                if (Part(x.Children, name) is { } deeper) return deeper;
            }
            return null;
        }

        switch (type)
        {
            case 17: case 79:
                if (Part(items, "Head") is { } head) Body["Head"] = head;
                break;
            case >= 27 and <= 31:
                var folder = items.FirstOrDefault(i => i.Props.GetValueOrDefault("Name") as string == "R15ArtistIntent")
                    ?? items.FirstOrDefault(i => i.Props.GetValueOrDefault("Name") as string == "R15Fixed");
                if (folder is null) break;
                foreach (var part in folder.Children.Where(c => c.ClassName == "MeshPart"))
                    if (part.Props.GetValueOrDefault("Name") is string n && R15Look.BodyParts.Contains(n)) Body[n] = part;
                break;
            case 11: Shirt = Content("Shirt", "ShirtTemplate"); break;
            case 12: Pants = Content("Pants", "PantsTemplate"); break;
            case 2: TShirt = Content("ShirtGraphic", "Graphic"); break;
            case 18: Face = Content("Decal", "Texture"); break;
            default:
                if (Find(items, "Accessory", "Hat", "Accoutrement") is { } accessory) Accessories.Add(accessory);
                break;
        }
    }

    static List<WorldInstance> Read(byte[] file)
    {
        if (file.AsSpan().StartsWith("<roblox!"u8))
        {
            var temp = Path.GetTempFileName();
            try { File.WriteAllBytes(temp, file); return BinaryPlaceReader.Load(temp).ToList(); }
            finally { File.Delete(temp); }
        }
        var root = XDocument.Parse(Encoding.UTF8.GetString(file).TrimStart('﻿')).Root!;
        return root.Elements("Item").Select(PlaceLoader.ParseItem).ToList();
    }

    /// <summary>"http://www.roblox.com/asset/?id=5" and the like as rbxassetid://5.</summary>
    public static string Normalise(string url)
    {
        var id = Regex.Match(url, @"(?:[?&]id=|rbxassetid://)(\d+)", RegexOptions.IgnoreCase);
        return id.Success ? "rbxassetid://" + id.Groups[1].Value : url;
    }

    // ---- where accessories sit ------------------------------------------------------------------------------------

    /// <summary>The R6 character's attachment points: the body part that has each, and its offset on that part.</summary>
    public static readonly Dictionary<string, (string Part, float X, float Y, float Z)> Sockets = new(StringComparer.Ordinal)
    {
        ["HatAttachment"] = ("Head", 0, 0.6f, 0), ["HairAttachment"] = ("Head", 0, 0.6f, 0),
        ["FaceFrontAttachment"] = ("Head", 0, 0, -0.6f), ["FaceCenterAttachment"] = ("Head", 0, 0, 0),
        ["NeckAttachment"] = ("Torso", 0, 1, 0), ["BodyFrontAttachment"] = ("Torso", 0, 0, -0.5f),
        ["BodyBackAttachment"] = ("Torso", 0, 0, 0.5f), ["LeftCollarAttachment"] = ("Torso", -1, 1, 0),
        ["RightCollarAttachment"] = ("Torso", 1, 1, 0), ["WaistFrontAttachment"] = ("Torso", 0, -1, -0.5f),
        ["WaistBackAttachment"] = ("Torso", 0, -1, 0.5f), ["WaistCenterAttachment"] = ("Torso", 0, -1, 0),
        ["LeftShoulderAttachment"] = ("Left Arm", 0, 1, 0), ["RightShoulderAttachment"] = ("Right Arm", 0, 1, 0),
        ["LeftGripAttachment"] = ("Left Arm", 0, -1, 0), ["RightGripAttachment"] = ("Right Arm", 0, -1, 0),
        ["LeftFootAttachment"] = ("Left Leg", 0, -1, 0), ["RightFootAttachment"] = ("Right Leg", 0, -1, 0),
    };
}
