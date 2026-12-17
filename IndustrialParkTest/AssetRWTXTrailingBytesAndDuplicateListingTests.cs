using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class AssetRWTXTrailingBytesAndDuplicateListingTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "IndustrialParkRwtxTrailingTests_" + Guid.NewGuid().ToString("N"));

    public AssetRWTXTrailingBytesAndDuplicateListingTests()
    {
        Directory.CreateDirectory(directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    [Fact]
    public void TextureAssetLoadsAndRoundTripsWithTrailingZeroBytes()
    {
        byte[] dictionaryBytes = MakeMinimalDictionaryBytes("zero_pad");
        byte[] trailingZeros = new byte[dictionaryBytes.Length];
        byte[] combined = [.. dictionaryBytes, .. trailingZeros];

        var header = HipHopFileEnumMapper.CreateAHDR("cgang002.RW3", AssetType.Texture, 0, combined, GameVersion.N100F, Platform.PlayStation2);
        var asset = Assert.IsType<AssetRWTX>(AssetService.ConvertHeaderToAsset(header, testBuild: true, out var error, GameVersion.N100F));

        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Single(asset.Natives);
        Assert.Equal("zero_pad", asset.Native.textureNativeStruct.textureName);
        Assert.Equal(combined, asset.Serialize(Platform.PlayStation2.Endianness()));
    }

    [Fact]
    public void TextureAssetLoadsAndRoundTripsWithTrailingNonZeroOverlapBytes()
    {
        byte[] dictionaryBytes = MakeMinimalDictionaryBytes("overlap_pad");
        byte[] trailingNonZero = Enumerable.Range(0, dictionaryBytes.Length).Select(i => (byte)((i * 37 + 0xA5) & 0xFF)).ToArray();
        byte[] combined = [.. dictionaryBytes, .. trailingNonZero];

        var header = HipHopFileEnumMapper.CreateAHDR("pipe.RW3", AssetType.Texture, 0, combined, GameVersion.N100F, Platform.PlayStation2);
        var asset = Assert.IsType<AssetRWTX>(AssetService.ConvertHeaderToAsset(header, testBuild: true, out var error, GameVersion.N100F));

        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Single(asset.Natives);
        Assert.Equal("overlap_pad", asset.Native.textureNativeStruct.textureName);
        Assert.Equal(combined, asset.Serialize(Platform.PlayStation2.Endianness()));
    }

    [Fact]
    public void TextureAssetStillRejectsInvalidEmptyOrTruncatedDictionaries()
    {
        byte[] emptyDictBytes = ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016(new List<TextureNative_0015>()),
            new RWVersion(0x310));
        Assert.Throws<InvalidDataException>((Action)(() => new AssetRWTX("empty.RW3", emptyDictBytes)));

        byte[] wrongSection = [0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x03, 0x00, 0x00];
        Assert.Throws<InvalidDataException>((Action)(() => new AssetRWTX("wrong.RW3", wrongSection)));

        byte[] validBytes = MakeMinimalDictionaryBytes("truncated");
        // Inflate sectionSize in header so dictionary claims to extend past asset length.
        byte[] oversizedHeader = (byte[])validBytes.Clone();
        int declaredSize = BitConverter.ToInt32(oversizedHeader, 4);
        BitConverter.GetBytes(declaredSize + 16).CopyTo(oversizedHeader, 4);
        Assert.Throws<InvalidDataException>((Action)(() => new AssetRWTX("truncated.RW3", oversizedHeader)));
    }

    [Fact]
    public void ReplaceDictionaryWithTrailingBytesRemainsAtomicAndClearsTrailingBytesOnCleanReplacement()
    {
        byte[] dictionaryBytes = MakeMinimalDictionaryBytes("original");
        byte[] trailing = [0xDE, 0xAD, 0xBE, 0xEF];
        byte[] combined = [.. dictionaryBytes, .. trailing];

        var asset = new AssetRWTX("sea.RW3", combined);
        Assert.Equal(combined, asset.Serialize(Platform.PlayStation2.Endianness()));

        Assert.Throws<InvalidDataException>((Action)(() => asset.ReplaceDictionary([0x01, 0x00, 0x00, 0x00])));
        Assert.Equal(combined, asset.Serialize(Platform.PlayStation2.Endianness()));

        byte[] cleanReplacement = MakeMinimalDictionaryBytes("replaced");
        asset.ReplaceDictionary(cleanReplacement);
        Assert.Equal("replaced", asset.Native.textureNativeStruct.textureName);
        Assert.Equal(cleanReplacement, asset.Serialize(Platform.PlayStation2.Endianness()));
    }

    [Fact]
    public void ArchiveWithDuplicateListedTextureAndDoubledSizePreservesListingsAndBytesWithNoErrors()
    {
        byte[] dictionaryBytes = MakeMinimalDictionaryBytes("cgang002");
        byte[] trailing = Enumerable.Range(0, dictionaryBytes.Length).Select(i => (byte)(i == 0 ? 0x00 : (i & 0xFF))).ToArray();
        byte[] doubledData = [.. dictionaryBytes, .. trailing];
        Assert.Equal(dictionaryBytes.Length * 2, doubledData.Length);

        uint assetId = new AssetID("cgang002.RW3");
        string inputPath = WriteSingleLayerDuplicateAssetArchive("dup_rwtx_valid.hip", assetId, "cgang002.RW3", AssetType.Texture, doubledData);

        var openOptions = new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.N100F,
            KnownPlatform = Platform.PlayStation2
        };

        var opened = Archive.Open(inputPath, openOptions);
        try
        {
            Assert.Empty(opened.Errors);
            Assert.Equal([assetId, assetId], opened.Archive.GetLayerAssetIDs(0).ToList());

            var rwtx = Assert.IsType<AssetRWTX>(opened.Archive.GetAsset(assetId));
            Assert.Equal("cgang002", rwtx.Native.textureNativeStruct.textureName);

            string savedPath = Path.Combine(directory, "dup_rwtx_valid_saved.hip");
            opened.Archive.Save(savedPath);

            var savedContainer = ArchiveContainerAdapter.Default.Load(savedPath, knownGame: GameVersion.N100F);
            Assert.Single(savedContainer.Layers);
            Assert.Equal([assetId, assetId], savedContainer.Layers[0].AssetIds);
            var savedRecord = Assert.Single(savedContainer.Assets);
            Assert.Equal(assetId, savedRecord.AssetID);
            Assert.Equal(doubledData, savedRecord.Data);

            var reopened = Archive.Open(savedPath, openOptions);
            try
            {
                Assert.Empty(reopened.Errors);
                Assert.Equal([assetId, assetId], reopened.Archive.GetLayerAssetIDs(0).ToList());
                var reopenedRwtx = Assert.IsType<AssetRWTX>(reopened.Archive.GetAsset(assetId));
                Assert.Equal(doubledData, reopenedRwtx.Serialize(Platform.PlayStation2.Endianness()));
            }
            finally
            {
                reopened.Archive.Dispose();
            }
        }
        finally
        {
            opened.Archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveWithDuplicateListedFailingAssetDeduplicatesDiagnosticAndPreservesListingsAndBytes()
    {
        byte[] singleInvalidPayload = [0x01, 0x00, 0x00, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC];
        byte[] doubledData = [.. singleInvalidPayload, .. singleInvalidPayload];

        uint assetId = new AssetID("broken_dup.RW3");
        string inputPath = WriteSingleLayerDuplicateAssetArchive("dup_rwtx_invalid.hip", assetId, "broken_dup.RW3", AssetType.Texture, doubledData);

        var openOptions = new ArchiveOpenOptions
        {
            Subscriptions = false,
            KnownGame = GameVersion.N100F,
            KnownPlatform = Platform.PlayStation2
        };

        var opened = Archive.Open(inputPath, openOptions);
        try
        {
            var singleError = Assert.Single(opened.Errors);
            Assert.Equal(assetId, singleError.assetID);
            Assert.Equal(ErrorReason.ParseException, singleError.reason);
            Assert.Equal([assetId, assetId], opened.Archive.GetLayerAssetIDs(0).ToList());

            string savedPath = Path.Combine(directory, "dup_rwtx_invalid_saved.hip");
            opened.Archive.Save(savedPath);

            var savedContainer = ArchiveContainerAdapter.Default.Load(savedPath, knownGame: GameVersion.N100F);
            Assert.Single(savedContainer.Layers);
            Assert.Equal([assetId, assetId], savedContainer.Layers[0].AssetIds);
            var savedRecord = Assert.Single(savedContainer.Assets);
            Assert.Equal(assetId, savedRecord.AssetID);
            Assert.Equal(doubledData, savedRecord.Data);

            var reopened = Archive.Open(savedPath, openOptions);
            try
            {
                var reopenedError = Assert.Single(reopened.Errors);
                Assert.Equal(assetId, reopenedError.assetID);
                Assert.Equal(ErrorReason.ParseException, reopenedError.reason);
                Assert.Equal([assetId, assetId], reopened.Archive.GetLayerAssetIDs(0).ToList());
            }
            finally
            {
                reopened.Archive.Dispose();
            }
        }
        finally
        {
            opened.Archive.Dispose();
        }

        string soakReport = ArchiveSoak.Run(
            progress: null,
            paths: [inputPath],
            selectGame: () => GameVersion.N100F,
            selectPlatform: () => Platform.PlayStation2,
            cancellationToken: TestContext.Current.CancellationToken);
        int occurrences = soakReport.Split($"[{assetId:X8}]", StringSplitOptions.None).Length - 1;
        Assert.Equal(1, occurrences);
    }

    private string WriteSingleLayerDuplicateAssetArchive(string fileName, uint assetId, string assetName, AssetType assetType, byte[] data)
    {
        var package = ArchiveService.GeneratePackage(
            Platform.PlayStation2,
            GameVersion.N100F,
            new DateTime(2001, 6, 11, 0, 0, 0, DateTimeKind.Utc),
            "Mon Jun 11 00:00:00 2001");

        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(assetType),
            Flags = 0,
            AssetName = assetName,
            AssetFileName = assetName,
            Checksum = 0,
            Data = data,
            Game = GameVersion.N100F,
            Platform = Platform.PlayStation2,
            Alignment = 0,
            FileSize = data.Length
        };

        var layer = new ArchiveLayerEntry
        {
            Type = LayerType.Texture,
            AssetIds = [assetId, assetId],
            DebugValue = 0
        };

        var container = new ArchiveContainer(
            GameVersion.N100F,
            Platform.PlayStation2,
            package,
            [record],
            [layer],
            hipb: null);

        string path = Path.Combine(directory, fileName);
        ArchiveContainerAdapter.Default.Save(container, path, includeHipb: false);
        return path;
    }

    private static byte[] MakeMinimalDictionaryBytes(string textureName)
    {
        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = textureName,
                alphaName = "",
                width = 1,
                height = 1,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                mipMaps = [new MipMapEntry(4, [1, 2, 3, 255])]
            },
            textureNativeExtension = new Extension_0003()
        };

        return ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), new RWVersion(0x310));
    }
}
