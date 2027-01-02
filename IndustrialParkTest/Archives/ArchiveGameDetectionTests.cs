using EvilHop.Assets;
using EvilHop.Blocks;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace IndustrialParkTest.Archives;

public sealed class ArchiveGameDetectionTests
{
    private static readonly DateTimeOffset XboxScoobyDate = new(2003, 2, 21, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The start of a RenderWare texture dictionary, up to the platform stored in its first texture.
    /// </summary>
    private static byte[] MakeTexture(params byte[] platformId) => [.. new byte[52], .. platformId, .. new byte[8]];

    private static AssetRecord MakeRecord(uint id, AssetType type, byte[] data) => new()
    {
        AssetID = id,
        AssetName = $"{type}_{id:X}",
        AssetFileName = "",
        AssetKind = new AssetKind(type),
        Flags = AssetFlags.SourceVirtual,
        Data = data
    };

    /// <summary>
    /// Writes an archive without a <c>PLAT</c> block and loads it without saying what it is.
    /// </summary>
    private static ArchiveContainer SaveAndLoad(params AssetRecord[] records) => SaveAndLoad(ClientVersion.Default, records);

    private static ArchiveContainer SaveAndLoad(ClientVersion clientVersion, params AssetRecord[] records)
    {
        var package = new ArchivePackageMetadata
        {
            ClientVersion = clientVersion,
            CreatedDate = (int)XboxScoobyDate.ToUnixTimeSeconds()
        };
        var layer = new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [.. records.Select(record => record.AssetID)] };
        var container = new ArchiveContainer(GameVersion.N100F, Platform.GameCube, package, [.. records], [layer]);
        byte[] file = ArchiveContainerAdapter.Default.SaveToBytes(container, includeHipb: false);
        return ArchiveContainerAdapter.Default.Load(new MemoryStream(file));
    }

    [Fact]
    public void Load_WhenAnUnmarkedArchiveHasAShadowTable_IsBfbb()
    {
        var container = SaveAndLoad(
            MakeRecord(0x100, AssetType.Texture, MakeTexture(0, 0, 0, 6)),
            MakeRecord(0x200, AssetType.SimpleShadowTable, new byte[4]));

        Assert.Equal(GameVersion.BFBB, container.Game);
        Assert.Equal(Platform.GameCube, container.Platform);
    }

    [Fact]
    public void Load_WhenAnUnmarkedArchiveHasNoShadowTable_IsN100F()
    {
        var container = SaveAndLoad(
            ClientVersion.N100FRelease,
            MakeRecord(0x100, AssetType.Texture, MakeTexture(0, 0, 0, 6)));

        Assert.Equal(GameVersion.N100F, container.Game);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 6 }, Platform.GameCube)]
    [InlineData(new byte[] { 5, 0, 0, 0 }, Platform.Xbox)]
    [InlineData(new byte[] { (byte)'P', (byte)'S', (byte)'2', 0 }, Platform.PlayStation2)]
    public void Load_WhenNoBlockNamesThePlatform_ReadsItFromATexture(byte[] platformId, Platform expected)
    {
        var container = SaveAndLoad(MakeRecord(0x100, AssetType.Texture, MakeTexture(platformId)));

        Assert.Equal(expected, container.Platform);
    }

    [Fact]
    public void Load_WhenNoTextureNamesThePlatform_GuessesItFromTheDate()
    {
        var container = SaveAndLoad(MakeRecord(0x100, AssetType.Texture, new byte[16]));

        Assert.Equal(Platform.Xbox, container.Platform);
    }
}
