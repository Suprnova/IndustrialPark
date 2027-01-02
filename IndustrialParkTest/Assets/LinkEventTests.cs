using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.Assets;

public class LinkEventTests
{
    private sealed class StubVerificationService : IAssetVerificationService
    {
        public bool AssetExists(uint assetID) => true;
        public bool HasReferencesTo(uint assetID) => true;
        public void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result) { }
        public void VerifyAsset(GenericAssetDataContainer container, List<string> result) { }
        public void VerifyAsset(object asset, List<string> result) { }
    }

    [Theory]
    [InlineData(GameVersion.N100F, 306)]
    [InlineData(GameVersion.BFBB, 541)]
    [InlineData(GameVersion.TSSM, 803)]
    [InlineData(GameVersion.Incredibles, 818)]
    [InlineData(GameVersion.ROTU, 1032)]
    [InlineData(GameVersion.Ratatouille, 1109)]
    public void Link_Verify_RejectsZeroAndEventCount_AcceptsMaxValidId(GameVersion game, int expectedCount)
    {
        Assert.Equal(expectedCount, GameEvents.CountOf(game));
        var verifier = new StubVerificationService();

        var zeroLink = new Link(game) { EventReceiveID = 0, EventSendID = 0, TargetAsset = 1 };
        var zeroErrors = new List<string>();
        zeroLink.Verify(verifier, zeroErrors);
        Assert.Contains(zeroErrors, e => e.Contains("receives event of unknown type: 0"));
        Assert.Contains(zeroErrors, e => e.Contains("sends event of unknown type: 0"));

        var atCountLink = new Link(game) { EventReceiveID = (ushort)expectedCount, EventSendID = (ushort)expectedCount, TargetAsset = 1 };
        var atCountErrors = new List<string>();
        atCountLink.Verify(verifier, atCountErrors);
        Assert.Contains(atCountErrors, e => e.Contains($"receives event of unknown type: {expectedCount}"));
        Assert.Contains(atCountErrors, e => e.Contains($"sends event of unknown type: {expectedCount}"));

        var maxValidLink = new Link(game) { EventReceiveID = (ushort)(expectedCount - 1), EventSendID = 1, TargetAsset = 1 };
        var validErrors = new List<string>();
        maxValidLink.Verify(verifier, validErrors);
        Assert.Empty(validErrors);
    }

    [Theory]
    [InlineData((ushort)304, "DispatcherScreenAdjustON")]
    [InlineData((ushort)305, "DispatcherScreenAdjustOFF")]
    public void N100F_PalEvents304And305_AreValidAndNamed(ushort eventId, string expectedName)
    {
        var verifier = new StubVerificationService();
        var link = new Link(GameVersion.N100F)
        {
            EventReceiveID = eventId,
            EventSendID = eventId,
            TargetAsset = 0x12345678
        };

        var errors = new List<string>();
        link.Verify(verifier, errors);
        Assert.Empty(errors);

        Assert.StartsWith($"{expectedName} => {expectedName} => ", link.ToString());
        Assert.Equal(expectedName, ArchiveTransformer.FormatEventName(GameVersion.N100F, eventId));

        var cache = LinkEditorAutocompleteCache.GetEventEnumCache(GameVersion.N100F);
        Assert.Equal(306, cache.Values.Length);
        Assert.Equal(expectedName, cache.Values[eventId].ToString());
        Assert.Equal(expectedName, cache.AutoComplete[eventId]);
    }

    [Fact]
    public void Link_Verify_Rejects803To817ForTssm_Accepts803To817ForIncredibles()
    {
        var verifier = new StubVerificationService();

        for (ushort eventId = 803; eventId <= 817; eventId++)
        {
            var tssmLink = new Link(GameVersion.TSSM)
            {
                EventReceiveID = eventId,
                EventSendID = eventId,
                TargetAsset = 1
            };
            var tssmErrors = new List<string>();
            tssmLink.Verify(verifier, tssmErrors);
            Assert.Contains(tssmErrors, e => e.Contains($"receives event of unknown type: {eventId}"));
            Assert.Contains(tssmErrors, e => e.Contains($"sends event of unknown type: {eventId}"));

            var incLink = new Link(GameVersion.Incredibles)
            {
                EventReceiveID = eventId,
                EventSendID = eventId,
                TargetAsset = 1
            };
            var incErrors = new List<string>();
            incLink.Verify(verifier, incErrors);
            Assert.Empty(incErrors);
        }
    }

    [Fact]
    public void LinkEditorAutocompleteCache_SeparatesTssmAndIncredibles()
    {
        Assert.Equal(typeof(TSSMEvent), LinkEditorAutocompleteCache.GetEventEnumType(GameVersion.TSSM));
        Assert.Equal(typeof(IncrediblesEvent), LinkEditorAutocompleteCache.GetEventEnumType(GameVersion.Incredibles));

        var tssm = LinkEditorAutocompleteCache.GetEventEnumCache(GameVersion.TSSM);
        var incredibles = LinkEditorAutocompleteCache.GetEventEnumCache(GameVersion.Incredibles);

        Assert.NotSame(tssm.Values, incredibles.Values);
        Assert.NotSame(tssm.AutoComplete, incredibles.AutoComplete);
        Assert.Equal(803, tssm.Values.Length);
        Assert.Equal(803, tssm.AutoComplete.Count);
        Assert.Equal(818, incredibles.Values.Length);
        Assert.Equal(818, incredibles.AutoComplete.Count);
    }

    [Fact]
    public void Link_ToString_And_ArchiveTransformer_FormatEventName_UseGameEventsWithNumericFallback()
    {
        var validLink = new Link(GameVersion.BFBB)
        {
            EventReceiveBFBB = BFBBEvent.SceneBegin,
            EventSendBFBB = BFBBEvent.SetSkyDome,
            TargetAsset = 0x11223344
        };
        Assert.StartsWith("SceneBegin => SetSkyDome => ", validLink.ToString());
        Assert.Equal("SceneBegin", ArchiveTransformer.FormatEventName(GameVersion.BFBB, (ushort)BFBBEvent.SceneBegin));
        Assert.Equal("SetSkyDome", ArchiveTransformer.FormatEventName(GameVersion.BFBB, (ushort)BFBBEvent.SetSkyDome));

        // Out-of-range in TSSM (803 is Incredibles-only) falls back to numeric string
        var tssmOutOfRange = new Link(GameVersion.TSSM)
        {
            EventReceiveID = 803,
            EventSendID = ushort.MaxValue,
            TargetAsset = 0x11223344
        };
        Assert.StartsWith("803 => 65535 => ", tssmOutOfRange.ToString());
        Assert.Equal("803", ArchiveTransformer.FormatEventName(GameVersion.TSSM, 803));
        Assert.Equal("65535", ArchiveTransformer.FormatEventName(GameVersion.TSSM, ushort.MaxValue));

        // Valid in Incredibles (803)
        var incInRange = new Link(GameVersion.Incredibles)
        {
            EventReceiveID = 803,
            EventSendID = 817,
            TargetAsset = 0x11223344
        };
        string expected803 = GameEvents.NameOf(GameVersion.Incredibles, 803);
        string expected817 = GameEvents.NameOf(GameVersion.Incredibles, 817);
        Assert.NotNull(expected803);
        Assert.NotNull(expected817);
        Assert.StartsWith($"{expected803} => {expected817} => ", incInRange.ToString());
        Assert.Equal(expected803, ArchiveTransformer.FormatEventName(GameVersion.Incredibles, 803));
        Assert.Equal(expected817, ArchiveTransformer.FormatEventName(GameVersion.Incredibles, 817));
    }

    [Fact]
    public void LegacyClipboardJson_WithOldEnumWrapperFields_DeserializesCleanly()
    {
        var baseLinks = new[]
        {
            new Link(GameVersion.BFBB)
            {
                TargetAsset = 0x12345678,
                EventReceiveID = 87,
                EventSendID = 306,
                Enabled = true
            },
            new Link(GameVersion.BFBB)
            {
                TargetAsset = 0x12345678,
                EventReceiveID = 87,
                EventSendID = 307,
                Enabled = true
            }
        };

        var legacyArray = JArray.Parse(LinkEditorCoordinator.SerializeLinks(baseLinks));
        var first = (JObject)legacyArray[0];
        first["EventReceiveScooby"] = 87;
        first["EventSendScooby"] = 306;
        first["EventReceiveBFBB"] = 87;
        first["EventSendBFBB"] = 306;
        first["EventReceiveTSSM"] = 87;
        first["EventSendTSSM"] = 306;
        first["EventReceiveROTU"] = 87;
        first["EventSendROTU"] = 306;
        first["EventReceiveRatProto"] = 87;
        first["EventSendRatProto"] = 306;

        var second = (JObject)legacyArray[1];
        second["EventReceiveBFBB"] = "ScenePrepare";
        second["EventSendBFBB"] = "Connect_IOwnYou";
        second["EventSendTSSM"] = "CollisionVisibleOff";

        string legacyJson = legacyArray.ToString();
        var links = LinkEditorCoordinator.DeserializeAndNormalizeLinks(legacyJson, GameVersion.BFBB, LinkType.Normal);

        Assert.NotNull(links);
        Assert.Equal(2, links.Count);
        Assert.Equal((uint)0x12345678, (uint)links[0].TargetAsset);
        Assert.Equal((ushort)87, links[0].EventReceiveID);
        Assert.Equal((ushort)306, links[0].EventSendID);
        Assert.Equal(BFBBEvent.SceneBegin, links[0].EventReceiveBFBB);
        Assert.Equal(BFBBEvent.SetSkyDome, links[0].EventSendBFBB);

        Assert.Equal((uint)0x12345678, (uint)links[1].TargetAsset);
        Assert.Equal((ushort)87, links[1].EventReceiveID);
        Assert.Equal((ushort)307, links[1].EventSendID);
        Assert.Equal(BFBBEvent.ConnectToChild, links[1].EventSendBFBB);

        // Re-serializing should omit [JsonIgnore] wrapper properties while keeping EventReceiveID/EventSendID
        string reserialized = LinkEditorCoordinator.SerializeLinks([links[0]]);
        var reserializedObj = (JObject)JArray.Parse(reserialized)[0];
        Assert.Equal(87, reserializedObj["EventReceiveID"]!.Value<int>());
        Assert.Equal(306, reserializedObj["EventSendID"]!.Value<int>());
        Assert.Null(reserializedObj["EventReceiveBFBB"]);
        Assert.Null(reserializedObj["EventSendTSSM"]);
        Assert.Null(reserializedObj["EventReceiveIncredibles"]);
    }

    [Theory]
    [InlineData(LinkType.Timed)]
    [InlineData(LinkType.TimedRotu)]
    [InlineData(LinkType.Progress)]
    public void Link_Verify_NonNormalLinkTypes_AllowZeroReceiveEvent_AndValidateSendEvent(LinkType linkType)
    {
        var verifier = new StubVerificationService();

        var validLink = new Link(GameVersion.TSSM)
        {
            LinkType = linkType,
            EventReceiveID = 0,
            EventSendID = (ushort)TSSMEvent.Enable,
            TargetAsset = 1
        };
        var validErrors = new List<string>();
        validLink.Verify(verifier, validErrors);
        Assert.Empty(validErrors);

        var zeroSendLink = new Link(GameVersion.TSSM)
        {
            LinkType = linkType,
            EventReceiveID = 0,
            EventSendID = 0,
            TargetAsset = 1
        };
        var zeroSendErrors = new List<string>();
        zeroSendLink.Verify(verifier, zeroSendErrors);
        Assert.Single(zeroSendErrors);
        Assert.Contains("sends event of unknown type: 0", zeroSendErrors[0]);

        var outOfRangeSendLink = new Link(GameVersion.TSSM)
        {
            LinkType = linkType,
            EventReceiveID = 0,
            EventSendID = 803,
            TargetAsset = 1
        };
        var outOfRangeSendErrors = new List<string>();
        outOfRangeSendLink.Verify(verifier, outOfRangeSendErrors);
        Assert.Single(outOfRangeSendErrors);
        Assert.Contains("sends event of unknown type: 803", outOfRangeSendErrors[0]);
    }

    [Fact]
    public void Link_Verify_NormalLinkType_StillRejectsZeroAndOutOfRangeReceiveEvent()
    {
        var verifier = new StubVerificationService();

        var zeroReceive = new Link(GameVersion.TSSM)
        {
            LinkType = LinkType.Normal,
            EventReceiveID = 0,
            EventSendID = (ushort)TSSMEvent.Enable,
            TargetAsset = 1
        };
        var zeroReceiveErrors = new List<string>();
        zeroReceive.Verify(verifier, zeroReceiveErrors);
        Assert.Single(zeroReceiveErrors);
        Assert.Contains("receives event of unknown type: 0", zeroReceiveErrors[0]);

        var outOfRangeReceive = new Link(GameVersion.TSSM)
        {
            LinkType = LinkType.Normal,
            EventReceiveID = 803,
            EventSendID = (ushort)TSSMEvent.Enable,
            TargetAsset = 1
        };
        var outOfRangeReceiveErrors = new List<string>();
        outOfRangeReceive.Verify(verifier, outOfRangeReceiveErrors);
        Assert.Single(outOfRangeReceiveErrors);
        Assert.Contains("receives event of unknown type: 803", outOfRangeReceiveErrors[0]);
    }
}
