using HipHopFile;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class AssetTypeCompatibilityTests
{
    [Theory]
    [InlineData(GameVersion.N100F)]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void KnownGamesUseTheirOwnAssetTypeSet(GameVersion game)
    {
        HashSet<AssetKind> expected = game switch
        {
            GameVersion.N100F => AssetTypes.ScoobyAssetTypes,
            GameVersion.BFBB => AssetTypes.BfbbAssetTypes,
            GameVersion.ROTU => AssetTypes.RotuAssetTypes,
            GameVersion.Ratatouille => AssetTypes.RatProtoAssetTypes,
            _ => throw new ArgumentOutOfRangeException(nameof(game))
        };

        foreach (var type in Enum.GetValues<AssetType>())
        {
            if (type == AssetType.Dynamic)
                continue;
            Assert.Equal(expected.Contains(type), AssetTypes.IsSupported(game, type));
        }

        Assert.True(AssetTypes.IsSupported(game, EvilHopExtensions.AssetTypeFromCode("ZZZZ")));
        Assert.True(AssetTypes.IsSupported(game, AssetKind.FromDynamic((DynamicKind)0x12345678u)));
    }

    [Fact]
    public void SharedMovieAndIncrediblesGameAcceptsEitherSet()
    {
        Assert.NotEmpty(AssetTypes.MovieAssetTypes.Except(AssetTypes.IncrediblesAssetTypes));
        Assert.NotEmpty(AssetTypes.IncrediblesAssetTypes.Except(AssetTypes.MovieAssetTypes));

        foreach (var type in Enum.GetValues<AssetType>())
        {
            if (type == AssetType.Dynamic)
                continue;
            Assert.Equal(
                AssetTypes.MovieAssetTypes.Contains(type) || AssetTypes.IncrediblesAssetTypes.Contains(type),
                AssetTypes.IsSupported(GameVersion.Incredibles, type));
            Assert.Equal(
                AssetTypes.MovieAssetTypes.Contains(type) || AssetTypes.IncrediblesAssetTypes.Contains(type),
                AssetTypes.IsSupported(GameVersion.TSSM, type));
        }
    }

    [Theory]
    [InlineData((GameVersion)999)]
    public void UnknownGameHasUnknownCompatibility(GameVersion game)
    {
        Assert.Null(AssetTypes.IsSupported(game, AssetType.Texture));
        Assert.Null(AssetTypes.IsSupported(game, AssetType.BSP));
    }

    [Fact]
    public void WarningListsDistinctUnsupportedTypesOnly()
    {
        var warning = ArchiveEditor.GetAssetTypeWarning(GameVersion.BFBB, [AssetType.Texture, AssetType.BSP, AssetType.BSP]);

        Assert.Contains("BFBB", warning);
        Assert.Contains("BSP", warning);
        Assert.DoesNotContain("Texture", warning);
        Assert.Equal(1, warning.Split("BSP").Length - 1);
        Assert.Null(ArchiveEditor.GetAssetTypeWarning(GameVersion.BFBB, [AssetType.Texture]));
        Assert.Null(ArchiveEditor.GetAssetTypeWarning((GameVersion)999, []));
        Assert.Null(ArchiveEditor.GetAssetTypeWarning((GameVersion)999, [AssetType.Texture, AssetType.BSP]));
    }

    [Fact]
    public void SharedGameWarnsOnlyForTypesUnsupportedByBothTitles()
    {
        var movieOnly = AssetTypes.MovieAssetTypes.Except(AssetTypes.IncrediblesAssetTypes).First();
        var incrediblesOnly = AssetTypes.IncrediblesAssetTypes.Except(AssetTypes.MovieAssetTypes).First();
        var unsupported = Enum.GetValues<AssetType>().First(type =>
            type != AssetType.Dynamic &&
            !AssetTypes.MovieAssetTypes.Contains(type) && !AssetTypes.IncrediblesAssetTypes.Contains(type));

        Assert.Null(ArchiveEditor.GetAssetTypeWarning(GameVersion.Incredibles, [movieOnly, incrediblesOnly, AssetType.Texture]));
        Assert.Null(ArchiveEditor.GetAssetTypeWarning(GameVersion.TSSM, [movieOnly, incrediblesOnly, AssetType.Texture]));

        var warning = ArchiveEditor.GetAssetTypeWarning(GameVersion.Incredibles, [movieOnly, incrediblesOnly, unsupported, unsupported]);
        Assert.Contains("SpongeBob Movie or The Incredibles", warning);
        Assert.Contains(((AssetKind)unsupported).ToString(), warning);
        Assert.DoesNotContain(movieOnly.ToString(), warning);
        Assert.DoesNotContain(incrediblesOnly.ToString(), warning);
        Assert.Equal(1, warning.Split(((AssetKind)unsupported).ToString()).Length - 1);
    }
}
