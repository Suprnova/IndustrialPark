using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public sealed class AssetEditorCodecsAndCoordinatorTests
{
    private static AssetWIRE CreateEmptyLegacyWire(uint assetId = 0x81000001u, string name = "LEGACY_WIRE")
    {
        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = new AssetKind(AssetType.Wireframe),
            Flags = AssetFlags.SourceFile,
            AssetName = name,
            Data = new byte[20],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            FileSize = 20
        };
        var asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        return Assert.IsType<AssetWIRE>(asset);
    }

    #region WireframeObjCodec

    [Fact]
    public void WireframeObjCodec_SerializeAndParse_RoundTripsVerticesAndEdges()
    {
        NumVector3[] vertices =
        [
            new(-1.25f, 0.5f, 3.75f),
            new(2.5f, -4.125f, 0f),
            new(0f, 10.5f, -2.25f)
        ];
        WireframeEdge[] edges =
        [
            new(0, 1),
            new(1, 2),
            new(2, 0)
        ];

        string objText = WireframeObjCodec.Serialize(vertices, edges);
        Assert.Contains("# Created by Industrial Park", objText);
        Assert.Contains("o wireframe_01", objText);
        Assert.Contains("v -1.25 0.5 3.75", objText);
        Assert.Contains("l 1 2", objText);
        Assert.Contains("l 3 1", objText);

        WireframeObjData parsed = WireframeObjCodec.Parse(objText.Split(["\r\n", "\n"], StringSplitOptions.None));
        Assert.Equal(vertices, parsed.Vertices);
        Assert.Equal(edges, parsed.Edges);
    }

    [Fact]
    public void WireframeObjCodec_Parse_ToleratesWhitespaceCommentsAndSplines()
    {
        string[] lines =
        [
            "# Comment line",
            "   ",
            "  v   1.5\t\t-2.25   3.0   ",
            "v\t4.0  5.5\t6.25",
            "v 7.0 8.0 9.0",
            "v 10.0 11.0 12.0",
            "o spline_mesh",
            "  l  1   2\t3   4  ",
            "l 4 1"
        ];

        WireframeObjData parsed = WireframeObjCodec.Parse(lines);
        Assert.Equal(4, parsed.Vertices.Count);
        Assert.Equal(new NumVector3(1.5f, -2.25f, 3.0f), parsed.Vertices[0]);
        Assert.Equal(new NumVector3(4.0f, 5.5f, 6.25f), parsed.Vertices[1]);

        WireframeEdge[] expectedEdges =
        [
            new(0, 1),
            new(1, 2),
            new(2, 3),
            new(3, 0)
        ];
        Assert.Equal(expectedEdges, parsed.Edges);
    }

    [Fact]
    public void WireframeObjCodec_Parse_TriangleFacePreservesAllThreeEdges()
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0",
            "f 1/1/1 2/2/1 3/3/1"
        ];

        WireframeObjData parsed = WireframeObjCodec.Parse(lines);
        Assert.Equal(3, parsed.Vertices.Count);
        Assert.Equal(
            [new WireframeEdge(0, 1), new WireframeEdge(1, 2), new WireframeEdge(2, 0)],
            parsed.Edges);
    }

    [Fact]
    public void WireframeObjCodec_Parse_NGonExtractsLinearPerimeterEdgesInsteadOfQuadraticChords()
    {
        const int vertexCount = 12;
        var lines = Enumerable.Range(0, vertexCount)
            .Select(i => $"v {i} 0 0")
            .Append("f " + string.Join(" ", Enumerable.Range(1, vertexCount).Select(i => $"{i}/{i}/{i}")))
            .ToArray();

        WireframeObjData parsed = WireframeObjCodec.Parse(lines);
        Assert.Equal(vertexCount, parsed.Vertices.Count);
        // Linear O(K) perimeter produces exactly K edges, not K*(K-1)/2 = 66
        Assert.Equal(vertexCount, parsed.Edges.Count);
        for (ushort i = 0; i < vertexCount; i++)
        {
            ushort next = (ushort)((i + 1) % vertexCount);
            Assert.Equal(new WireframeEdge(i, next), parsed.Edges[i]);
        }
    }

    [Fact]
    public void WireframeObjCodec_ExportAndImportFiles_SupportEvilHopAndLegacyWireHosts()
    {
        var evilWire = new WireframeAsset { Id = new AssetId(0x81000010u), Name = "EVIL_WIRE" };
        evilWire.Vertices.Add(new NumVector3(1f, 2f, 3f));
        evilWire.Vertices.Add(new NumVector3(4f, 5f, 6f));
        evilWire.Vertices.Add(new NumVector3(7f, 8f, 9f));
        evilWire.Lines.Add(new WireframeAsset.Line(0, 1));
        evilWire.Lines.Add(new WireframeAsset.Line(1, 2));
        var evilHost = AssetHost.FromEvilHop(evilWire, GameVersion.BFBB, Platform.GameCube);

        var legacyWire = CreateEmptyLegacyWire();
        var legacyHost = AssetHost.FromLegacy(legacyWire, Platform.GameCube);

        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_codec_{Guid.NewGuid():N}.obj");
        try
        {
            WireframeObjCodec.ExportToFile(evilHost, tempPath);

            // Import into legacy AssetWIRE
            WireframeObjCodec.ImportFromFile(legacyHost, tempPath);
            Assert.Equal(3, legacyWire.Points.Length);
            Assert.Equal(2, legacyWire.Lines.Length);
            Assert.Equal(7f, (float)legacyWire.Points[2].X);
            Assert.Equal((ushort)1, legacyWire.Lines[1].Vertex0);
            Assert.Equal((ushort)2, legacyWire.Lines[1].Vertex1);

            // Export from legacy AssetWIRE and import into fresh EvilHop WireframeAsset
            string tempLegacyPath = Path.Combine(Path.GetTempPath(), $"wire_codec_legacy_{Guid.NewGuid():N}.obj");
            try
            {
                WireframeObjCodec.ExportToFile(legacyHost, tempLegacyPath);
                var roundTripEvil = new WireframeAsset { Id = new AssetId(0x81000011u), Name = "EVIL_WIRE_RT" };
                var roundTripHost = AssetHost.FromEvilHop(roundTripEvil, GameVersion.BFBB, Platform.GameCube);
                WireframeObjCodec.ImportFromFile(roundTripHost, tempLegacyPath);

                Assert.Equal(3, roundTripEvil.Vertices.Count);
                Assert.Equal(new NumVector3(7f, 8f, 9f), roundTripEvil.Vertices[2]);
                Assert.Equal(2, roundTripEvil.Lines.Count);
                Assert.Equal((ushort)0, roundTripEvil.Lines[0].Start);
                Assert.Equal((ushort)1, roundTripEvil.Lines[0].End);
            }
            finally
            {
                if (File.Exists(tempLegacyPath))
                    File.Delete(tempLegacyPath);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        // Null / unsupported host is a safe no-op
        var nonWireHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x81000012u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        WireframeObjCodec.ExportToFile(null, tempPath);
        WireframeObjCodec.ImportFromFile(nonWireHost, tempPath);
        Assert.False(File.Exists(tempPath));
    }

    #endregion

    #region ScriptToTimerGroupConverter

    [Fact]
    public void ScriptToTimerGroupConverter_ConvertsBfbbEvilHopScriptWithTimedEventsAndNormalLinks()
    {
        var script = new ScriptAsset { Id = new AssetId(0x82000001u), Name = "BFBB_SCRIPT" };
        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 0.5f,
            WidgetId = new AssetId(0x11110001u),
            ParamEvent = (uint)EventBFBB.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(1),
                new IntParameter(2),
                new IntParameter(3),
                new IntParameter(4)),
            ParamWidgetId = new AssetId(0x22220001u),
            Enabled = true
        });
        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 2.75f,
            WidgetId = new AssetId(0x11110002u),
            ParamEvent = (uint)EventBFBB.Disable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(5),
                new IntParameter(6),
                new IntParameter(7),
                new IntParameter(8)),
            ParamWidgetId = new AssetId(0x22220002u),
            Enabled = true
        });
        script.Links.Add(new EvilLink
        {
            SourceEvent = (short)EventBFBB.ScenePrepare,
            DestinationEvent = (short)EventBFBB.Run,
            DestinationAssetId = new AssetId(0x33330001u),
            ParamWidgetAssetId = new AssetId(0x44440001u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(9),
                new IntParameter(10),
                new IntParameter(11),
                new IntParameter(12))
        });

        var host = AssetHost.FromEvilHop(script, GameVersion.BFBB, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(host, Platform.GameCube, _ => false);

        Assert.Equal(3, result.Count);
        var group = Assert.IsType<AssetGRUP>(result[0]);
        var timer1 = Assert.IsType<AssetTIMR>(result[1]);
        var timer2 = Assert.IsType<AssetTIMR>(result[2]);

        Assert.Equal("BFBB_SCRIPT_GROUP", group.assetName);
        Assert.Equal("BFBB_SCRIPT_TIMER_01", timer1.assetName);
        Assert.Equal("BFBB_SCRIPT_TIMER_02", timer2.assetName);

        Assert.Equal(0.5f, (float)timer1.Time);
        Assert.Single(timer1.Links);
        Assert.Equal((ushort)EventBFBB.Expired, timer1.Links[0].EventReceiveID);
        Assert.Equal((ushort)EventBFBB.Enable, timer1.Links[0].EventSendID);
        Assert.Equal(0x11110001u, (uint)timer1.Links[0].TargetAsset);
        Assert.Equal(0x22220001u, (uint)timer1.Links[0].ArgumentAsset);

        Assert.Equal(2.75f, (float)timer2.Time);
        Assert.Single(timer2.Links);
        Assert.Equal((ushort)EventBFBB.Disable, timer2.Links[0].EventSendID);
        Assert.Equal(0x11110002u, (uint)timer2.Links[0].TargetAsset);

        Assert.Equal([timer1.assetID, timer2.assetID], group.Items.Select(i => (uint)i).ToArray());
        Assert.Single(group.Links);
        Assert.Equal((ushort)EventBFBB.ScenePrepare, group.Links[0].EventReceiveID);
        Assert.Equal((ushort)EventBFBB.Run, group.Links[0].EventSendID);
        Assert.Equal(0x33330001u, (uint)group.Links[0].TargetAsset);
    }

    [Fact]
    public void ScriptToTimerGroupConverter_ConvertsRotuEvilHopScriptWithTimedRotuAndNormalLinks()
    {
        var rotuScript = new ScriptAsset { Id = new AssetId(0x82000002u), Name = "ROTU_SCRIPT" };
        rotuScript.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 3.25f,
            WidgetId = new AssetId(0x55550001u),
            ParamEvent = (uint)EventROTU.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(100),
                new IntParameter(200),
                new IntParameter(300),
                new IntParameter(400)),
            ParamWidgetId = new AssetId(0x66660001u),
            Enabled = true
        });
        rotuScript.Links.Add(new EvilLink
        {
            SourceEvent = (short)EventROTU.ScenePrepare,
            DestinationEvent = (short)EventROTU.Run,
            DestinationAssetId = new AssetId(0x77770001u),
            ParamWidgetAssetId = new AssetId(0u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0))
        });

        var host = AssetHost.FromEvilHop(rotuScript, GameVersion.ROTU, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(host, Platform.GameCube, _ => false);

        Assert.Equal(2, result.Count);
        var group = Assert.IsType<AssetGRUP>(result[0]);
        var timer = Assert.IsType<AssetTIMR>(result[1]);
        Assert.Equal(3.25f, (float)timer.Time);
        Assert.Single(timer.Links);
        Assert.Equal((ushort)EventROTU.Enable, timer.Links[0].EventSendID);
        Assert.Equal(0x55550001u, (uint)timer.Links[0].TargetAsset);
        Assert.Single(group.Items);
        Assert.Equal(timer.assetID, (uint)group.Items[0]);
        Assert.Single(group.Links);
        Assert.Equal((ushort)EventROTU.Run, group.Links[0].EventSendID);
    }

    [Fact]
    public void ScriptToTimerGroupConverter_DelegatesLegacyAssetScrpAndHandlesUnsupportedHosts()
    {
        var legacyScript = new AssetSCRP("LEGACY_SCRP")
        {
            TimedLinks =
            [
                new IpLink(GameVersion.BFBB)
                {
                    Time = 1.25f,
                    EventSendID = (ushort)EventBFBB.Visible,
                    TargetAsset = 0x88880001u
                }
            ],
            Links =
            [
                new IpLink(GameVersion.BFBB)
                {
                    EventReceiveID = (ushort)EventBFBB.ScenePrepare,
                    EventSendID = (ushort)EventBFBB.Run,
                    TargetAsset = 0x88880002u
                }
            ]
        };

        var legacyHost = AssetHost.FromLegacy(legacyScript, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(legacyHost, Platform.GameCube, _ => false);

        Assert.Equal(2, result.Count);
        var group = Assert.IsType<AssetGRUP>(result[0]);
        var timer = Assert.IsType<AssetTIMR>(result[1]);
        Assert.Equal(1.25f, (float)timer.Time);
        Assert.Single(group.Items);
        Assert.Equal(timer.assetID, (uint)group.Items[0]);
        Assert.Single(group.Links);

        Assert.Empty(ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(null, Platform.GameCube, _ => false));
        var nonScriptHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x82000099u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.Empty(ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimers(nonScriptHost, Platform.GameCube, _ => false));
    }

    #endregion

    #region AssetEditorActionCoordinator

    [Fact]
    public void AssetEditorActionCoordinator_CapabilityPredicates_EvaluateEvilHopLegacyAndNullHosts()
    {
        Assert.False(AssetEditorActionCoordinator.CanSetupCam(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupAddSelected(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupScrp(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupWire(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupFog(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(null));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(null));

        // Legacy hosts
        var legacyCamHost = AssetHost.FromLegacy(new AssetCAM("L_CAM", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var legacyScrpHost = AssetHost.FromLegacy(new AssetSCRP("L_SCRP"), Platform.GameCube);
        var legacyWireHost = AssetHost.FromLegacy(CreateEmptyLegacyWire(), Platform.GameCube);
        var legacyFogHost = AssetHost.FromLegacy(new AssetFOG("L_FOG"), Platform.GameCube);
        var legacyGrupHost = AssetHost.FromLegacy(new AssetGRUP("L_GRUP"), Platform.GameCube);
        var legacySimpHost = AssetHost.FromLegacy(new AssetSIMP("L_SIMP", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var legacyTrigHost = AssetHost.FromLegacy(new AssetTRIG("L_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);

        Assert.True(AssetEditorActionCoordinator.CanSetupCam(legacyCamHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupScrp(legacyScrpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupWire(legacyWireHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupFog(legacyFogHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(legacyGrupHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(legacySimpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupBakeScaleRot(legacySimpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(legacyTrigHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(legacyTrigHost));

        // EvilHop hosts & exclusions
        var evilCamHost = AssetHost.FromEvilHop(new StaticCameraAsset { Id = new AssetId(1u), Name = "E_CAM" }, GameVersion.BFBB, Platform.GameCube);
        var evilVolHost = AssetHost.FromEvilHop(new VolumeAsset { Id = new AssetId(2u), Name = "E_VOL" }, GameVersion.BFBB, Platform.GameCube);
        var evilPlayerHost = AssetHost.FromEvilHop(new PlayerAsset { Id = new AssetId(3u), Name = "E_PLYR" }, GameVersion.BFBB, Platform.GameCube);
        var evilPickupHost = AssetHost.FromEvilHop(new PickupAsset { Id = new AssetId(4u), Name = "E_PKUP" }, GameVersion.BFBB, Platform.GameCube);
        var evilSimpHost = AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(5u), Name = "E_SIMP" }, GameVersion.BFBB, Platform.GameCube);

        Assert.True(AssetEditorActionCoordinator.CanSetupCam(evilCamHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(evilCamHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(evilVolHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(evilPlayerHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(evilPickupHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupBakeScaleRot(evilSimpHost));
    }

    [Fact]
    public void AssetEditorActionCoordinator_CameraActions_MutateEvilHopAndLegacyCameras()
    {
        var evilCam = new StaticCameraAsset { Id = new AssetId(0x83000001u), Name = "E_CAM" };
        var evilCamHost = AssetHost.FromEvilHop(evilCam, GameVersion.BFBB, Platform.GameCube);
        int evilNotifies = 0;
        evilCamHost.AssetPropertyChanged += _ => evilNotifies++;

        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewPosition(evilCamHost, new Vector3(4f, 5f, 6f)));
        Assert.Equal(new NumVector3(4f, 5f, 6f), evilCam.Position);
        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewDirection(
            evilCamHost,
            new Vector3(0f, 0f, -1f),
            new Vector3(0f, 1f, 0f),
            new Vector3(1f, 0f, 0f)));
        Assert.Equal(new NumVector3(0f, 0f, -1f), evilCam.Forward);
        Assert.Equal(new NumVector3(0f, 1f, 0f), evilCam.Up);
        Assert.Equal(new NumVector3(-1f, 0f, 0f), evilCam.Left);
        Assert.Equal(2, evilNotifies);

        var legacyCam = new AssetCAM("L_CAM", Vector3.Zero, AssetTemplate.Null);
        var legacyCamHost = AssetHost.FromLegacy(legacyCam, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewPosition(legacyCamHost, new Vector3(7f, 8f, 9f)));
        Assert.Equal(7f, (float)legacyCam.PositionX);
        Assert.Equal(8f, (float)legacyCam.PositionY);
        Assert.Equal(9f, (float)legacyCam.PositionZ);
        Assert.True(AssetEditorActionCoordinator.ApplyCameraViewDirection(
            legacyCamHost,
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 1f, 0f),
            new Vector3(1f, 0f, 0f)));
        Assert.Equal(1f, (float)legacyCam.NormalizedForwardZ, precision: 4);

        var nonCamHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x83000002u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.False(AssetEditorActionCoordinator.ApplyCameraViewPosition(nonCamHost, Vector3.Zero));
        Assert.False(AssetEditorActionCoordinator.ApplyCameraViewDirection(nonCamHost, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX));
    }

    [Fact]
    public void AssetEditorActionCoordinator_FogPreview_SupportsEvilHopFogAndRejectsNonEvilFog()
    {
        var evilFog = new FogAsset
        {
            Id = new AssetId(0x83000010u),
            Name = "E_FOG",
            StartDistance = 25f,
            StopDistance = 250f,
            Density = 0.5f
        };
        var evilFogHost = AssetHost.FromEvilHop(evilFog, GameVersion.BFBB, Platform.GameCube);

        Assert.True(AssetEditorActionCoordinator.TryCreateFogPreviewState(evilFogHost, out var state));
        Assert.Equal(0x83000010u, state.AssetID);
        Assert.Equal(25f, state.StartDistance);
        Assert.Equal(250f, state.EndDistance);

        var legacyFogHost = AssetHost.FromLegacy(new AssetFOG("L_FOG"), Platform.GameCube);
        Assert.False(AssetEditorActionCoordinator.TryCreateFogPreviewState(legacyFogHost, out _));
        Assert.False(AssetEditorActionCoordinator.TryCreateFogPreviewState(null, out _));
    }

    [Fact]
    public void AssetEditorActionCoordinator_TransformCopyPaste_SupportsEntitiesSfxMvptAndLegacy()
    {
        // SoundFXAsset inner/outer radius mapping
        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x83000020u),
            Name = "E_SFX",
            Position = new NumVector3(1f, 2f, 3f),
            InnerRadius = 5f,
            OuterRadius = 15f
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
        var sfxTransform = AssetEditorActionCoordinator.GetHostTransformation(sfxHost);
        Assert.NotNull(sfxTransform);
        Assert.Equal(5f, sfxTransform._scaleSfxMin);
        Assert.Equal(15f, sfxTransform._scaleSfxMax);

        var targetSfx = new SoundFXAsset { Id = new AssetId(0x83000021u), Name = "E_SFX_2" };
        var targetSfxHost = AssetHost.FromEvilHop(targetSfx, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetSfxHost, sfxTransform));
        Assert.Equal(new NumVector3(1f, 2f, 3f), targetSfx.Position);
        Assert.Equal(5f, targetSfx.InnerRadius);
        Assert.Equal(15f, targetSfx.OuterRadius);

        // MovePointAsset arena radius mapping
        var mvpt = new MovePointAsset
        {
            Id = new AssetId(0x83000022u),
            Name = "E_MVPT",
            Position = new NumVector3(9f, 8f, 7f),
            ArenaRadius = 12.5f
        };
        var mvptHost = AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube);
        var mvptTransform = AssetEditorActionCoordinator.GetHostTransformation(mvptHost);
        Assert.NotNull(mvptTransform);
        Assert.Equal(12.5f, mvptTransform._scaleSingle);

        var targetMvpt = new MovePointAsset { Id = new AssetId(0x83000023u), Name = "E_MVPT_2" };
        var targetMvptHost = AssetHost.FromEvilHop(targetMvpt, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetMvptHost, mvptTransform));
        Assert.Equal(new NumVector3(9f, 8f, 7f), targetMvpt.Position);
        Assert.Equal(12.5f, targetMvpt.ArenaRadius);

        // PlayerAsset preserves scale when pasting transformation
        var player = new PlayerAsset
        {
            Id = new AssetId(0x83000024u),
            Name = "E_PLYR",
            Scale = new NumVector3(1f, 1f, 1f)
        };
        var playerHost = AssetHost.FromEvilHop(player, GameVersion.BFBB, Platform.GameCube);
        var pasteTransform = new AssetTransformation
        {
            _positionX = 11f,
            _positionY = 22f,
            _positionZ = 33f,
            _scaleX = 5f,
            _scaleY = 6f,
            _scaleZ = 7f
        };
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(playerHost, pasteTransform));
        Assert.Equal(new NumVector3(11f, 22f, 33f), player.Position);
        Assert.Equal(new NumVector3(1f, 1f, 1f), player.Scale);

        // Legacy AssetSIMP round-trip
        var legacySimp = new AssetSIMP("L_SIMP", new Vector3(3f, 4f, 5f), AssetTemplate.Null)
        {
            ScaleX = 2f,
            ScaleY = 3f,
            ScaleZ = 4f
        };
        var legacySimpHost = AssetHost.FromLegacy(legacySimp, Platform.GameCube);
        var legacyTransform = AssetEditorActionCoordinator.GetHostTransformation(legacySimpHost);
        Assert.NotNull(legacyTransform);
        var targetLegacySimp = new AssetSIMP("L_SIMP_2", Vector3.Zero, AssetTemplate.Null);
        var targetLegacySimpHost = AssetHost.FromLegacy(targetLegacySimp, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetLegacySimpHost, legacyTransform));
        Assert.Equal(3f, (float)targetLegacySimp.PositionX);
        Assert.Equal(3f, (float)targetLegacySimp.ScaleY);

        // Null guards
        Assert.Null(AssetEditorActionCoordinator.GetHostTransformation(null));
        Assert.False(AssetEditorActionCoordinator.SetHostTransformation(null, pasteTransform));
        Assert.False(AssetEditorActionCoordinator.SetHostTransformation(playerHost, null));
    }

    [Fact]
    public void AssetEditorActionCoordinator_BakeRotationAndScale_NotifyEntityHostsAndRejectNonEntities()
    {
        var evilSimp = new SimpleObjectAsset
        {
            Id = new AssetId(0x83000030u),
            Name = "E_BAKE_SIMP",
            Angle = new NumVector3(0.5f, 0f, 0f),
            Scale = new NumVector3(2f, 2f, 2f)
        };
        var evilSimpHost = AssetHost.FromEvilHop(evilSimp, GameVersion.BFBB, Platform.GameCube);
        int evilNotifies = 0;
        evilSimpHost.AssetPropertyChanged += _ => evilNotifies++;

        Assert.True(AssetEditorActionCoordinator.ApplyHostBakeRotation(evilSimpHost, HeadlessArchiveHost.Instance));
        Assert.True(AssetEditorActionCoordinator.ApplyHostBakeScale(evilSimpHost, HeadlessArchiveHost.Instance));
        Assert.Equal(2, evilNotifies);

        var legacySimp = new AssetSIMP("L_BAKE_SIMP", Vector3.Zero, AssetTemplate.Null);
        var legacySimpHost = AssetHost.FromLegacy(legacySimp, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.ApplyHostBakeRotation(legacySimpHost, HeadlessArchiveHost.Instance));
        Assert.True(AssetEditorActionCoordinator.ApplyHostBakeScale(legacySimpHost, HeadlessArchiveHost.Instance));

        var nonEntityHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x83000031u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.False(AssetEditorActionCoordinator.ApplyHostBakeRotation(nonEntityHost, HeadlessArchiveHost.Instance));
        Assert.False(AssetEditorActionCoordinator.ApplyHostBakeScale(nonEntityHost, HeadlessArchiveHost.Instance));
        Assert.False(AssetEditorActionCoordinator.ApplyHostBakeRotation(null));
        Assert.False(AssetEditorActionCoordinator.ApplyHostBakeScale(null));
    }

    #endregion
}
