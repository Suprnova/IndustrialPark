using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.Rendering.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;
using EvilLink = EvilHop.Assets.Link;
using LegacyLink = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;
using Vector4 = SharpDX.Vector4;

namespace IndustrialParkTest.Rendering;

public class SceneStateFogAndSettingsTests
{
    private sealed class CountingPassModelAdapter(uint assetId, ulong drawPasses) : IModelResourceAdapter
    {
        public uint AssetID => assetId;
        public object TargetAsset => null;
        public string FileNameWithoutExtension => $"MODEL_{assetId:X8}";
        public Matrix TransformMatrix => Matrix.Identity;
        public int DrawCalls { get; private set; }
        public int GetDrawPassesCalls { get; private set; }

        public void Draw(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
            DrawCalls++;

        public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) => null;
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public void ApplyScale(Vector3 factor) { }

        ulong IModelResourceAdapter.GetDrawPasses(SharpRenderer renderer, HashSet<uint> visited)
        {
            GetDrawPassesCalls++;
            return drawPasses;
        }
    }

    private static SharpRenderer CreateIsolatedRenderer(SceneStateService sceneState = null)
    {
        var state = sceneState ?? new SceneStateService();
        return new SharpRenderer(
            assets: null,
            textureProvider: null,
            viewportHost: null,
            visibility: new AssetVisibilityState(),
            sceneState: state,
            gpuResources: new GpuResourceRegistry());
    }

    [Fact]
    public void FogPipeline_SceneFogStateOnlySwitchingAndPreviewing_UpdatesActiveFogStateAndBackgroundColor()
    {
        var sceneState = new SceneStateService();
        using var renderer = CreateIsolatedRenderer(sceneState);

        Assert.Null(renderer.ActiveFogState);
        Assert.Equal(SharpRenderer.defaultBackgroundColor, renderer.backgroundColor);

        var firstFog = new FogAsset
        {
            Id = new AssetId(0x71000001u),
            Name = "FIRST_FOG",
            Color = new Rgba(0x11 / 255f, 0x22 / 255f, 0x33 / 255f, 1f),
            BackgroundColor = new Rgba(0x40 / 255f, 0x80 / 255f, 0xC0 / 255f, 1f),
            StartDistance = 10f,
            StopDistance = 200f
        };
        firstFog.Links.Add(new EvilLink { DestinationEvent = (short)BFBBEvent.On });
        var firstHost = AssetHost.FromEvilHop(firstFog, GameVersion.BFBB, Platform.GameCube);
        var firstDescriptor = SceneDescriptorFactory.Create(firstHost);
        Assert.NotNull(firstDescriptor);

        firstDescriptor.OnAdded(renderer.Assets, archive: null);
        SceneFogState expectedFirst = EvilHopFogSceneDescriptor.CreateState(firstHost.AssetID, firstFog);
        Assert.Equal(expectedFirst, sceneState.ActiveFogState);
        Assert.Equal(expectedFirst, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedFirst.BackgroundColor), renderer.backgroundColor);

        // Adding a second EvilHop FogAsset switches active fog to the new SceneFogState.
        var evilFog = new FogAsset
        {
            Id = new AssetId(0x71000002u),
            Name = "EVIL_FOG",
            Color = new Rgba(0.2f, 0.4f, 0.6f, 1f),
            BackgroundColor = new Rgba(0.9f, 0.3f, 0.1f, 1f),
            StartDistance = 25f,
            StopDistance = 400f
        };
        evilFog.Links.Add(new EvilLink { DestinationEvent = (short)BFBBEvent.On });
        var evilHost = AssetHost.FromEvilHop(evilFog, GameVersion.BFBB, Platform.GameCube);
        var evilDescriptor = SceneDescriptorFactory.Create(evilHost);
        Assert.NotNull(evilDescriptor);

        evilDescriptor.OnAdded(renderer.Assets, archive: null);
        SceneFogState expectedEvil = EvilHopFogSceneDescriptor.CreateState(evilHost.AssetID, evilFog);
        Assert.Equal(expectedEvil, sceneState.ActiveFogState);
        Assert.Equal(expectedEvil, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedEvil.BackgroundColor), renderer.backgroundColor);

        // Removing the top EvilHop fog restores the first fog SceneFogState.
        evilDescriptor.OnRemoved(renderer.Assets, isDisposing: false);
        Assert.Equal(expectedFirst, sceneState.ActiveFogState);
        Assert.Equal(expectedFirst, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedFirst.BackgroundColor), renderer.backgroundColor);

        // Removing the last fog clears ActiveFogState and restores defaultBackgroundColor.
        firstDescriptor.OnRemoved(renderer.Assets, isDisposing: false);
        Assert.Null(sceneState.ActiveFogState);
        Assert.Null(renderer.ActiveFogState);
        Assert.Equal(SharpRenderer.defaultBackgroundColor, renderer.backgroundColor);

        // Previewing EvilHop FogAsset hosts updates renderer.ActiveFogState and backgroundColor.
        Assert.True(AssetEditorSceneActions.TryCreateFogPreviewState(firstHost, out var firstPreview));
        Assert.Equal(expectedFirst, firstPreview);

        Assert.True(AssetEditorToolHelper.TryPreviewFog(firstHost, null, renderer));
        Assert.Equal(expectedFirst, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedFirst.BackgroundColor), renderer.backgroundColor);

        Assert.True(AssetEditorToolHelper.TryPreviewFog(evilHost, null, renderer));
        Assert.Equal(expectedEvil, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedEvil.BackgroundColor), renderer.backgroundColor);

        // Clearing ActiveFogState restores defaultBackgroundColor.
        renderer.ActiveFogState = null;
        Assert.Equal(SharpRenderer.defaultBackgroundColor, renderer.backgroundColor);
    }

    [Fact]
    public void DrawOnlyFirstMinf_PropagatesThroughSceneStateService_ToMinfModelAdapterCache()
    {
        var sceneState = new SceneStateService();
        var otherSceneState = new SceneStateService();
        Assert.False(sceneState.DrawOnlyFirstMinf);
        Assert.False(otherSceneState.DrawOnlyFirstMinf);

        using var renderer = CreateIsolatedRenderer(sceneState);
        var modelA = new CountingPassModelAdapter(0x72000001u, 1UL << 1);
        var modelB = new CountingPassModelAdapter(0x72000002u, 1UL << 2);
        renderer.Assets.AddModelAdapter(modelA);
        renderer.Assets.AddModelAdapter(modelB);

        var evilMinf = new ModelInfoAsset
        {
            Id = new AssetId(0x72000011u),
            Name = "EVIL_MINF"
        };
        evilMinf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(modelA.AssetID) });
        evilMinf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(modelB.AssetID) });
        IModelResourceAdapter evilAdapter = new EvilHopMinfModelResourceAdapter(
            AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube),
            evilMinf);

        // DrawOnlyFirstMinf == false (default): draws and resolves passes for both references.
        evilAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(1, modelA.DrawCalls);
        Assert.Equal(1, modelB.DrawCalls);
        Assert.Equal((1UL << 1) | (1UL << 2), evilAdapter.GetDrawPasses(renderer));

        // DrawOnlyFirstMinf == true: draws and resolves passes for only the first reference without affecting other instances.
        sceneState.DrawOnlyFirstMinf = true;
        Assert.False(otherSceneState.DrawOnlyFirstMinf);

        evilAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(2, modelA.DrawCalls);
        Assert.Equal(1, modelB.DrawCalls);
        Assert.Equal(1UL << 1, evilAdapter.GetDrawPasses(renderer));
    }

    [Fact]
    public void CameraWidgetDrawMinDistance_PropagatesThroughSceneStateService_ToEvilHopCamAdapter()
    {
        var sceneState = new SceneStateService();
        var otherSceneState = new SceneStateService();
        Assert.Equal(0.5f, sceneState.CameraWidgetDrawMinDistance);
        Assert.Equal(0.5f, otherSceneState.CameraWidgetDrawMinDistance);

        using var renderer = CreateIsolatedRenderer(sceneState);
        renderer.Camera.SetPosition(new Vector3(0f, 0f, 2f));

        // EvilHop FollowCameraAsset at origin (distance 2.0 from camera)
        var evilCam = new FollowCameraAsset
        {
            Id = new AssetId(0x73000002u),
            Name = "EVIL_CAM",
            Position = NumVector3.Zero
        };
        var evilHost = AssetHost.FromEvilHop(evilCam, GameVersion.BFBB, Platform.GameCube);
        evilHost.IsSelected = true;
        var evilAdapter = new EvilHopCamRenderAdapter(evilHost, evilCam);

        // Default threshold 0.5f < 2.0f -> draws.
        Assert.True(evilAdapter.ShouldDraw(renderer));

        // Raising threshold above 2.0f culls widget without affecting other SceneStateService instances.
        sceneState.CameraWidgetDrawMinDistance = 3.0f;
        Assert.Equal(0.5f, otherSceneState.CameraWidgetDrawMinDistance);
        Assert.False(evilAdapter.ShouldDraw(renderer));

        // Lowering threshold below 2.0f draws again.
        sceneState.CameraWidgetDrawMinDistance = 1.5f;
        Assert.True(evilAdapter.ShouldDraw(renderer));
    }

    [Fact]
    public void ReflectionAudit_NoOrphanedDontRenderFieldsOrRetiredWaveCLegacyCodecsRemain()
    {
        // 1. Retired legacy entity codecs and render adapter are removed from IndustrialPark assembly.
        var assembly = typeof(SceneStateService).Assembly;
        Assert.Null(assembly.GetType("IndustrialPark.Assets.EntityAsset"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetSIMP"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetWithMotion"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.IVolumeAsset"));
        Assert.Null(assembly.GetType("IndustrialPark.EntityRenderAdapter"));

        // 2. Retired legacy codecs and bridges are removed from IndustrialPark assembly.
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetANIM_V1"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetMINF"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetCAM"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.CamSpecific_Generic"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetDUPC"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetLITE"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetMRKR"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetMVPT"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetSDFX"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetSFX"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetVOLU"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.VolumeSpecific_Generic"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetZLIN"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.DynaGObjectTeleport"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.IAssetAddSelected"));
        Assert.Null(assembly.GetType("IndustrialPark.Archives.EvilHopMarkerProxy"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetFOG"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetLKIT"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetBOUL"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetNPC"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetPKUP"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetPLAT"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetPLYR"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetTRIG"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetUI"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetUIFT"));
        Assert.Null(assembly.GetType("IndustrialPark.Assets.AssetVIL"));
    }
}

[Collection("SceneStateDefault")]
public class SceneStateDefaultSettingsFallbackTests
{
    [Fact]
    public void DrawOnlyFirstMinf_DefaultSceneState_AppliesToDefaultRendererAndNullRendererSettingsTarget()
    {
        bool previous = SceneStateService.Default.DrawOnlyFirstMinf;
        try
        {
            using var defaultRenderer = new SharpRenderer();
            Assert.Same(SceneStateService.Default, defaultRenderer.SceneState);

            var form = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            ISettingsWorkspaceTarget settingsTarget = form.CreateSettingsWorkspaceTarget();

            settingsTarget.DrawOnlyFirstMinf = true;
            Assert.True(SceneStateService.Default.DrawOnlyFirstMinf);
            Assert.True(settingsTarget.DrawOnlyFirstMinf);

            var cache = new MinfModelAdapterCache();
            var refs = new uint[] { 0x1u, 0x2u };
            int queriedIndices = 0;
            _ = cache.GetDrawPasses(0x74000001u, renderer: null, visited: null, refs, refs.Length, (r, i) =>
            {
                queriedIndices++;
                return r[i];
            });
            Assert.Equal(1, queriedIndices);

            settingsTarget.DrawOnlyFirstMinf = false;
            Assert.False(SceneStateService.Default.DrawOnlyFirstMinf);
            Assert.False(settingsTarget.DrawOnlyFirstMinf);
        }
        finally
        {
            SceneStateService.Default.DrawOnlyFirstMinf = previous;
        }
    }
}
