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
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

public sealed class AssetEditorToolHelperTests
{
    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    public void CanShowToolError_RequiresOpenNonDisposedNonDisposingState(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool expected)
    {
        Assert.Equal(expected, AssetEditorToolHelper.CanShowToolError(isClosed, isDisposed, isDisposing));
    }

    [Fact]
    public void CanRunToolAction_ChecksLifecycleHostAndOptionalArchive()
    {
        var host = CreateCameraHost();
        var archive = CreateTestArchive();

        Assert.True(AssetEditorToolHelper.CanRunToolAction(false, false, false, host));
        Assert.True(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, currentArchive: null, requireArchive: false));
        Assert.True(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, archive, requireArchive: true));
        Assert.True(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, archive, requireArchive: true, isBusy: false));

        Assert.False(AssetEditorToolHelper.CanRunToolAction(true, false, false, host, archive, requireArchive: true));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, true, false, host, archive, requireArchive: true));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, false, true, host, archive, requireArchive: true));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, false, false, currentHost: null, archive, requireArchive: false));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, currentArchive: null, requireArchive: true));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, currentArchive: null, requireArchive: false, isBusy: true));
        Assert.False(AssetEditorToolHelper.CanRunToolAction(false, false, false, host, archive, requireArchive: true, isBusy: true));
    }

    [Fact]
    public void TryEditHeader_RespectsCanStartAndCanOpenEditorGuards()
    {
        var host = CreateCameraHost();
        var updatedHost = CreateCameraHost();

        int editCalls = 0;
        int openCalls = 0;
        Assert.False(InternalEditorActionHelper.TryEditHeader(
            host,
            _ => { editCalls++; return updatedHost; },
            _ => openCalls++,
            canStart: () => false,
            canOpenEditor: () => true));
        Assert.Equal(0, editCalls);
        Assert.Equal(0, openCalls);

        Assert.False(InternalEditorActionHelper.TryEditHeader(
            host,
            _ => { editCalls++; return updatedHost; },
            _ => openCalls++,
            canStart: () => true,
            canOpenEditor: () => false));
        Assert.Equal(1, editCalls);
        Assert.Equal(0, openCalls);

        AssetHost opened = null;
        Assert.True(InternalEditorActionHelper.TryEditHeader(
            host,
            _ => { editCalls++; return updatedHost; },
            h => { openCalls++; opened = h; },
            canStart: () => true,
            canOpenEditor: () => true));
        Assert.Equal(2, editCalls);
        Assert.Equal(1, openCalls);
        Assert.Same(updatedHost, opened);
    }

    [Fact]
    public void CanStartJspInfoGeneration_ChecksLifecycleBusyHostAndArchive()
    {
        var host = CreateCameraHost();
        var archive = CreateTestArchive();

        Assert.True(AssetEditorToolHelper.CanStartJspInfoGeneration(false, false, false, false, host, archive));

        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(true, false, false, false, host, archive));
        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(false, true, false, false, host, archive));
        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(false, false, true, false, host, archive));
        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(false, false, false, true, host, archive));
        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(false, false, false, false, currentHost: null, archive));
        Assert.False(AssetEditorToolHelper.CanStartJspInfoGeneration(false, false, false, false, host, currentArchive: null));
    }

    [Fact]
    public void TryApplyCameraViewPositionAndDirection_GuardsNullsAndAppliesCameraVectors()
    {
        var cameraAsset = new StaticCameraAsset { Id = new AssetId(0x91000001u), Name = "HELPER_CAM" };
        var camHost = AssetHost.FromEvilHop(cameraAsset, GameVersion.BFBB, Platform.GameCube);
        var camera = new SharpCamera();
        camera.SetPosition(new Vector3(12f, 34f, 56f));

        Assert.False(AssetEditorToolHelper.TryApplyCameraViewPosition(null, camera));
        Assert.False(AssetEditorToolHelper.TryApplyCameraViewPosition(camHost, null));
        Assert.True(AssetEditorToolHelper.TryApplyCameraViewPosition(camHost, camera));
        Assert.Equal(12f, cameraAsset.Position.X, precision: 4);
        Assert.Equal(34f, cameraAsset.Position.Y, precision: 4);
        Assert.Equal(56f, cameraAsset.Position.Z, precision: 4);

        Assert.False(AssetEditorToolHelper.TryApplyCameraViewDirection(null, camera));
        Assert.False(AssetEditorToolHelper.TryApplyCameraViewDirection(camHost, null));
        Assert.True(AssetEditorToolHelper.TryApplyCameraViewDirection(camHost, camera));
        Assert.Equal(camera.Forward.X, cameraAsset.Forward.X, precision: 4);
        Assert.Equal(camera.Up.Y, cameraAsset.Up.Y, precision: 4);
        Assert.Equal(-camera.Right.X, cameraAsset.Left.X, precision: 4);
    }

    [Fact]
    public void TrySelectAndAddSelectedItems_GuardsNullsAndMutatesHost()
    {
        var legacyMvpt = new AssetMVPT("HELPER_MVPT", SharpDX.Vector3.Zero, GameVersion.BFBB, AssetTemplate.MovePoint) { NextMovePoints = [0x11110001u] };
        var mvptHost = AssetHost.FromLegacy(legacyMvpt, Platform.GameCube);

        Assert.False(AssetEditorToolHelper.TrySelectHostItems(null, (_, _) => { }));
        Assert.False(AssetEditorToolHelper.TrySelectHostItems(mvptHost, null));

        List<uint> selectedIds = null;
        bool? clearIfEmpty = null;
        Assert.True(AssetEditorToolHelper.TrySelectHostItems(mvptHost, (ids, clear) =>
        {
            selectedIds = ids;
            clearIfEmpty = clear;
        }));
        Assert.Equal([0x11110001u], selectedIds);
        Assert.False(clearIfEmpty);

        Assert.False(AssetEditorToolHelper.TryAddSelectedItemsToHost(null, [0x22220002u]));
        Assert.False(AssetEditorToolHelper.TryAddSelectedItemsToHost(mvptHost, null));
        Assert.True(AssetEditorToolHelper.TryAddSelectedItemsToHost(mvptHost, [0x22220002u]));
        Assert.Contains(0x22220002u, legacyMvpt.NextMovePoints.Select(i => (uint)i));
    }

    [Fact]
    public void TryPreviewFog_GuardsNullRendererAndHandlesLegacyAndEvilHopFog()
    {
        var legacyFog = new AssetFOG("HELPER_LEGACY_FOG");
        var legacyFogHost = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));

        Assert.False(AssetEditorToolHelper.TryPreviewFog(legacyFogHost, legacyFog, null));
        Assert.True(AssetEditorToolHelper.TryPreviewFog(legacyFogHost, legacyFog, renderer));
        Assert.Equal(SceneFogState.FromLegacy(legacyFog), renderer.ActiveFogState);

        var evilFog = new FogAsset
        {
            Id = new AssetId(0x91000002u),
            Name = "HELPER_EVIL_FOG",
            StartDistance = 10f,
            StopDistance = 250f,
        };
        var evilFogHost = AssetHost.FromEvilHop(evilFog, GameVersion.BFBB, Platform.GameCube);
        Assert.True(AssetEditorToolHelper.TryPreviewFog(evilFogHost, null, renderer));
        Assert.NotNull(renderer.ActiveFogState);
        Assert.Equal(0x91000002u, renderer.ActiveFogState.Value.AssetID);

        var nonFogHost = CreateCameraHost();
        Assert.False(AssetEditorToolHelper.TryPreviewFog(nonFogHost, null, renderer));
    }

    [Fact]
    public void TryConvertScriptToTimerGroup_GuardsInvalidInputsAndConvertsScriptHost()
    {
        var archive = CreateTestArchive();
        var nonScriptHost = CreateCameraHost();

        Assert.False(AssetEditorToolHelper.TryConvertScriptToTimerGroup(null, archive, () => new NoOpDisposable(), _ => { }));
        Assert.False(AssetEditorToolHelper.TryConvertScriptToTimerGroup(nonScriptHost, null, () => new NoOpDisposable(), _ => { }));
        Assert.False(AssetEditorToolHelper.TryConvertScriptToTimerGroup(nonScriptHost, archive, null, _ => { }));
        Assert.False(AssetEditorToolHelper.TryConvertScriptToTimerGroup(nonScriptHost, archive, () => new NoOpDisposable(), _ => { }));

        var populatedScript = new ScriptAsset
        {
            Id = new AssetId(0x91000004u),
            Name = "POPULATED_SCRP",
        };
        populatedScript.Events.Add(new ScriptAsset.ScriptEvent
        {
            Time = 0.5f,
            WidgetId = new AssetId(0x91000005u),
            ParamEvent = (uint)BFBBEvent.Enable,
            Param = ImmutableArray.Create<Parameter>(
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0),
                new IntParameter(0)),
            ParamWidgetId = new AssetId(0u),
            Enabled = true,
        });
        var populatedScriptHost = AssetHost.FromEvilHop(populatedScript, GameVersion.BFBB, Platform.GameCube, formatProfile: archive.FormatProfile);

        int scopeEntered = 0;
        int scopeDisposed = 0;
        IReadOnlyList<AssetHost> selectedHosts = null;

        bool converted = AssetEditorToolHelper.TryConvertScriptToTimerGroup(
            populatedScriptHost,
            archive,
            () =>
            {
                scopeEntered++;
                return new ActionDisposable(() => scopeDisposed++);
            },
            hosts => selectedHosts = hosts);

        Assert.True(converted);
        Assert.Equal(1, scopeEntered);
        Assert.Equal(1, scopeDisposed);
        Assert.NotNull(selectedHosts);
        Assert.NotEmpty(selectedHosts);
    }

    private static AssetHost CreateCameraHost() =>
        AssetHost.FromEvilHop(new StaticCameraAsset { Id = new AssetId(0x91000000u), Name = "TEST_CAM" }, GameVersion.BFBB, Platform.GameCube);

    private static Archive CreateTestArchive() =>
        new(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2003, 10, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);

    private sealed class NoOpDisposable : IDisposable
    {
        public void Dispose() { }
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
