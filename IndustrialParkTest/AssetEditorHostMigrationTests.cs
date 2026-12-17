using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;
using NumVector2 = System.Numerics.Vector2;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public sealed class AssetEditorHostMigrationTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static AssetRecord CreateEvilHopRecord(EvilAsset asset, AssetKind kind, GameVersion game, Platform platform)
    {
        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(asset, profile);
        return new AssetRecord
        {
            AssetID = asset.Id.Value,
            AssetKind = kind,
            Flags = AssetFlags.SourceVirtual,
            AssetName = asset.Name ?? "",
            AssetFileName = "",
            Checksum = 0,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = bytes.Length
        };
    }

    [Fact]
    public void CreateAssetEditor_DispatchesSpecializedEditorsForEvilHopTextAndFlyHosts()
    {
        RunOnSta(() =>
        {
            AssetMetadataRegistration.EnsureRegistered();

            var evilTextHost = AssetHost.FromEvilHop(
                new TextAsset { Id = new AssetId(0x70000001u), Name = "EVIL_TEXT", Text = "Hello" },
                GameVersion.BFBB,
                Platform.GameCube);
            using (var editor = AssetEditorManager.CreateAssetEditor(evilTextHost, null))
                Assert.IsType<InternalTextEditor>(editor);

            var evilFlyHost = AssetHost.FromEvilHop(
                new FlyAsset { Id = new AssetId(0x70000002u), Name = "EVIL_FLY" },
                GameVersion.BFBB,
                Platform.GameCube);
            using (var editor = AssetEditorManager.CreateAssetEditor(evilFlyHost, null))
                Assert.IsType<InternalFlyEditor>(editor);

            var evilMarkerHost = AssetHost.FromEvilHop(
                new MarkerAsset { Id = new AssetId(0x70000003u), Name = "EVIL_MRKR" },
                GameVersion.BFBB,
                Platform.GameCube);
            using (var editor = AssetEditorManager.CreateAssetEditor(evilMarkerHost, null))
                Assert.IsType<InternalAssetEditor>(editor);

            var legacyText = new AssetTEXT("LEGACY_TEXT") { Text = "Legacy" };
            using (var editor = AssetEditorManager.CreateAssetEditor(AssetHost.FromLegacy(legacyText, Platform.GameCube), null))
                Assert.IsType<InternalTextEditor>(editor);

            var legacyFly = new AssetFLY("LEGACY_FLY");
            using (var editor = AssetEditorManager.CreateAssetEditor(AssetHost.FromLegacy(legacyFly, Platform.GameCube), null))
                Assert.IsType<InternalFlyEditor>(editor);
        });
    }

    [Fact]
    public void InternalTextEditor_EvilHopHost_EditsTextFiresNotifyAndSurvivesSetAssetRebind()
    {
        RunOnSta(() =>
        {
            var text1 = new TextAsset { Id = new AssetId(0x71000001u), Name = "TEXT_REBIND", Text = "Initial" };
            var host1 = AssetHost.FromEvilHop(text1, GameVersion.BFBB, Platform.GameCube);

            int host1Notifies = 0;
            bool lastHard = false;
            host1.AssetPropertyChanged += hard =>
            {
                host1Notifies++;
                lastHard = hard;
            };

            using var editor = new InternalTextEditor(host1, null);
            Assert.Equal("Initial", editor.GetText());
            Assert.Equal("Initial", editor.EditorText);

            editor.ApplyTextEdit("Updated text");
            Assert.Equal("Updated text", text1.Text);
            Assert.Equal(1, host1Notifies);
            Assert.True(lastHard);

            // No-op edit does not fire again
            editor.ApplyTextEdit("Updated text");
            Assert.Equal(1, host1Notifies);

            // Rebind via SetAsset (simulating undo / data swap)
            var text2 = new TextAsset { Id = new AssetId(0x71000001u), Name = "TEXT_REBIND", Text = "Undone" };
            var host2 = AssetHost.FromEvilHop(text2, GameVersion.BFBB, Platform.GameCube);
            int host2Notifies = 0;
            host2.AssetPropertyChanged += _ => host2Notifies++;

            editor.SetAsset(host2);
            Assert.Equal("Undone", editor.GetText());
            Assert.Equal("Undone", editor.EditorText);
            Assert.Equal(1, host1Notifies);
            Assert.Equal(0, host2Notifies);

            editor.ApplyTextEdit("Redone");
            Assert.Equal("Redone", text2.Text);
            Assert.Equal("Updated text", text1.Text);
            Assert.Equal(1, host1Notifies);
            Assert.Equal(1, host2Notifies);
        });
    }

    [Fact]
    public void InternalFlyEditor_EvilHopHost_RoundTripsKeysFiresNotifyAndSurvivesSetAssetRebind()
    {
        RunOnSta(() =>
        {
            var fly1 = new FlyAsset { Id = new AssetId(0x72000001u), Name = "FLY_REBIND" };
            fly1.Keys.Add(new FlyAsset.Key
            {
                Frame = 0,
                Right = new NumVector3(1f, 0f, 0f),
                Up = new NumVector3(0f, 1f, 0f),
                At = new NumVector3(0f, 0f, 1f),
                Position = new NumVector3(10f, 20f, 30f),
                Aperture = new NumVector2(0.98f, 0.735f),
                FocalLength = 26.5f
            });
            var host1 = AssetHost.FromEvilHop(fly1, GameVersion.BFBB, Platform.GameCube);

            int host1Notifies = 0;
            host1.AssetPropertyChanged += hard =>
            {
                if (hard)
                    host1Notifies++;
            };

            using var editor = new InternalFlyEditor(host1, null);
            Assert.Equal(1, editor.EditorFrameCount);
            var initialFrames = editor.GetFrames();
            Assert.Single(initialFrames);
            Assert.Equal(0, initialFrames[0].FrameNumber);
            Assert.Equal(10f, (float)initialFrames[0].CameraPosition.X);
            Assert.Equal(26.5f, (float)initialFrames[0].Focal);

            var addedFrame = new FlyFrame
            {
                FrameNumber = 99,
                CameraNormalizedRight = new WireVector(0f, 1f, 0f),
                CameraNormalizedUp = new WireVector(0f, 0f, 1f),
                CameraNormalizedBackward = new WireVector(1f, 0f, 0f),
                CameraPosition = new WireVector(40f, 50f, 60f),
                ApertureX = 1.2f,
                ApertureY = 0.8f,
                Focal = 35f
            };
            editor.SaveFrames([initialFrames[0], addedFrame], renumber: true);

            Assert.Equal(2, fly1.Keys.Count);
            Assert.Equal(0, fly1.Keys[0].Frame);
            Assert.Equal(1, fly1.Keys[1].Frame);
            Assert.Equal(new NumVector3(40f, 50f, 60f), fly1.Keys[1].Position);
            Assert.Equal(new NumVector2(1.2f, 0.8f), fly1.Keys[1].Aperture);
            Assert.Equal(35f, fly1.Keys[1].FocalLength);
            Assert.Equal(1, host1Notifies);

            // Rebind via SetAsset
            var fly2 = new FlyAsset { Id = new AssetId(0x72000001u), Name = "FLY_REBIND" };
            fly2.Keys.Add(new FlyAsset.Key { Frame = 0, Position = new NumVector3(1f, 2f, 3f) });
            fly2.Keys.Add(new FlyAsset.Key { Frame = 1, Position = new NumVector3(4f, 5f, 6f) });
            fly2.Keys.Add(new FlyAsset.Key { Frame = 2, Position = new NumVector3(7f, 8f, 9f) });
            var host2 = AssetHost.FromEvilHop(fly2, GameVersion.BFBB, Platform.GameCube);

            editor.SetAsset(host2);
            Assert.Equal(3, editor.EditorFrameCount);
            Assert.Equal(3, editor.GetFrames().Length);
            Assert.Equal(7f, (float)editor.GetFrames()[2].CameraPosition.X);
        });
    }

    [Fact]
    public void InternalEditor_CanDockAssetEditor_ChecksAssetTypeForEvilHopHosts()
    {
        Assert.False(InternalEditor.CanDockAssetEditor((AssetHost)null));

        var soundHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Sound) { Id = new AssetId(0x73000001u), Name = "SND" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Sound));
        Assert.False(InternalEditor.CanDockAssetEditor(soundHost));

        var streamSoundHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.StreamingSound) { Id = new AssetId(0x73000002u), Name = "SNDS" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.StreamingSound));
        Assert.False(InternalEditor.CanDockAssetEditor(streamSoundHost));

        var modelHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Model) { Id = new AssetId(0x73000003u), Name = "MODL" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));
        Assert.False(InternalEditor.CanDockAssetEditor(modelHost));

        var jspHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x73000004u), Name = "JSP" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.JSP));
        Assert.False(InternalEditor.CanDockAssetEditor(jspHost));

        var jspInfoHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x73000005u), Name = "JSP_INFO" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: AssetKind.JspInfo);
        Assert.True(InternalEditor.CanDockAssetEditor(jspInfoHost));

        var textHost = AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(0x73000006u), Name = "TEXT" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(InternalEditor.CanDockAssetEditor(textHost));

        var entityHost = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(0x73000007u), Name = "SIMP" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(InternalEditor.CanDockAssetEditor(entityHost));
    }

    [Fact]
    public void InternalEditor_BaseMenuActions_WorkOnEvilHopHosts()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var marker = new MarkerAsset { Id = new AssetId(0x74000001u), Name = "CHILD_MRKR", Position = new NumVector3(12f, 24f, 36f) };
        var group = new GroupAsset { Id = new AssetId(0x74000002u), Name = "PARENT_GRUP" };
        group.Items.Add(marker.Id);

        var markerHost = archive.AddNewAssetHost(CreateEvilHopRecord(marker, new AssetKind(AssetType.Marker), GameVersion.BFBB, Platform.GameCube), layer);
        var groupHost = archive.AddNewAssetHost(CreateEvilHopRecord(group, new AssetKind(AssetType.Group), GameVersion.BFBB, Platform.GameCube), layer);

        // Edit Header delegates to EditHeader(AssetHost) and opens the returned host
        AssetHost openedHost = null;
        bool edited = InternalEditor.TryEditHeader(groupHost, h => h, h => openedHost = h);
        Assert.True(edited);
        Assert.Same(groupHost, openedHost);

        // View eligibility & framing
        var non3dSfx = AssetHost.FromEvilHop(
            new SoundFXAsset { Id = new AssetId(0x74000003u), Name = "SFX_2D", Positional = false },
            GameVersion.BFBB,
            Platform.GameCube);
        var positionalSfx = AssetHost.FromEvilHop(
            new SoundFXAsset { Id = new AssetId(0x74000004u), Name = "SFX_3D", Positional = true, Position = new NumVector3(5f, 6f, 7f) },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.True(InternalEditor.CanViewAssetHost(markerHost));
        Assert.True(InternalEditor.CanViewAssetHost(positionalSfx));
        Assert.False(InternalEditor.CanViewAssetHost(non3dSfx));
        Assert.False(InternalEditor.CanViewAssetHost(groupHost));

        var camera = new SharpCamera();
        Assert.True(InternalEditor.TryViewHost(markerHost, camera));
        Assert.False(InternalEditor.TryViewHost(non3dSfx, camera));

        // Copy single EvilHop host
        string singleJson = InternalEditor.SerializeHostForClipboard(groupHost, archive);
        var singleClipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(singleJson);
        Assert.NotNull(singleClipboard);
        Assert.Single(singleClipboard);
        Assert.Equal(groupHost.AssetID, singleClipboard[0].AHDR.assetID);

        // Copy EvilHop host hierarchy
        var workspace = new SingleArchiveWorkspaceHost(archive);
        string hierarchyJson = InternalEditor.SerializeHostHierarchyForClipboard(groupHost, archive, workspace);
        var hierarchyClipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(hierarchyJson);
        Assert.NotNull(hierarchyClipboard);
        Assert.Equal(2, hierarchyClipboard.Count);
        Assert.Contains(hierarchyClipboard, c => c.AHDR.assetID == groupHost.AssetID);
        Assert.Contains(hierarchyClipboard, c => c.AHDR.assetID == markerHost.AssetID);
    }

    [Fact]
    public void InternalAssetEditor_ToolbarEligibilityAndHostActions_SupportEvilHopHosts()
    {
        var cam = new StaticCameraAsset { Id = new AssetId(0x75000001u), Name = "EVIL_CAM" };
        var camHost = AssetHost.FromEvilHop(cam, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupCam(camHost));
        Assert.False(InternalAssetEditor.CanSetupCopyPasteTransformation(camHost));

        int camNotifies = 0;
        camHost.AssetPropertyChanged += _ => camNotifies++;
        Assert.True(InternalAssetEditor.ApplyCameraViewPosition(camHost, new Vector3(1f, 2f, 3f)));
        Assert.Equal(new NumVector3(1f, 2f, 3f), cam.Position);
        Assert.True(InternalAssetEditor.ApplyCameraViewDirection(camHost, new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f)));
        Assert.Equal(new NumVector3(0f, 0f, 1f), cam.Forward);
        Assert.Equal(new NumVector3(0f, 1f, 0f), cam.Up);
        Assert.Equal(new NumVector3(-1f, 0f, 0f), cam.Left);
        Assert.Equal(2, camNotifies);

        var group = new GroupAsset { Id = new AssetId(0x75000002u), Name = "EVIL_GRUP" };
        group.Items.Add(new AssetId(0x11111111u));
        group.Items.Add(new AssetId(0u));
        var groupHost = AssetHost.FromEvilHop(group, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupAddSelected(groupHost));
        Assert.Equal("group", InternalAssetEditor.GetAddSelectedItemsText(groupHost));
        Assert.Equal([0x11111111u], InternalAssetEditor.GetAddSelectedItems(groupHost));
        Assert.True(InternalAssetEditor.AddSelectedItemsToHost(groupHost, [0x11111111u, 0x22222222u]));
        Assert.Equal([0x11111111u, 0x22222222u], InternalAssetEditor.GetAddSelectedItems(groupHost));

        var fog = new FogAsset
        {
            Id = new AssetId(0x75000003u),
            Name = "EVIL_FOG",
            StartDistance = 15f,
            StopDistance = 120f,
            Density = 0.75f
        };
        var fogHost = AssetHost.FromEvilHop(fog, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupFog(fogHost));
        Assert.True(InternalAssetEditor.TryCreateFogPreviewState(fogHost, out var fogState));
        Assert.Equal(fogHost.AssetID, fogState.AssetID);
        Assert.Equal(15f, fogState.StartDistance);
        Assert.Equal(120f, fogState.EndDistance);

        var script = new ScriptAsset { Id = new AssetId(0x75000004u), Name = "EVIL_SCRP" };
        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 1.5f,
            WidgetId = new AssetId(0x33333333u),
            ParamEvent = (uint)EventBFBB.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(10),
                new IntParameter(20),
                new IntParameter(30),
                new IntParameter(40)),
            ParamWidgetId = new AssetId(0x44444444u),
            Enabled = true
        });
        var scriptHost = AssetHost.FromEvilHop(script, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupScrp(scriptHost));
        var converted = InternalAssetEditor.ConvertScriptHostToGroupOfTimers(scriptHost, Platform.GameCube, _ => false);
        Assert.Equal(2, converted.Count);
        var convertedGroup = Assert.IsType<AssetGRUP>(converted[0]);
        var convertedTimer = Assert.IsType<AssetTIMR>(converted[1]);
        Assert.Equal(1.5f, (float)convertedTimer.Time);
        Assert.Single(convertedGroup.Items);
        Assert.Equal(convertedTimer.assetID, (uint)convertedGroup.Items[0]);

        var wire = new WireframeAsset { Id = new AssetId(0x75000005u), Name = "EVIL_WIRE" };
        wire.Vertices.Add(new NumVector3(1f, 2f, 3f));
        wire.Vertices.Add(new NumVector3(4f, 5f, 6f));
        wire.Lines.Add(new WireframeAsset.Line(0, 1));
        var wireHost = AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupWire(wireHost));

        string tempObj = Path.Combine(Path.GetTempPath(), $"evil_wire_{Guid.NewGuid():N}.obj");
        try
        {
            InternalAssetEditor.ExportWireframeToObj(wireHost, tempObj);
            var importedWire = new WireframeAsset { Id = new AssetId(0x75000006u), Name = "EVIL_WIRE_2" };
            var importedWireHost = AssetHost.FromEvilHop(importedWire, GameVersion.BFBB, Platform.GameCube);
            InternalAssetEditor.ImportWireframeFromObj(importedWireHost, tempObj);
            Assert.Equal(2, importedWire.Vertices.Count);
            Assert.Equal(new NumVector3(4f, 5f, 6f), importedWire.Vertices[1]);
            Assert.Single(importedWire.Lines);
            Assert.Equal((ushort)0, importedWire.Lines[0].Start);
            Assert.Equal((ushort)1, importedWire.Lines[0].End);
        }
        finally
        {
            if (File.Exists(tempObj))
                File.Delete(tempObj);
        }

        // Transform copy/paste and bake eligibility
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(0x75000007u),
            Name = "EVIL_SIMP",
            Position = new NumVector3(10f, 20f, 30f),
            Angle = new NumVector3(0.5f, 0.25f, -0.75f),
            Scale = new NumVector3(2f, 3f, 4f)
        };
        var simpHost = AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupCopyPasteTransformation(simpHost));
        Assert.True(InternalAssetEditor.CanSetupBakeScaleRot(simpHost));

        var triggerHost = AssetHost.FromEvilHop(
            new TriggerAsset { Id = new AssetId(0x75000008u), Name = "EVIL_TRIG" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(InternalAssetEditor.CanSetupCopyPasteTransformation(triggerHost));
        Assert.False(InternalAssetEditor.CanSetupBakeScaleRot(triggerHost));

        var transform = InternalAssetEditor.GetHostTransformation(simpHost);
        Assert.NotNull(transform);
        Assert.Equal(10f, transform._positionX);
        Assert.Equal(0.5f, transform._yaw, precision: 4);
        Assert.Equal(3f, transform._scaleY);

        var targetSimp = new SimpleObjectAsset { Id = new AssetId(0x75000009u), Name = "EVIL_SIMP_2" };
        var targetSimpHost = AssetHost.FromEvilHop(targetSimp, GameVersion.BFBB, Platform.GameCube);
        int pasteNotifies = 0;
        targetSimpHost.AssetPropertyChanged += _ => pasteNotifies++;
        Assert.True(InternalAssetEditor.SetHostTransformation(targetSimpHost, transform));
        Assert.Equal(new NumVector3(10f, 20f, 30f), targetSimp.Position);
        Assert.Equal(0.5f, targetSimp.Angle.X, precision: 4);
        Assert.Equal(new NumVector3(2f, 3f, 4f), targetSimp.Scale);
        Assert.Equal(1, pasteNotifies);
    }

    [Fact]
    public void LinkListEditor_EvilHopScriptAndProgressEvents_ResolveContextAndRoundTripLosslessly()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // 1. Timed Script (BFBB) and TimedRotu Script (ROTU, GameCube big-endian)
        var rotuScript = new ScriptAsset { Id = new AssetId(0x76000001u), Name = "ROTU_SCRP" };
        rotuScript.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 2.25f,
            WidgetId = new AssetId(0x76000010u),
            ParamEvent = (uint)EventROTU.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new RawParameter([0x12, 0x34, 0x56, 0x78]),
                new FloatParameter(3.5f),
                new AssetIdParameter(new AssetId(0x76000020u)),
                new IntParameter(-42)),
            ParamWidgetId = new AssetId(0x76000030u),
            Enabled = false
        });
        var rotuHost = AssetHost.FromEvilHop(rotuScript, GameVersion.ROTU, Platform.GameCube);
        var wrappedRotu = DynamicTypeDescriptor.Create(rotuScript);
        var scriptEventsProp = TypeDescriptor.GetProperties(wrappedRotu)[nameof(ScriptAsset.Events)];
        Assert.NotNull(scriptEventsProp);

        var rotuServiceProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(rotuHost));

        LinkEditContext rotuContext = LinkListEditor.ResolveLinkContext(
            new SimpleTypeDescriptorContext(wrappedRotu, scriptEventsProp),
            rotuServiceProvider);
        Assert.Equal(GameVersion.ROTU, rotuContext.Game);
        Assert.Equal(LinkType.TimedRotu, rotuContext.LinkType);
        Assert.Equal(0x76000001u, rotuContext.OwnerAssetID);
        Assert.True(rotuContext.IsBigEndian);

        var bfbbHost = AssetHost.FromEvilHop(
            new ScriptAsset { Id = new AssetId(0x76000002u), Name = "BFBB_SCRP" },
            GameVersion.BFBB,
            Platform.PlayStation2);
        LinkEditContext bfbbContext = LinkListEditor.ResolveLinkContext(
            new SimpleTypeDescriptorContext(bfbbHost, scriptEventsProp),
            null);
        Assert.Equal(GameVersion.BFBB, bfbbContext.Game);
        Assert.Equal(LinkType.Timed, bfbbContext.LinkType);
        Assert.False(bfbbContext.IsBigEndian);

        rotuServiceProvider.Register<ILinkEditorService>(new RecordingLinkEditorService((game, inputLinks, linkType, ownerId) =>
        {
            Assert.Equal(GameVersion.ROTU, game);
            Assert.Equal(LinkType.TimedRotu, linkType);
            Assert.Equal(0x76000001u, ownerId);
            Assert.Single(inputLinks);
            Assert.Equal(2.25f, inputLinks[0].Time);
            Assert.False(inputLinks[0].Enabled);
            Assert.Equal((AssetID)0x12345678u, inputLinks[0].Parameter1);
            Assert.Equal(3.5f, inputLinks[0].FloatParameter2);
            Assert.Equal((AssetID)0x76000020u, inputLinks[0].Parameter3);

            inputLinks[0].Time = 4.5f;
            inputLinks[0].Enabled = true;
            inputLinks[0].Parameter1 = 0xAABBCCDDu;
            return inputLinks;
        }));

        var editor = new LinkListEditor();
        object editedScript = editor.EditValue(
            new SimpleTypeDescriptorContext(wrappedRotu, scriptEventsProp),
            rotuServiceProvider,
            rotuScript.Events);
        Assert.Same(rotuScript.Events, editedScript);
        Assert.Single(rotuScript.Events);
        Assert.Equal(4.5f, rotuScript.Events[0].Time);
        Assert.True(rotuScript.Events[0].Enabled);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD }, Assert.IsType<RawParameter>(rotuScript.Events[0].Param[0]).Bytes.ToArray());
        Assert.Equal(3.5f, Assert.IsType<FloatParameter>(rotuScript.Events[0].Param[1]).Value);
        Assert.Equal(0x76000020u, Assert.IsType<AssetIdParameter>(rotuScript.Events[0].Param[2]).Value.Value);
        Assert.Equal(-42, Assert.IsType<IntParameter>(rotuScript.Events[0].Param[3]).Value);

        // 2. Progress Script (Incredibles, GameCube big-endian)
        var progressScript = new ProgressScriptAsset { Id = new AssetId(0x77000001u), Name = "INC_PGRS" };
        progressScript.Events.Add(new ProgressScriptAsset.ProgressEvent
        {
            Percent = 0.5f,
            Flags = ProgressScriptAsset.Behavior.Once,
            WidgetId = new AssetId(0x77000010u),
            ParamEvent = (uint)EventTSSM.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new RawParameter([0xDE, 0xAD, 0xBE, 0xEF]),
                new IntParameter(7),
                new FloatParameter(1.25f),
                new AssetIdParameter(new AssetId(0x77000020u))),
            ParamWidgetId = new AssetId(0x77000030u)
        });
        var progressHost = AssetHost.FromEvilHop(progressScript, GameVersion.Incredibles, Platform.GameCube);
        var wrappedProgress = DynamicTypeDescriptor.Create(progressScript);
        var progressEventsProp = TypeDescriptor.GetProperties(wrappedProgress)[nameof(ProgressScriptAsset.Events)];
        Assert.NotNull(progressEventsProp);

        var progressServiceProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(progressHost))
            .Register<ILinkEditorService>(new RecordingLinkEditorService((game, inputLinks, linkType, ownerId) =>
            {
                Assert.Equal(GameVersion.Incredibles, game);
                Assert.Equal(LinkType.Progress, linkType);
                Assert.Equal(0x77000001u, ownerId);
                Assert.Single(inputLinks);
                Assert.Equal(0.5f, inputLinks[0].Time);
                Assert.Equal((int)ProgressScriptAsset.Behavior.Once, inputLinks[0].Flags);
                Assert.Equal((AssetID)0xDEADBEEFu, inputLinks[0].Parameter1);

                inputLinks[0].Time = 0.85f;
                return inputLinks;
            }));

        object editedProgress = editor.EditValue(
            new SimpleTypeDescriptorContext(wrappedProgress, progressEventsProp),
            progressServiceProvider,
            progressScript.Events);
        Assert.Same(progressScript.Events, editedProgress);
        Assert.Single(progressScript.Events);
        Assert.Equal(0.85f, progressScript.Events[0].Percent);
        Assert.Equal(ProgressScriptAsset.Behavior.Once, progressScript.Events[0].Flags);
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, Assert.IsType<RawParameter>(progressScript.Events[0].Param[0]).Bytes.ToArray());
    }

    [Fact]
    public void AssetMetadataRegistration_ExposesScriptLinkEditorsAndExpandablePhysicalProperties()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // ScriptAsset.Events and ProgressScriptAsset.Events bind LinkListEditor
        var scriptProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new ScriptAsset()))[nameof(ScriptAsset.Events)];
        Assert.NotNull(scriptProp);
        Assert.IsType<LinkListEditor>(scriptProp.GetEditor(typeof(UITypeEditor)));

        var progressProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new ProgressScriptAsset()))[nameof(ProgressScriptAsset.Events)];
        Assert.NotNull(progressProp);
        Assert.IsType<LinkListEditor>(progressProp.GetEditor(typeof(UITypeEditor)));

        // EvilEntityAsset exposes expandable Physical with ModelId, SurfaceId, AnimListId
        var simp = new SimpleObjectAsset();
        var simpPhysical = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(simp))[nameof(EvilEntityAsset.Physical)];
        Assert.NotNull(simpPhysical);
        Assert.True(simpPhysical.IsBrowsable);
        Assert.IsAssignableFrom<ExpandableObjectConverter>(simpPhysical.Converter);
        var entityPhysicalProps = simpPhysical.Converter.GetProperties(simpPhysical.GetValue(simp));
        Assert.NotNull(entityPhysicalProps[nameof(EvilHop.Assets.Physical.IEntity.ModelId)]);
        Assert.NotNull(entityPhysicalProps[nameof(EvilHop.Assets.Physical.IEntity.SurfaceId)]);
        Assert.NotNull(entityPhysicalProps[nameof(EvilHop.Assets.Physical.IEntity.AnimListId)]);

        // Concrete dynamic subclasses expose expandable Physical
        object[] dynamicInstances =
        [
            new BusStopDynamicAsset(),
            new RingDynamicAsset(),
            new RingControlDynamicAsset(),
            new RaceTimerDynamicAsset(),
            new TalkBoxDynamicAsset(),
            new TeleportDynamicAsset(),
            new EnemySBStandardDynamicAsset(),
            new EnemySBBucketOTronDynamicAsset()
        ];
        foreach (var dyna in dynamicInstances)
        {
            var prop = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(dyna))["Physical"];
            Assert.NotNull(prop);
            Assert.True(prop.IsBrowsable, $"{dyna.GetType().Name}.Physical should be browsable");
            Assert.IsAssignableFrom<ExpandableObjectConverter>(prop.Converter);
        }

        // Header-only Physical remains hidden on base EvilAsset / EvilBaseAsset / non-entity assets
        Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new TimerAsset()))[nameof(EvilBaseAsset.Physical)]);
        var timerPhysical = TypeDescriptor.GetProperties(typeof(TimerAsset))[nameof(EvilBaseAsset.Physical)];
        Assert.NotNull(timerPhysical);
        Assert.False(timerPhysical.IsBrowsable);

        Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new TextAsset()))[nameof(EvilAsset.Physical)]);
        var textPhysical = TypeDescriptor.GetProperties(typeof(TextAsset))[nameof(EvilAsset.Physical)];
        Assert.NotNull(textPhysical);
        Assert.False(textPhysical.IsBrowsable);
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousArchiveManager = Program.ArchiveManager;
            var previousNameRepository = Program.NameRepository;
            var previousUndoBuffer = Program.UndoBuffer;
            try
            {
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.NameRepository = new NameRepository();
                Program.UndoBuffer = new UndoBuffer();
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class TestPayloadAsset(EvilHop.Common.AssetType type) : PayloadAsset(type)
    {
    }

    private sealed class SingleArchiveWorkspaceHost(Archive archive) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => [archive];
        public Archive FindArchiveContainingAsset(uint assetId) => archive.ContainsAsset(assetId) ? archive : null;
        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) =>
            asset != null && archive.ContainsAsset(asset.assetID) ? archive : null;
        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }
        public void RegisterArchiveSubscriptions(Archive targetArchive) { }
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

    private sealed class RecordingLinkEditorService(Func<GameVersion, IpLink[], LinkType, uint, IpLink[]> handler) : ILinkEditorService
    {
        public IpLink[] EditLinks(GameVersion game, IpLink[] links, LinkType linkType, uint ownerAssetID) =>
            handler(game, links, linkType, ownerAssetID);
    }
}
