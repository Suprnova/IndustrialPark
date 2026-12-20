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

namespace IndustrialPark.Archives;

internal readonly record struct NamedTexture(string Name, TextureNative_0015 Native);

internal readonly record struct DecodedTexture(int Width, int Height, byte[][] Mipmaps);

public sealed class TextureBitmapDecoder
{
    public static TextureBitmapDecoder Default { get; } = new TextureBitmapDecoder(ExternalTxdConverter.Default);

    private readonly IExternalTxdConverter converter;

    public TextureBitmapDecoder(IExternalTxdConverter converter)
    {
        this.converter = converter ?? throw new ArgumentNullException(nameof(converter));
    }

    public Bitmap GetTextureAsBitmap(TextureNative_0015 texture)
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

    public async Task<Bitmap> GetTextureAsBitmapAsync(TextureNative_0015 texture, CancellationToken cancellationToken = default)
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

    public List<(string, Bitmap)> GetTexturesAsBitmaps(IEnumerable<AssetRWTX> assets)
    {
        var textures = assets.Select(asset => new NamedTexture(asset.assetName, asset.Native)).ToList();
        return CreateBitmaps(textures).Select(b => (b.Key, b.Value)).ToList();
    }

    public Dictionary<string, Bitmap> GetTexturesAsBitmaps(Archive archive, string[] textureNames) =>
        CreateBitmaps(FindTextures(archive, textureNames));

    internal DecodedTexture? DecodeNative(TextureNative_0015 texture, bool allMipmaps)
    {
        if (allMipmaps)
        {
            var mipmaps = TextureDecoder.DecodeAll(texture, out int width, out int height);
            return mipmaps == null ? null : new DecodedTexture(width, height, mipmaps);
        }

        var pixels = TextureDecoder.DecodeBase(texture, out int baseWidth, out int baseHeight);
        return pixels == null ? null : new DecodedTexture(baseWidth, baseHeight, [pixels]);
    }

    internal void DecodeFallback(List<NamedTexture> fallback, bool allMipmaps, Action<string, DecodedTexture> receive)
    {
        DecodeFallback(
            fallback,
            allMipmaps,
            (index, texture) => receive(fallback[index].Name, texture),
            default);
    }

    internal void DecodeFallback(
        List<NamedTexture> fallback,
        bool allMipmaps,
        Action<int, DecodedTexture> receive,
        CancellationToken cancellationToken)
    {
        if (fallback == null || fallback.Count == 0)
            return;

        foreach (var group in fallback
            .Select((item, index) => (Item: item, Index: index))
            .GroupBy(entry => entry.Item.Native.renderWareVersion.Write()))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entries = group.ToList();
            var originals = entries.Select(entry => entry.Item).ToList();
            var copies = CloneWithSyntheticNames(originals);
            byte[] txd = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(copies), group.Key);
            byte[] convertedBytes = converter.ConvertTxdBytes(
                txd,
                compress: false,
                generateMipmaps: false,
                customOutput: null,
                inputIsPcDir: false,
                waitMilliseconds: 60000);

            var converted = ReadConvertedDictionary(convertedBytes);
            DeliverConvertedTextures(
                originals,
                copies,
                converted,
                allMipmaps,
                (groupIndex, texture) => receive(entries[groupIndex].Index, texture),
                cancellationToken);
        }
    }

    internal async Task DecodeFallbackAsync(
        List<NamedTexture> fallback,
        bool allMipmaps,
        Action<string, DecodedTexture> receive,
        CancellationToken cancellationToken)
    {
        foreach (var group in fallback.GroupBy(t => t.Native.renderWareVersion.Write()))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var originals = group.ToList();
            var copies = CloneWithSyntheticNames(originals);
            byte[] txd = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(copies), group.Key);
            byte[] convertedBytes = await converter.ConvertTxdBytesAsync(
                txd,
                compress: false,
                generateMipmaps: false,
                customOutput: null,
                inputIsPcDir: false,
                waitMilliseconds: 60000,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var converted = ReadConvertedDictionary(convertedBytes);
            DeliverConvertedTextures(
                originals,
                copies,
                converted,
                allMipmaps,
                (groupIndex, texture) => receive(originals[groupIndex].Name, texture),
                cancellationToken);
        }
    }

    internal static Bitmap CreateBitmap(DecodedTexture texture)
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

    internal static List<NamedTexture> FindTextures(Archive archive, string[] textureNames)
    {
        var textures = new List<NamedTexture>();

        foreach (string t in textureNames)
        {
            AssetRWTX rwtx;

            uint assetID = new AssetID(t + ".RW3");
            if (archive.TryGetAsset(assetID, out Asset asset) && asset is AssetRWTX rwtx1)
                rwtx = rwtx1;
            else
            {
                assetID = new AssetID(t);
                if (archive.TryGetAsset(assetID, out asset) && asset is AssetRWTX rwtx2)
                    rwtx = rwtx2;
                else
                    continue;
            }

            textures.Add(new NamedTexture(t, rwtx.Native));
        }

        return textures;
    }

    private Dictionary<string, Bitmap> CreateBitmaps(List<NamedTexture> textures)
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

    private static List<TextureNative_0015> CloneWithSyntheticNames(List<NamedTexture> originals) =>
        originals.Select((item, index) =>
        {
            var copy = TextureNativeCloner.Clone(item.Native);
            copy.textureNativeStruct.textureName = $"ip_{index:X8}";
            return copy;
        }).ToList();

    private static Dictionary<string, TextureNative_0015> ReadConvertedDictionary(byte[] convertedBytes)
    {
        var converted = new Dictionary<string, TextureNative_0015>();
        foreach (RWSection rw in ReadFileMethods.ReadRenderWareFile(convertedBytes))
            if (rw is TextureDictionary_0016 td)
                foreach (TextureNative_0015 tn in td.textureNativeList)
                    converted.TryAdd(tn.textureNativeStruct.textureName, tn);
        return converted;
    }

    private void DeliverConvertedTextures(
        List<NamedTexture> originals,
        List<TextureNative_0015> copies,
        Dictionary<string, TextureNative_0015> converted,
        bool allMipmaps,
        Action<int, DecodedTexture> receive,
        CancellationToken cancellationToken)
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
            receive(i, texture.Value);
        }
    }
}
