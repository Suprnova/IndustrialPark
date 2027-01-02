using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace IndustrialParkTest.Rendering;

public class TextureConverterSnapshotTests
{
    private static readonly RWVersion Rw3500 = new(3, 5, 0, 0);

    private static GenericSection CreateGenericSection(Section section, byte[] payload)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        writer.Write(payload.Length);
        writer.Write(Rw3500.Write());
        writer.Write(payload);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        return new GenericSection(reader, section);
    }

    private static TextureNative_0015 ParseSingleTexture(TextureNative_0015 source, RWVersion version)
    {
        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(source), version);
        RWSection[] sections = ReadFileMethods.ReadRenderWareFile(txdBytes);
        var dictionary = Assert.IsType<TextureDictionary_0016>(Assert.Single(sections));
        return Assert.Single(dictionary.textureNativeList);
    }

    private static TextureNative_0015 CreateMultiMipPcTexture(
        string name,
        TexturePlatformID platform = TexturePlatformID.PCD3D8,
        int width = 8,
        int height = 8,
        bool includePalette = false,
        bool includeNonEmptyExtension = false,
        byte seed = 1)
    {
        int mipCount = 1 + (int)Math.Log(Math.Max(width, height), 2);
        var mipMaps = new MipMapEntry[mipCount];
        for (int i = 0; i < mipCount; i++)
        {
            int w = Math.Max(1, width >> i);
            int h = Math.Max(1, height >> i);
            int size = includePalette ? w * h : w * h * 4;
            var data = new byte[size];
            for (int b = 0; b < data.Length; b++)
                data[b] = (byte)((seed + i * 31 + b * 7) & 0xFF);
            mipMaps[i] = new MipMapEntry(size, data);
        }

        Color[] palette = null;
        if (includePalette)
        {
            palette = new Color[256];
            for (int i = 0; i < palette.Length; i++)
                palette[i] = new Color((byte)((i + seed) & 0xFF), (byte)((i * 3) & 0xFF), (byte)((i * 5) & 0xFF), 255);
        }

        var textureStruct = new TextureNativeStruct_0001
        {
            platformType = platform,
            filterMode = TextureFilterMode.FILTERLINEARMIPLINEAR,
            addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
            addressModeV = TextureAddressMode.TEXTUREADDRESSMIRROR,
            textureName = name,
            alphaName = name + "_a",
            rasterFormatFlags = includePalette
                ? TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_PAL8 | TextureRasterFormat.RASTER_MIPMAP
                : TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_MIPMAP,
            hasAlpha = true,
            d3dFormat = platform == TexturePlatformID.PCD3D9 ? 21u : 1u,
            width = (short)width,
            height = (short)height,
            bitDepth = (byte)(includePalette ? 8 : 32),
            mipMapCount = (byte)mipCount,
            type = 4,
            compression = 0,
            palette = palette,
            mipMaps = mipMaps
        };

        Extension_0003 extension = includeNonEmptyExtension
            ? new Extension_0003([CreateGenericSection(Section.SkyMipmapVal, [0x01, 0x02, 0x03, 0x04])])
            : new Extension_0003();

        var native = new TextureNative_0015
        {
            textureNativeStruct = textureStruct,
            textureNativeExtension = extension
        };

        return ParseSingleTexture(native, Rw3500);
    }

    private static TextureNative_0015 CreateXboxTexture(string name, byte compression = 0, bool includePalette = false)
    {
        MipMapEntry[] mipMaps;
        if (compression == 12 || compression == 13 || compression == 16)
        {
            int blockBytes = compression == 12 ? 8 : 16;
            mipMaps =
            [
                new MipMapEntry(4 * blockBytes, Enumerable.Range(0, 4 * blockBytes).Select(i => (byte)(i + 11)).ToArray()),
                new MipMapEntry(blockBytes, Enumerable.Range(0, blockBytes).Select(i => (byte)(i + 77)).ToArray())
            ];
        }
        else
        {
            int mip0Size = includePalette ? 64 : 256;
            int mip1Size = includePalette ? 16 : 64;
            mipMaps =
            [
                new MipMapEntry(mip0Size, Enumerable.Range(0, mip0Size).Select(i => (byte)(i + 3)).ToArray()),
                new MipMapEntry(mip1Size, Enumerable.Range(0, mip1Size).Select(i => (byte)(i + 19)).ToArray())
            ];
        }

        Color[] palette = null;
        if (includePalette)
        {
            palette = new Color[256];
            for (int i = 0; i < 256; i++)
                palette[i] = new Color((byte)i, (byte)(255 - i), (byte)((i * 7) & 0xFF), 255);
        }

        var textureStruct = new TextureNativeStruct_0001
        {
            platformType = TexturePlatformID.Xbox,
            filterMode = TextureFilterMode.FILTERLINEAR,
            addressModeU = TextureAddressMode.TEXTUREADDRESSCLAMP,
            addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
            textureName = name,
            alphaName = "",
            rasterFormatFlags = includePalette
                ? TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_PAL8 | TextureRasterFormat.RASTER_MIPMAP
                : TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_MIPMAP,
            hasAlpha = true,
            width = 8,
            height = 8,
            bitDepth = (byte)(includePalette ? 8 : 32),
            mipMapCount = (byte)mipMaps.Length,
            type = 4,
            compression = compression,
            palette = palette,
            mipMaps = mipMaps
        };

        var native = new TextureNative_0015
        {
            textureNativeStruct = textureStruct,
            textureNativeExtension = new Extension_0003()
        };

        return ParseSingleTexture(native, Rw3500);
    }

    private static TextureNative_0015 CreateGameCubeTexture(string name, byte gxType = 0x9, bool includePalette = true)
    {
        // GX CI8 (0x9) has 8x4 blocks of 32 bytes; 8x8 => 2 blocks = 64 bytes, 4x4 => 1 block = 32 bytes.
        var mip0 = Enumerable.Range(0, 64).Select(i => (byte)(i * 3 + 5)).ToArray();
        var mip1 = Enumerable.Range(0, 32).Select(i => (byte)(i * 5 + 9)).ToArray();
        byte[] gcPalette = includePalette
            ? Enumerable.Range(0, 512).Select(i => (byte)(i & 0xFF)).ToArray()
            : null;

        var textureStruct = new TextureNativeStruct_0001
        {
            platformType = TexturePlatformID.GameCube,
            filterMode = TextureFilterMode.FILTERLINEARMIPLINEAR,
            addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
            addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
            maxAniso = 2,
            biasClamp = 1,
            edgeLod = 1,
            lodBias = -0.5f,
            textureName = name,
            alphaName = "",
            rasterFormatFlags = includePalette
                ? TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_PAL8 | TextureRasterFormat.RASTER_MIPMAP
                : TextureRasterFormat.RASTER_C8888 | TextureRasterFormat.RASTER_MIPMAP,
            width = 8,
            height = 8,
            bitDepth = (byte)(includePalette ? 8 : 32),
            mipMapCount = 2,
            type = gxType,
            compression = 2,
            unknownGameCube = 0x00010203u,
            gameCubePalette = gcPalette,
            mipMaps =
            [
                new MipMapEntry(mip0.Length, mip0),
                new MipMapEntry(mip1.Length, mip1)
            ]
        };

        var native = new TextureNative_0015
        {
            textureNativeStruct = textureStruct,
            textureNativeExtension = new Extension_0003()
        };

        return ParseSingleTexture(native, Rw3500);
    }

    private static TextureNative_0015 CreatePs2Texture(string name, bool includeNonEmptyExtension = false)
    {
        var header = new byte[96];
        BitConverter.GetBytes(Rw3500.Write()).CopyTo(header, 4);
        using var reader = new BinaryReader(new MemoryStream(header));
        byte[] sectionData = Enumerable.Range(0, 64).Select(i => (byte)(i * 7 + 13)).ToArray();

        var raster = new Ps2TextureRasterFormatStruct_0001(reader)
        {
            Width = 4,
            Height = 4,
            Depth = 32,
            FullRasterFormat = 0x20504,
            TEX0 = 0x1122334455667788UL,
            TEX1 = 0x8877665544332211UL,
            MipTbp1 = 0x0102030405060708UL,
            MipTbp2 = 0x0807060504030201UL,
            gsMipmapDataSize = sectionData.Length,
            gsCLUTDataSize = 0,
            textureMemorySize = 256,
            skyMipmapVal = 0x1234,
            sectionData = sectionData
        };

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PS2,
                filterMode = TextureFilterMode.FILTERLINEAR,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSCLAMP,
                textureName = name,
                alphaName = name + "_a"
            },
            PS2RasterFormat = raster,
            textureNativeExtension = includeNonEmptyExtension
                ? new Extension_0003([CreateGenericSection(Section.SkyMipmapVal, [0xAA, 0xBB, 0xCC, 0xDD])])
                : new Extension_0003()
        };

        return ParseSingleTexture(native, Rw3500);
    }

    private static AssetRWTX CreateAssetFromNative(string assetName, TextureNative_0015 native)
    {
        byte[] data = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), native.renderWareVersion);
        return new AssetRWTX(assetName, data);
    }

    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    [Fact]
    public void Clone_Full_ProducesByteIdenticalGetBytes_AcrossAllPlatformsAndExtensions()
    {
        TextureNative_0015[] textures =
        [
            CreateMultiMipPcTexture("pc_d3d8", TexturePlatformID.PCD3D8, includePalette: true, includeNonEmptyExtension: false),
            CreateMultiMipPcTexture("pc_d3d9", TexturePlatformID.PCD3D9, includePalette: false, includeNonEmptyExtension: true),
            CreateXboxTexture("xbox_pal", compression: 0, includePalette: true),
            CreateXboxTexture("xbox_dxt1", compression: 12, includePalette: false),
            CreateGameCubeTexture("gc_ci8", gxType: 0x9, includePalette: true),
            CreatePs2Texture("ps2_ext", includeNonEmptyExtension: true)
        ];

        foreach (TextureNative_0015 original in textures)
        {
            byte[] originalBytes = original.GetBytes(original.renderWareVersion);
            TextureNative_0015 cloned = TextureNativeCloner.Clone(original, baseMipOnly: false);
            byte[] clonedBytes = cloned.GetBytes(cloned.renderWareVersion);

            Assert.NotSame(original, cloned);
            Assert.NotSame(original.textureNativeStruct, cloned.textureNativeStruct);
            Assert.Equal(originalBytes, clonedBytes);
        }
    }

    [Fact]
    public void Clone_IsolatesMutations_AcrossMipMapsPalettesPs2DataAndExtensions()
    {
        // PC D3D8 with palette + multi-mip
        TextureNative_0015 pc = CreateMultiMipPcTexture("pc_mut", TexturePlatformID.PCD3D8, includePalette: true, includeNonEmptyExtension: true);
        byte[] expectedPcBytes = pc.GetBytes(pc.renderWareVersion);
        TextureNative_0015 pcClone = TextureNativeCloner.Clone(pc, baseMipOnly: false);

        pc.textureNativeStruct.textureName = "changed";
        pc.textureNativeStruct.mipMaps[0].data[0] ^= 0xFF;
        pc.textureNativeStruct.mipMaps[1].data[0] ^= 0xFF;
        pc.textureNativeStruct.palette[0] = new Color(99, 88, 77, 66);
        pc.textureNativeExtension.extensionSectionList = Array.Empty<RWSection>();

        Assert.Equal(expectedPcBytes, pcClone.GetBytes(pcClone.renderWareVersion));

        // GameCube with gameCubePalette
        TextureNative_0015 gc = CreateGameCubeTexture("gc_mut");
        byte[] expectedGcBytes = gc.GetBytes(gc.renderWareVersion);
        TextureNative_0015 gcClone = TextureNativeCloner.Clone(gc, baseMipOnly: false);

        gc.textureNativeStruct.gameCubePalette[0] ^= 0xFF;
        gc.textureNativeStruct.mipMaps[0].data[0] ^= 0xFF;
        Assert.Equal(expectedGcBytes, gcClone.GetBytes(gcClone.renderWareVersion));

        // PS2 with PS2RasterFormat.sectionData
        TextureNative_0015 ps2 = CreatePs2Texture("ps2_mut", includeNonEmptyExtension: true);
        byte[] expectedPs2Bytes = ps2.GetBytes(ps2.renderWareVersion);
        TextureNative_0015 ps2Clone = TextureNativeCloner.Clone(ps2, baseMipOnly: false);

        ps2.PS2RasterFormat.sectionData[0] ^= 0xFF;
        ps2.textureNativeStruct.textureName = "changed_ps2";
        Assert.Equal(expectedPs2Bytes, ps2Clone.GetBytes(ps2Clone.renderWareVersion));
    }

    [Fact]
    public void Clone_BaseMipOnly_DecodesIdenticallyAndTrimsLowerMipmapsForDecodableTextures()
    {
        TextureNative_0015[] decodableTextures =
        [
            CreateMultiMipPcTexture("pc_base", TexturePlatformID.PCD3D8, width: 16, height: 16),
            CreateXboxTexture("xbox_base", compression: 0, includePalette: false),
            CreateGameCubeTexture("gc_base", gxType: 0x9, includePalette: true)
        ];

        foreach (TextureNative_0015 original in decodableTextures)
        {
            Assert.True(original.textureNativeStruct.mipMaps.Length > 1);
            byte[] expectedPixels = TextureDecoder.DecodeBase(original, out int expectedW, out int expectedH);
            Assert.NotNull(expectedPixels);

            TextureNative_0015 baseClone = TextureNativeCloner.Clone(original, baseMipOnly: true);

            Assert.Single(baseClone.textureNativeStruct.mipMaps);
            Assert.Equal((byte)1, baseClone.textureNativeStruct.mipMapCount);

            // Mutate original base mip to confirm isolation
            Array.Fill(original.textureNativeStruct.mipMaps[0].data, (byte)0x00);

            byte[] clonedPixels = TextureDecoder.DecodeBase(baseClone, out int clonedW, out int clonedH);
            Assert.Equal(expectedW, clonedW);
            Assert.Equal(expectedH, clonedH);
            Assert.Equal(expectedPixels, clonedPixels);
        }
    }

    [Theory]
    [InlineData(13)]
    [InlineData(16)]
    public void Clone_BaseMipOnly_RetainsAllMipmaps_ForUnsupportedXboxCompression(byte compression)
    {
        TextureNative_0015 original = CreateXboxTexture($"xbox_c{compression}", compression: compression);
        Assert.False(TextureDecoder.CanDecode(original.textureNativeStruct));
        Assert.Equal(2, original.textureNativeStruct.mipMaps.Length);

        byte[] expectedBytes = original.GetBytes(original.renderWareVersion);
        TextureNative_0015 cloned = TextureNativeCloner.Clone(original, baseMipOnly: true);

        Assert.Equal(2, cloned.textureNativeStruct.mipMaps.Length);
        Assert.Equal((byte)2, cloned.textureNativeStruct.mipMapCount);
        Assert.Equal(expectedBytes, cloned.GetBytes(cloned.renderWareVersion));
    }

    [Fact]
    public void Clone_BaseMipOnly_RetainsAllMipmaps_ForUnknownGameCubeAndPs2Textures()
    {
        // Unknown GameCube GX format (0xFF)
        var gcUnknown = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.GameCube,
                textureName = "gc_unknown",
                alphaName = "",
                width = 8,
                height = 8,
                bitDepth = 32,
                mipMapCount = 2,
                type = 0xFF,
                mipMaps =
                [
                    new MipMapEntry(32, Enumerable.Range(0, 32).Select(i => (byte)i).ToArray()),
                    new MipMapEntry(16, Enumerable.Range(0, 16).Select(i => (byte)(i + 50)).ToArray())
                ]
            },
            textureNativeExtension = new Extension_0003()
        };
        Assert.False(TextureDecoder.CanDecode(gcUnknown.textureNativeStruct));

        TextureNative_0015 gcClone = TextureNativeCloner.Clone(gcUnknown, baseMipOnly: true);
        Assert.Equal(2, gcClone.textureNativeStruct.mipMaps.Length);
        Assert.Equal((byte)2, gcClone.textureNativeStruct.mipMapCount);
        Assert.Equal(gcUnknown.GetBytes(Rw3500), gcClone.GetBytes(Rw3500));

        // PS2 texture
        TextureNative_0015 ps2 = CreatePs2Texture("ps2_fallback");
        Assert.False(TextureDecoder.CanDecode(ps2.textureNativeStruct));
        byte[] expectedPs2Bytes = ps2.GetBytes(ps2.renderWareVersion);

        TextureNative_0015 ps2Clone = TextureNativeCloner.Clone(ps2, baseMipOnly: true);
        Assert.Equal(expectedPs2Bytes, ps2Clone.GetBytes(ps2Clone.renderWareVersion));
    }

    [Fact]
    public void Clone_HandlesNullAndEmptyEdgeCasesSafely()
    {
        Assert.Throws<ArgumentNullException>(() => _ = TextureNativeCloner.Clone(null));

        var emptyNative = new TextureNative_0015
        {
            textureNativeStruct = null,
            PS2RasterFormat = null,
            textureNativeExtension = null
        };
        TextureNative_0015 emptyClone = TextureNativeCloner.Clone(emptyNative, baseMipOnly: true);
        Assert.Null(emptyClone.textureNativeStruct);
        Assert.Null(emptyClone.PS2RasterFormat);
        Assert.Null(emptyClone.textureNativeExtension);

        var nullFieldsStruct = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = "null_fields",
                alphaName = "",
                width = 4,
                height = 4,
                mipMaps = null,
                palette = null,
                gameCubePalette = null
            },
            textureNativeExtension = new Extension_0003 { extensionSectionList = null }
        };
        TextureNative_0015 nullFieldsClone = TextureNativeCloner.Clone(nullFieldsStruct, baseMipOnly: true);
        Assert.Null(nullFieldsClone.textureNativeStruct.mipMaps);
        Assert.Null(nullFieldsClone.textureNativeStruct.palette);
        Assert.Null(nullFieldsClone.textureNativeStruct.gameCubePalette);
        Assert.Null(nullFieldsClone.textureNativeExtension.extensionSectionList);

        var emptyMipsStruct = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = "empty_mips",
                alphaName = "",
                width = 4,
                height = 4,
                mipMaps = Array.Empty<MipMapEntry>()
            },
            textureNativeExtension = new Extension_0003()
        };
        TextureNative_0015 emptyMipsClone = TextureNativeCloner.Clone(emptyMipsStruct, baseMipOnly: true);
        Assert.Empty(emptyMipsClone.textureNativeStruct.mipMaps);
        Assert.Empty(emptyMipsClone.textureNativeExtension.extensionSectionList);

        var nullMipDataStruct = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = "null_mip_data",
                alphaName = "",
                width = 4,
                height = 4,
                mipMapCount = 1,
                mipMaps = [new MipMapEntry(0, null)]
            }
        };
        TextureNative_0015 nullMipDataClone = TextureNativeCloner.Clone(nullMipDataStruct, baseMipOnly: true);
        Assert.Single(nullMipDataClone.textureNativeStruct.mipMaps);
        Assert.Null(nullMipDataClone.textureNativeStruct.mipMaps[0].data);
    }

    [Fact]
    public void CapturePngExportSnapshot_ArchiveOverloads_PreservePrecedence_Deduplicate_AndStopEarly()
    {
        Archive archive1 = CreateHeadlessArchive();
        Archive archive2 = CreateHeadlessArchive();
        Archive archive3 = CreateHeadlessArchive();

        // shared_tex exists in both archive1 (.RW3) and archive2 (plain): archive1 must win.
        // rw3_pref exists in archive1 as both .RW3 and plain: .RW3 must win.
        // second_only exists only in archive2 (plain).
        archive1.AddNewAsset(CreateAssetFromNative("shared_tex.RW3", CreateMultiMipPcTexture("shared_tex", seed: 10)), 0);
        archive1.AddNewAsset(CreateAssetFromNative("rw3_pref.RW3", CreateMultiMipPcTexture("rw3_pref", seed: 20)), 0);
        archive1.AddNewAsset(CreateAssetFromNative("rw3_pref", CreateMultiMipPcTexture("rw3_pref", seed: 99)), 0);

        archive2.AddNewAsset(CreateAssetFromNative("shared_tex", CreateMultiMipPcTexture("shared_tex", seed: 88)), 0);
        archive2.AddNewAsset(CreateAssetFromNative("second_only", CreateMultiMipPcTexture("second_only", seed: 30)), 0);

        archive3.AddNewAsset(CreateAssetFromNative("unused_tex", CreateMultiMipPcTexture("unused_tex", seed: 40)), 0);

        int enumeratedArchives = 0;
        IEnumerable<Archive> LazyArchives()
        {
            enumeratedArchives++;
            yield return archive1;
            enumeratedArchives++;
            yield return archive2;
            enumeratedArchives++;
            yield return archive3;
        }

        string[] requestedWithDupesAndNull = [null, "shared_tex", "second_only", "shared_tex", "rw3_pref", null];

        // Overload 1: IEnumerable<Archive>
        TexturePngExportSnapshot archiveSnapshot = TextureConverter.CapturePngExportSnapshot(
            LazyArchives(),
            requestedWithDupesAndNull);

        // archive3 must not be enumerated once all 3 distinct names resolve in archive1 + archive2.
        Assert.Equal(2, enumeratedArchives);
        Assert.Empty(archiveSnapshot.Warnings);
        Assert.Equal(3, archiveSnapshot.Count);
        // Output order matches archive-first then input-order: archive1 resolves shared_tex, rw3_pref; archive2 resolves second_only.
        Assert.Equal(["shared_tex", "rw3_pref", "second_only"], archiveSnapshot.Entries.Select(e => e.Name).ToArray());

        // Verify .RW3 precedence and archive1 precedence via decoded pixel seed byte
        Assert.Equal((byte)10, archiveSnapshot.Entries[0].Native.textureNativeStruct.mipMaps[0].data[0]);
        Assert.Equal((byte)20, archiveSnapshot.Entries[1].Native.textureNativeStruct.mipMaps[0].data[0]);
        Assert.Equal((byte)30, archiveSnapshot.Entries[2].Native.textureNativeStruct.mipMaps[0].data[0]);

        // Verify baseMipOnly trimmed lower mipmaps for PNG snapshots
        Assert.All(archiveSnapshot.Entries, entry => Assert.Single(entry.Native.textureNativeStruct.mipMaps));

        // Overload 2: TextureArchiveReferenceSnapshot with missing texture name
        TextureArchiveReferenceSnapshot refs = TextureConverter.CaptureArchiveTextureReferences([archive1, archive2, archive3]);
        TexturePngExportSnapshot refSnapshot = TextureConverter.CapturePngExportSnapshot(
            refs,
            [null, "shared_tex", "missing_tex", "second_only", "shared_tex", "rw3_pref"],
            TestContext.Current.CancellationToken);

        Assert.Empty(refSnapshot.Warnings);
        Assert.Equal(3, refSnapshot.Count);
        Assert.Equal(["shared_tex", "rw3_pref", "second_only"], refSnapshot.Entries.Select(e => e.Name).ToArray());
        Assert.Equal((byte)10, refSnapshot.Entries[0].Native.textureNativeStruct.mipMaps[0].data[0]);
        Assert.Equal((byte)20, refSnapshot.Entries[1].Native.textureNativeStruct.mipMaps[0].data[0]);
        Assert.Equal((byte)30, refSnapshot.Entries[2].Native.textureNativeStruct.mipMaps[0].data[0]);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void CaptureSnapshots_AvoidBinaryRoundTripAllocationBlowup()
    {
        // 32 synthetic 256x256 RGBA8888 9-mipmap textures:
        // Base mip per texture = 256 * 256 * 4 = 262,144 bytes (~8.0 MiB total base mips).
        // Full mip chain per texture = 349,524 bytes (~10.67 MiB total full mips).
        // Old binary round-trip allocated ~8x full mip chain (~85+ MiB).
        const int textureCount = 32;
        const int width = 256;
        const int height = 256;
        const long baseMipTotalBytes = (long)textureCount * width * height * 4;

        var assets = new List<AssetRWTX>(textureCount);
        var names = new List<string>(textureCount);
        Archive[] archives = [CreateHeadlessArchive(), CreateHeadlessArchive(), CreateHeadlessArchive(), CreateHeadlessArchive()];

        long fullMipTotalBytes = 0;
        for (int i = 0; i < textureCount; i++)
        {
            string name = $"bench_tex_{i:D3}";
            TextureNative_0015 native = CreateMultiMipPcTexture(name, TexturePlatformID.PCD3D8, width, height, seed: (byte)(i + 1));
            fullMipTotalBytes += native.textureNativeStruct.mipMaps.Sum(m => (long)m.data.Length);

            AssetRWTX asset = CreateAssetFromNative(name + ".RW3", native);
            assets.Add(asset);
            names.Add(name);
            archives[i % archives.Length].AddNewAsset(asset, 0);
        }

        TextureArchiveReferenceSnapshot archiveRefs = TextureConverter.CaptureArchiveTextureReferences(archives);

        // Warmup JIT and type initializers
        _ = TextureConverter.CapturePngExportSnapshot(archiveRefs, names, TestContext.Current.CancellationToken);
        _ = TextureConverter.CaptureTxdExportSnapshot(assets);

        // Measure PNG archive snapshot allocations (should be close to baseMipTotalBytes, well under 1.5x)
        long pngBefore = GC.GetAllocatedBytesForCurrentThread();
        TexturePngExportSnapshot pngSnapshot = TextureConverter.CapturePngExportSnapshot(archiveRefs, names, TestContext.Current.CancellationToken);
        long pngAllocated = GC.GetAllocatedBytesForCurrentThread() - pngBefore;

        Assert.Equal(textureCount, pngSnapshot.Count);
        Assert.All(pngSnapshot.Entries, e => Assert.Single(e.Native.textureNativeStruct.mipMaps));
        Assert.True(
            pngAllocated < baseMipTotalBytes * 3 / 2,
            $"Expected PNG snapshot allocations ({pngAllocated:N0} B) to stay below 1.5x base mip payload ({baseMipTotalBytes * 3 / 2:N0} B).");

        // Measure TXD snapshot allocations (should be close to fullMipTotalBytes, well under 1.5x)
        long txdBefore = GC.GetAllocatedBytesForCurrentThread();
        TextureTxdExportSnapshot txdSnapshot = TextureConverter.CaptureTxdExportSnapshot(assets);
        long txdAllocated = GC.GetAllocatedBytesForCurrentThread() - txdBefore;

        Assert.Equal(textureCount, txdSnapshot.Count);
        Assert.All(txdSnapshot.Textures, t => Assert.Equal(9, t.textureNativeStruct.mipMaps.Length));
        Assert.True(
            txdAllocated < fullMipTotalBytes * 3 / 2,
            $"Expected TXD snapshot allocations ({txdAllocated:N0} B) to stay below 1.5x full mip payload ({fullMipTotalBytes * 3 / 2:N0} B).");
    }
}
