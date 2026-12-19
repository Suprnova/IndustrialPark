using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest;

public sealed class LinkListCodecAndContextResolverTests
{
    [Theory]
    [InlineData(false, 0x44332211u)]
    [InlineData(true, 0x11223344u)]
    public void ParameterCodec_RawParameter_RespectsEndianness(bool isBigEndian, uint expectedUInt32)
    {
        ImmutableArray<Parameter> parameters = ImmutableArray.Create<Parameter>(
            new RawParameter([0x11, 0x22, 0x33, 0x44]));

        Assert.Equal(LinkParameterKind.Raw, LinkListCodec.GetParameterKind(parameters, 0));
        uint decoded = LinkListCodec.ParameterToUInt32(parameters, 0, isBigEndian);
        Assert.Equal(expectedUInt32, decoded);

        Parameter reencoded = LinkListCodec.UInt32ToParameter(decoded, LinkParameterKind.Raw, isBigEndian);
        var raw = Assert.IsType<RawParameter>(reencoded);
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, raw.Bytes.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NormalLinks_RoundTrip_AllParameterSubtypesAndFields(bool isBigEndian)
    {
        byte[] rawBytes = [0xDE, 0xAD, 0xBE, 0xEF];
        var evilLinks = new List<EvilLink>
        {
            new()
            {
                SourceEvent = (short)BFBBEvent.SceneBegin,
                DestinationEvent = (short)BFBBEvent.Enable,
                DestinationAssetId = new AssetId(0x10000001u),
                ParamWidgetAssetId = new AssetId(0x10000002u),
                CheckAssetId = new AssetId(0x10000003u),
                Params = ImmutableArray.Create<Parameter>(
                    new FloatParameter(-3.25f),
                    new IntParameter(-123456),
                    new AssetIdParameter(new AssetId(0xCAFEBABEu)),
                    new RawParameter(rawBytes))
            }
        };

        IpLink[] legacy = LinkListCodec.ToIndustrialParkLinks(evilLinks, GameVersion.Incredibles, LinkType.Normal, isBigEndian);
        Assert.Single(legacy);
        IpLink link = legacy[0];
        Assert.Equal(GameVersion.Incredibles, link.game);
        Assert.Equal(LinkType.Normal, link.LinkType);
        Assert.Equal((ushort)BFBBEvent.SceneBegin, link.EventReceiveID);
        Assert.Equal((ushort)BFBBEvent.Enable, link.EventSendID);
        Assert.Equal((AssetID)0x10000001u, link.TargetAsset);
        Assert.Equal((AssetID)0x10000002u, link.ArgumentAsset);
        Assert.Equal((AssetID)0x10000003u, link.SourceCheckAsset);
        Assert.Equal(LinkParameterKind.Float, link.ParameterKind1);
        Assert.Equal(LinkParameterKind.Int, link.ParameterKind2);
        Assert.Equal(LinkParameterKind.AssetId, link.ParameterKind3);
        Assert.Equal(LinkParameterKind.Raw, link.ParameterKind4);
        Assert.Equal(-3.25f, link.FloatParameter1);
        Assert.Equal(unchecked((uint)-123456), (uint)link.Parameter2);
        Assert.Equal(0xCAFEBABEu, (uint)link.Parameter3);
        Assert.Equal(isBigEndian ? 0xDEADBEEFu : 0xEFBEADDEu, (uint)link.Parameter4);

        List<EvilLink> roundTripped = LinkListCodec.ToEvilHopLinks(legacy, isBigEndian);
        Assert.Single(roundTripped);
        EvilLink rt = roundTripped[0];
        Assert.Equal((short)BFBBEvent.SceneBegin, rt.SourceEvent);
        Assert.Equal((short)BFBBEvent.Enable, rt.DestinationEvent);
        Assert.Equal(0x10000001u, rt.DestinationAssetId.Value);
        Assert.Equal(0x10000002u, rt.ParamWidgetAssetId.Value);
        Assert.Equal(0x10000003u, rt.CheckAssetId.Value);
        Assert.Equal(-3.25f, Assert.IsType<FloatParameter>(rt.Params[0]).Value);
        Assert.Equal(-123456, Assert.IsType<IntParameter>(rt.Params[1]).Value);
        Assert.Equal(0xCAFEBABEu, Assert.IsType<AssetIdParameter>(rt.Params[2]).Value.Value);
        Assert.Equal(rawBytes, Assert.IsType<RawParameter>(rt.Params[3]).Bytes.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScriptEvents_RoundTrip_AllParameterSubtypesAndFields(bool isBigEndian)
    {
        byte[] rawBytes = [0x01, 0x02, 0x03, 0x04];
        var scriptEvents = new List<ScriptAsset.ScriptEvent>
        {
            new()
            {
                Time = 4.75f,
                WidgetId = new AssetId(0x20000001u),
                ParamEvent = (uint)ROTUEvent.Enable,
                ParamWidgetId = new AssetId(0x20000002u),
                Enabled = false,
                Param = ImmutableArray.Create<Parameter>(
                    new FloatParameter(1.5f),
                    new IntParameter(42),
                    new AssetIdParameter(new AssetId(0x20000003u)),
                    new RawParameter(rawBytes))
            }
        };

        IpLink[] legacy = LinkListCodec.ToIndustrialParkScriptLinks(scriptEvents, GameVersion.ROTU, LinkType.TimedRotu, isBigEndian);
        Assert.Single(legacy);
        IpLink link = legacy[0];
        Assert.Equal(GameVersion.ROTU, link.game);
        Assert.Equal(LinkType.TimedRotu, link.LinkType);
        Assert.Equal(4.75f, link.Time);
        Assert.False(link.Enabled);
        Assert.Equal((AssetID)0x20000001u, link.TargetAsset);
        Assert.Equal((ushort)ROTUEvent.Enable, link.EventSendID);
        Assert.Equal((AssetID)0x20000002u, link.ArgumentAsset);
        Assert.Equal(isBigEndian ? 0x01020304u : 0x04030201u, (uint)link.Parameter4);

        List<ScriptAsset.ScriptEvent> roundTripped = LinkListCodec.ToEvilHopScriptEvents(legacy, isBigEndian);
        Assert.Single(roundTripped);
        ScriptAsset.ScriptEvent rt = roundTripped[0];
        Assert.Equal(4.75f, rt.Time);
        Assert.False(rt.Enabled);
        Assert.Equal(0x20000001u, rt.WidgetId.Value);
        Assert.Equal((uint)ROTUEvent.Enable, rt.ParamEvent);
        Assert.Equal(0x20000002u, rt.ParamWidgetId.Value);
        Assert.Equal(1.5f, Assert.IsType<FloatParameter>(rt.Param[0]).Value);
        Assert.Equal(42, Assert.IsType<IntParameter>(rt.Param[1]).Value);
        Assert.Equal(0x20000003u, Assert.IsType<AssetIdParameter>(rt.Param[2]).Value.Value);
        Assert.Equal(rawBytes, Assert.IsType<RawParameter>(rt.Param[3]).Bytes.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProgressEvents_RoundTrip_AllParameterSubtypesAndFields(bool isBigEndian)
    {
        byte[] rawBytes = [0xAA, 0xBB, 0xCC, 0xDD];
        var progressEvents = new List<ProgressScriptAsset.ProgressEvent>
        {
            new()
            {
                Percent = 0.625f,
                Flags = (ProgressScriptAsset.Behavior)3,
                WidgetId = new AssetId(0x30000001u),
                ParamEvent = (uint)BFBBEvent.GiveShinyObjects,
                ParamWidgetId = new AssetId(0x30000002u),
                Param = ImmutableArray.Create<Parameter>(
                    new FloatParameter(9.5f),
                    new IntParameter(-7),
                    new AssetIdParameter(new AssetId(0x30000003u)),
                    new RawParameter(rawBytes))
            }
        };

        IpLink[] legacy = LinkListCodec.ToIndustrialParkProgressLinks(progressEvents, GameVersion.BFBB, isBigEndian);
        Assert.Single(legacy);
        IpLink link = legacy[0];
        Assert.Equal(GameVersion.BFBB, link.game);
        Assert.Equal(LinkType.Progress, link.LinkType);
        Assert.Equal(0.625f, link.Time);
        Assert.Equal(3, link.Flags);
        Assert.Equal((AssetID)0x30000001u, link.TargetAsset);
        Assert.Equal((ushort)BFBBEvent.GiveShinyObjects, link.EventSendID);
        Assert.Equal((AssetID)0x30000002u, link.ArgumentAsset);
        Assert.Equal(isBigEndian ? 0xAABBCCDDu : 0xDDCCBBAAu, (uint)link.Parameter4);

        List<ProgressScriptAsset.ProgressEvent> roundTripped = LinkListCodec.ToEvilHopProgressEvents(legacy, isBigEndian);
        Assert.Single(roundTripped);
        ProgressScriptAsset.ProgressEvent rt = roundTripped[0];
        Assert.Equal(0.625f, rt.Percent);
        Assert.Equal((ProgressScriptAsset.Behavior)3, rt.Flags);
        Assert.Equal(0x30000001u, rt.WidgetId.Value);
        Assert.Equal((uint)BFBBEvent.GiveShinyObjects, rt.ParamEvent);
        Assert.Equal(0x30000002u, rt.ParamWidgetId.Value);
        Assert.Equal(9.5f, Assert.IsType<FloatParameter>(rt.Param[0]).Value);
        Assert.Equal(-7, Assert.IsType<IntParameter>(rt.Param[1]).Value);
        Assert.Equal(0x30000003u, Assert.IsType<AssetIdParameter>(rt.Param[2]).Value.Value);
        Assert.Equal(rawBytes, Assert.IsType<RawParameter>(rt.Param[3]).Bytes.ToArray());
    }

    [Fact]
    public void Codecs_HandleNullEmptyAndMalformedParameterEdgeCases()
    {
        // Null and empty collections
        Assert.Empty(LinkListCodec.ToIndustrialParkLinks(null, GameVersion.BFBB, LinkType.Normal));
        Assert.Empty(LinkListCodec.ToIndustrialParkLinks([], GameVersion.BFBB, LinkType.Normal));
        Assert.Empty(LinkListCodec.ToEvilHopLinks(null));
        Assert.Empty(LinkListCodec.ToIndustrialParkScriptLinks(null, GameVersion.BFBB, LinkType.Timed));
        Assert.Empty(LinkListCodec.ToIndustrialParkScriptLinks([], GameVersion.BFBB, LinkType.Timed));
        Assert.Empty(LinkListCodec.ToEvilHopScriptEvents(null));
        Assert.Empty(LinkListCodec.ToIndustrialParkProgressLinks(null, GameVersion.BFBB));
        Assert.Empty(LinkListCodec.ToIndustrialParkProgressLinks([], GameVersion.BFBB));
        Assert.Empty(LinkListCodec.ToEvilHopProgressEvents(null));

        // Null elements inside EvilHop lists produce default legacy links; null legacy links are skipped on write-back
        IpLink[] fromNullEvil = LinkListCodec.ToIndustrialParkLinks([null], GameVersion.BFBB, LinkType.Normal);
        Assert.Single(fromNullEvil);
        Assert.Equal(0u, (uint)fromNullEvil[0].TargetAsset);

        IpLink[] fromNullScript = LinkListCodec.ToIndustrialParkScriptLinks([null], GameVersion.BFBB, LinkType.Timed);
        Assert.Single(fromNullScript);

        IpLink[] fromNullProgress = LinkListCodec.ToIndustrialParkProgressLinks([null], GameVersion.BFBB);
        Assert.Single(fromNullProgress);

        Assert.Empty(LinkListCodec.ToEvilHopLinks([null]));
        Assert.Empty(LinkListCodec.ToEvilHopScriptEvents([null]));
        Assert.Empty(LinkListCodec.ToEvilHopProgressEvents([null]));

        // Default ImmutableArray<Parameter> and out-of-range indices
        ImmutableArray<Parameter> defaultParams = default;
        Assert.Equal(LinkParameterKind.Unknown, LinkListCodec.GetParameterKind(defaultParams, 0));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(defaultParams, 0, false));

        // Uninitialized RawParameter (Bytes.IsDefault == true) and null parameter in a short array
        var uninitializedRaw = (RawParameter)RuntimeHelpers.GetUninitializedObject(typeof(RawParameter));
        ImmutableArray<Parameter> shortParams = ImmutableArray.Create<Parameter>(
            uninitializedRaw,
            null);

        Assert.Equal(LinkParameterKind.Unknown, LinkListCodec.GetParameterKind(shortParams, -1));
        Assert.Equal(LinkParameterKind.Unknown, LinkListCodec.GetParameterKind(shortParams, 2));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(shortParams, -1, false));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(shortParams, 2, true));

        // Uninitialized RawParameter and null parameter decode as 0u
        Assert.Equal(LinkParameterKind.Raw, LinkListCodec.GetParameterKind(shortParams, 0));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(shortParams, 0, false));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(shortParams, 0, true));
        Assert.Equal(LinkParameterKind.Unknown, LinkListCodec.GetParameterKind(shortParams, 1));
        Assert.Equal(0u, LinkListCodec.ParameterToUInt32(shortParams, 1, false));

        // LinkParameterKind.Unknown encodes as IntParameter
        var unknownParam = Assert.IsType<IntParameter>(LinkListCodec.UInt32ToParameter(unchecked((uint)-99), LinkParameterKind.Unknown, false));
        Assert.Equal(-99, unknownParam.Value);
    }

    [Fact]
    public void CloneLegacyLinks_DeepCopiesAllFieldsAndIsolatesMultiTargetEdits()
    {
        Assert.Empty(LinkListCodec.CloneLegacyLinks(null));
        Assert.Empty(LinkListCodec.CloneLegacyLinks([]));

        var source = new IpLink(GameVersion.ROTU)
        {
            LinkType = LinkType.TimedRotu,
            TargetAsset = 0x40000001u,
            EventReceiveID = 11,
            EventSendID = 22,
            Parameter1 = 100u,
            Parameter2 = BitConverter.SingleToUInt32Bits(2.5f),
            Parameter3 = 0x40000002u,
            Parameter4 = 0xAABBCCDDu,
            ParameterKind1 = LinkParameterKind.Int,
            ParameterKind2 = LinkParameterKind.Float,
            ParameterKind3 = LinkParameterKind.AssetId,
            ParameterKind4 = LinkParameterKind.Raw,
            ArgumentAsset = 0x40000003u,
            SourceCheckAsset = 0x40000004u,
            Time = 3.25f,
            Flags = 5,
            Enabled = false
        };

        IpLink[] original = [source, null];
        IpLink[] targetA = LinkListCodec.CloneLegacyLinks(original);
        IpLink[] targetB = LinkListCodec.CloneLegacyLinks(original);

        Assert.Equal(2, targetA.Length);
        Assert.Equal(2, targetB.Length);
        Assert.Null(targetA[1]);
        Assert.Null(targetB[1]);
        Assert.NotSame(original, targetA);
        Assert.NotSame(targetA, targetB);
        Assert.NotSame(source, targetA[0]);
        Assert.NotSame(targetA[0], targetB[0]);

        IpLink clone = targetA[0];
        Assert.Equal(source.game, clone.game);
        Assert.Equal(source.LinkType, clone.LinkType);
        Assert.Equal(source.TargetAsset, clone.TargetAsset);
        Assert.Equal(source.EventReceiveID, clone.EventReceiveID);
        Assert.Equal(source.EventSendID, clone.EventSendID);
        Assert.Equal(source.Parameter1, clone.Parameter1);
        Assert.Equal(source.Parameter2, clone.Parameter2);
        Assert.Equal(source.Parameter3, clone.Parameter3);
        Assert.Equal(source.Parameter4, clone.Parameter4);
        Assert.Equal(source.ParameterKind1, clone.ParameterKind1);
        Assert.Equal(source.ParameterKind2, clone.ParameterKind2);
        Assert.Equal(source.ParameterKind3, clone.ParameterKind3);
        Assert.Equal(source.ParameterKind4, clone.ParameterKind4);
        Assert.Equal(source.ArgumentAsset, clone.ArgumentAsset);
        Assert.Equal(source.SourceCheckAsset, clone.SourceCheckAsset);
        Assert.Equal(source.Time, clone.Time);
        Assert.Equal(source.Flags, clone.Flags);
        Assert.Equal(source.Enabled, clone.Enabled);

        // Mutating targetA does not affect original or targetB
        targetA[0].TargetAsset = 0x99999999u;
        targetA[0].Parameter1 = 999u;
        targetA[0].ParameterKind1 = LinkParameterKind.Raw;
        targetA[0].Enabled = true;

        Assert.Equal((AssetID)0x40000001u, source.TargetAsset);
        Assert.Equal((AssetID)100u, source.Parameter1);
        Assert.Equal(LinkParameterKind.Int, source.ParameterKind1);
        Assert.False(source.Enabled);

        Assert.Equal((AssetID)0x40000001u, targetB[0].TargetAsset);
        Assert.Equal((AssetID)100u, targetB[0].Parameter1);
        Assert.Equal(LinkParameterKind.Int, targetB[0].ParameterKind1);
        Assert.False(targetB[0].Enabled);
    }

    [Fact]
    public void ResolveLinkContext_RespectsProviderPrecedence()
    {
        var instanceContext = new LinkEditContext(GameVersion.Incredibles, LinkType.Progress, 0x11111111u, IsBigEndian: true);
        var serviceContext = new LinkEditContext(GameVersion.ROTU, LinkType.TimedRotu, 0x22222222u, IsBigEndian: false);

        var instanceProvider = new StubLinkContextProvider(instanceContext);
        var serviceProvider = new StubServiceProvider(new StubLinkContextProvider(serviceContext));
        var prop = new NamedPropertyDescriptor("Events");

        // 1. Instance ILinkContextProvider wins over IServiceProvider
        LinkEditContext resolvedFromInstance = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(instanceProvider, prop),
            serviceProvider);
        Assert.Equal(instanceContext, resolvedFromInstance);
        Assert.Equal("Events", instanceProvider.LastPropertyName);

        // 2. IServiceProvider ILinkContextProvider wins over AssetHost / assets
        var host = AssetHost.FromEvilHop(new PortalAsset { Id = new AssetId(0x33333333u) }, GameVersion.BFBB, Platform.PlayStation2);
        LinkEditContext resolvedFromService = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(host, prop),
            serviceProvider);
        Assert.Equal(serviceContext, resolvedFromService);
    }

    [Fact]
    public void ResolveLinkContext_ResolvesAssetHostEvilHopLegacyAndFallbackBranches()
    {
        // AssetHost wrapping EvilHop ScriptAsset (ROTU GameCube -> TimedRotu, big-endian; BFBB PS2 -> Timed, little-endian)
        var rotuEvilScript = new ScriptAsset { Id = new AssetId(0x50000001u), Name = "ROTU_EVIL_SCRP" };
        var rotuEvilScriptHost = AssetHost.FromEvilHop(rotuEvilScript, GameVersion.ROTU, Platform.GameCube);
        LinkEditContext hostEvilRotuEvents = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(rotuEvilScriptHost, new NamedPropertyDescriptor(nameof(ScriptAsset.Events))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.ROTU, LinkType.TimedRotu, 0x50000001u, IsBigEndian: true), hostEvilRotuEvents);

        LinkEditContext hostEvilRotuLinks = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(rotuEvilScriptHost, new NamedPropertyDescriptor(nameof(EvilHop.Assets.BaseAsset.Links))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.ROTU, LinkType.Normal, 0x50000001u, IsBigEndian: true), hostEvilRotuLinks);

        var bfbbEvilScriptHost = AssetHost.FromEvilHop(rotuEvilScript, GameVersion.BFBB, Platform.PlayStation2);
        LinkEditContext hostEvilBfbbEvents = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(bfbbEvilScriptHost, new NamedPropertyDescriptor(nameof(ScriptAsset.Events))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Timed, 0x50000001u, IsBigEndian: false), hostEvilBfbbEvents);

        // AssetHost wrapping EvilHop ProgressScriptAsset
        var evilProgress = new ProgressScriptAsset { Id = new AssetId(0x50000002u), Name = "EVIL_PGRS" };
        var evilProgressHost = AssetHost.FromEvilHop(evilProgress, GameVersion.Incredibles, Platform.GameCube);
        LinkEditContext hostEvilProgressEvents = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(evilProgressHost, new NamedPropertyDescriptor(nameof(ProgressScriptAsset.Events))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.Incredibles, LinkType.Progress, 0x50000002u, IsBigEndian: true), hostEvilProgressEvents);

        // AssetHost wrapping legacy AssetSCRP and AssetPGRS
        var legacyRotuScrp = new AssetSCRP("LEGACY_ROTU_SCRP") { assetID = 0x50000003u };
        legacyRotuScrp.SetGame(GameVersion.ROTU);
        var legacyRotuScrpHost = AssetHost.FromLegacy(legacyRotuScrp, Platform.GameCube);
        LinkEditContext hostLegacyScrpTimed = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyRotuScrpHost, new NamedPropertyDescriptor(nameof(AssetSCRP.TimedLinks))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.ROTU, LinkType.TimedRotu, 0x50000003u, IsBigEndian: true), hostLegacyScrpTimed);

        var legacyPgrs = new AssetPGRS("LEGACY_PGRS") { assetID = 0x50000004u };
        legacyPgrs.SetGame(GameVersion.Incredibles);
        var legacyPgrsHost = AssetHost.FromLegacy(legacyPgrs, Platform.PlayStation2);
        LinkEditContext hostLegacyPgrsProgress = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyPgrsHost, new NamedPropertyDescriptor(nameof(AssetPGRS.ProgressLinks))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.Incredibles, LinkType.Progress, 0x50000004u, IsBigEndian: false), hostLegacyPgrsProgress);

        // Direct EvilHop assets (without AssetHost)
        LinkEditContext directEvilScript = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(rotuEvilScript, new NamedPropertyDescriptor(nameof(ScriptAsset.Events))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Timed, 0x50000001u, IsBigEndian: false), directEvilScript);

        LinkEditContext directEvilScriptNormal = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(rotuEvilScript, new NamedPropertyDescriptor(nameof(EvilHop.Assets.BaseAsset.Links))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0x50000001u, IsBigEndian: false), directEvilScriptNormal);

        LinkEditContext directEvilProgress = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(evilProgress, new NamedPropertyDescriptor(nameof(ProgressScriptAsset.Events))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Progress, 0x50000002u, IsBigEndian: false), directEvilProgress);

        var portal = new PortalAsset { Id = new AssetId(0x50000005u), Name = "PORTAL" };
        LinkEditContext directEvilBase = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(portal, new NamedPropertyDescriptor(nameof(EvilHop.Assets.BaseAsset.Links))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0x50000005u, IsBigEndian: false), directEvilBase);

        // Direct legacy assets (without AssetHost)
        LinkEditContext directLegacyRotuScrp = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyRotuScrp, new NamedPropertyDescriptor(nameof(AssetSCRP.TimedLinks))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.ROTU, LinkType.TimedRotu, 0x50000003u, IsBigEndian: false), directLegacyRotuScrp);

        var legacyBfbbScrp = new AssetSCRP("LEGACY_BFBB_SCRP") { assetID = 0x50000006u };
        legacyBfbbScrp.SetGame(GameVersion.BFBB);
        LinkEditContext directLegacyBfbbScrp = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyBfbbScrp, new NamedPropertyDescriptor(nameof(AssetSCRP.TimedLinks))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Timed, 0x50000006u, IsBigEndian: false), directLegacyBfbbScrp);

        LinkEditContext directLegacyPgrs = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyPgrs, new NamedPropertyDescriptor(nameof(AssetPGRS.ProgressLinks))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.Incredibles, LinkType.Progress, 0x50000004u, IsBigEndian: false), directLegacyPgrs);

        var legacyTimer = new AssetTIMR("LEGACY_TIMR") { assetID = 0x50000007u };
        legacyTimer.SetGame(GameVersion.Incredibles);
        LinkEditContext directLegacyBase = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(legacyTimer, new NamedPropertyDescriptor(nameof(IndustrialPark.Assets.BaseAsset.Links))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.Incredibles, LinkType.Normal, 0x50000007u, IsBigEndian: false), directLegacyBase);

        // Multi-target array unwrapping
        LinkEditContext multiTargetContext = LinkEditContextResolver.ResolveLinkContext(
            new StubTypeDescriptorContext(new object[] { legacyTimer, portal }, new NamedPropertyDescriptor(nameof(IndustrialPark.Assets.BaseAsset.Links))),
            null);
        Assert.Equal(new LinkEditContext(GameVersion.Incredibles, LinkType.Normal, 0x50000007u, IsBigEndian: false), multiTargetContext);

        // Fallback defaults for null context and unrecognized instances
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0u, IsBigEndian: false), LinkEditContextResolver.ResolveLinkContext(null, null));
        Assert.Equal(new LinkEditContext(GameVersion.BFBB, LinkType.Normal, 0u, IsBigEndian: false), LinkEditContextResolver.ResolveLinkContext(new StubTypeDescriptorContext(new object()), null));
    }

    [Fact]
    public void LinkListEditor_ForwardingShims_DelegateToCodecAndResolver()
    {
        var portal = new PortalAsset { Id = new AssetId(0x60000001u) };
        var ctx = new StubTypeDescriptorContext(portal, new NamedPropertyDescriptor(nameof(EvilHop.Assets.BaseAsset.Links)));

        Assert.Equal(
            LinkEditContextResolver.ResolveLinkContext(ctx, null),
            LinkListEditor.ResolveLinkContext(ctx, null));

        var evilLink = new EvilLink
        {
            SourceEvent = 1,
            DestinationEvent = 2,
            DestinationAssetId = new AssetId(0x60000002u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(10),
                new FloatParameter(2.0f),
                new AssetIdParameter(new AssetId(0x60000003u)),
                new RawParameter([0x10, 0x20, 0x30, 0x40]))
        };

        IpLink[] viaShim = LinkListEditor.ToIndustrialParkLinks([evilLink], GameVersion.BFBB, LinkType.Normal, isBigEndian: true);
        IpLink[] viaCodec = LinkListCodec.ToIndustrialParkLinks([evilLink], GameVersion.BFBB, LinkType.Normal, isBigEndian: true);
        Assert.Equal((uint)viaCodec[0].Parameter4, (uint)viaShim[0].Parameter4);

        List<EvilLink> backViaShim = LinkListEditor.ToEvilHopLinks(viaShim, isBigEndian: true);
        Assert.Single(backViaShim);
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0x40 }, Assert.IsType<RawParameter>(backViaShim[0].Params[3]).Bytes.ToArray());

        IpLink[] clonedViaShim = LinkListEditor.CloneLegacyLinks(viaShim);
        Assert.Single(clonedViaShim);
        Assert.NotSame(viaShim[0], clonedViaShim[0]);
    }

    private sealed class StubLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public string LastPropertyName { get; private set; }

        public LinkEditContext GetLinkEditContext(string propertyName)
        {
            LastPropertyName = propertyName;
            return context;
        }
    }

    private sealed class StubServiceProvider(ILinkContextProvider contextProvider) : IServiceProvider
    {
        public object GetService(Type serviceType) =>
            serviceType == typeof(ILinkContextProvider) ? contextProvider : null;
    }

    private sealed class StubTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor = null) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    private sealed class NamedPropertyDescriptor(string name) : PropertyDescriptor(name, null)
    {
        public override Type ComponentType => typeof(object);
        public override bool IsReadOnly => false;
        public override Type PropertyType => typeof(object);
        public override bool CanResetValue(object component) => false;
        public override object GetValue(object component) => null;
        public override void ResetValue(object component) { }
        public override void SetValue(object component, object value) { }
        public override bool ShouldSerializeValue(object component) => false;
    }
}
