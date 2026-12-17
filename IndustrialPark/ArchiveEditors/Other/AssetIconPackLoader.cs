using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public sealed class AssetIconPackLoader : IDisposable
{
    public static AssetIconPackLoader Shared { get; } = new();

    private ImageList imageList;
    private Dictionary<AssetKind, string> customImageKeys = new();
    private Dictionary<(AssetKind, string), string> subtypeImageKeys = new();

    public ImageList ImageList => imageList;
    public IReadOnlyDictionary<AssetKind, string> CustomImageKeys => customImageKeys;
    public IReadOnlyDictionary<(AssetKind, string), string> SubtypeImageKeys => subtypeImageKeys;
    public string IconPackTitle { get; private set; }

    public bool LoadFromDirectory(string directoryPath, bool invertForDarkMode)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return false;

        imageList?.Dispose();
        imageList = new ImageList
        {
            ImageSize = new Size(20, 20),
            ColorDepth = ColorDepth.Depth32Bit
        };

        foreach (string file in Directory.GetFiles(directoryPath, "*.png"))
        {
            string key = Path.GetFileNameWithoutExtension(file);
            using var image = Image.FromFile(file);
            if (invertForDarkMode)
            {
                using var inverted = InvertImage(image);
                imageList.Images.Add(key, inverted);
            }
            else
            {
                imageList.Images.Add(key, image);
            }
        }

        customImageKeys = new Dictionary<AssetKind, string>();
        subtypeImageKeys = new Dictionary<(AssetKind, string), string>();

        string keysConfig = Path.Combine(directoryPath, "Config.ini");
        if (File.Exists(keysConfig))
            ApplyCustomImageKeys(File.ReadAllLines(keysConfig));

        return true;
    }

    public void ApplyCustomImageKeys(IEnumerable<string> lines)
    {
        if (imageList == null)
            return;

        var (parsedCustom, parsedSubtype, title) = ParseCustomImageKeys(lines, imageList.Images.ContainsKey);
        if (title != null)
            IconPackTitle = title;
        customImageKeys = parsedCustom;
        subtypeImageKeys = parsedSubtype;
    }

    public string GetImageKey(Asset asset)
    {
        if (imageList == null || asset == null)
            return null;

        string subtype = asset switch
        {
            AssetPLAT plat => plat.PlatformType.ToString(),
            AssetTRIG trig => trig.Shape.ToString(),
            AssetBUTN butn => butn.ActMethod.ToString(),
            _ => null,
        };

        return ResolveImageKey(asset.AssetKind, subtype, customImageKeys, subtypeImageKeys, imageList.Images.ContainsKey);
    }

    public string GetImageKey(AssetHost host)
    {
        if (imageList == null || host == null)
            return null;

        if (host.LegacyAsset != null)
            return GetImageKey(host.LegacyAsset);

        return ResolveImageKey(host.AssetKind, subtype: null, customImageKeys, subtypeImageKeys, imageList.Images.ContainsKey);
    }

    public static Bitmap InvertImage(Image source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var result = new Bitmap(source.Width, source.Height);
        using var graphics = Graphics.FromImage(result);
        using var attributes = new ImageAttributes();
        var matrix = new ColorMatrix([
            [-1,  0,  0,  0, 0],
            [0, -1,  0,  0, 0],
            [0,  0, -1,  0, 0],
            [0,  0,  0,  1, 0],
            [1,  1,  1,  0, 1]]);

        attributes.SetColorMatrix(matrix);
        graphics.DrawImage(
            source,
            new Rectangle(0, 0, result.Width, result.Height),
            0,
            0,
            source.Width,
            source.Height,
            GraphicsUnit.Pixel,
            attributes);
        return result;
    }

    public static string ResolveImageKey(
        AssetKind assetKind,
        string subtype,
        IReadOnlyDictionary<AssetKind, string> customImageKeys,
        IReadOnlyDictionary<(AssetKind, string), string> subtypeImageKeys,
        Func<string, bool> hasImageKey)
    {
        if (subtype != null && subtypeImageKeys != null && subtypeImageKeys.TryGetValue((assetKind, subtype), out string key))
            return key;

        if (customImageKeys != null && customImageKeys.TryGetValue(assetKind, out key))
            return key;

        string legacyKey = LegacyAssetNameTable.GetLegacyName(assetKind);
        if (hasImageKey(legacyKey))
            return legacyKey;

        if (LegacyAssetNameTable.TryGetUnambiguousCanonicalName(assetKind, out string canonicalKey)
            && hasImageKey(canonicalKey))
            return canonicalKey;

        return hasImageKey("Default") ? "Default" : null;
    }

    public static (Dictionary<AssetKind, string> CustomImageKeys, Dictionary<(AssetKind, string), string> SubtypeImageKeys, string IconPackTitle) ParseCustomImageKeys(
        IEnumerable<string> strings,
        Func<string, bool> hasImageKey)
    {
        var customImageKeys = new Dictionary<AssetKind, string>();
        var subtypeImageKeys = new Dictionary<(AssetKind, string), string>();
        string iconPackTitle = null;

        foreach (var line in strings)
        {
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                iconPackTitle = line[1..^1].Trim();
                continue;
            }

            var content = line.Split('#', 2)[0].Trim();
            if (content.Length == 0)
                continue;

            var separator = content.IndexOf('=');
            if (separator < 0)
                continue;

            var assetTypeName = content[..separator].Trim();
            var imageKey = content[(separator + 1)..].Trim();
            if (assetTypeName.Length == 0 || imageKey.Length == 0)
                continue;

            if (!hasImageKey(imageKey))
                continue;

            var subtypeSeparator = assetTypeName.IndexOf('_');
            string subtype = null;
            if (subtypeSeparator >= 0)
            {
                subtype = assetTypeName[(subtypeSeparator + 1)..].Trim();
                assetTypeName = assetTypeName[..subtypeSeparator].Trim();
                if (subtype.Length == 0)
                    continue;
            }

            if (!LegacyAssetNameTable.TryParse(assetTypeName, out AssetKind assetKind))
                continue;

            if (subtype is null)
                customImageKeys[assetKind] = imageKey;
            else
                subtypeImageKeys[(assetKind, subtype)] = imageKey;
        }

        return (customImageKeys, subtypeImageKeys, iconPackTitle);
    }

    public void Dispose()
    {
        imageList?.Dispose();
        imageList = null;
    }
}
