using RenderWareFile.Sections;
using System;
using System.Collections.Generic;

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

internal readonly record struct TexturePngReferenceEntry(
    string AssetName,
    TextureNative_0015 Native,
    string CaptureError = null);

public sealed class TexturePngReferenceSnapshot
{
    private readonly IReadOnlyList<TexturePngReferenceEntry> entries;

    internal TexturePngReferenceSnapshot(IReadOnlyList<TexturePngReferenceEntry> entries)
    {
        this.entries = entries ?? [];
    }

    public int Count => entries.Count;
    internal IReadOnlyList<TexturePngReferenceEntry> Entries => entries;
}

internal readonly record struct TextureArchiveReferenceEntry(
    TextureNative_0015 Native,
    string CaptureError = null);

public sealed class TextureArchiveReferenceSnapshot
{
    private readonly IReadOnlyList<IReadOnlyDictionary<uint, TextureArchiveReferenceEntry>> archiveMaps;
    private readonly int totalTextureCount;

    internal TextureArchiveReferenceSnapshot(
        IReadOnlyList<IReadOnlyDictionary<uint, TextureArchiveReferenceEntry>> archiveMaps)
    {
        this.archiveMaps = archiveMaps ?? [];
        int count = 0;
        for (int i = 0; i < this.archiveMaps.Count; i++)
            count += this.archiveMaps[i].Count;
        totalTextureCount = count;
    }

    public int Count => totalTextureCount;
    internal IReadOnlyList<IReadOnlyDictionary<uint, TextureArchiveReferenceEntry>> ArchiveMaps => archiveMaps;
}

internal readonly record struct TextureTxdReferenceEntry(
    string AssetName,
    IReadOnlyList<TextureNative_0015> Natives,
    string CaptureError = null);

public sealed class TextureTxdReferenceSnapshot
{
    private readonly IReadOnlyList<TextureTxdReferenceEntry> entries;

    internal TextureTxdReferenceSnapshot(IReadOnlyList<TextureTxdReferenceEntry> entries)
    {
        this.entries = entries ?? [];
    }

    public int Count => entries.Count;
    internal IReadOnlyList<TextureTxdReferenceEntry> Entries => entries;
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
