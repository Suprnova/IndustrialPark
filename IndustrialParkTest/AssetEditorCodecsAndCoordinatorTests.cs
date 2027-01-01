using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public sealed class AssetEditorCodecsAndCoordinatorTests
{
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
    public void WireframeObjCodec_ExportAndImportFiles_SupportEvilHopWireHosts()
    {
        var evilWire = new WireframeAsset { Id = new AssetId(0x81000010u), Name = "EVIL_WIRE" };
        evilWire.Vertices.Add(new NumVector3(1f, 2f, 3f));
        evilWire.Vertices.Add(new NumVector3(4f, 5f, 6f));
        evilWire.Vertices.Add(new NumVector3(7f, 8f, 9f));
        evilWire.Lines.Add(new WireframeAsset.Line(0, 1));
        evilWire.Lines.Add(new WireframeAsset.Line(1, 2));
        var evilHost = AssetHost.FromEvilHop(evilWire, GameVersion.BFBB, Platform.GameCube);

        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_codec_{Guid.NewGuid():N}.obj");
        try
        {
            WireframeObjCodec.ExportToFile(evilHost, tempPath);

            var roundTripEvil = new WireframeAsset { Id = new AssetId(0x81000011u), Name = "EVIL_WIRE_RT" };
            var roundTripHost = AssetHost.FromEvilHop(roundTripEvil, GameVersion.BFBB, Platform.GameCube);
            WireframeObjCodec.ImportFromFile(roundTripHost, tempPath);

            Assert.Equal(3, roundTripEvil.Vertices.Count);
            Assert.Equal(new NumVector3(7f, 8f, 9f), roundTripEvil.Vertices[2]);
            Assert.Equal(2, roundTripEvil.Lines.Count);
            Assert.Equal((ushort)0, roundTripEvil.Lines[0].Start);
            Assert.Equal((ushort)1, roundTripEvil.Lines[0].End);
            Assert.Equal((ushort)1, roundTripEvil.Lines[1].Start);
            Assert.Equal((ushort)2, roundTripEvil.Lines[1].End);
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

    [Theory]
    [InlineData("l 0 1", "0")]
    [InlineData("f 0/1/1 2/2/1 3/3/1", "0/1/1")]
    public void WireframeObjCodec_Parse_RejectsZeroVertexIndex(string recordLine, string offendingToken)
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0",
            recordLine
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Contains(offendingToken, ex.Message);
        Assert.Contains("3", ex.Message);
    }

    [Theory]
    [InlineData("l 1 4", "4")]
    [InlineData("f 1 2 99/1/1", "99/1/1")]
    public void WireframeObjCodec_Parse_RejectsOutOfRangePositiveIndices(string recordLine, string offendingToken)
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0",
            recordLine
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Contains(offendingToken, ex.Message);
        Assert.Contains("3", ex.Message);
    }

    [Fact]
    public void WireframeObjCodec_Parse_ResolvesValidNegativeRelativeIndices()
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0",
            "l -3 -2 -1",
            "f -3/1/1 -2/2/1 -1/3/1"
        ];

        WireframeObjData parsed = WireframeObjCodec.Parse(lines);
        Assert.Equal(3, parsed.Vertices.Count);
        Assert.Equal(
            [
                new WireframeEdge(0, 1),
                new WireframeEdge(1, 2),
                new WireframeEdge(0, 1),
                new WireframeEdge(1, 2),
                new WireframeEdge(2, 0)
            ],
            parsed.Edges);
    }

    [Theory]
    [InlineData("l -4 -1", "-4")]
    [InlineData("f -1 -2 -5/1/1", "-5/1/1")]
    public void WireframeObjCodec_Parse_RejectsOutOfRangeNegativeRelativeIndices(string recordLine, string offendingToken)
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0",
            recordLine
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Contains(offendingToken, ex.Message);
        Assert.Contains("3", ex.Message);
    }

    [Fact]
    public void WireframeObjCodec_Parse_RejectsIndicesExceedingUShortMaxValue()
    {
        int vertexCount = ushort.MaxValue + 2; // 65537 vertices: valid 0-based ushort indices are 0..65535 (1-based 1..65536)
        string[] vertexLines = Enumerable.Repeat("v 0 0 0", vertexCount).ToArray();

        // Exact ushort.MaxValue boundary (1-based 65536 -> 0-based 65535) succeeds
        WireframeObjData validBoundary = WireframeObjCodec.Parse(vertexLines.Append("l 65535 65536"));
        Assert.Single(validBoundary.Edges);
        Assert.Equal(new WireframeEdge(65534, 65535), validBoundary.Edges[0]);

        // Positive index resolving to 65536 (> ushort.MaxValue) fails
        var positiveEx = Assert.Throws<InvalidDataException>(
            () => WireframeObjCodec.Parse(vertexLines.Append("l 1 65537")));
        Assert.Contains("65537", positiveEx.Message);
        Assert.Contains(vertexCount.ToString(), positiveEx.Message);

        // Negative relative index -1 resolves to 65536 (> ushort.MaxValue) and fails
        var negativeEx = Assert.Throws<InvalidDataException>(
            () => WireframeObjCodec.Parse(vertexLines.Append("l 1 -1")));
        Assert.Contains("-1", negativeEx.Message);
        Assert.Contains(vertexCount.ToString(), negativeEx.Message);
    }

    [Theory]
    [InlineData("f 1 2 3", "1")]
    [InlineData("l 1 2", "1")]
    [InlineData("l -1 -2", "-1")]
    public void WireframeObjCodec_Parse_RejectsFaceOrLineBeforeAnyVertex(string recordLine, string offendingToken)
    {
        string[] lines =
        [
            recordLine,
            "v 0 0 0",
            "v 1 0 0",
            "v 0 1 0"
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Contains(offendingToken, ex.Message);
        Assert.Contains("0", ex.Message);
    }

    [Theory]
    [InlineData("l /1/1 1", "/1/1")]
    [InlineData("f abc 1 2", "abc")]
    public void WireframeObjCodec_Parse_RejectsMalformedVertexIndexTokens(string recordLine, string offendingToken)
    {
        string[] lines =
        [
            "v 0 0 0",
            "v 1 0 0",
            recordLine
        ];

        var ex = Assert.Throws<InvalidDataException>(() => WireframeObjCodec.Parse(lines));
        Assert.Contains(offendingToken, ex.Message);
        Assert.Contains("2", ex.Message);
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
            ParamEvent = (uint)BFBBEvent.Enable,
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
            ParamEvent = (uint)BFBBEvent.Disable,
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
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Run,
            DestinationAssetId = new AssetId(0x33330001u),
            ParamWidgetAssetId = new AssetId(0x44440001u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(9),
                new IntParameter(10),
                new IntParameter(11),
                new IntParameter(12))
        });

        var host = AssetHost.FromEvilHop(script, GameVersion.BFBB, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(host, Platform.GameCube, _ => false);

        Assert.Equal(3, result.Count);
        var groupHost = result[0];
        var timer1Host = result[1];
        var timer2Host = result[2];
        var group = Assert.IsType<GroupAsset>(groupHost.EvilHopAsset);
        var timer1 = Assert.IsType<TimerAsset>(timer1Host.EvilHopAsset);
        var timer2 = Assert.IsType<TimerAsset>(timer2Host.EvilHopAsset);

        Assert.Equal("BFBB_SCRIPT_GROUP", groupHost.AssetName);
        Assert.Equal("BFBB_SCRIPT_TIMER_01", timer1Host.AssetName);
        Assert.Equal("BFBB_SCRIPT_TIMER_02", timer2Host.AssetName);

        Assert.Equal(0.5f, timer1.Seconds);
        Assert.Single(timer1.Links);
        Assert.Equal((short)BFBBEvent.Expired, timer1.Links[0].SourceEvent);
        Assert.Equal((short)BFBBEvent.Enable, timer1.Links[0].DestinationEvent);
        Assert.Equal(0x11110001u, timer1.Links[0].DestinationAssetId.Value);
        Assert.Equal(0x22220001u, timer1.Links[0].ParamWidgetAssetId.Value);

        Assert.Equal(2.75f, timer2.Seconds);
        Assert.Single(timer2.Links);
        Assert.Equal((short)BFBBEvent.Disable, timer2.Links[0].DestinationEvent);
        Assert.Equal(0x11110002u, timer2.Links[0].DestinationAssetId.Value);

        Assert.Equal([timer1Host.AssetID, timer2Host.AssetID], group.Items.Select(i => i.Value).ToArray());
        Assert.Single(group.Links);
        Assert.Equal((short)BFBBEvent.SceneBegin, group.Links[0].SourceEvent);
        Assert.Equal((short)BFBBEvent.Run, group.Links[0].DestinationEvent);
        Assert.Equal(0x33330001u, group.Links[0].DestinationAssetId.Value);
    }

    [Fact]
    public void ScriptToTimerGroupConverter_ConvertsRotuEvilHopScriptWithTimedRotuAndNormalLinks()
    {
        var rotuScript = new ScriptAsset { Id = new AssetId(0x82000002u), Name = "ROTU_SCRIPT" };
        rotuScript.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 3.25f,
            WidgetId = new AssetId(0x55550001u),
            ParamEvent = (uint)ROTUEvent.Enable,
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
            SourceEvent = (short)ROTUEvent.SceneBegin,
            DestinationEvent = (short)ROTUEvent.Run,
            DestinationAssetId = new AssetId(0x77770001u),
            ParamWidgetAssetId = new AssetId(0u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0))
        });

        var host = AssetHost.FromEvilHop(rotuScript, GameVersion.ROTU, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(host, Platform.GameCube, _ => false);

        Assert.Equal(2, result.Count);
        var group = Assert.IsType<GroupAsset>(result[0].EvilHopAsset);
        var timer = Assert.IsType<TimerAsset>(result[1].EvilHopAsset);
        Assert.Equal(3.25f, timer.Seconds);
        Assert.Single(timer.Links);
        Assert.Equal((short)ROTUEvent.Enable, timer.Links[0].DestinationEvent);
        Assert.Equal(0x55550001u, timer.Links[0].DestinationAssetId.Value);
        Assert.Single(group.Items);
        Assert.Equal(result[1].AssetID, group.Items[0].Value);
        Assert.Single(group.Links);
        Assert.Equal((short)ROTUEvent.Run, group.Links[0].DestinationEvent);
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
                    EventSendID = (ushort)BFBBEvent.Visible,
                    TargetAsset = 0x88880001u
                }
            ],
            Links =
            [
                new IpLink(GameVersion.BFBB)
                {
                    EventReceiveID = (ushort)BFBBEvent.SceneBegin,
                    EventSendID = (ushort)BFBBEvent.Run,
                    TargetAsset = 0x88880002u
                }
            ]
        };

        var legacyHost = AssetHost.FromLegacy(legacyScript, Platform.GameCube);
        var result = ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(legacyHost, Platform.GameCube, _ => false);

        Assert.Equal(2, result.Count);
        var group = Assert.IsType<GroupAsset>(result[0].EvilHopAsset);
        var timer = Assert.IsType<TimerAsset>(result[1].EvilHopAsset);
        Assert.Equal(1.25f, timer.Seconds);
        Assert.Single(group.Items);
        Assert.Equal(result[1].AssetID, group.Items[0].Value);
        Assert.Single(group.Links);

        Assert.Empty(ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(null, Platform.GameCube, _ => false));
        var nonScriptHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x82000099u), Name = "TIMR" }, GameVersion.BFBB, Platform.GameCube);
        Assert.Empty(ScriptToTimerGroupConverter.ConvertScriptHostToGroupOfTimerHosts(nonScriptHost, Platform.GameCube, _ => false));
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
        var legacyFogHost = AssetHost.FromLegacy(new AssetFOG("L_FOG"), Platform.GameCube);
        var legacyMvptHost = AssetHost.FromLegacy(new AssetMVPT("L_MVPT", Vector3.Zero, GameVersion.BFBB, AssetTemplate.MovePoint), Platform.GameCube);
        var legacySimpHost = AssetHost.FromLegacy(new AssetSIMP("L_SIMP", Vector3.Zero, AssetTemplate.Null), Platform.GameCube);
        var legacyTrigHost = AssetHost.FromLegacy(new AssetTRIG("L_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);

        Assert.True(AssetEditorActionCoordinator.CanSetupCam(legacyCamHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupScrp(legacyScrpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupFog(legacyFogHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(legacyMvptHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(legacySimpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupBakeScaleRot(legacySimpHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupCopyPasteTransformation(legacyTrigHost));
        Assert.False(AssetEditorActionCoordinator.CanSetupBakeScaleRot(legacyTrigHost));

        // EvilHop hosts & exclusions
        var evilCamHost = AssetHost.FromEvilHop(new StaticCameraAsset { Id = new AssetId(1u), Name = "E_CAM" }, GameVersion.BFBB, Platform.GameCube);
        var evilWireHost = AssetHost.FromEvilHop(new WireframeAsset { Id = new AssetId(6u), Name = "E_WIRE" }, GameVersion.BFBB, Platform.GameCube);
        var evilVolHost = AssetHost.FromEvilHop(new VolumeAsset { Id = new AssetId(2u), Name = "E_VOL" }, GameVersion.BFBB, Platform.GameCube);
        var evilPlayerHost = AssetHost.FromEvilHop(new PlayerAsset { Id = new AssetId(3u), Name = "E_PLYR" }, GameVersion.BFBB, Platform.GameCube);
        var evilPickupHost = AssetHost.FromEvilHop(new PickupAsset { Id = new AssetId(4u), Name = "E_PKUP" }, GameVersion.BFBB, Platform.GameCube);
        var evilSimpHost = AssetHost.FromEvilHop(new SimpleObjectAsset { Id = new AssetId(5u), Name = "E_SIMP" }, GameVersion.BFBB, Platform.GameCube);

        Assert.True(AssetEditorActionCoordinator.CanSetupCam(evilCamHost));
        Assert.True(AssetEditorActionCoordinator.CanSetupWire(evilWireHost));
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

        var legacyFog = new AssetFOG("L_FOG")
        {
            StartDistance = 12f,
            EndDistance = 120f
        };
        var legacyFogHost = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.TryCreateFogPreviewState(legacyFogHost, out var legacyState));
        Assert.Equal(SceneFogState.FromLegacy(legacyFog), legacyState);
        Assert.True(AssetEditorActionCoordinator.TryCreateFogPreviewState(legacyFog, out var directLegacyState));
        Assert.Equal(SceneFogState.FromLegacy(legacyFog), directLegacyState);
        Assert.False(AssetEditorActionCoordinator.TryCreateFogPreviewState((AssetHost)null, out _));
        Assert.False(AssetEditorActionCoordinator.TryCreateFogPreviewState((IndustrialPark.Assets.Asset)null, out _));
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

    #region Editor Handler Guards

    [Fact]
    public void InternalEditor_TryRunConfirmedAction_EnforcesLifecycleGuardsAndCatchesExceptions()
    {
        // 1. Blocked before confirmation when closed, disposed, or busy
        bool confirmCalled = false;
        bool applyCalled = false;
        Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => false,
            confirm: () => { confirmCalled = true; return true; },
            canApplyAfterConfirm: () => true,
            apply: () => applyCalled = true));
        Assert.False(confirmCalled);
        Assert.False(applyCalled);

        // 2. Cancelled confirmation aborts without checking post-dialog state or mutating
        bool postCheckCalled = false;
        Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => true,
            confirm: () => false,
            canApplyAfterConfirm: () => { postCheckCalled = true; return true; },
            apply: () => applyCalled = true));
        Assert.False(postCheckCalled);
        Assert.False(applyCalled);

        // 3. Closing/disposing the editor while confirmation dialog is open aborts mutation cleanly
        bool editorClosedDuringDialog = false;
        Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => !editorClosedDuringDialog,
            confirm: () =>
            {
                editorClosedDuringDialog = true;
                return true;
            },
            canApplyAfterConfirm: () => !editorClosedDuringDialog,
            apply: () => applyCalled = true));
        Assert.False(applyCalled);

        // 4. Runtime exception in apply is caught and forwarded to onError
        Exception capturedError = null;
        Assert.False(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => true,
            confirm: () => true,
            canApplyAfterConfirm: () => true,
            apply: () => throw new InvalidOperationException("Bake failed"),
            onError: ex => capturedError = ex));
        var invalidOp = Assert.IsType<InvalidOperationException>(capturedError);
        Assert.Equal("Bake failed", invalidOp.Message);

        // 5. Active before and after confirmation executes apply and returns true
        int applyCount = 0;
        Assert.True(InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () => true,
            confirm: () => true,
            canApplyAfterConfirm: () => true,
            apply: () => applyCount++,
            onError: _ => Assert.Fail("onError should not be called on success")));
        Assert.Equal(1, applyCount);
    }

    [Fact]
    public void InternalEditor_TryOpenWikiUrl_GuardsInvalidInputsAndCatchesLaunchExceptions()
    {
        Assert.False(InternalEditorActionHelper.TryOpenWikiUrl(null, _ => { }));
        Assert.False(InternalEditorActionHelper.TryOpenWikiUrl("   ", _ => { }));
        Assert.False(InternalEditorActionHelper.TryOpenWikiUrl("https://example.invalid/wiki/SIMP", null));

        Exception captured = null;
        Assert.False(InternalEditorActionHelper.TryOpenWikiUrl(
            "https://example.invalid/wiki/SIMP",
            _ => throw new Win32Exception("No URL handler registered"),
            ex => captured = ex));
        Assert.IsType<Win32Exception>(captured);

        ProcessStartInfo capturedStartInfo = null;
        Assert.True(InternalEditorActionHelper.TryOpenWikiUrl(
            "https://example.invalid/wiki/SIMP",
            info => capturedStartInfo = info,
            _ => Assert.Fail("onError should not be called on success")));
        Assert.NotNull(capturedStartInfo);
        Assert.Equal("https://example.invalid/wiki/SIMP", capturedStartInfo.FileName);
        Assert.True(capturedStartInfo.UseShellExecute);
    }

    [Fact]
    public void InternalAssetEditor_HandlerGuardHelpers_RejectNullDependenciesAndAllowValidOperations()
    {
        var camHost = AssetHost.FromEvilHop(new StaticCameraAsset { Id = new AssetId(0x84000001u), Name = "GUARD_CAM" }, GameVersion.BFBB, Platform.GameCube);
        Assert.False(InternalAssetEditor.TryApplyCameraViewPosition(camHost, null));
        Assert.False(InternalAssetEditor.TryApplyCameraViewPosition(null, null));
        Assert.False(InternalAssetEditor.TryApplyCameraViewDirection(camHost, null));
        Assert.False(InternalAssetEditor.TryApplyCameraViewDirection(null, null));

        var legacyMvpt = new AssetMVPT("GUARD_MVPT", Vector3.Zero, GameVersion.BFBB, AssetTemplate.MovePoint) { NextMovePoints = [0x11110001u] };
        var mvptHost = AssetHost.FromLegacy(legacyMvpt, Platform.GameCube);
        Assert.False(InternalAssetEditor.TrySelectHostItems(mvptHost, null));
        Assert.False(InternalAssetEditor.TrySelectHostItems(null, (_, _) => { }));

        List<uint> selectedIds = null;
        bool? clearIfEmpty = null;
        Assert.True(InternalAssetEditor.TrySelectHostItems(mvptHost, (ids, clear) =>
        {
            selectedIds = ids;
            clearIfEmpty = clear;
        }));
        Assert.Equal([0x11110001u], selectedIds);
        Assert.False(clearIfEmpty);

        Assert.False(InternalAssetEditor.TryAddSelectedItemsToHost(mvptHost, null));
        Assert.False(InternalAssetEditor.TryAddSelectedItemsToHost(null, [0x22220002u]));
        Assert.True(InternalAssetEditor.TryAddSelectedItemsToHost(mvptHost, [0x22220002u]));
        Assert.Contains(0x22220002u, legacyMvpt.NextMovePoints.Select(i => (uint)i));

        var legacyFog = new AssetFOG("GUARD_FOG");
        var fogHost = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        Assert.False(InternalAssetEditor.TryPreviewFog(fogHost, legacyFog, null));

        var scriptHost = AssetHost.FromEvilHop(new ScriptAsset { Id = new AssetId(0x84000002u), Name = "GUARD_SCRP" }, GameVersion.BFBB, Platform.GameCube);
        Action<IReadOnlyList<AssetHost>> selectHosts = _ => { };
        Assert.False(InternalAssetEditor.TryConvertScriptToTimerGroup(null, null, null, null));
        Assert.False(InternalAssetEditor.TryConvertScriptToTimerGroup(scriptHost, null, () => new NoOpDisposable(), selectHosts));
    }

    [Fact]
    public void InternalAssetEditor_TryConvertScriptToTimerGroup_SelectsStoredEvilHopHostsAndHandlesNameCollisions()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

        var script = new ScriptAsset { Id = new AssetId(0x84000010u), Name = "CONVERT_SCRP" };
        script.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 0.5f,
            WidgetId = new AssetId(0x11110001u),
            ParamEvent = (uint)BFBBEvent.Enable,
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
            Time = 1.75f,
            WidgetId = new AssetId(0x11110002u),
            ParamEvent = (uint)BFBBEvent.Disable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(5),
                new IntParameter(6),
                new IntParameter(7),
                new IntParameter(8)),
            ParamWidgetId = new AssetId(0u),
            Enabled = true
        });
        script.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Run,
            DestinationAssetId = new AssetId(0x33330001u),
            ParamWidgetAssetId = new AssetId(0u),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0))
        });

        var scriptHost = AssetHost.FromEvilHop(script, GameVersion.BFBB, Platform.GameCube, formatProfile: archive.FormatProfile);

        // Non-script host returns false without opening a transaction or invoking selection.
        int scopeOpens = 0;
        int scopeDisposes = 0;
        var nonScriptHost = AssetHost.FromEvilHop(new TimerAsset { Id = new AssetId(0x84000011u), Name = "NOT_A_SCRIPT" }, GameVersion.BFBB, Platform.GameCube, formatProfile: archive.FormatProfile);
        Assert.False(InternalAssetEditor.TryConvertScriptToTimerGroup(
            nonScriptHost,
            archive,
            () => { scopeOpens++; return new TrackingDisposable(() => scopeDisposes++); },
            _ => Assert.Fail("selectHosts should not be called when conversion produces no assets")));
        Assert.Equal(0, scopeOpens);
        Assert.Equal(0, scopeDisposes);

        // Null beginTransactionScope returns false even with a valid script host and archive.
        Assert.False(InternalAssetEditor.TryConvertScriptToTimerGroup(
            scriptHost,
            archive,
            null,
            _ => Assert.Fail("selectHosts should not be called when beginTransactionScope is null")));

        // First conversion: inserts EvilHop-backed Group and Timer hosts and passes stored hosts to SetSelectedHosts.
        var editors = new[] { archive };
        var selectionCalls = new List<(IReadOnlyList<AssetHost> Hosts, bool ClearIfEmpty)>();
        IReadOnlyList<AssetHost> firstAdded = null;

        bool firstConverted = InternalAssetEditor.TryConvertScriptToTimerGroup(
            scriptHost,
            archive,
            () => { scopeOpens++; return new TrackingDisposable(() => scopeDisposes++); },
            hosts =>
            {
                firstAdded = hosts;
                ArchiveEditorManager.SetSelectedHosts(
                    editors,
                    hosts,
                    clearIfEmpty: true,
                    hasArchive: a => a != null,
                    containsHost: (a, h) => a.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h),
                    setSelectedHosts: (_, matchingHosts, clear) => selectionCalls.Add((matchingHosts, clear)));
            });

        Assert.True(firstConverted);
        Assert.Equal(1, scopeOpens);
        Assert.Equal(1, scopeDisposes);
        Assert.NotNull(firstAdded);
        Assert.Equal(3, firstAdded.Count);

        Assert.True(firstAdded[0].IsEvilHopBacked);
        Assert.Null(firstAdded[0].LegacyAsset);
        Assert.IsType<GroupAsset>(firstAdded[0].EvilHopAsset);
        Assert.Equal("CONVERT_SCRP_GROUP", firstAdded[0].AssetName);

        Assert.True(firstAdded[1].IsEvilHopBacked);
        Assert.Null(firstAdded[1].LegacyAsset);
        Assert.IsType<TimerAsset>(firstAdded[1].EvilHopAsset);
        Assert.Equal("CONVERT_SCRP_TIMER_01", firstAdded[1].AssetName);

        Assert.True(firstAdded[2].IsEvilHopBacked);
        Assert.Null(firstAdded[2].LegacyAsset);
        Assert.IsType<TimerAsset>(firstAdded[2].EvilHopAsset);
        Assert.Equal("CONVERT_SCRP_TIMER_02", firstAdded[2].AssetName);

        foreach (AssetHost added in firstAdded)
        {
            Assert.True(archive.TryGetHost(added.AssetID, out var stored));
            Assert.Same(stored, added);
        }

        Assert.Single(selectionCalls);
        Assert.True(selectionCalls[0].ClearIfEmpty);
        Assert.Equal(3, selectionCalls[0].Hosts.Count);
        for (int i = 0; i < firstAdded.Count; i++)
            Assert.Same(firstAdded[i], selectionCalls[0].Hosts[i]);

        // Second conversion on the same archive: colliding asset names are deduplicated (overwrite = false)
        // and SetSelectedHosts resolves and selects the new deduplicated EvilHop hosts.
        IReadOnlyList<AssetHost> secondAdded = null;
        bool secondConverted = InternalAssetEditor.TryConvertScriptToTimerGroup(
            scriptHost,
            archive,
            () => { scopeOpens++; return new TrackingDisposable(() => scopeDisposes++); },
            hosts =>
            {
                secondAdded = hosts;
                ArchiveEditorManager.SetSelectedHosts(
                    editors,
                    hosts,
                    clearIfEmpty: true,
                    hasArchive: a => a != null,
                    containsHost: (a, h) => a.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h),
                    setSelectedHosts: (_, matchingHosts, clear) => selectionCalls.Add((matchingHosts, clear)));
            });

        Assert.True(secondConverted);
        Assert.Equal(2, scopeOpens);
        Assert.Equal(2, scopeDisposes);
        Assert.NotNull(secondAdded);
        Assert.Equal(3, secondAdded.Count);

        var firstIds = firstAdded.Select(h => h.AssetID).ToHashSet();
        foreach (AssetHost added in secondAdded)
        {
            Assert.True(added.IsEvilHopBacked);
            Assert.Null(added.LegacyAsset);
            Assert.DoesNotContain(added.AssetID, firstIds);
            Assert.True(archive.TryGetHost(added.AssetID, out var stored));
            Assert.Same(stored, added);
        }

        // First conversion hosts remain intact in the archive.
        foreach (AssetHost original in firstAdded)
        {
            Assert.True(archive.TryGetHost(original.AssetID, out var stored));
            Assert.Same(original, stored);
        }

        Assert.Equal(2, selectionCalls.Count);
        Assert.True(selectionCalls[1].ClearIfEmpty);
        Assert.Equal(3, selectionCalls[1].Hosts.Count);
        for (int i = 0; i < secondAdded.Count; i++)
            Assert.Same(secondAdded[i], selectionCalls[1].Hosts[i]);
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class TrackingDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    #endregion
}
