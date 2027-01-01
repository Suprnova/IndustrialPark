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

[Collection("Asset reference display")]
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
            using (var editor = AssetEditorFactory.CreateAssetEditor(evilTextHost, null))
                Assert.IsType<InternalTextEditor>(editor);

            var evilFlyHost = AssetHost.FromEvilHop(
                new FlyAsset { Id = new AssetId(0x70000002u), Name = "EVIL_FLY" },
                GameVersion.BFBB,
                Platform.GameCube);
            using (var editor = AssetEditorFactory.CreateAssetEditor(evilFlyHost, null))
                Assert.IsType<InternalFlyEditor>(editor);

            var evilMarkerHost = AssetHost.FromEvilHop(
                new MarkerAsset { Id = new AssetId(0x70000003u), Name = "EVIL_MRKR" },
                GameVersion.BFBB,
                Platform.GameCube);
            using (var editor = AssetEditorFactory.CreateAssetEditor(evilMarkerHost, null))
                Assert.IsType<InternalAssetEditor>(editor);

            var legacyText = new AssetTEXT("LEGACY_TEXT") { Text = "Legacy" };
            using (var editor = AssetEditorFactory.CreateAssetEditor(AssetHost.FromLegacy(legacyText, Platform.GameCube), null))
                Assert.IsType<InternalTextEditor>(editor);

            var legacyFly = new AssetFLY("LEGACY_FLY");
            using (var editor = AssetEditorFactory.CreateAssetEditor(AssetHost.FromLegacy(legacyFly, Platform.GameCube), null))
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
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor((AssetHost)null));

        var soundHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Sound) { Id = new AssetId(0x73000001u), Name = "SND" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Sound));
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(soundHost));

        var streamSoundHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.StreamingSound) { Id = new AssetId(0x73000002u), Name = "SNDS" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.StreamingSound));
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(streamSoundHost));

        var modelHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.Model) { Id = new AssetId(0x73000003u), Name = "MODL" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.Model));
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(modelHost));

        var jspHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x73000004u), Name = "JSP" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.JSP));
        Assert.False(InternalEditorActionHelper.CanDockAssetEditor(jspHost));

        var jspInfoHost = AssetHost.FromEvilHop(
            new TestPayloadAsset(EvilHop.Common.AssetType.JSP) { Id = new AssetId(0x73000005u), Name = "JSP_INFO" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: AssetKind.JspInfo);
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(jspInfoHost));

        var textHost = AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(0x73000006u), Name = "TEXT" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(textHost));

        var entityHost = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(0x73000007u), Name = "SIMP" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(InternalEditorActionHelper.CanDockAssetEditor(entityHost));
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
        bool edited = InternalEditorActionHelper.TryEditHeader(groupHost, h => h, h => openedHost = h);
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

        Assert.True(InternalEditorActionHelper.CanViewAssetHost(markerHost));
        Assert.True(InternalEditorActionHelper.CanViewAssetHost(positionalSfx));
        Assert.False(InternalEditorActionHelper.CanViewAssetHost(non3dSfx));
        Assert.False(InternalEditorActionHelper.CanViewAssetHost(groupHost));

        var camera = new SharpCamera();
        Assert.True(InternalEditorActionHelper.TryViewHost(markerHost, camera));
        Assert.False(InternalEditorActionHelper.TryViewHost(non3dSfx, camera));

        // Copy single EvilHop host
        string singleJson = InternalEditorActionHelper.SerializeHostForClipboard(groupHost, archive);
        var singleClipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(singleJson);
        Assert.NotNull(singleClipboard);
        Assert.Single(singleClipboard);
        Assert.Equal(groupHost.AssetID, singleClipboard[0].AHDR.assetID);

        // Copy EvilHop host hierarchy
        var workspace = new SingleArchiveWorkspaceHost(archive);
        string hierarchyJson = InternalEditorActionHelper.SerializeHostHierarchyForClipboard(groupHost, archive, workspace);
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
        Assert.True(AssetEditorActionCoordinator.CanSetupCam(camHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(camHost));

        int camNotifies = 0;
        camHost.AssetPropertyChanged += _ => camNotifies++;
        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewPosition(camHost, new Vector3(1f, 2f, 3f)));
        Assert.Equal(new NumVector3(1f, 2f, 3f), cam.Position);
        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewDirection(camHost, new Vector3(0f, 0f, 1f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f)));
        Assert.Equal(new NumVector3(0f, 0f, 1f), cam.Forward);
        Assert.Equal(new NumVector3(0f, 1f, 0f), cam.Up);
        Assert.Equal(new NumVector3(-1f, 0f, 0f), cam.Left);
        Assert.Equal(2, camNotifies);

        var group = new GroupAsset { Id = new AssetId(0x75000002u), Name = "EVIL_GRUP" };
        group.Items.Add(new AssetId(0x11111111u));
        group.Items.Add(new AssetId(0u));
        var groupHost = AssetHost.FromEvilHop(group, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(groupHost));
        Assert.Equal("group", AssetEditorActionCoordinator.GetAddSelectedItemsText(groupHost));
        Assert.Equal([0x11111111u], AssetEditorActionCoordinator.GetAddSelectedItems(groupHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(groupHost, [0x11111111u, 0x22222222u]));
        Assert.Equal([0x11111111u, 0x22222222u], AssetEditorActionCoordinator.GetAddSelectedItems(groupHost));

        var fog = new FogAsset
        {
            Id = new AssetId(0x75000003u),
            Name = "EVIL_FOG",
            StartDistance = 15f,
            StopDistance = 120f,
            Density = 0.75f
        };
        var fogHost = AssetHost.FromEvilHop(fog, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupFog(fogHost));
        Assert.True(AssetEditorActionCoordinator.TryCreateFogPreviewState(fogHost, out var fogState));
        Assert.Equal(fogHost.AssetID, fogState.AssetID);
        Assert.Equal(15f, fogState.StartDistance);
        Assert.Equal(120f, fogState.EndDistance);

        var script = new ScriptAsset { Id = new AssetId(0x75000004u), Name = "EVIL_SCRP" };
        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 1.5f,
            WidgetId = new AssetId(0x33333333u),
            ParamEvent = (uint)BFBBEvent.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(10),
                new IntParameter(20),
                new IntParameter(30),
                new IntParameter(40)),
            ParamWidgetId = new AssetId(0x44444444u),
            Enabled = true
        });
        var scriptHost = AssetHost.FromEvilHop(script, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupScrp(scriptHost));
        var converted = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(scriptHost, Platform.GameCube, _ => false);
        Assert.Equal(2, converted.Count);
        var convertedGroup = Assert.IsType<GroupAsset>(converted[0].EvilHopAsset);
        var convertedTimer = Assert.IsType<TimerAsset>(converted[1].EvilHopAsset);
        Assert.Equal(1.5f, convertedTimer.Seconds);
        Assert.Single(convertedGroup.Items);
        Assert.Equal(converted[1].AssetID, convertedGroup.Items[0].Value);

        var wire = new WireframeAsset { Id = new AssetId(0x75000005u), Name = "EVIL_WIRE" };
        wire.Vertices.Add(new NumVector3(1f, 2f, 3f));
        wire.Vertices.Add(new NumVector3(4f, 5f, 6f));
        wire.Lines.Add(new WireframeAsset.Line(0, 1));
        var wireHost = AssetHost.FromEvilHop(wire, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupWire(wireHost));

        string tempObj = Path.Combine(Path.GetTempPath(), $"evil_wire_{Guid.NewGuid():N}.obj");
        try
        {
            WireframeObjCodec.ExportToFile(wireHost, tempObj);
            var importedWire = new WireframeAsset { Id = new AssetId(0x75000006u), Name = "EVIL_WIRE_2" };
            var importedWireHost = AssetHost.FromEvilHop(importedWire, GameVersion.BFBB, Platform.GameCube);
            WireframeObjCodec.ImportFromFile(importedWireHost, tempObj);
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
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(simpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupBakeScaleRot(simpHost));

        var triggerHost = AssetHost.FromEvilHop(
            new TriggerAsset { Id = new AssetId(0x75000008u), Name = "EVIL_TRIG" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(triggerHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(triggerHost));

        var transform = AssetEditorActionCoordinator.GetHostTransformation(simpHost);
        Assert.NotNull(transform);
        Assert.Equal(10f, transform._positionX);
        Assert.Equal(0.5f, transform._yaw, precision: 4);
        Assert.Equal(3f, transform._scaleY);

        var targetSimp = new SimpleObjectAsset { Id = new AssetId(0x75000009u), Name = "EVIL_SIMP_2" };
        var targetSimpHost = AssetHost.FromEvilHop(targetSimp, GameVersion.BFBB, Platform.GameCube);
        int pasteNotifies = 0;
        targetSimpHost.AssetPropertyChanged += _ => pasteNotifies++;
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetSimpHost, transform));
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
            ParamEvent = (uint)ROTUEvent.Enable,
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
            ParamEvent = (uint)TSSMEvent.Enable,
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

    [Fact]
    public void InternalAssetEditor_AddSelected_SupportsAllEvilHopTypesAndLegacyFallback()
    {
        // 1. GroupAsset
        var group = new GroupAsset { Id = new AssetId(0x78000001u), Name = "EVIL_GRUP" };
        group.Items.Add(new AssetId(0x10000001u));
        group.Items.Add(new AssetId(0u));
        var groupHost = AssetHost.FromEvilHop(group, GameVersion.BFBB, Platform.GameCube);
        int groupNotifies = 0;
        groupHost.AssetPropertyChanged += hard => { if (hard) groupNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(groupHost));
        Assert.Equal("group", AssetEditorActionCoordinator.GetAddSelectedItemsText(groupHost));
        Assert.Equal([0x10000001u], AssetEditorActionCoordinator.GetAddSelectedItems(groupHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(groupHost, [0u, 0x10000001u, 0x10000002u, 0x10000002u]));
        Assert.Equal([0x10000001u, 0x10000002u], AssetEditorActionCoordinator.GetAddSelectedItems(groupHost));
        Assert.Equal(1, groupNotifies);

        // 2. CollisionTableAsset
        var coll = new CollisionTableAsset { Id = new AssetId(0x78000002u), Name = "EVIL_COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry
        {
            ModelId = new AssetId(0x20000001u),
            CollisionModelId = new AssetId(0x20000002u),
            CameraCollisionModelId = new AssetId(0u)
        });
        var collHost = AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube);
        int collNotifies = 0;
        collHost.AssetPropertyChanged += hard => { if (hard) collNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(collHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(collHost));
        Assert.Equal([0x20000001u, 0x20000002u], AssetEditorActionCoordinator.GetAddSelectedItems(collHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(collHost, [0u, 0x20000001u, 0x20000003u]));
        Assert.Equal(2, coll.Entries.Count);
        Assert.Equal(0x20000001u, coll.Entries[0].ModelId.Value);
        Assert.Equal(0u, coll.Entries[0].CollisionModelId.Value);
        Assert.Equal(0x20000003u, coll.Entries[1].ModelId.Value);
        Assert.Equal(1, collNotifies);

        // 3. LODTableAsset
        var lodt = new LODTableAsset { Id = new AssetId(0x78000003u), Name = "EVIL_LODT" };
        lodt.Entries.Add(new LODTableAsset.Entry
        {
            BaseModelId = new AssetId(0x30000001u),
            Lod1ModelId = new AssetId(0x30000002u),
            Lod2ModelId = new AssetId(0u),
            Lod3ModelId = new AssetId(0x30000004u)
        });
        var lodtHost = AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube);
        int lodtNotifies = 0;
        lodtHost.AssetPropertyChanged += hard => { if (hard) lodtNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(lodtHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(lodtHost));
        Assert.Equal([0x30000001u, 0x30000002u, 0x30000004u], AssetEditorActionCoordinator.GetAddSelectedItems(lodtHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(lodtHost, [0u, 0x30000001u, 0x30000005u]));
        Assert.Equal(2, lodt.Entries.Count);
        Assert.Equal(0x30000001u, lodt.Entries[0].BaseModelId.Value);
        Assert.Equal(100f, lodt.Entries[0].NoRenderDistance);
        Assert.Equal(0x30000005u, lodt.Entries[1].BaseModelId.Value);
        Assert.Equal(100f, lodt.Entries[1].NoRenderDistance);
        Assert.Equal(1, lodtNotifies);

        // 4. PipeInfoTableAsset (deduplicates, sets SubObjectBits=0xFFFFFFFF and AlphaBlend preset)
        var pipt = new PipeInfoTableAsset { Id = new AssetId(0x78000004u), Name = "EVIL_PIPT" };
        pipt.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(0x40000001u) });
        pipt.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(0x40000001u) });
        pipt.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(0u) });
        var piptHost = AssetHost.FromEvilHop(pipt, GameVersion.BFBB, Platform.GameCube);
        int piptNotifies = 0;
        piptHost.AssetPropertyChanged += hard => { if (hard) piptNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(piptHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(piptHost));
        Assert.Equal([0x40000001u], AssetEditorActionCoordinator.GetAddSelectedItems(piptHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(piptHost, [0u, 0x40000001u, 0x40000002u, 0x40000002u]));
        Assert.Equal(4, pipt.Entries.Count);
        Assert.Equal(0x40000002u, pipt.Entries[3].ModelId.Value);
        Assert.Equal(0xFFFFFFFFu, pipt.Entries[3].SubObjectBits);
        Assert.Equal((uint)PiptPreset.AlphaBlend, pipt.Entries[3].Flags.Value);
        Assert.Equal(1, piptNotifies);

        // 5. SimpleShadowTableAsset
        var shdw = new SimpleShadowTableAsset { Id = new AssetId(0x78000005u), Name = "EVIL_SHDW" };
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry
        {
            ModelId = new AssetId(0x50000001u),
            ShadowModelId = new AssetId(0x50000002u)
        });
        var shdwHost = AssetHost.FromEvilHop(shdw, GameVersion.BFBB, Platform.GameCube);
        int shdwNotifies = 0;
        shdwHost.AssetPropertyChanged += hard => { if (hard) shdwNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(shdwHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(shdwHost));
        Assert.Equal([0x50000001u, 0x50000002u], AssetEditorActionCoordinator.GetAddSelectedItems(shdwHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(shdwHost, [0u, 0x50000001u, 0x50000003u]));
        Assert.Equal(2, shdw.Entries.Count);
        Assert.Equal(0x50000001u, shdw.Entries[0].ModelId.Value);
        Assert.Equal(0u, shdw.Entries[0].ShadowModelId.Value);
        Assert.Equal(0x50000003u, shdw.Entries[1].ModelId.Value);
        Assert.Equal(1, shdwNotifies);

        // 6. SoundGroupAsset (deduplicates, sets default Volume = 0.8f)
        var sgrp = new SoundGroupAsset { Id = new AssetId(0x78000006u), Name = "EVIL_SGRP" };
        sgrp.Entries.Add(new SoundGroupAsset.Entry { SoundId = new AssetId(0x60000001u), Volume = 0.5f });
        sgrp.Entries.Add(new SoundGroupAsset.Entry { SoundId = new AssetId(0u) });
        var sgrpHost = AssetHost.FromEvilHop(sgrp, GameVersion.BFBB, Platform.GameCube);
        int sgrpNotifies = 0;
        sgrpHost.AssetPropertyChanged += hard => { if (hard) sgrpNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(sgrpHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(sgrpHost));
        Assert.Equal([0x60000001u], AssetEditorActionCoordinator.GetAddSelectedItems(sgrpHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(sgrpHost, [0u, 0x60000001u, 0x60000002u, 0x60000002u]));
        Assert.Equal(3, sgrp.Entries.Count);
        Assert.Equal(0x60000002u, sgrp.Entries[2].SoundId.Value);
        Assert.Equal(0.8f, sgrp.Entries[2].Volume);
        Assert.Equal(1, sgrpNotifies);

        // 7. MovePointAsset (label "next", deduplicates)
        var mvpt = new MovePointAsset { Id = new AssetId(0x78000007u), Name = "EVIL_MVPT" };
        mvpt.SiblingIds.Add(new AssetId(0x70000001u));
        mvpt.SiblingIds.Add(new AssetId(0u));
        var mvptHost = AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
        int mvptNotifies = 0;
        mvptHost.AssetPropertyChanged += hard => { if (hard) mvptNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(mvptHost));
        Assert.Equal("next", AssetEditorActionCoordinator.GetAddSelectedItemsText(mvptHost));
        Assert.Equal([0x70000001u], AssetEditorActionCoordinator.GetAddSelectedItems(mvptHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(mvptHost, [0u, 0x70000001u, 0x70000002u, 0x70000002u]));
        Assert.Equal([0x70000001u, 0x70000002u], AssetEditorActionCoordinator.GetAddSelectedItems(mvptHost));
        Assert.Equal(1, mvptNotifies);

        // 8. AnimationListAsset (10-slot limit, fills zero slots in order, ignores zeros)
        var alst = new AnimationListAsset { Id = new AssetId(0x78000008u), Name = "EVIL_ALST" };
        alst.Ids = ImmutableArray.Create(
            new AssetId(0x80000001u), new AssetId(0u), new AssetId(0x80000003u), new AssetId(0u), new AssetId(0u),
            new AssetId(0u), new AssetId(0u), new AssetId(0u), new AssetId(0u), new AssetId(0u));
        var alstHost = AssetHost.FromEvilHop(alst, GameVersion.BFBB, Platform.GameCube);
        int alstNotifies = 0;
        alstHost.AssetPropertyChanged += hard => { if (hard) alstNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(alstHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(alstHost));
        Assert.Equal([0x80000001u, 0x80000003u], AssetEditorActionCoordinator.GetAddSelectedItems(alstHost));
        uint[] manyIds = [0u, 0x81u, 0x82u, 0x83u, 0x84u, 0x85u, 0x86u, 0x87u, 0x88u, 0x89u, 0x8Au];
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(alstHost, manyIds));
        Assert.Equal(10, alst.Ids.Length);
        Assert.Equal(0x80000001u, alst.Ids[0].Value);
        Assert.Equal(0x81u, alst.Ids[1].Value);
        Assert.Equal(0x80000003u, alst.Ids[2].Value);
        Assert.Equal(0x82u, alst.Ids[3].Value);
        Assert.Equal(0x88u, alst.Ids[9].Value);
        Assert.DoesNotContain(alst.Ids, id => id.Value == 0x89u || id.Value == 0x8Au);
        Assert.Equal(1, alstNotifies);

        // 9. RingControlDynamicAsset (label "rings", deduplicates)
        var ringControl = new RingControlDynamicAsset { Id = new AssetId(0x78000009u), Name = "EVIL_RINGCTRL" };
        ringControl.Rings.Add(new AssetId(0x90000001u));
        ringControl.Rings.Add(new AssetId(0u));
        var ringControlHost = AssetHost.FromEvilHop(ringControl, GameVersion.BFBB, Platform.GameCube);
        int ringControlNotifies = 0;
        ringControlHost.AssetPropertyChanged += hard => { if (hard) ringControlNotifies++; };
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(ringControlHost));
        Assert.Equal("rings", AssetEditorActionCoordinator.GetAddSelectedItemsText(ringControlHost));
        Assert.Equal([0x90000001u], AssetEditorActionCoordinator.GetAddSelectedItems(ringControlHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(ringControlHost, [0u, 0x90000001u, 0x90000002u, 0x90000002u]));
        Assert.Equal([0x90000001u, 0x90000002u], AssetEditorActionCoordinator.GetAddSelectedItems(ringControlHost));
        Assert.Equal(1, ringControlNotifies);

        // 10. Legacy IAssetAddSelected fallback & unsupported EvilHop host
        var legacyColl = new AssetCOLL("LEGACY_COLL");
        var legacyCollHost = AssetHost.FromLegacy(legacyColl, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(legacyCollHost));
        Assert.Equal("entries", AssetEditorActionCoordinator.GetAddSelectedItemsText(legacyCollHost));
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(legacyCollHost, [0xA0000001u]));
        Assert.Equal([0xA0000001u], AssetEditorActionCoordinator.GetAddSelectedItems(legacyCollHost));

        var timerHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x78000010u), Name = "EVIL_TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.False(AssetEditorActionCoordinator.CanSetupAddSelected(timerHost));
        Assert.Equal("items", AssetEditorActionCoordinator.GetAddSelectedItemsText(timerHost));
        Assert.Empty(AssetEditorActionCoordinator.GetAddSelectedItems(timerHost));
        Assert.False(AssetEditorActionCoordinator.AddSelectedItemsToHost(timerHost, [0xB0000001u]));
    }

    [Fact]
    public void AddSelectedItemsToHost_TableCompaction_PreservesOrderDuplicatesZerosAndDefaults()
    {
        // 1. CollisionTableAsset: surviving order, pre-existing duplicates, incoming duplicates (last-occurrence-wins), zero preservation, defaults
        var coll = new CollisionTableAsset { Id = new AssetId(0x78100001u), Name = "COMPACT_COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0u), CollisionModelId = new AssetId(0x9001u) });
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0x10u), CollisionModelId = new AssetId(0x9010u) });
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0x20u), CollisionModelId = new AssetId(0x9020u) });
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0x10u), CollisionModelId = new AssetId(0x9011u) });
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0x30u), CollisionModelId = new AssetId(0x9030u) });
        var collHost = AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube);
        int collNotifies = 0;
        collHost.AssetPropertyChanged += hard => { if (hard) collNotifies++; };

        // Incoming [0, A(0x10), B(0x40), A(0x10), 0, C(0x30)] -> tail must be [B(0x40), A(0x10), C(0x30)]
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(collHost, [0u, 0x10u, 0x40u, 0x10u, 0u, 0x30u]));
        Assert.Equal(1, collNotifies);
        Assert.Equal([0u, 0x20u, 0x40u, 0x10u, 0x30u], coll.Entries.Select(e => e.ModelId.Value).ToArray());
        // Existing zero-keyed and unreplaced entries keep their original secondary fields
        Assert.Equal(0x9001u, coll.Entries[0].CollisionModelId.Value);
        Assert.Equal(0x9020u, coll.Entries[1].CollisionModelId.Value);
        // Replaced and newly added tail entries have default secondary fields
        for (int i = 2; i < coll.Entries.Count; i++)
        {
            Assert.Equal(0u, coll.Entries[i].CollisionModelId.Value);
            Assert.Equal(0u, coll.Entries[i].CameraCollisionModelId.Value);
        }

        // 2. LODTableAsset: surviving order, pre-existing duplicates, incoming duplicates (last-occurrence-wins), zero preservation, NoRenderDistance == 100f
        var lodt = new LODTableAsset { Id = new AssetId(0x78100002u), Name = "COMPACT_LODT" };
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0u), Lod1ModelId = new AssetId(0xA001u), NoRenderDistance = 55f });
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x10u), Lod1ModelId = new AssetId(0xA010u), NoRenderDistance = 25f });
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x20u), Lod1ModelId = new AssetId(0xA020u), NoRenderDistance = 75f });
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x10u), Lod1ModelId = new AssetId(0xA011u), NoRenderDistance = 35f });
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x30u), Lod1ModelId = new AssetId(0xA030u), NoRenderDistance = 45f });
        var lodtHost = AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube);
        int lodtNotifies = 0;
        lodtHost.AssetPropertyChanged += hard => { if (hard) lodtNotifies++; };

        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(lodtHost, [0u, 0x10u, 0x40u, 0x10u, 0u, 0x30u]));
        Assert.Equal(1, lodtNotifies);
        Assert.Equal([0u, 0x20u, 0x40u, 0x10u, 0x30u], lodt.Entries.Select(e => e.BaseModelId.Value).ToArray());
        Assert.Equal(0xA001u, lodt.Entries[0].Lod1ModelId.Value);
        Assert.Equal(55f, lodt.Entries[0].NoRenderDistance);
        Assert.Equal(0xA020u, lodt.Entries[1].Lod1ModelId.Value);
        Assert.Equal(75f, lodt.Entries[1].NoRenderDistance);
        for (int i = 2; i < lodt.Entries.Count; i++)
        {
            Assert.Equal(100f, lodt.Entries[i].NoRenderDistance);
            Assert.Equal(0u, lodt.Entries[i].Lod1ModelId.Value);
            Assert.Equal(0u, lodt.Entries[i].Lod2ModelId.Value);
            Assert.Equal(0u, lodt.Entries[i].Lod3ModelId.Value);
        }

        // 3. SimpleShadowTableAsset: surviving order, pre-existing duplicates, incoming duplicates (last-occurrence-wins), zero preservation, defaults
        var shdw = new SimpleShadowTableAsset { Id = new AssetId(0x78100003u), Name = "COMPACT_SHDW" };
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0u), ShadowModelId = new AssetId(0xB001u) });
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0x10u), ShadowModelId = new AssetId(0xB010u) });
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0x20u), ShadowModelId = new AssetId(0xB020u) });
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0x10u), ShadowModelId = new AssetId(0xB011u) });
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0x30u), ShadowModelId = new AssetId(0xB030u) });
        var shdwHost = AssetHost.FromEvilHop(shdw, GameVersion.BFBB, Platform.GameCube);
        int shdwNotifies = 0;
        shdwHost.AssetPropertyChanged += hard => { if (hard) shdwNotifies++; };

        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(shdwHost, [0u, 0x10u, 0x40u, 0x10u, 0u, 0x30u]));
        Assert.Equal(1, shdwNotifies);
        Assert.Equal([0u, 0x20u, 0x40u, 0x10u, 0x30u], shdw.Entries.Select(e => e.ModelId.Value).ToArray());
        Assert.Equal(0xB001u, shdw.Entries[0].ShadowModelId.Value);
        Assert.Equal(0xB020u, shdw.Entries[1].ShadowModelId.Value);
        for (int i = 2; i < shdw.Entries.Count; i++)
            Assert.Equal(0u, shdw.Entries[i].ShadowModelId.Value);
    }

    [Fact]
    public void AddSelectedItemsToHost_TableCompaction_NullEmptyAndAllZeroSelectionsPreserveEntriesAndNotify()
    {
        IEnumerable<uint>[] noOpSelections = [null, Array.Empty<uint>(), [0u, 0u, 0u]];

        // CollisionTableAsset
        var coll = new CollisionTableAsset { Id = new AssetId(0x78100011u), Name = "NOOP_COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0u), CollisionModelId = new AssetId(0x111u) });
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0x222u), CollisionModelId = new AssetId(0x333u) });
        var collHost = AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube);
        int collNotifies = 0;
        collHost.AssetPropertyChanged += hard => { if (hard) collNotifies++; };

        for (int i = 0; i < noOpSelections.Length; i++)
        {
            Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(collHost, noOpSelections[i]));
            Assert.Equal(i + 1, collNotifies);
            Assert.Equal([0u, 0x222u], coll.Entries.Select(e => e.ModelId.Value).ToArray());
            Assert.Equal(0x111u, coll.Entries[0].CollisionModelId.Value);
            Assert.Equal(0x333u, coll.Entries[1].CollisionModelId.Value);
        }

        // LODTableAsset
        var lodt = new LODTableAsset { Id = new AssetId(0x78100012u), Name = "NOOP_LODT" };
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0u), NoRenderDistance = 42f });
        lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(0x222u), NoRenderDistance = 84f });
        var lodtHost = AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube);
        int lodtNotifies = 0;
        lodtHost.AssetPropertyChanged += hard => { if (hard) lodtNotifies++; };

        for (int i = 0; i < noOpSelections.Length; i++)
        {
            Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(lodtHost, noOpSelections[i]));
            Assert.Equal(i + 1, lodtNotifies);
            Assert.Equal([0u, 0x222u], lodt.Entries.Select(e => e.BaseModelId.Value).ToArray());
            Assert.Equal(42f, lodt.Entries[0].NoRenderDistance);
            Assert.Equal(84f, lodt.Entries[1].NoRenderDistance);
        }

        // SimpleShadowTableAsset
        var shdw = new SimpleShadowTableAsset { Id = new AssetId(0x78100013u), Name = "NOOP_SHDW" };
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0u), ShadowModelId = new AssetId(0x444u) });
        shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(0x222u), ShadowModelId = new AssetId(0x555u) });
        var shdwHost = AssetHost.FromEvilHop(shdw, GameVersion.BFBB, Platform.GameCube);
        int shdwNotifies = 0;
        shdwHost.AssetPropertyChanged += hard => { if (hard) shdwNotifies++; };

        for (int i = 0; i < noOpSelections.Length; i++)
        {
            Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(shdwHost, noOpSelections[i]));
            Assert.Equal(i + 1, shdwNotifies);
            Assert.Equal([0u, 0x222u], shdw.Entries.Select(e => e.ModelId.Value).ToArray());
            Assert.Equal(0x444u, shdw.Entries[0].ShadowModelId.Value);
            Assert.Equal(0x555u, shdw.Entries[1].ShadowModelId.Value);
        }
    }

    [Fact]
    public void AddSelectedItemsToHost_TableCompaction_StaysWithinLinearAllocationBoundsAt1000Entries()
    {
        const int count = 1000;
        var selectedIds = new uint[count];
        for (int i = 0; i < count / 2; i++)
        {
            selectedIds[i] = (i % 20 == 0)
                ? 0u
                : (i % 10 == 0 && i > 0 ? (uint)i : (uint)(i + 1));
        }
        for (int i = count / 2; i < count; i++)
            selectedIds[i] = (uint)(100_000 + i);

        // Warm up JIT and static delegate caches outside the measured allocation window
        AssetEditorActionCoordinator.AddSelectedItemsToHost(
            AssetHost.FromEvilHop(new CollisionTableAsset(), GameVersion.BFBB, Platform.GameCube), [1u]);
        AssetEditorActionCoordinator.AddSelectedItemsToHost(
            AssetHost.FromEvilHop(new LODTableAsset(), GameVersion.BFBB, Platform.GameCube), [1u]);
        AssetEditorActionCoordinator.AddSelectedItemsToHost(
            AssetHost.FromEvilHop(new SimpleShadowTableAsset(), GameVersion.BFBB, Platform.GameCube), [1u]);

        // CollisionTableAsset (baseline quadratic RemoveWhere allocates ~111 KB due to per-ID closures/predicates)
        var coll = new CollisionTableAsset { Id = new AssetId(0x78100021u), Name = "ALLOC_COLL" };
        for (int i = 1; i <= count; i++)
            coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId((uint)i) });
        var collHost = AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube);

        long collBefore = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(collHost, selectedIds));
        long collAllocated = GC.GetAllocatedBytesForCurrentThread() - collBefore;
        Assert.Equal(1500, coll.Entries.Count);
        Assert.True(collAllocated <= 75_000, $"Expected COLL allocation <= 75,000 B, actual: {collAllocated:N0} B");

        // LODTableAsset (baseline quadratic RemoveWhere allocates ~157 KB)
        var lodt = new LODTableAsset { Id = new AssetId(0x78100022u), Name = "ALLOC_LODT" };
        for (int i = 1; i <= count; i++)
            lodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId((uint)i), NoRenderDistance = 100f });
        var lodtHost = AssetHost.FromEvilHop(lodt, GameVersion.BFBB, Platform.GameCube);

        long lodtBefore = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(lodtHost, selectedIds));
        long lodtAllocated = GC.GetAllocatedBytesForCurrentThread() - lodtBefore;
        Assert.Equal(1500, lodt.Entries.Count);
        Assert.True(lodtAllocated <= 125_000, $"Expected LODT allocation <= 125,000 B, actual: {lodtAllocated:N0} B");

        // SimpleShadowTableAsset (baseline quadratic RemoveWhere allocates ~111 KB)
        var shdw = new SimpleShadowTableAsset { Id = new AssetId(0x78100023u), Name = "ALLOC_SHDW" };
        for (int i = 1; i <= count; i++)
            shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId((uint)i) });
        var shdwHost = AssetHost.FromEvilHop(shdw, GameVersion.BFBB, Platform.GameCube);

        long shdwBefore = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(shdwHost, selectedIds));
        long shdwAllocated = GC.GetAllocatedBytesForCurrentThread() - shdwBefore;
        Assert.Equal(1500, shdw.Entries.Count);
        Assert.True(shdwAllocated <= 75_000, $"Expected SHDW allocation <= 75,000 B, actual: {shdwAllocated:N0} B");
    }

    [Fact]
    public void AssetMetadataRegistration_ResolvesCollectionEditorsAndOptionsForEvilHopTypes()
    {
        AssetMetadataRegistration.EnsureRegistered();

        static PropertyDescriptor GetProp(object target, string propertyName)
        {
            var prop = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(target))[propertyName];
            Assert.NotNull(prop);
            return prop;
        }

        // ShrapnelAsset.Frags
        var shrapnelProp = GetProp(new ShrapnelAsset(), nameof(ShrapnelAsset.Frags));
        Assert.IsType<AssetPropertyCollectionEditor>(shrapnelProp.GetEditor(typeof(UITypeEditor)));
        var shrapnelOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(shrapnelProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.True(shrapnelOpts.AllowCopy);

        // UIMotionAsset.Commands
        var uimProp = GetProp(new UIMotionAsset(), nameof(UIMotionAsset.Commands));
        Assert.IsType<AssetPropertyCollectionEditor>(uimProp.GetEditor(typeof(UITypeEditor)));
        var uimOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(uimProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(uimOpts.AllowCopy);

        // ParticleSystemAsset.Physical -> IParticleSystemAsset.CommandData
        var pars = new ParticleSystemAsset();
        var parsPhysicalProp = GetProp(pars, nameof(ParticleSystemAsset.Physical));
        Assert.True(parsPhysicalProp.IsBrowsable);
        Assert.IsAssignableFrom<ExpandableObjectConverter>(parsPhysicalProp.Converter);
        var parsPhysicalProps = parsPhysicalProp.Converter.GetProperties(parsPhysicalProp.GetValue(pars));
        var commandDataProp = parsPhysicalProps[nameof(EvilHop.Assets.Physical.IParticleSystemAsset.CommandData)];
        Assert.NotNull(commandDataProp);
        Assert.Equal("Commands", commandDataProp.DisplayName);
        Assert.IsType<AssetPropertyCollectionEditor>(commandDataProp.GetEditor(typeof(UITypeEditor)));
        var parsOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(commandDataProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(parsOpts.AllowCopy);

        // Table collections
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new CollisionTableAsset(), nameof(CollisionTableAsset.Entries)).GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new LODTableAsset(), nameof(LODTableAsset.Entries)).GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new SimpleShadowTableAsset(), nameof(SimpleShadowTableAsset.Entries)).GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new PickupTableAsset(), nameof(PickupTableAsset.Entries)).GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new PickupTypesAsset(), nameof(PickupTypesAsset.Entries)).GetEditor(typeof(UITypeEditor)));
        Assert.IsType<AssetPropertyCollectionEditor>(GetProp(new ThrowableTableAsset(), nameof(ThrowableTableAsset.Rows)).GetEditor(typeof(UITypeEditor)));

        var piptProp = GetProp(new PipeInfoTableAsset(), nameof(PipeInfoTableAsset.Entries));
        Assert.IsType<AssetPropertyCollectionEditor>(piptProp.GetEditor(typeof(UITypeEditor)));
        var piptOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(piptProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.True(piptOpts.AllowSearch);

        var jawProp = GetProp(new JawDataTableAsset(), nameof(JawDataTableAsset.Entries));
        Assert.IsType<AssetPropertyCollectionEditor>(jawProp.GetEditor(typeof(UITypeEditor)));
        var jawOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(jawProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(jawOpts.AllowAdd);
        Assert.False(jawOpts.AllowCopy);

        var ctocProp = GetProp(new CutsceneTableAsset(), nameof(CutsceneTableAsset.Cutscenes));
        Assert.IsType<AssetPropertyCollectionEditor>(ctocProp.GetEditor(typeof(UITypeEditor)));
        var ctocOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(ctocProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(ctocOpts.AllowAdd);
        Assert.False(ctocOpts.AllowRemove);
        Assert.False(ctocOpts.AllowCopy);
        Assert.False(ctocOpts.AllowReorder);
    }

    [Fact]
    public void AssetPropertyCollectionEditor_SupportsIListRoundTripCancelAndParticleCommandAdapter()
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        // 1. IList<AssetId> (GroupAsset.Items) confirm mutates in place & cancel preserves original reference/contents
        var group = new GroupAsset { Id = new AssetId(0x79000001u), Name = "LIST_GRUP" };
        group.Items.Add(new AssetId(0x11111111u));
        var groupHost = AssetHost.FromEvilHop(group, GameVersion.BFBB, Platform.GameCube);
        var wrappedGroup = DynamicTypeDescriptor.Create(group);
        var itemsProp = TypeDescriptor.GetProperties(wrappedGroup)[nameof(GroupAsset.Items)];
        Assert.NotNull(itemsProp);

        var cancelProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(groupHost))
            .Register<ICollectionEditorService>(new RecordingCollectionEditorService((_, elementType, items, _) =>
            {
                Assert.Equal(typeof(AssetIdWrapper), elementType);
                Assert.Single(items);
                return null;
            }));

        object cancelResult = editor.EditValue(new SimpleTypeDescriptorContext(wrappedGroup, itemsProp), cancelProvider, group.Items);
        Assert.Same(group.Items, cancelResult);
        Assert.Single(group.Items);
        Assert.Equal(0x11111111u, group.Items[0].Value);

        var confirmProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(groupHost))
            .Register<ICollectionEditorService>(new RecordingCollectionEditorService((game, elementType, items, _) =>
            {
                Assert.Equal(GameVersion.BFBB, game);
                Assert.Equal(typeof(AssetIdWrapper), elementType);
                return new AssetIdWrapper[] { new(0x22222222u), new(0x33333333u) };
            }));

        object confirmResult = editor.EditValue(new SimpleTypeDescriptorContext(wrappedGroup, itemsProp), confirmProvider, group.Items);
        Assert.Same(group.Items, confirmResult);
        Assert.Equal([0x22222222u, 0x33333333u], group.Items.Select(id => id.Value).ToArray());

        // 2. List<T> confirm mutates in place & cancel preserves reference/contents
        var list = new List<CollisionTableAsset.Entry>
        {
            new() { ModelId = new AssetId(0x12345678u) }
        };
        var listConfirmProvider = new DictionaryServiceProvider()
            .Register<ICollectionEditorService>(new RecordingCollectionEditorService((_, elementType, items, _) =>
            {
                Assert.Equal(typeof(CollisionTableAsset.Entry), elementType);
                Assert.Single(items);
                return new CollisionTableAsset.Entry[]
                {
                    new() { ModelId = new AssetId(0xAAAAAAAAu) },
                    new() { ModelId = new AssetId(0xBBBBBBBBu) }
                };
            }));

        object editedList = editor.EditValue(new SimpleTypeDescriptorContext(null), listConfirmProvider, list);
        Assert.Same(list, editedList);
        Assert.Equal(2, list.Count);
        Assert.Equal(0xAAAAAAAAu, list[0].ModelId.Value);
        Assert.Equal(0xBBBBBBBBu, list[1].ModelId.Value);

        // 3. ParticleSystemAsset.Physical.CommandData decoded command round-trip (GameCube big-endian) and cancel
        var pars = new ParticleSystemAsset { Id = new AssetId(0x79000002u), Name = "EVIL_PARS" };
        var initialAge = new ParticleCommand_Age { Enabled = true, Mode = 0, AgeRate = 1.5f };
        pars.Physical.CommandCount = 1;
        pars.Physical.CommandData = EvilHopParticleCommandAdapter.EncodeCommands([initialAge], Endianness.Big);

        var parsHost = AssetHost.FromEvilHop(pars, GameVersion.BFBB, Platform.GameCube);
        var parsPhysicalProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(pars))[nameof(ParticleSystemAsset.Physical)];
        var commandDataProp = parsPhysicalProp.Converter.GetProperties(pars.Physical)[nameof(EvilHop.Assets.Physical.IParticleSystemAsset.CommandData)];
        Assert.NotNull(commandDataProp);

        byte[] originalBytes = pars.Physical.CommandData;
        var parsCancelProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(parsHost))
            .Register<ICollectionEditorService>(new RecordingCollectionEditorService((game, elementType, items, opts) =>
            {
                Assert.Equal(GameVersion.BFBB, game);
                Assert.Equal(typeof(ParticleCommand), elementType);
                Assert.NotNull(opts);
                Assert.False(opts.AllowCopy);
                var decoded = Assert.Single(items.Cast<ParticleCommand>());
                var ageCmd = Assert.IsType<ParticleCommand_Age>(decoded);
                Assert.Equal(1.5f, (float)ageCmd.AgeRate);
                return null;
            }));

        object parsCancelResult = editor.EditValue(
            new SimpleTypeDescriptorContext(pars.Physical, commandDataProp),
            parsCancelProvider,
            pars.Physical.CommandData);
        Assert.Same(originalBytes, parsCancelResult);
        Assert.Equal((byte)1, pars.Physical.CommandCount);

        var parsConfirmProvider = new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(InternalAssetEditor.CreateLinkContextProvider(parsHost))
            .Register<ICollectionEditorService>(new RecordingCollectionEditorService((_, _, items, _) =>
            {
                var existing = items.Cast<ParticleCommand>().ToList();
                existing.Add(new ParticleCommand_Age { Enabled = true, Mode = 2, AgeRate = 3.25f });
                return existing.ToArray();
            }));

        object parsConfirmResult = editor.EditValue(
            new SimpleTypeDescriptorContext(pars.Physical, commandDataProp),
            parsConfirmProvider,
            pars.Physical.CommandData);
        var updatedBytes = Assert.IsType<byte[]>(parsConfirmResult);
        Assert.Equal((byte)2, pars.Physical.CommandCount);
        Assert.Same(updatedBytes, pars.Physical.CommandData);

        var redecoded = EvilHopParticleCommandAdapter.DecodeCommands(pars.Physical.CommandData, pars.Physical.CommandCount, GameVersion.BFBB, Endianness.Big);
        Assert.Equal(2, redecoded.Length);
        Assert.Equal(1.5f, (float)Assert.IsType<ParticleCommand_Age>(redecoded[0]).AgeRate);
        Assert.Equal(3.25f, (float)Assert.IsType<ParticleCommand_Age>(redecoded[1]).AgeRate);
    }

    [Fact]
    public void CollectionEditorCoordinator_CreateItemFactory_DispatchesEvilHopAndLegacyElementTypes()
    {
        // EvilHop ShrapnelAsset.Fragment valid kinds by game version
        Assert.Empty(CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.N100F));
        Assert.Equal(6, CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.BFBB).Count);
        Assert.Equal(9, CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.Incredibles).Count);
        Assert.Equal(9, CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.TSSM).Count);
        Assert.Equal(12, CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.ROTU).Count);
        Assert.Equal(12, CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(GameVersion.Ratatouille).Count);

        var shrapnelFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(ShrapnelAsset.Fragment),
            GameVersion.Incredibles,
            (enumType, allowed) =>
            {
                Assert.Equal(typeof(ShrapnelAsset.FragmentKind), enumType);
                Assert.Contains(ShrapnelAsset.FragmentKind.Explosion, allowed.Cast<ShrapnelAsset.FragmentKind>());
                return (ShrapnelAsset.FragmentKind.Explosion, true);
            });
        var frag = Assert.IsType<ShrapnelAsset.Fragment>(shrapnelFactory());
        Assert.Equal(ShrapnelAsset.FragmentKind.Explosion, frag.Kind);
        Assert.NotNull(frag.Data);
        Assert.Equal(48, frag.Data.Length);

        Assert.Throws<ArgumentException>(() =>
            CollectionEditorCoordinator.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Explosion, GameVersion.BFBB));
        Assert.Throws<ArgumentException>(() =>
            CollectionEditorCoordinator.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Inactive, GameVersion.Incredibles));

        var canceledShrapnelFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(ShrapnelAsset.Fragment),
            GameVersion.BFBB,
            (_, _) => (null, false));
        Assert.Null(canceledShrapnelFactory());

        // EvilHop UIMotionCommand all 8 concrete subclasses
        foreach (UIMotionCommand.Command cmdKind in Enum.GetValues<UIMotionCommand.Command>())
        {
            var uimFactory = CollectionEditorCoordinator.CreateItemFactory(
                typeof(UIMotionCommand),
                GameVersion.BFBB,
                (enumType, _) =>
                {
                    Assert.Equal(typeof(UIMotionCommand.Command), enumType);
                    return (cmdKind, true);
                });
            var cmd = Assert.IsAssignableFrom<UIMotionCommand>(uimFactory());
            Assert.Equal(cmdKind, cmd.Type);
        }

        // Legacy ParticleCommand and default types
        var legacyParsFactory = CollectionEditorCoordinator.CreateItemFactory(
            typeof(ParticleCommand),
            GameVersion.BFBB,
            (enumType, _) =>
            {
                Assert.Equal(typeof(ParticleCommandType), enumType);
                return (ParticleCommandType.Age, true);
            });
        Assert.IsType<ParticleCommand_Age>(legacyParsFactory());

        var defaultTableEntryFactory = CollectionEditorCoordinator.CreateItemFactory(typeof(LODTableAsset.Entry), GameVersion.BFBB);
        Assert.IsType<LODTableAsset.Entry>(defaultTableEntryFactory());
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

    [Fact]
    public void ShrapnelFragment_KindProperty_IsReadOnlyInPropertyGridMetadata()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var directKindProp = TypeDescriptor.GetProperties(typeof(ShrapnelAsset.Fragment))[nameof(ShrapnelAsset.Fragment.Kind)];
        Assert.NotNull(directKindProp);
        Assert.True(directKindProp.IsReadOnly);

        var frag = CollectionEditorCoordinator.CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind.Particle, GameVersion.BFBB);
        var wrappedKindProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(frag))[nameof(ShrapnelAsset.Fragment.Kind)];
        Assert.NotNull(wrappedKindProp);
        Assert.True(wrappedKindProp.IsReadOnly);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, 6)]
    [InlineData(GameVersion.Incredibles, 9)]
    [InlineData(GameVersion.TSSM, 9)]
    [InlineData(GameVersion.ROTU, 12)]
    [InlineData(GameVersion.Ratatouille, 12)]
    public void ShrapnelFragment_FactoryCreatedFragments_RoundTripTypedAcrossAllFiveGames(GameVersion game, int expectedKindCount)
    {
        var validKinds = CollectionEditorCoordinator.GetValidEvilHopShrapnelKinds(game);
        Assert.Equal(expectedKindCount, validKinds.Count);

        var shrp = new ShrapnelAsset
        {
            Id = new AssetId(0x64001000u + (uint)game),
            Name = $"SHRP_FACTORY_{game}"
        };

        var expectedSizes = new Dictionary<ShrapnelAsset.FragmentKind, int>();
        foreach (ShrapnelAsset.FragmentKind kind in validKinds)
        {
            var frag = CollectionEditorCoordinator.CreateEvilHopShrapnelFragment(kind, game);
            Assert.Equal(kind, frag.Kind);
            Assert.NotEmpty(frag.Data);
            frag.Id = new AssetId(0x64002000u + (uint)kind);
            frag.Data[0] = (byte)((int)kind + 1);
            frag.Data[^1] = (byte)(0xF0 - (int)kind);
            expectedSizes[kind] = frag.Data.Length;
            shrp.Frags.Add(frag);
        }

        AssetRecord record = AssetHost.FromEvilHop(shrp, game, Platform.GameCube).ToAssetRecord(game, Platform.GameCube);
        AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.Null(reloadedHost.LoadDiagnostic);
        Assert.True(reloadedHost.IsEvilHopBacked);
        var reloaded = Assert.IsType<ShrapnelAsset>(reloadedHost.EvilHopAsset);
        Assert.Equal(SupportState.Typed, reloaded.Support);
        Assert.Equal(expectedKindCount, reloaded.Frags.Count);

        for (int i = 0; i < validKinds.Count; i++)
        {
            ShrapnelAsset.FragmentKind kind = validKinds[i];
            ShrapnelAsset.Fragment reloadedFrag = reloaded.Frags[i];
            Assert.Equal(kind, reloadedFrag.Kind);
            Assert.Equal(new AssetId(0x64002000u + (uint)kind), reloadedFrag.Id);
            Assert.Equal(expectedSizes[kind], reloadedFrag.Data.Length);
            Assert.Equal((byte)((int)kind + 1), reloadedFrag.Data[0]);
            Assert.Equal((byte)(0xF0 - (int)kind), reloadedFrag.Data[^1]);
        }

        Assert.Equal(record.Data, reloadedHost.ToAssetRecord(game, Platform.GameCube).Data);
    }

    private sealed class RecordingCollectionEditorService(Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> handler) : ICollectionEditorService
    {
        public Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options) =>
            handler(game, elementType, items, options);
    }
}
