using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public class EditorDialogFilteringAndCachingTests
{
    [Fact]
    public void CollectionEditor_CreateDefaultItem_And_WrapItemIfNeeded_HandleNonContainerAndValueTypes()
    {
        var wireVector = CollectionEditorCoordinator.CreateDefaultItem(typeof(WireVector), GameVersion.BFBB);
        Assert.IsType<WireVector>(wireVector);
        var wrappedWireVector = CollectionEditorCoordinator.WrapItemIfNeeded(wireVector, isGenericAssetData: false);
        Assert.Same(wireVector, wrappedWireVector);
        Assert.IsNotType<DynamicTypeDescriptor>(wrappedWireVector);

        var wireArray = Array.CreateInstance(typeof(WireVector), 1);
        wireArray.SetValue(wrappedWireVector, 0);
        Assert.Same(wireVector, wireArray.GetValue(0));

        var assetSingle = CollectionEditorCoordinator.CreateDefaultItem(typeof(AssetSingle), GameVersion.BFBB);
        Assert.IsType<AssetSingle>(assetSingle);
        Assert.Equal(0f, (float)(AssetSingle)assetSingle);
        var wrappedSingle = CollectionEditorCoordinator.WrapItemIfNeeded(assetSingle, isGenericAssetData: false);
        Assert.IsType<AssetSingle>(wrappedSingle);

        var singleArray = Array.CreateInstance(typeof(AssetSingle), 1);
        singleArray.SetValue(wrappedSingle, 0);
        Assert.Equal((AssetSingle)0f, (AssetSingle)singleArray.GetValue(0));

        var tileState = CollectionEditorCoordinator.CreateDefaultItem(typeof(PiptCullMode), GameVersion.BFBB);
        Assert.IsType<PiptCullMode>(tileState);
        Assert.Equal(PiptCullMode.Unknown, (PiptCullMode)tileState);
        var wrappedTileState = CollectionEditorCoordinator.WrapItemIfNeeded(tileState, isGenericAssetData: false);
        Assert.IsType<PiptCullMode>(wrappedTileState);

        var tileArray = Array.CreateInstance(typeof(PiptCullMode), 1);
        tileArray.SetValue(wrappedTileState, 0);
        Assert.Equal(PiptCullMode.Unknown, (PiptCullMode)tileArray.GetValue(0));
    }

    [Fact]
    public void CollectionEditor_CreateDefaultItem_And_WrapItemIfNeeded_HandleGenericAssetDataTypes()
    {
        var assetIdWrapper = CollectionEditorCoordinator.CreateDefaultItem(typeof(AssetIdWrapper), GameVersion.BFBB);
        Assert.IsType<AssetIdWrapper>(assetIdWrapper);
        var wrappedAssetId = CollectionEditorCoordinator.WrapItemIfNeeded(assetIdWrapper, isGenericAssetData: true);
        var assetIdDescriptor = Assert.IsType<DynamicTypeDescriptor>(wrappedAssetId);
        Assert.Same(assetIdWrapper, assetIdDescriptor.Component);

        var pipeInfoBfbb = CollectionEditorCoordinator.CreateDefaultItem(typeof(PipeInfo), GameVersion.BFBB);
        Assert.IsAssignableFrom<PipeInfo>(pipeInfoBfbb);
        var wrappedPipeBfbb = CollectionEditorCoordinator.WrapItemIfNeeded(pipeInfoBfbb, isGenericAssetData: true);
        var pipeDescriptor = Assert.IsType<DynamicTypeDescriptor>(wrappedPipeBfbb);
        Assert.Same(pipeInfoBfbb, pipeDescriptor.Component);

        var pipeInfoIncredibles = CollectionEditorCoordinator.CreateDefaultItem(typeof(PipeInfo), GameVersion.Incredibles);
        Assert.IsAssignableFrom<PipeInfo>(pipeInfoIncredibles);
    }

    [Fact]
    public void CollectionEditor_FilterItems_FiltersCaseInsensitivelyAndPreservesReferences()
    {
        var first = new WireVector(1, 2, 3);
        var second = new WireVector(10, 20, 30);
        var third = new WireVector(1, 2, 3);
        var items = new List<object> { first, second, third };

        var all = CollectionEditorCoordinator.FilterItems(items, "   ");
        Assert.Equal(3, all.Count);
        Assert.Same(first, all[0]);
        Assert.Same(second, all[1]);
        Assert.Same(third, all[2]);

        var matched = CollectionEditorCoordinator.FilterItems(items, " 20 ");
        Assert.Single(matched);
        Assert.Same(second, matched[0]);

        var none = CollectionEditorCoordinator.FilterItems(items, "999");
        Assert.Empty(none);

        var namedItems = new List<object> { PiptCullMode.Unknown, PiptCullMode.None, PiptCullMode.BackThenFront };
        var caseInsensitive = CollectionEditorCoordinator.FilterItems(namedItems, "front");
        Assert.Single(caseInsensitive);
        Assert.Equal(PiptCullMode.BackThenFront, caseInsensitive[0]);
    }

    [Theory]
    [InlineData(GameVersion.N100F, typeof(N100FEvent))]
    [InlineData(GameVersion.BFBB, typeof(BFBBEvent))]
    [InlineData(GameVersion.Incredibles, typeof(IncrediblesEvent))]
    [InlineData(GameVersion.TSSM, typeof(TSSMEvent))]
    [InlineData(GameVersion.ROTU, typeof(ROTUEvent))]
    [InlineData(GameVersion.Ratatouille, typeof(RatatouilleEvent))]
    public void LinkEditor_GetEventEnumCache_CachesPerGameVersion(GameVersion game, Type expectedEnumType)
    {
        Assert.Equal(expectedEnumType, LinkEditor.GetEventEnumType(game));

        var first = LinkEditor.GetEventEnumCache(game);
        var second = LinkEditor.GetEventEnumCache(game);

        Assert.Same(first.Values, second.Values);
        Assert.Same(first.AutoComplete, second.AutoComplete);

        Array expectedValues = Enum.GetValues(expectedEnumType);
        Assert.Equal(expectedValues.Length, first.Values.Length);
        Assert.Equal(expectedValues.Length, first.AutoComplete.Count);
        Assert.Equal(expectedValues.GetValue(0), first.Values[0]);
        Assert.Equal(expectedValues.GetValue(0).ToString(), first.AutoComplete[0]);
    }

    [Fact]
    public void LinkEditor_GetEventEnumCache_SeparatesIncrediblesAndTssm()
    {
        var incredibles = LinkEditor.GetEventEnumCache(GameVersion.Incredibles);
        var tssm = LinkEditor.GetEventEnumCache(GameVersion.TSSM);

        Assert.NotSame(incredibles.Values, tssm.Values);
        Assert.NotSame(incredibles.AutoComplete, tssm.AutoComplete);
        Assert.Equal(818, incredibles.Values.Length);
        Assert.Equal(818, incredibles.AutoComplete.Count);
        Assert.Equal(803, tssm.Values.Length);
        Assert.Equal(803, tssm.AutoComplete.Count);
    }

    [Fact]
    public void LinkEditor_NormalizePastedLink_NormalizesForAllLinkTypes()
    {
        var normal = new Link(GameVersion.Incredibles) { EventReceiveID = 5, Time = 2.5f, Flags = 7, Enabled = false, LinkType = LinkType.Timed };
        LinkEditor.NormalizePastedLink(normal, GameVersion.BFBB, LinkType.Normal);
        Assert.Equal(GameVersion.BFBB, normal.game);
        Assert.Equal(LinkType.Normal, normal.LinkType);
        Assert.Equal((ushort)5, normal.EventReceiveID);
        Assert.Equal(0f, normal.Time);
        Assert.Equal(0, normal.Flags);
        Assert.False(normal.Enabled);

        var timed = new Link(GameVersion.Incredibles) { EventReceiveID = 5, Time = 2.5f, Flags = 7, Enabled = false };
        LinkEditor.NormalizePastedLink(timed, GameVersion.BFBB, LinkType.Timed);
        Assert.Equal(GameVersion.BFBB, timed.game);
        Assert.Equal(LinkType.Timed, timed.LinkType);
        Assert.Equal((ushort)0, timed.EventReceiveID);
        Assert.Equal(2.5f, timed.Time);
        Assert.Equal(7, timed.Flags);
        Assert.False(timed.Enabled);

        var progress = new Link(GameVersion.Incredibles) { EventReceiveID = 5, Time = 0.5f, Flags = 7, Enabled = false };
        LinkEditor.NormalizePastedLink(progress, GameVersion.BFBB, LinkType.Progress);
        Assert.Equal(GameVersion.BFBB, progress.game);
        Assert.Equal(LinkType.Progress, progress.LinkType);
        Assert.Equal((ushort)0, progress.EventReceiveID);
        Assert.Equal(0.5f, progress.Time);
        Assert.Equal(0, progress.Flags);
        Assert.False(progress.Enabled);

        var timedRotu = new Link(GameVersion.BFBB) { EventReceiveID = 5, Time = 3.0f, Flags = 7, Enabled = false };
        LinkEditor.NormalizePastedLink(timedRotu, GameVersion.ROTU, LinkType.TimedRotu);
        Assert.Equal(GameVersion.ROTU, timedRotu.game);
        Assert.Equal(LinkType.TimedRotu, timedRotu.LinkType);
        Assert.Equal((ushort)0, timedRotu.EventReceiveID);
        Assert.Equal(3.0f, timedRotu.Time);
        Assert.Equal(7, timedRotu.Flags);
        Assert.True(timedRotu.Enabled);
    }

    [Fact]
    public void LinkEditor_FieldParsingHelpers_ParseValidValuesAndRejectInvalidValues()
    {
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            HexUIntTypeConverter.Legacy = true;
            Assert.Equal((AssetID)0x1234ABCDu, LinkEditor.ParseAssetID("1234ABCD"));
            Assert.Throws<FormatException>(() => LinkEditor.ParseAssetID("NOT_HEX"));

            HexUIntTypeConverter.Legacy = false;
            Assert.Equal((AssetID)0xDEADBEEFu, LinkEditor.ParseAssetID("0xDEADBEEF"));
        }
        finally
        {
            HexUIntTypeConverter.Legacy = previousLegacy;
        }

        Assert.Equal(42, LinkEditor.ParseLinkFlags("42"));
        Assert.Throws<FormatException>(() => LinkEditor.ParseLinkFlags("abc"));

        string formattedFloat = 3.5f.ToString(CultureInfo.InvariantCulture);
        Assert.Equal(3.5f, LinkEditor.ParseLinkFloatParameter(formattedFloat));
        Assert.Throws<FormatException>(() => LinkEditor.ParseLinkFloatParameter("not-a-float"));
    }

    [Fact]
    public void InternalModelEditor_CachedAtomicFlags_MatchesEnumValuesAndReusesArray()
    {
        var expected = Enum.GetValues(typeof(AtomicFlags)).Cast<object>().ToArray();
        var cached = InternalModelEditor.CachedAtomicFlags;

        Assert.NotEmpty(cached);
        Assert.Equal(expected, cached);
        Assert.Same(cached, InternalModelEditor.CachedAtomicFlags);
    }
}
