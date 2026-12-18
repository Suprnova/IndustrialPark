using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Xunit;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopLinkParameterSubtypeTests
{
    [Fact]
    public void LinkParameterKinds_CloneJsonAndBrowsableMetadata_WorkAsExpected()
    {
        var link = new IpLink(GameVersion.BFBB)
        {
            Parameter1 = 0x11223344u,
            Parameter2 = BitConverter.SingleToUInt32Bits(2.5f),
            Parameter3 = 0xCAFEBABEu,
            Parameter4 = 0x44332211u
        };

        link.SetParameterKind(0, LinkParameterKind.Int);
        link.SetParameterKind(1, LinkParameterKind.Float);
        link.SetParameterKind(2, LinkParameterKind.AssetId);
        link.SetParameterKind(3, LinkParameterKind.Raw);

        Assert.Equal(LinkParameterKind.Int, link.GetParameterKind(0));
        Assert.Equal(LinkParameterKind.Float, link.GetParameterKind(1));
        Assert.Equal(LinkParameterKind.AssetId, link.GetParameterKind(2));
        Assert.Equal(LinkParameterKind.Raw, link.GetParameterKind(3));

        Assert.Throws<ArgumentOutOfRangeException>(() => link.GetParameterKind(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => link.GetParameterKind(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => link.SetParameterKind(-1, LinkParameterKind.Int));
        Assert.Throws<ArgumentOutOfRangeException>(() => link.SetParameterKind(4, LinkParameterKind.Int));

        foreach (string propName in new[]
        {
            nameof(IpLink.ParameterKind1),
            nameof(IpLink.ParameterKind2),
            nameof(IpLink.ParameterKind3),
            nameof(IpLink.ParameterKind4)
        })
        {
            var prop = TypeDescriptor.GetProperties(typeof(IpLink))[propName];
            Assert.NotNull(prop);
            Assert.False(prop.IsBrowsable);
        }

        IpLink clone = link.Clone();
        Assert.Equal(LinkParameterKind.Int, clone.ParameterKind1);
        Assert.Equal(LinkParameterKind.Float, clone.ParameterKind2);
        Assert.Equal(LinkParameterKind.AssetId, clone.ParameterKind3);
        Assert.Equal(LinkParameterKind.Raw, clone.ParameterKind4);

        clone.SetParameterKind(2, LinkParameterKind.Unknown);
        Assert.Equal(LinkParameterKind.AssetId, link.ParameterKind3);

        string json = LinkEditorCoordinator.SerializeLinks([link]);
        List<IpLink> pasted = LinkEditorCoordinator.DeserializeAndNormalizeLinks(json, LinkType.Normal);
        Assert.Single(pasted);
        Assert.Equal(LinkParameterKind.Int, pasted[0].ParameterKind1);
        Assert.Equal(LinkParameterKind.Float, pasted[0].ParameterKind2);
        Assert.Equal(LinkParameterKind.AssetId, pasted[0].ParameterKind3);
        Assert.Equal(LinkParameterKind.Raw, pasted[0].ParameterKind4);

        // Unknown kinds are omitted from serialized JSON by DefaultValueHandling.Ignore
        var unknownLink = new IpLink(GameVersion.BFBB)
        {
            TargetAsset = 100u,
            EventReceiveID = 1,
            EventSendID = 2,
            Parameter1 = 7u,
            Parameter2 = 8u,
            Parameter3 = 9u,
            Parameter4 = 10u
        };
        string unknownJson = LinkEditorCoordinator.SerializeLinks([unknownLink]);
        Assert.DoesNotContain("ParameterKind", unknownJson, StringComparison.Ordinal);

        // Legacy JSON without ParameterKind1..4 deserializes as Unknown and converts to IntParameter
        string legacyJson = """
        [
          {
            "TargetAsset": { "value": 100 },
            "EventReceiveID": 1,
            "EventSendID": 2,
            "Parameter1": { "value": 7 },
            "Parameter2": { "value": 8 },
            "Parameter3": { "value": 9 },
            "Parameter4": { "value": 10 }
          }
        ]
        """;
        List<IpLink> legacyPasted = LinkEditorCoordinator.DeserializeAndNormalizeLinks(legacyJson, LinkType.Normal);
        Assert.Single(legacyPasted);
        Assert.Equal(LinkParameterKind.Unknown, legacyPasted[0].ParameterKind1);
        Assert.Equal(LinkParameterKind.Unknown, legacyPasted[0].ParameterKind2);
        Assert.Equal(LinkParameterKind.Unknown, legacyPasted[0].ParameterKind3);
        Assert.Equal(LinkParameterKind.Unknown, legacyPasted[0].ParameterKind4);

        List<EvilLink> convertedLegacy = LinkListEditor.ToEvilHopLinks([.. legacyPasted]);
        Assert.Single(convertedLegacy);
        Assert.Equal(7, Assert.IsType<IntParameter>(convertedLegacy[0].Params[0]).Value);
        Assert.Equal(8, Assert.IsType<IntParameter>(convertedLegacy[0].Params[1]).Value);
        Assert.Equal(9, Assert.IsType<IntParameter>(convertedLegacy[0].Params[2]).Value);
        Assert.Equal(10, Assert.IsType<IntParameter>(convertedLegacy[0].Params[3]).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkListEditor_EvilHopLinks_PreservesAllSubtypesAcrossDeleteInsertReorderAndCopyPaste(bool isBigEndian)
    {
        AssetMetadataRegistration.EnsureRegistered();

        var portal = new PortalAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "SUBTYPE_PORTAL"
        };

        var linkA = CreateTypedEvilLink(
            sourceEvent: (short)EventBFBB.ScenePrepare,
            destEvent: (short)EventBFBB.Enable,
            destId: 0x61000010u,
            p0: new IntParameter(11),
            p1: new IntParameter(22),
            p2: new IntParameter(33),
            p3: new IntParameter(44));

        var linkB = CreateTypedEvilLink(
            sourceEvent: (short)EventBFBB.EnterPlayer,
            destEvent: (short)EventBFBB.Reset,
            destId: 0x61000020u,
            p0: new AssetIdParameter(new AssetId(0xCAFE0001u)),
            p1: new FloatParameter(-3.75f),
            p2: new RawParameter([0x11, 0x22, 0x33, 0x44]),
            p3: new IntParameter(-99));

        portal.Links.Add(linkA);
        portal.Links.Add(linkB);

        var wrappedPortal = DynamicTypeDescriptor.Create(portal);
        var linksProp = TypeDescriptor.GetProperties(wrappedPortal)[nameof(EvilBaseAsset.Links)];

        // Delete link 0, insert a new link at index 0, reorder with MoveUp, and copy/paste linkB
        var fakeLinkService = new RecordingLinkEditorService((game, inputLinks, linkType, _) =>
        {
            Assert.Equal(2, inputLinks.Length);

            var state = new LinkEditorState(inputLinks.Select(l => l.Clone()));

            // Delete first link (shifts linkB from index 1 -> 0)
            state.Links.RemoveAt(0);

            // Clipboard copy/paste of linkB
            string clipboard = LinkEditorCoordinator.SerializeLinks([state.Links[0]]);
            List<IpLink> pasted = LinkEditorCoordinator.DeserializeAndNormalizeLinks(clipboard, linkType);
            state.Links.Add(pasted[0]);

            // Insert a brand-new link at index 0 (shifts original linkB -> 1 and pasted linkB -> 2)
            var inserted = new IpLink(game)
            {
                LinkType = linkType,
                EventReceiveID = (ushort)EventBFBB.ExitPlayer,
                EventSendID = (ushort)EventBFBB.Disable,
                TargetAsset = 0x61000030u
            };
            state.Links.Insert(0, inserted);

            // Reorder: move link at index 2 (pasted linkB) up to index 1
            LinkReorderResult moveResult = state.MoveUp([2]);
            Assert.True(moveResult.Changed);
            Assert.Equal(1, moveResult.NewSelectedIndex);

            return LinkEditorCoordinator.FinalizeLinks(state.Links, linkType);
        });

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(
                new LinkEditContext(GameVersion.BFBB, LinkType.Normal, portal.Id.Value, isBigEndian)));

        var editor = new LinkListEditor();
        object result = editor.EditValue(new SimpleTypeDescriptorContext(wrappedPortal, linksProp), provider, portal.Links);

        Assert.Same(portal.Links, result);
        Assert.Equal(3, portal.Links.Count);

        // Index 0: inserted link (all Unknown -> IntParameter)
        Assert.All(portal.Links[0].Params, p => Assert.IsType<IntParameter>(p));

        // Indices 1 and 2: pasted and original linkB, both preserving all four subtypes + endianness
        foreach (int idx in new[] { 1, 2 })
        {
            EvilLink edited = portal.Links[idx];
            Assert.Equal(new AssetId(0x61000020u), edited.DestinationAssetId);
            Assert.Equal(new AssetId(0xCAFE0001u), Assert.IsType<AssetIdParameter>(edited.Params[0]).Value);
            Assert.Equal(-3.75f, Assert.IsType<FloatParameter>(edited.Params[1]).Value);
            Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44 }, Assert.IsType<RawParameter>(edited.Params[2]).Bytes.ToArray());
            Assert.Equal(-99, Assert.IsType<IntParameter>(edited.Params[3]).Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkListEditor_ScriptEvents_PreservesAllSubtypesAcrossFinalizeLinksSortingDeleteAndCopyPaste(bool isBigEndian)
    {
        AssetMetadataRegistration.EnsureRegistered();

        var script = new ScriptAsset
        {
            Id = new AssetId(0x62000001u),
            Name = "SUBTYPE_SCRIPT"
        };

        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 5.0f,
            WidgetId = new AssetId(0x62000010u),
            ParamEvent = (uint)EventBFBB.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new AssetIdParameter(new AssetId(0xBEEF0001u)),
                new FloatParameter(1.25f),
                new RawParameter([0xAA, 0xBB, 0xCC, 0xDD]),
                new IntParameter(77)),
            ParamWidgetId = new AssetId(0x62000011u),
            Enabled = true
        });

        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 1.0f,
            WidgetId = new AssetId(0x62000020u),
            ParamEvent = (uint)EventBFBB.Disable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(1),
                new FloatParameter(2.5f),
                new AssetIdParameter(new AssetId(0xBEEF0002u)),
                new RawParameter([0x01, 0x02, 0x03, 0x04])),
            ParamWidgetId = new AssetId(0x62000021u),
            Enabled = true
        });

        var wrappedScript = DynamicTypeDescriptor.Create(script);
        var eventsProp = TypeDescriptor.GetProperties(wrappedScript)[nameof(ScriptAsset.Events)];

        var fakeLinkService = new RecordingLinkEditorService((_, inputLinks, linkType, _) =>
        {
            Assert.Equal(2, inputLinks.Length);

            var state = new LinkEditorState(inputLinks.Select(l => l.Clone()));

            // Copy event 0 (Time=5.0f), paste it and give it Time=0.25f so FinalizeLinks sorts it first
            string clipboard = LinkEditorCoordinator.SerializeLinks([state.Links[0]]);
            List<IpLink> pasted = LinkEditorCoordinator.DeserializeAndNormalizeLinks(clipboard, linkType);
            pasted[0].Time = 0.25f;
            state.Links.Add(pasted[0]);

            // FinalizeLinks sorts timed links ascending by Time: 0.25f, 1.0f, 5.0f
            return LinkEditorCoordinator.FinalizeLinks(state.Links, linkType);
        });

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(
                new LinkEditContext(GameVersion.BFBB, LinkType.Timed, script.Id.Value, isBigEndian)));

        var editor = new LinkListEditor();
        object result = editor.EditValue(new SimpleTypeDescriptorContext(wrappedScript, eventsProp), provider, script.Events);

        Assert.Same(script.Events, result);
        Assert.Equal(3, script.Events.Count);

        // Index 0: pasted copy of original event 0 (Time = 0.25f)
        Assert.Equal(0.25f, script.Events[0].Time);
        Assert.Equal(new AssetId(0xBEEF0001u), Assert.IsType<AssetIdParameter>(script.Events[0].Param[0]).Value);
        Assert.Equal(1.25f, Assert.IsType<FloatParameter>(script.Events[0].Param[1]).Value);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, Assert.IsType<RawParameter>(script.Events[0].Param[2]).Bytes.ToArray());
        Assert.Equal(77, Assert.IsType<IntParameter>(script.Events[0].Param[3]).Value);

        // Index 1: original event 1 (Time = 1.0f)
        Assert.Equal(1.0f, script.Events[1].Time);
        Assert.Equal(1, Assert.IsType<IntParameter>(script.Events[1].Param[0]).Value);
        Assert.Equal(2.5f, Assert.IsType<FloatParameter>(script.Events[1].Param[1]).Value);
        Assert.Equal(new AssetId(0xBEEF0002u), Assert.IsType<AssetIdParameter>(script.Events[1].Param[2]).Value);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, Assert.IsType<RawParameter>(script.Events[1].Param[3]).Bytes.ToArray());

        // Index 2: original event 0 (Time = 5.0f)
        Assert.Equal(5.0f, script.Events[2].Time);
        Assert.Equal(new AssetId(0xBEEF0001u), Assert.IsType<AssetIdParameter>(script.Events[2].Param[0]).Value);
        Assert.Equal(1.25f, Assert.IsType<FloatParameter>(script.Events[2].Param[1]).Value);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, Assert.IsType<RawParameter>(script.Events[2].Param[2]).Bytes.ToArray());
        Assert.Equal(77, Assert.IsType<IntParameter>(script.Events[2].Param[3]).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkListEditor_ProgressEvents_PreservesAllSubtypesAcrossDeleteReorderAndCopyPaste(bool isBigEndian)
    {
        AssetMetadataRegistration.EnsureRegistered();

        var progress = new ProgressScriptAsset
        {
            Id = new AssetId(0x63000001u),
            Name = "SUBTYPE_PROGRESS"
        };

        progress.Events.Add(new ProgressScriptAsset.ProgressEvent
        {
            Percent = 0.25f,
            Flags = ProgressScriptAsset.Behavior.Once,
            WidgetId = new AssetId(0x63000010u),
            ParamEvent = (uint)EventTSSM.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(5),
                new IntParameter(6),
                new IntParameter(7),
                new IntParameter(8)),
            ParamWidgetId = new AssetId(0x63000011u)
        });

        progress.Events.Add(new ProgressScriptAsset.ProgressEvent
        {
            Percent = 0.75f,
            Flags = ProgressScriptAsset.Behavior.None,
            WidgetId = new AssetId(0x63000020u),
            ParamEvent = (uint)EventTSSM.Reset,
            Param = ImmutableArray.Create<Parameter>(
                new RawParameter([0xDE, 0xAD, 0xBE, 0xEF]),
                new AssetIdParameter(new AssetId(0xFEED0001u)),
                new FloatParameter(4.5f),
                new IntParameter(-12)),
            ParamWidgetId = new AssetId(0x63000021u)
        });

        var wrappedProgress = DynamicTypeDescriptor.Create(progress);
        var eventsProp = TypeDescriptor.GetProperties(wrappedProgress)[nameof(ProgressScriptAsset.Events)];

        var fakeLinkService = new RecordingLinkEditorService((_, inputLinks, linkType, _) =>
        {
            Assert.Equal(2, inputLinks.Length);

            var state = new LinkEditorState(inputLinks.Select(l => l.Clone()));

            // Move index 1 up to index 0, delete index 1 (original event 0), and paste copy of index 0
            LinkReorderResult moveUp = state.MoveUp([1]);
            Assert.True(moveUp.Changed);
            state.Links.RemoveAt(1);

            string clipboard = LinkEditorCoordinator.SerializeLinks([state.Links[0]]);
            List<IpLink> pasted = LinkEditorCoordinator.DeserializeAndNormalizeLinks(clipboard, linkType);
            state.Links.Add(pasted[0]);

            return LinkEditorCoordinator.FinalizeLinks(state.Links, linkType);
        });

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(
                new LinkEditContext(GameVersion.TSSM, LinkType.Progress, progress.Id.Value, isBigEndian)));

        var editor = new LinkListEditor();
        object result = editor.EditValue(new SimpleTypeDescriptorContext(wrappedProgress, eventsProp), provider, progress.Events);

        Assert.Same(progress.Events, result);
        Assert.Equal(2, progress.Events.Count);

        foreach (var ev in progress.Events)
        {
            Assert.Equal(0.75f, ev.Percent);
            Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, Assert.IsType<RawParameter>(ev.Param[0]).Bytes.ToArray());
            Assert.Equal(new AssetId(0xFEED0001u), Assert.IsType<AssetIdParameter>(ev.Param[1]).Value);
            Assert.Equal(4.5f, Assert.IsType<FloatParameter>(ev.Param[2]).Value);
            Assert.Equal(-12, Assert.IsType<IntParameter>(ev.Param[3]).Value);
        }
    }

    [Fact]
    public void ApplyParameterText_NewLinkAndExistingTypedSlots_RecordsAndPreservesParameterKinds()
    {
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        HexUIntTypeConverter.Legacy = false;
        try
        {
            const uint knownAssetId = 0x77770001u;
            const uint unknownHexId = 0x77770002u;

            var newLink = new IpLink(GameVersion.BFBB);
            var state = new LinkEditorState([newLink]);

            // Slot 0: float mode on Unknown -> Float
            var r0 = state.ApplyParameterText(
                0,
                "3.5",
                isHexMode: false,
                selectedIndices: [0],
                parseFloat: s => float.Parse(s, CultureInfo.InvariantCulture));
            Assert.True(r0.Succeeded);
            Assert.Equal(LinkParameterKind.Float, newLink.ParameterKind1);

            // Slot 1: hex mode with asset name (non-0x, non-zero) on Unknown -> AssetId
            var r1 = state.ApplyParameterText(
                1,
                "TARGET_PLATFORM_01",
                isHexMode: true,
                selectedIndices: [0],
                parseAssetId: s => new AssetID(s),
                isKnownAsset: _ => false);
            Assert.True(r1.Succeeded);
            Assert.Equal(LinkParameterKind.AssetId, newLink.ParameterKind2);

            // Slot 2: hex mode with 0x... matching known asset on Unknown -> AssetId
            var r2 = state.ApplyParameterText(
                2,
                $"0x{knownAssetId:X8}",
                isHexMode: true,
                selectedIndices: [0],
                parseAssetId: s => Convert.ToUInt32(s, 16),
                isKnownAsset: id => (uint)id == knownAssetId);
            Assert.True(r2.Succeeded);
            Assert.Equal(LinkParameterKind.AssetId, newLink.ParameterKind3);

            // Slot 3: hex mode with 0x... NOT matching known asset on Unknown -> stays Unknown (converts to IntParameter)
            var r3 = state.ApplyParameterText(
                3,
                $"0x{unknownHexId:X8}",
                isHexMode: true,
                selectedIndices: [0],
                parseAssetId: s => Convert.ToUInt32(s, 16),
                isKnownAsset: id => (uint)id == knownAssetId);
            Assert.True(r3.Succeeded);
            Assert.Equal(LinkParameterKind.Unknown, newLink.ParameterKind4);

            // Zero value in hex mode does NOT become AssetId even if isKnownAsset returns true
            var zeroLink = new IpLink(GameVersion.BFBB);
            var zeroState = new LinkEditorState([zeroLink]);
            var rZero = zeroState.ApplyParameterText(
                0,
                "0x00000000",
                isHexMode: true,
                selectedIndices: [0],
                parseAssetId: _ => 0u,
                isKnownAsset: _ => true);
            Assert.True(rZero.Succeeded);
            Assert.Equal(LinkParameterKind.Unknown, zeroLink.ParameterKind1);

            // Existing non-Unknown kinds (Raw, Int) are preserved when edited in either mode
            var typedLink = new IpLink(GameVersion.BFBB)
            {
                ParameterKind1 = LinkParameterKind.Raw,
                ParameterKind2 = LinkParameterKind.Int
            };
            var typedState = new LinkEditorState([typedLink]);
            typedState.ApplyParameterText(0, "1.0", isHexMode: false, selectedIndices: [0], parseFloat: s => float.Parse(s, CultureInfo.InvariantCulture));
            typedState.ApplyParameterText(1, "SOME_ASSET_NAME", isHexMode: true, selectedIndices: [0], parseAssetId: s => new AssetID(s), isKnownAsset: _ => true);
            Assert.Equal(LinkParameterKind.Raw, typedLink.ParameterKind1);
            Assert.Equal(LinkParameterKind.Int, typedLink.ParameterKind2);

            // Convert newLink to EvilHop Link and verify all 4 subtypes
            List<EvilLink> converted = LinkListEditor.ToEvilHopLinks([newLink]);
            Assert.Single(converted);
            Assert.Equal(3.5f, Assert.IsType<FloatParameter>(converted[0].Params[0]).Value);
            Assert.Equal(new AssetId((uint)new AssetID("TARGET_PLATFORM_01")), Assert.IsType<AssetIdParameter>(converted[0].Params[1]).Value);
            Assert.Equal(new AssetId(knownAssetId), Assert.IsType<AssetIdParameter>(converted[0].Params[2]).Value);
            Assert.Equal(unchecked((int)unknownHexId), Assert.IsType<IntParameter>(converted[0].Params[3]).Value);
        }
        finally
        {
            HexUIntTypeConverter.Legacy = previousLegacy;
        }
    }

    [Fact]
    public void ShouldUseHexParameters_ReturnsTrueWhenAnySlotIsAssetIdEvenIfMissing()
    {
        var link = new IpLink(GameVersion.BFBB)
        {
            Parameter1 = 0xDEAD0001u,
            Parameter2 = 0xDEAD0002u,
            Parameter3 = 0xDEAD0003u,
            Parameter4 = 0xDEAD0004u
        };

        // Missing IDs all format as 0x... -> false when all kinds are Unknown
        Assert.False(LinkEditorCoordinator.ShouldUseHexParameters(link, id => $"0x{(uint)id:X8}"));

        // Any slot with LinkParameterKind.AssetId forces hex mode even when formatting as 0x...
        for (int slot = 0; slot < 4; slot++)
        {
            var slotLink = link.Clone();
            slotLink.SetParameterKind(slot, LinkParameterKind.AssetId);
            Assert.True(LinkEditorCoordinator.ShouldUseHexParameters(slotLink, id => $"0x{(uint)id:X8}"));
        }
    }

    [Fact]
    public void PostEdit_AssetHostReferencesHierarchyReplacementAndVerification_WorkForPreservedAssetIdParameters()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingParamId = 0x91000010u;
        const uint missingParamId = 0x9100DEADu;
        const uint replacementParamId = 0x91000099u;

        var portal = new PortalAsset
        {
            Id = new AssetId(0x91000001u),
            Name = "HOST_PORTAL",
            SceneId = "HB01"
        };

        // Link 0 will be deleted; Link 1 carries an existing AssetIdParameter and a missing AssetIdParameter
        portal.Links.Add(CreateTypedEvilLink(
            (short)EventBFBB.ScenePrepare,
            (short)EventBFBB.Enable,
            0x91000002u,
            new IntParameter(1),
            new IntParameter(2),
            new IntParameter(3),
            new IntParameter(4)));

        portal.Links.Add(CreateTypedEvilLink(
            (short)EventBFBB.EnterPlayer,
            (short)EventBFBB.GiveShinyObjects,
            0x91000003u,
            new AssetIdParameter(new AssetId(existingParamId)),
            new AssetIdParameter(new AssetId(missingParamId)),
            new FloatParameter(2.0f),
            new RawParameter([0x10, 0x20, 0x30, 0x40])));

        var host = AssetHost.FromEvilHop(portal, GameVersion.BFBB, Platform.GameCube);
        var wrappedPortal = DynamicTypeDescriptor.Create(portal);
        var linksProp = TypeDescriptor.GetProperties(wrappedPortal)[nameof(EvilBaseAsset.Links)];

        // Delete link 0 so link 1 shifts from index 1 -> 0
        var fakeLinkService = new RecordingLinkEditorService((_, inputLinks, linkType, _) =>
        {
            var state = new LinkEditorState(inputLinks.Select(l => l.Clone()));
            state.Links.RemoveAt(0);
            return LinkEditorCoordinator.FinalizeLinks(state.Links, linkType);
        });

        var provider = new DictionaryServiceProvider()
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(
                new LinkEditContext(GameVersion.BFBB, LinkType.Normal, host.AssetID, IsBigEndian: true)));

        var editor = new LinkListEditor();
        editor.EditValue(new SimpleTypeDescriptorContext(wrappedPortal, linksProp), provider, portal.Links);

        // AssetHost.HasReference finds both preserved AssetIdParameter references
        Assert.True(host.HasReference(existingParamId));
        Assert.True(host.HasReference(missingParamId));

        // AssetHost.GetHierarchy includes both preserved AssetIdParameter references
        List<uint> hierarchy = host.GetHierarchy();
        Assert.Contains(existingParamId, hierarchy);
        Assert.Contains(missingParamId, hierarchy);

        // DefaultAssetVerificationService reports the missing AssetIdParameter and ignores the existing one
        var knownIds = new HashSet<uint> { portal.Id.Value, 0x91000003u, existingParamId };
        var verificationService = new DefaultAssetVerificationService(new StubArchiveContext(knownIds));
        var messages = new List<string>();
        verificationService.VerifyAsset(portal, messages);

        Assert.Contains(messages, m => m.Contains($"0x{missingParamId:X8}", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(messages, m => m.Contains($"0x{existingParamId:X8}", StringComparison.OrdinalIgnoreCase));

        // AssetHost.ReplaceReferences replaces the preserved AssetIdParameter and keeps its subtype
        Assert.True(host.ReplaceReferences(missingParamId, replacementParamId));
        Assert.False(host.HasReference(missingParamId));
        Assert.True(host.HasReference(replacementParamId));
        Assert.Equal(new AssetId(replacementParamId), Assert.IsType<AssetIdParameter>(portal.Links[0].Params[1]).Value);
    }

    private static EvilLink CreateTypedEvilLink(
        short sourceEvent,
        short destEvent,
        uint destId,
        Parameter p0,
        Parameter p1,
        Parameter p2,
        Parameter p3) =>
        new()
        {
            SourceEvent = sourceEvent,
            DestinationEvent = destEvent,
            DestinationAssetId = new AssetId(destId),
            ParamWidgetAssetId = new AssetId(0u),
            CheckAssetId = new AssetId(0u),
            Params = ImmutableArray.Create(p0, p1, p2, p3)
        };

    private sealed class StubArchiveContext(HashSet<uint> knownIds) : IArchiveContext
    {
        public bool AssetExists(uint assetID) => knownIds.Contains(assetID);
        public string GetAssetName(uint assetID) => knownIds.Contains(assetID) ? $"ASSET_{assetID:X8}" : $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => knownIds.Contains(assetID);
    }

    private sealed class SimpleTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor = null) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    private sealed class DictionaryServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> services = new();

        public DictionaryServiceProvider Register<T>(T service)
        {
            services[typeof(T)] = service;
            return this;
        }

        public object GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out var service) ? service : null;
    }

    private sealed class StaticLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) => context;
    }

    private sealed class RecordingLinkEditorService(Func<GameVersion, IpLink[], LinkType, uint, IpLink[]> handler) : ILinkEditorService
    {
        public IpLink[] EditLinks(GameVersion game, IpLink[] links, LinkType linkType, uint ownerAssetID) =>
            handler(game, links, linkType, ownerAssetID);
    }
}
