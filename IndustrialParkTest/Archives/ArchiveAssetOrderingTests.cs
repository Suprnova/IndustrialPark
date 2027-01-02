using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using Xunit;

namespace IndustrialParkTest.Archives;

public class ArchiveAssetOrderingTests
{
    public static TheoryData<FormatProfile> Layouts => new(
        Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile,
        Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile with { EntityHasPadding = false },
        Serializer.Create(GameVersion.TSSM, Platform.Xbox).Profile,
        Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile,
        Serializer.Create(GameVersion.N100F, Platform.PlayStation2).Profile with { EntityHasExtendedFields = false });

    [Theory]
    [MemberData(nameof(Layouts))]
    public void GetCompareValue_WithoutAHost_ReadsThePlatformTypeFromTheProfilesLayout(FormatProfile profile)
    {
        var platform = new PlatformAsset { Id = new AssetId(0x1234), Name = "plat", Motion = new PlatformMotion.ConveyorBelt() };
        platform.Physical.PlatformType = PlatformType.ConveyorBelt;
        var host = AssetHost.FromEvilHop(platform, profile.Game, profile.Platform.Value, formatProfile: profile);
        var record = host.ToAssetRecord();

        int value = ArchiveAssetOrdering.GetCompareValue(record, profile);

        Assert.Equal(ArchiveAssetOrdering.GetCompareValue(record, profile, host), value);
        Assert.Equal(220, value);
    }
}
