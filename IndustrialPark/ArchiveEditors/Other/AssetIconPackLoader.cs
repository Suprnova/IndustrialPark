using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Other;

public sealed class AssetIconPackLoader : IDisposable
{
    public static AssetIconPackLoader Shared { get; } = new();

    private ImageList imageList;
    private HashSet<string> availableImageKeys;
    private AssetIconKeyIndex imageKeyIndex = AssetIconKeyIndex.Empty;
    private Func<string, bool> hasImageKeyOverride;
    private Dictionary<AssetKind, string> customImageKeys = new();
    private Dictionary<(AssetKind, string), string> subtypeImageKeys = new();
    private readonly Dictionary<(AssetKind, string), string> resolvedKeyCache = new();

    public event Action<ImageList> ImageListChanged;

    public ImageList ImageList => imageList;
    internal AssetIconKeyIndex ImageKeyIndex => imageKeyIndex;
    public int GetImageIndex(string imageKey) => imageKeyIndex.IndexOfKey(imageKey);
    public IReadOnlyDictionary<AssetKind, string> CustomImageKeys => customImageKeys;
    public IReadOnlyDictionary<(AssetKind, string), string> SubtypeImageKeys => subtypeImageKeys;
    public string IconPackTitle { get; private set; }

    public bool LoadFromDirectory(string directoryPath, bool invertForDarkMode)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
            return false;

        string[] pngFiles = Directory.GetFiles(directoryPath, "*.png");
        var newAvailableImageKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newImageKeyMap = AssetIconKeyIndex.CreateBuilderMap(pngFiles.Length);
        int loadedImageCount = 0;
        var newImageList = new ImageList
        {
            ImageSize = new Size(20, 20),
            ColorDepth = ColorDepth.Depth32Bit
        };
        _ = newImageList.Handle;
        var newCustomImageKeys = new Dictionary<AssetKind, string>();
        var newSubtypeImageKeys = new Dictionary<(AssetKind, string), string>();
        string newIconPackTitle = IconPackTitle;

        try
        {
            foreach (string file in pngFiles)
            {
                string key = Path.GetFileNameWithoutExtension(file);
                using var image = Image.FromFile(file);
                if (invertForDarkMode)
                {
                    using var inverted = InvertImage(image);
                    newImageList.Images.Add(key, inverted);
                }
                else
                {
                    newImageList.Images.Add(key, image);
                }
                newAvailableImageKeys.Add(key);
                if (!string.IsNullOrEmpty(key))
                    newImageKeyMap.TryAdd(key, loadedImageCount);
                loadedImageCount++;
            }

            string keysConfig = Path.Combine(directoryPath, "Config.ini");
            if (File.Exists(keysConfig))
            {
                var (parsedCustom, parsedSubtype, title) = ParseCustomImageKeys(
                    File.ReadAllLines(keysConfig),
                    newAvailableImageKeys.Contains);
                if (title != null)
                    newIconPackTitle = title;
                newCustomImageKeys = parsedCustom;
                newSubtypeImageKeys = parsedSubtype;
            }
        }
        catch
        {
            newImageList.Dispose();
            throw;
        }

        ImageList previousImageList = imageList;
        imageList = newImageList;
        availableImageKeys = newAvailableImageKeys;
        imageKeyIndex = AssetIconKeyIndex.CreateFromMap(newImageKeyMap, loadedImageCount);
        hasImageKeyOverride = null;
        customImageKeys = newCustomImageKeys;
        subtypeImageKeys = newSubtypeImageKeys;
        IconPackTitle = newIconPackTitle;
        resolvedKeyCache.Clear();

        try
        {
            ImageListChanged?.Invoke(newImageList);
        }
        finally
        {
            previousImageList?.Dispose();
        }

        return true;
    }

    public void ApplyCustomImageKeys(IEnumerable<string> lines)
    {
        Func<string, bool> keyLookup = hasImageKeyOverride ?? (availableImageKeys != null ? availableImageKeys.Contains : imageList != null ? imageList.Images.ContainsKey : null);
        if (keyLookup == null)
            return;

        resolvedKeyCache.Clear();
        var (parsedCustom, parsedSubtype, title) = ParseCustomImageKeys(lines, keyLookup);
        if (title != null)
            IconPackTitle = title;
        customImageKeys = parsedCustom;
        subtypeImageKeys = parsedSubtype;
    }

    public string GetImageKey(Asset asset)
    {
        if (asset == null)
            return null;

        string subtype = AssetHostDisplayMetadata.GetIconSubtype(asset);
        return GetOrResolveImageKey(asset.AssetKind, subtype);
    }

    public string GetImageKey(AssetHost host)
    {
        if (host == null)
            return null;

        string subtype = AssetHostDisplayMetadata.GetIconSubtype(host);
        return GetOrResolveImageKey(host.AssetKind, subtype);
    }

    private string GetOrResolveImageKey(AssetKind assetKind, string subtype)
    {
        if (hasImageKeyOverride == null && availableImageKeys == null)
            return null;

        var cacheKey = (assetKind, subtype);
        if (resolvedKeyCache.TryGetValue(cacheKey, out string cached))
            return cached;

        string resolved = hasImageKeyOverride != null
            ? ResolveImageKey(assetKind, subtype, customImageKeys, subtypeImageKeys, hasImageKeyOverride)
            : ResolveImageKey(assetKind, subtype, customImageKeys, subtypeImageKeys, availableImageKeys);

        resolvedKeyCache[cacheKey] = resolved;
        return resolved;
    }

    internal void ConfigureHeadlessForTests(Func<string, bool> hasImageKey, IEnumerable<string> configLines = null)
    {
        availableImageKeys = null;
        imageKeyIndex = AssetIconKeyIndex.Empty;
        hasImageKeyOverride = hasImageKey;
        customImageKeys = new Dictionary<AssetKind, string>();
        subtypeImageKeys = new Dictionary<(AssetKind, string), string>();
        resolvedKeyCache.Clear();

        if (configLines != null && hasImageKey != null)
        {
            var (parsedCustom, parsedSubtype, title) = ParseCustomImageKeys(configLines, hasImageKey);
            if (title != null)
                IconPackTitle = title;
            customImageKeys = parsedCustom;
            subtypeImageKeys = parsedSubtype;
        }
    }

    internal void ConfigureHeadlessForTests(IEnumerable<string> imageKeys, IEnumerable<string> configLines = null)
    {
        hasImageKeyOverride = null;
        availableImageKeys = imageKeys != null
            ? new HashSet<string>(imageKeys, StringComparer.OrdinalIgnoreCase)
            : null;
        imageKeyIndex = AssetIconKeyIndex.FromKeys(imageKeys);
        customImageKeys = new Dictionary<AssetKind, string>();
        subtypeImageKeys = new Dictionary<(AssetKind, string), string>();
        resolvedKeyCache.Clear();

        if (configLines != null && availableImageKeys != null)
        {
            var (parsedCustom, parsedSubtype, title) = ParseCustomImageKeys(configLines, availableImageKeys.Contains);
            if (title != null)
                IconPackTitle = title;
            customImageKeys = parsedCustom;
            subtypeImageKeys = parsedSubtype;
        }
    }

    public static string ResolveImageKey(
        AssetHost host,
        IReadOnlyDictionary<AssetKind, string> customImageKeys,
        IReadOnlyDictionary<(AssetKind, string), string> subtypeImageKeys,
        Func<string, bool> hasImageKey)
    {
        if (host == null)
            return null;

        string subtype = AssetHostDisplayMetadata.GetIconSubtype(host);
        return ResolveImageKey(host.AssetKind, subtype, customImageKeys, subtypeImageKeys, hasImageKey);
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

    public static string ResolveImageKey(
        AssetKind assetKind,
        string subtype,
        IReadOnlyDictionary<AssetKind, string> customImageKeys,
        IReadOnlyDictionary<(AssetKind, string), string> subtypeImageKeys,
        IReadOnlySet<string> availableImageKeys)
    {
        if (subtype != null && subtypeImageKeys != null && subtypeImageKeys.TryGetValue((assetKind, subtype), out string key))
            return key;

        if (customImageKeys != null && customImageKeys.TryGetValue(assetKind, out key))
            return key;

        if (availableImageKeys == null)
            return null;

        string legacyKey = LegacyAssetNameTable.GetLegacyName(assetKind);
        if (availableImageKeys.Contains(legacyKey))
            return legacyKey;

        if (LegacyAssetNameTable.TryGetUnambiguousCanonicalName(assetKind, out string canonicalKey)
            && availableImageKeys.Contains(canonicalKey))
            return canonicalKey;

        return availableImageKeys.Contains("Default") ? "Default" : null;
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
        ImageList previousImageList = imageList;
        imageList = null;
        availableImageKeys = null;
        imageKeyIndex = AssetIconKeyIndex.Empty;
        hasImageKeyOverride = null;
        customImageKeys.Clear();
        subtypeImageKeys.Clear();
        resolvedKeyCache.Clear();

        try
        {
            if (previousImageList != null)
                ImageListChanged?.Invoke(null);
        }
        finally
        {
            previousImageList?.Dispose();
        }
    }
}
