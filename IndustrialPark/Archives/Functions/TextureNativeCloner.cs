using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Archives;

/// <summary>
/// Directly clones <see cref="TextureNative_0015"/> graphs in managed memory without
/// serializing and reparsing RenderWare binary payloads.
/// </summary>
internal static class TextureNativeCloner
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "MemberwiseClone")]
    private static extern object MemberwiseClone(object instance);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "totalMipMapDataSize")]
    private static extern ref int TotalMipMapDataSizeRef(TextureNativeStruct_0001 instance);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "textureNameRaw")]
    private static extern ref byte[] TextureNameRawRef(TextureNativeStruct_0001 instance);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "alphaNameRaw")]
    private static extern ref byte[] AlphaNameRawRef(TextureNativeStruct_0001 instance);

    public static TextureNative_0015 Clone(TextureNative_0015 source, bool baseMipOnly = false)
    {
        ArgumentNullException.ThrowIfNull(source);

        var clone = (TextureNative_0015)MemberwiseClone(source);
        clone.textureNativeStruct = CloneStruct(source.textureNativeStruct, baseMipOnly);
        clone.PS2RasterFormat = ClonePs2RasterFormat(source.PS2RasterFormat);
        clone.textureNativeExtension = CloneExtension(source.textureNativeExtension);
        return clone;
    }

    public static TextureNativeStruct_0001 CloneStruct(TextureNativeStruct_0001 source, bool baseMipOnly = false)
    {
        if (source == null)
            return null;

        var clone = (TextureNativeStruct_0001)MemberwiseClone(source);
        TextureNameRawRef(clone) = CloneBytes(TextureNameRawRef(source));
        AlphaNameRawRef(clone) = CloneBytes(AlphaNameRawRef(source));
        clone.palette = CloneColors(source.palette);
        clone.gameCubePalette = CloneBytes(source.gameCubePalette);

        if (source.mipMaps == null)
        {
            clone.mipMaps = null;
        }
        else if (source.mipMaps.Length == 0)
        {
            clone.mipMaps = Array.Empty<MipMapEntry>();
        }
        else if (baseMipOnly && TextureDecoder.CanDecode(source))
        {
            MipMapEntry baseMip = source.mipMaps[0];
            clone.mipMaps = [new MipMapEntry(baseMip.dataSize, CloneBytes(baseMip.data))];
            clone.mipMapCount = 1;
            TotalMipMapDataSizeRef(clone) = baseMip.dataSize;
        }
        else
        {
            var mipMaps = new MipMapEntry[source.mipMaps.Length];
            for (int i = 0; i < source.mipMaps.Length; i++)
            {
                MipMapEntry entry = source.mipMaps[i];
                mipMaps[i] = new MipMapEntry(entry.dataSize, CloneBytes(entry.data));
            }

            clone.mipMaps = mipMaps;
        }

        return clone;
    }

    public static Ps2TextureRasterFormatStruct_0001 ClonePs2RasterFormat(Ps2TextureRasterFormatStruct_0001 source)
    {
        if (source == null)
            return null;

        var clone = (Ps2TextureRasterFormatStruct_0001)MemberwiseClone(source);
        clone.sectionData = CloneBytes(source.sectionData);
        return clone;
    }

    public static Extension_0003 CloneExtension(Extension_0003 source)
    {
        if (source == null)
            return null;

        if (source.extensionSectionList == null || source.extensionSectionList.Length == 0)
        {
            var clone = (Extension_0003)MemberwiseClone(source);
            clone.extensionSectionList = source.extensionSectionList == null
                ? null
                : Array.Empty<RWSection>();
            return clone;
        }

        byte[] bytes = source.GetBytes(source.renderWareVersion);
        using var reader = new BinaryReader(new MemoryStream(bytes));
        _ = (Section)reader.ReadInt32();
        return new Extension_0003(reader);
    }

    private static byte[] CloneBytes(byte[] source)
    {
        if (source == null)
            return null;
        if (source.Length == 0)
            return Array.Empty<byte>();

        byte[] copy = GC.AllocateUninitializedArray<byte>(source.Length);
        Buffer.BlockCopy(source, 0, copy, 0, source.Length);
        return copy;
    }

    private static Color[] CloneColors(Color[] source)
    {
        if (source == null)
            return null;
        if (source.Length == 0)
            return Array.Empty<Color>();

        var copy = new Color[source.Length];
        Array.Copy(source, copy, source.Length);
        return copy;
    }
}
