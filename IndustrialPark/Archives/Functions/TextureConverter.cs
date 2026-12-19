using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static IndustrialPark.Archives.TextureIOHelper;

namespace IndustrialPark.Archives;

public sealed class PreDecodedTexture
{
    public PreDecodedTexture(
        uint assetID,
        string assetName,
        string textureName,
        TextureNativeStruct_0001 textureNativeStruct,
        int width,
        int height,
        byte[][] mipmaps)
    {
        AssetID = assetID;
        AssetName = assetName;
        TextureName = textureName;
        TextureNativeStruct = textureNativeStruct;
        Width = width;
        Height = height;
        Mipmaps = mipmaps;
    }

    public uint AssetID { get; }
    public string AssetName { get; }
    public string TextureName { get; }
    public TextureNativeStruct_0001 TextureNativeStruct { get; }
    public int Width { get; }
    public int Height { get; }
    public byte[][] Mipmaps { get; private set; }

    public void ReleaseBuffers()
    {
        Mipmaps = null;
    }
}

public sealed record TextureDecodeError(
    uint AssetID,
    string AssetName,
    string Message,
    Exception Exception = null);

public sealed class PreDecodedTextureBatch
{
    private readonly List<PreDecodedTexture> textures;
    private readonly List<TextureDecodeError> errors;

    public PreDecodedTextureBatch(
        List<PreDecodedTexture> textures,
        List<TextureDecodeError> errors)
    {
        this.textures = textures ?? [];
        this.errors = errors ?? [];
    }

    public IReadOnlyList<PreDecodedTexture> Textures => textures;
    public IReadOnlyList<TextureDecodeError> Errors => errors;

    public void ReleaseBuffers()
    {
        foreach (var texture in textures)
            texture.ReleaseBuffers();
        textures.Clear();
    }
}

internal readonly record struct TexturePngExportEntry(string Name, TextureNative_0015 Native);

public sealed class TexturePngExportSnapshot
{
    private readonly IReadOnlyList<TexturePngExportEntry> entries;
    private readonly IReadOnlyList<string> warnings;

    internal TexturePngExportSnapshot(
        IReadOnlyList<TexturePngExportEntry> entries,
        IReadOnlyList<string> warnings)
    {
        this.entries = entries ?? [];
        this.warnings = warnings ?? [];
    }

    public int Count => entries.Count;
    public IReadOnlyList<string> Warnings => warnings;
    internal IReadOnlyList<TexturePngExportEntry> Entries => entries;
}

public sealed class TextureArchiveReferenceSnapshot
{
    private readonly IReadOnlyList<IReadOnlyDictionary<uint, TextureNative_0015>> archiveMaps;
    private readonly int totalTextureCount;

    internal TextureArchiveReferenceSnapshot(
        IReadOnlyList<IReadOnlyDictionary<uint, TextureNative_0015>> archiveMaps)
    {
        this.archiveMaps = archiveMaps ?? [];
        int count = 0;
        for (int i = 0; i < this.archiveMaps.Count; i++)
            count += this.archiveMaps[i].Count;
        totalTextureCount = count;
    }

    public int Count => totalTextureCount;
    internal IReadOnlyList<IReadOnlyDictionary<uint, TextureNative_0015>> ArchiveMaps => archiveMaps;
}

public sealed class TextureTxdExportSnapshot
{
    private readonly IReadOnlyList<TextureNative_0015> textures;
    private readonly IReadOnlyList<string> warnings;

    internal TextureTxdExportSnapshot(
        IReadOnlyList<TextureNative_0015> textures,
        int fileVersion,
        IReadOnlyList<string> warnings)
    {
        this.textures = textures ?? [];
        FileVersion = fileVersion;
        this.warnings = warnings ?? [];
    }

    public int Count => textures.Count;
    public int FileVersion { get; }
    public IReadOnlyList<string> Warnings => warnings;
    internal IReadOnlyList<TextureNative_0015> Textures => textures;
}

public static class TextureConverter
{
    private readonly record struct NamedTexture(string Name, TextureNative_0015 Native);
    private readonly record struct DecodedTexture(int Width, int Height, byte[][] Mipmaps);

    public static void SetupTextureDisplay(
        IEnumerable<AssetRWTX> assets,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null)
    {
        displaySink ??= ArchiveHostDefaults.Current.Display;
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        displaySink.BeginTextureUpdates();
        try
        {
            foreach (var rwtx in assets)
                EnableTextureForDisplay(rwtx, displaySink, promptService);
        }
        finally
        {
            displaySink.EndTextureUpdates();
        }
    }

    public static bool TryDecodeTextureForDisplay(
        AssetRWTX rwtx,
        out PreDecodedTexture preDecoded,
        out TextureDecodeError error)
    {
        ArgumentNullException.ThrowIfNull(rwtx);

        try
        {
            var texture = new NamedTexture(DisplayTextureName(rwtx.assetName, out _), rwtx.Native);
            var decoded = DecodeNative(texture.Native, true);
            if (!decoded.HasValue)
                DecodeFallback([texture], true, (_, value) => decoded = value);
            if (!decoded.HasValue)
                throw new InvalidDataException($"Unable to decode texture '{texture.Name}'.");

            preDecoded = new PreDecodedTexture(
                rwtx.assetID,
                rwtx.assetName,
                texture.Name,
                texture.Native.textureNativeStruct,
                decoded.Value.Width,
                decoded.Value.Height,
                decoded.Value.Mipmaps);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            preDecoded = null;
            error = new TextureDecodeError(
                rwtx.assetID,
                rwtx.assetName,
                $"Unable to add {rwtx.assetName} to texture display: {ex.Message}",
                ex);
            return false;
        }
    }

    public static PreDecodedTextureBatch PreDecodeTexturesForDisplay(
        IEnumerable<AssetRWTX> assets,
        CancellationToken cancellationToken = default)
    {
        var decoded = new List<PreDecodedTexture>();
        var errors = new List<TextureDecodeError>();
        try
        {
            if (assets != null)
            {
                foreach (var rwtx in assets)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (rwtx == null)
                        continue;

                    if (TryDecodeTextureForDisplay(rwtx, out var preDecoded, out var error))
                        decoded.Add(preDecoded);
                    else if (error != null)
                        errors.Add(error);
                }
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var texture in decoded)
                texture.ReleaseBuffers();
            decoded.Clear();
            throw;
        }

        return new PreDecodedTextureBatch(decoded, errors);
    }

    public static void UploadPreDecodedTextures(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink = null)
    {
        if (batch == null)
            return;

        displaySink ??= ArchiveHostDefaults.Current.Display;
        displaySink.BeginTextureUpdates();
        try
        {
            UploadPreDecodedTexturesCore(batch, displaySink);
        }
        finally
        {
            batch.ReleaseBuffers();
            displaySink.EndTextureUpdates();
        }
    }

    internal static void UploadPreDecodedTexturesCore(
        PreDecodedTextureBatch batch,
        IArchiveDisplaySink displaySink)
    {
        if (batch == null)
            return;

        foreach (var texture in batch.Textures)
        {
            if (texture.Mipmaps == null)
                continue;

            displaySink.AddTextureMipmaps(
                texture.TextureName,
                texture.TextureNativeStruct,
                texture.Width,
                texture.Height,
                texture.Mipmaps);
            texture.ReleaseBuffers();
        }
    }

    public static void EnableTextureForDisplay(
        AssetRWTX RWTX,
        IArchiveDisplaySink displaySink = null,
        IArchivePromptService promptService = null)
    {
        displaySink ??= ArchiveHostDefaults.Current.Display;
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        if (TryDecodeTextureForDisplay(RWTX, out var preDecoded, out var error))
        {
            try
            {
                displaySink.AddTextureMipmaps(
                    preDecoded.TextureName,
                    preDecoded.TextureNativeStruct,
                    preDecoded.Width,
                    preDecoded.Height,
                    preDecoded.Mipmaps);
            }
            catch (Exception ex)
            {
                promptService.ShowMessage($"Unable to add {RWTX.assetName} to texture display: {ex.Message}");
            }
            finally
            {
                preDecoded.ReleaseBuffers();
            }
        }
        else if (error != null)
        {
            promptService.ShowMessage(error.Message);
        }
    }

    private static string DisplayTextureName(string name, out bool isRw3)
    {
        isRw3 = name.EndsWith(".RW3");
        if (name.Length == 31 && !isRw3)
        {
            if (name.EndsWith(".RW"))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 3);
            }
            if (name.EndsWith(".R"))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 2);
            }
            if (name.EndsWith("."))
            {
                isRw3 = true;
                return name.Substring(0, name.Length - 1);
            }
        }
        return isRw3 ? name.Substring(0, name.Length - 4) : name;
    }
    
    public static TextureTxdExportSnapshot CaptureTxdExportSnapshot(IEnumerable<AssetRWTX> assets)
    {
        List<TextureNative_0015> textNativeList = new List<TextureNative_0015>();
        List<string> warnings = new List<string>();
        int fileVersion = 0;

        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset == null)
                    continue;

                try
                {
                    var natives = asset.Natives ?? throw new InvalidDataException("Texture asset has no native entries.");
                    foreach (var native in natives)
                    {
                        var texture = CloneTexture(native);
                        fileVersion = texture.renderWareVersion;
                        texture.textureNativeStruct.textureName = DisplayTextureName(asset.assetName, out bool isRw3);
                        if (isRw3)
                            texture.textureNativeStruct.textureName += ".RW3";
                        textNativeList.Add(texture);
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to add {asset.assetName} to TXD archive: {ex.Message}");
                }
            }
        }

        return new TextureTxdExportSnapshot(textNativeList, fileVersion, warnings);
    }

    public static void ExportTXD(IEnumerable<AssetRWTX> assets, string fileName, IArchivePromptService promptService = null)
    {
        var snapshot = CaptureTxdExportSnapshot(assets);
        ExportTXD(snapshot, fileName, promptService);
    }

    public static void ExportTXD(TextureTxdExportSnapshot snapshot, string fileName, IArchivePromptService promptService = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        promptService ??= ArchiveHostDefaults.Current.Prompts;

        foreach (var warning in snapshot.Warnings)
            promptService.ShowMessage(warning);

        var orderedTextures = snapshot.Textures
            .OrderBy(f => f.textureNativeStruct.textureName)
            .ToList();
        TextureDictionary_0016 rws = new TextureDictionary_0016(orderedTextures);

        File.WriteAllBytes(fileName, ReadFileMethods.ExportRenderWareFile(rws, snapshot.FileVersion));
    }

    public static List<AssetRWTX> ImportTXD(string fileName, GameVersion game)
    {
        List<AssetRWTX> assets = new List<AssetRWTX>();

        foreach (RWSection rw in ReadFileMethods.ReadRenderWareFile(fileName))
        {
            if (rw is TextureDictionary_0016 td)
            {
                // For each texture in the dictionary...
                foreach (TextureNative_0015 tn in td.textureNativeList)
                {
                    string textureName = tn.textureNativeStruct.textureName;

                    // Create a new dictionary that has only that texture.
                    byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(tn), tn.renderWareVersion);

                    if (game == GameVersion.N100F)
                        FixTextureForScooby(ref data);

                    // And add the new dictionary as an asset.
                    assets.Add(new AssetRWTX(textureName, data));
                }
            }
        }
        return assets;
    }

    public static Bitmap GetTextureAsBitmap(TextureNative_0015 texture)
    {
        ArgumentNullException.ThrowIfNull(texture);

        var named = new NamedTexture(texture.textureNativeStruct.textureName, texture);
        var decoded = DecodeNative(texture, false);
        if (!decoded.HasValue)
            DecodeFallback([named], false, (_, value) => decoded = value);
        if (!decoded.HasValue)
            throw new InvalidDataException($"Unable to decode texture '{named.Name}'.");
        return CreateBitmap(decoded.Value);
    }

    public static async Task<Bitmap> GetTextureAsBitmapAsync(TextureNative_0015 texture, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texture);
        cancellationToken.ThrowIfCancellationRequested();

        var named = new NamedTexture(texture.textureNativeStruct.textureName, texture);
        var decoded = DecodeNative(texture, false);
        if (!decoded.HasValue)
            await DecodeFallbackAsync([named], false, (_, value) => decoded = value, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!decoded.HasValue)
            throw new InvalidDataException($"Unable to decode texture '{named.Name}'.");
        return CreateBitmap(decoded.Value);
    }

    internal static TextureNative_0015 CloneTexture(TextureNative_0015 texture, bool baseMipOnly = false)
    {
        return TextureNativeCloner.Clone(texture, baseMipOnly);
    }

    private static DecodedTexture? DecodeNative(TextureNative_0015 texture, bool allMipmaps)
    {
        if (allMipmaps)
        {
            var mipmaps = TextureDecoder.DecodeAll(texture, out int width, out int height);
            return mipmaps == null ? null : new DecodedTexture(width, height, mipmaps);
        }
        var pixels = TextureDecoder.DecodeBase(texture, out int baseWidth, out int baseHeight);
        return pixels == null ? null : new DecodedTexture(baseWidth, baseHeight, [pixels]);
    }

    private static void DecodeFallback(List<NamedTexture> fallback, bool allMipmaps, Action<string, DecodedTexture> receive)
    {
        foreach (var group in fallback.GroupBy(t => t.Native.renderWareVersion.Write()))
        {
            var originals = group.ToList();
            var copies = originals.Select((item, index) =>
            {
                var copy = CloneTexture(item.Native);
                copy.textureNativeStruct.textureName = $"ip_{index:X8}";
                return copy;
            }).ToList();
            byte[] txd = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(copies), group.Key);
            ExportTXDExternal(txd, converted =>
            {
                for (int i = 0; i < originals.Count; i++)
                {
                    string convertedName = copies[i].textureNativeStruct.textureName;
                    if (!converted.TryGetValue(convertedName, out var native))
                        throw new InvalidDataException($"External conversion did not produce texture '{originals[i].Name}'.");
                    var texture = DecodeNative(native, allMipmaps);
                    if (!texture.HasValue)
                        throw new InvalidDataException($"Unable to decode converted PC texture '{originals[i].Name}'.");
                    receive(originals[i].Name, texture.Value);
                }
            });
        }
    }

    private static async Task DecodeFallbackAsync(
        List<NamedTexture> fallback,
        bool allMipmaps,
        Action<string, DecodedTexture> receive,
        CancellationToken cancellationToken)
    {
        foreach (var group in fallback.GroupBy(t => t.Native.renderWareVersion.Write()))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var originals = group.ToList();
            var copies = originals.Select((item, index) =>
            {
                var copy = CloneTexture(item.Native);
                copy.textureNativeStruct.textureName = $"ip_{index:X8}";
                return copy;
            }).ToList();
            byte[] txd = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(copies), group.Key);
            await ExportTXDExternalAsync(txd, converted =>
            {
                for (int i = 0; i < originals.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string convertedName = copies[i].textureNativeStruct.textureName;
                    if (!converted.TryGetValue(convertedName, out var native))
                        throw new InvalidDataException($"External conversion did not produce texture '{originals[i].Name}'.");
                    var texture = DecodeNative(native, allMipmaps);
                    if (!texture.HasValue)
                        throw new InvalidDataException($"Unable to decode converted PC texture '{originals[i].Name}'.");
                    receive(originals[i].Name, texture.Value);
                }
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Bitmap CreateBitmap(DecodedTexture texture)
    {
        int width = texture.Width, height = texture.Height;
        byte[] pixels = texture.Mipmaps[0];

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * width * 4, IntPtr.Add(data.Scan0, y * data.Stride), width * 4);
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void ExportTXDExternal(byte[] txdFile, Action<Dictionary<string, TextureNative_0015>> receive)
    {
        ConverterLock.Wait();
        try
        {
            if (!Directory.Exists(tempPcTxdsDir))
                Directory.CreateDirectory(tempPcTxdsDir);
            if (!Directory.Exists(tempGcTxdsDir))
                Directory.CreateDirectory(tempGcTxdsDir);

            var converted = new Dictionary<string, TextureNative_0015>();
            try
            {
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
                File.WriteAllBytes(pathToGcTXD, txdFile);
                PerformTXDDecodingExternalUnlocked();
                if (!File.Exists(pathToPcTXD))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");
                foreach (RWSection rw in ReadFileMethods.ReadRenderWareFile(pathToPcTXD))
                    if (rw is TextureDictionary_0016 td)
                        foreach (TextureNative_0015 tn in td.textureNativeList)
                        {
                            converted.TryAdd(tn.textureNativeStruct.textureName, tn);
                        }
                receive(converted);
            }
            finally
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
            }
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    private static async Task ExportTXDExternalAsync(
        byte[] txdFile,
        Action<Dictionary<string, TextureNative_0015>> receive,
        CancellationToken cancellationToken)
    {
        await ConverterLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(tempPcTxdsDir))
                Directory.CreateDirectory(tempPcTxdsDir);
            if (!Directory.Exists(tempGcTxdsDir))
                Directory.CreateDirectory(tempGcTxdsDir);

            var converted = new Dictionary<string, TextureNative_0015>();
            try
            {
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
                await File.WriteAllBytesAsync(pathToGcTXD, txdFile, cancellationToken).ConfigureAwait(false);
                await PerformTXDDecodingExternalAsyncUnlocked(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!File.Exists(pathToPcTXD))
                    throw new InvalidDataException("External texture conversion did not produce an output dictionary.");
                foreach (RWSection rw in ReadFileMethods.ReadRenderWareFile(pathToPcTXD))
                    if (rw is TextureDictionary_0016 td)
                        foreach (TextureNative_0015 tn in td.textureNativeList)
                        {
                            converted.TryAdd(tn.textureNativeStruct.textureName, tn);
                        }
                receive(converted);
            }
            finally
            {
                if (File.Exists(pathToGcTXD))
                    File.Delete(pathToGcTXD);
                if (File.Exists(pathToPcTXD))
                    File.Delete(pathToPcTXD);
            }
        }
        finally
        {
            ConverterLock.Release();
        }
    }

    public static List<(string, Bitmap)> GetTexturesAsBitmaps(IEnumerable<AssetRWTX> assets)
    {
        var textures = assets.Select(asset => new NamedTexture(asset.assetName, asset.Native)).ToList();
        return CreateBitmaps(textures).Select(b => (b.Key, b.Value)).ToList();
    }

    public static Dictionary<string, Bitmap> GetTexturesAsBitmaps(Archive archive, string[] textureNames)
    {
        return CreateBitmaps(FindTextures(archive, textureNames));
    }

    private static List<NamedTexture> FindTextures(Archive archive, string[] textureNames)
    {
        List<NamedTexture> textures = new List<NamedTexture>();

        foreach (string t in textureNames)
        {
            AssetRWTX RWTX;

            uint assetID = new AssetID(t + ".RW3");
            if (archive.TryGetAsset(assetID, out Asset asset) && asset is AssetRWTX rWTX1)
                RWTX = rWTX1;
            else
            {
                assetID = new AssetID(t);
                if (archive.TryGetAsset(assetID, out asset) && asset is AssetRWTX rWTX2)
                    RWTX = rWTX2;
                else
                    continue;
            }

            textures.Add(new NamedTexture(t, RWTX.Native));
        }
        return textures;
    }

    private static Dictionary<string, Bitmap> CreateBitmaps(List<NamedTexture> textures)
    {
        var result = new Dictionary<string, Bitmap>();
        try
        {
            var names = new HashSet<string>();
            var fallback = new List<NamedTexture>();
            foreach (var texture in textures)
            {
                if (!names.Add(texture.Name))
                    continue;
                var decoded = DecodeNative(texture.Native, false);
                if (decoded.HasValue)
                    result.Add(texture.Name, CreateBitmap(decoded.Value));
                else
                    fallback.Add(texture);
            }
            DecodeFallback(fallback, false, (name, texture) => result.Add(name, CreateBitmap(texture)));
            return result;
        }
        catch
        {
            foreach (var bitmap in result.Values)
                bitmap.Dispose();
            throw;
        }
    }

    private readonly record struct TextureLookupKey(string Name, uint Rw3Id, uint PlainId);

    private static TextureLookupKey[] PrecomputeTextureLookupKeys(IEnumerable<string> textureNames)
    {
        var seen = new HashSet<string>();
        var keys = new List<TextureLookupKey>();
        foreach (string name in textureNames)
        {
            if (name == null || !seen.Add(name))
                continue;

            keys.Add(new TextureLookupKey(name, new AssetID(name + ".RW3"), new AssetID(name)));
        }

        return keys.ToArray();
    }

    public static TexturePngExportSnapshot CapturePngExportSnapshot(IEnumerable<AssetRWTX> assets)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset == null)
                    continue;

                try
                {
                    var cloned = CloneTexture(asset.Native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(asset.assetName, cloned));
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {asset.assetName}: {ex.Message}");
                }
            }
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public static TexturePngExportSnapshot CapturePngExportSnapshot(
        IEnumerable<Archive> archives,
        IEnumerable<string> textureNames)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (archives == null || textureNames == null)
            return new TexturePngExportSnapshot(entries, warnings);

        TextureLookupKey[] keys = PrecomputeTextureLookupKeys(textureNames);
        if (keys.Length == 0)
            return new TexturePngExportSnapshot(entries, warnings);

        bool[] resolved = new bool[keys.Length];
        int remaining = keys.Length;

        foreach (var archive in archives)
        {
            if (archive == null)
                continue;

            for (int i = 0; i < keys.Length; i++)
            {
                if (resolved[i])
                    continue;

                TextureLookupKey key = keys[i];
                AssetRWTX rwtx;
                if (archive.TryGetAsset(key.Rw3Id, out Asset asset) && asset is AssetRWTX rwtx1)
                    rwtx = rwtx1;
                else if (archive.TryGetAsset(key.PlainId, out asset) && asset is AssetRWTX rwtx2)
                    rwtx = rwtx2;
                else
                    continue;

                try
                {
                    var cloned = CloneTexture(rwtx.Native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(key.Name, cloned));
                    resolved[i] = true;
                    if (--remaining == 0)
                        break;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {key.Name}: {ex.Message}");
                }
            }

            if (remaining == 0)
                break;
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public static TextureArchiveReferenceSnapshot CaptureArchiveTextureReferences(IEnumerable<Archive> archives)
    {
        var archiveMaps = new List<IReadOnlyDictionary<uint, TextureNative_0015>>();

        if (archives != null)
        {
            foreach (var archive in archives)
            {
                if (archive == null)
                    continue;

                var map = new Dictionary<uint, TextureNative_0015>();
                foreach (var asset in archive.Assets)
                {
                    if (asset is AssetRWTX rwtx && rwtx.Native != null)
                        map.TryAdd(rwtx.assetID, rwtx.Native);
                }

                if (map.Count > 0)
                    archiveMaps.Add(map);
            }
        }

        return new TextureArchiveReferenceSnapshot(archiveMaps);
    }

    public static TexturePngExportSnapshot CapturePngExportSnapshot(
        TextureArchiveReferenceSnapshot archiveTextures,
        IEnumerable<string> textureNames,
        CancellationToken cancellationToken = default)
    {
        var entries = new List<TexturePngExportEntry>();
        var warnings = new List<string>();

        if (archiveTextures == null || archiveTextures.Count == 0 || textureNames == null)
            return new TexturePngExportSnapshot(entries, warnings);

        TextureLookupKey[] keys = PrecomputeTextureLookupKeys(textureNames);
        if (keys.Length == 0)
            return new TexturePngExportSnapshot(entries, warnings);

        bool[] resolved = new bool[keys.Length];
        int remaining = keys.Length;

        foreach (var archiveMap in archiveTextures.ArchiveMaps)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (int i = 0; i < keys.Length; i++)
            {
                if (resolved[i])
                    continue;

                cancellationToken.ThrowIfCancellationRequested();

                TextureLookupKey key = keys[i];
                if (!archiveMap.TryGetValue(key.Rw3Id, out TextureNative_0015 native) &&
                    !archiveMap.TryGetValue(key.PlainId, out native))
                    continue;

                try
                {
                    var cloned = CloneTexture(native, baseMipOnly: true);
                    entries.Add(new TexturePngExportEntry(key.Name, cloned));
                    resolved[i] = true;
                    if (--remaining == 0)
                        break;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Unable to export texture {key.Name}: {ex.Message}");
                }
            }

            if (remaining == 0)
                break;
        }

        return new TexturePngExportSnapshot(entries, warnings);
    }

    public static void ExportTexturesAsPng(
        TexturePngExportSnapshot snapshot,
        string folder,
        IProgress<IndustrialPark.Async.OperationProgress> progress = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var textures = snapshot.Entries.Select(entry => new NamedTexture(entry.Name, entry.Native)).ToList();
        ExportTexturesAsPng(textures, folder, progress, cancellationToken);
    }

    public static void ExportTexturesAsPng(IEnumerable<AssetRWTX> assets, string folder) =>
        ExportTexturesAsPng(assets.Select(asset => new NamedTexture(asset.assetName, asset.Native)), folder);

    public static void ExportTexturesAsPng(IEnumerable<Archive> archives, string[] textureNames, string folder) =>
        ExportTexturesAsPng(archives, textureNames, folder, progress: null, cancellationToken: default);

    public static void ExportTexturesAsPng(
        IEnumerable<Archive> archives,
        string[] textureNames,
        string folder,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        System.Threading.CancellationToken cancellationToken)
    {
        var textures = new List<NamedTexture>();
        foreach (var archive in archives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var texture in FindTextures(archive, textureNames))
                textures.Add(texture);
        }
        ExportTexturesAsPng(textures, folder, progress, cancellationToken);
    }

    public static void ExportTexturesAsPng(
        IEnumerable<AssetRWTX> assets,
        string folder,
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        System.Threading.CancellationToken cancellationToken) =>
        ExportTexturesAsPng(
            assets.Select(asset => new NamedTexture(asset.assetName, asset.Native)).ToList(),
            folder,
            progress,
            cancellationToken);

    private static void ExportTexturesAsPng(
        IEnumerable<NamedTexture> textures,
        string folder,
        IProgress<IndustrialPark.Async.OperationProgress> progress = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        var textureList = textures as IList<NamedTexture> ?? textures.ToList();
        int total = textureList.Count;
        int completed = 0;

        var names = new HashSet<string>();
        var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fallback = new List<NamedTexture>();
        foreach (var texture in textureList)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!names.Add(texture.Name))
            {
                completed++;
                progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, texture.Name));
                continue;
            }
            var decoded = DecodeNative(texture.Native, false);
            if (decoded.HasValue)
            {
                SavePng(texture.Name, decoded.Value, folder, usedFileNames);
                completed++;
                progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, texture.Name));
            }
            else
            {
                fallback.Add(texture);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (fallback.Count > 0)
        {
            DecodeFallback(fallback, false, (name, texture) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                SavePng(name, texture, folder, usedFileNames);
                completed++;
                progress?.Report(IndustrialPark.Async.OperationProgress.Create(completed, total, name));
            });
        }
    }

    private static void SavePng(string name, DecodedTexture texture, string folder, ISet<string> usedFileNames = null)
    {
        using var bitmap = CreateBitmap(texture);
        string destinationPath = usedFileNames != null
            ? ExportPathSanitizer.CombineSafeUniquePath(folder, name, usedFileNames, ".png")
            : ExportPathSanitizer.CombineSafePath(folder, name, ".png");
        bitmap.Save(destinationPath, ImageFormat.Png);
    }
}
