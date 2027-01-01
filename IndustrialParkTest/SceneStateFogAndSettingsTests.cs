using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using IndustrialPark.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;
using LegacyLink = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;
using Vector4 = SharpDX.Vector4;

namespace IndustrialParkTest;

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

        var legacyFog = new AssetFOG("LEGACY_FOG")
        {
            assetID = 0x71000001u,
            StartDistance = 10f,
            EndDistance = 200f,
            FogColor = new AssetColor(0x11, 0x22, 0x33, 0xFF),
            BackgroundColor = new AssetColor(0x40, 0x80, 0xC0, 0xFF),
            Links = [new LegacyLink(GameVersion.BFBB) { EventSendBFBB = BFBBEvent.On }]
        };
        var legacyDescriptor = SceneDescriptorFactory.Create(legacyFog);
        Assert.NotNull(legacyDescriptor);

        // FogSceneDescriptor converts legacy AssetFOG at descriptor boundary.
        legacyDescriptor.OnAdded(renderer.Assets, archive: null);
        SceneFogState expectedLegacy = SceneFogState.FromLegacy(legacyFog);
        Assert.Equal(expectedLegacy, sceneState.ActiveFogState);
        Assert.Equal(expectedLegacy, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedLegacy.BackgroundColor), renderer.backgroundColor);

        // Adding an EvilHop FogAsset switches active fog to the new SceneFogState.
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

        // Removing the top EvilHop fog restores the legacy fog SceneFogState.
        evilDescriptor.OnRemoved(renderer.Assets, isDisposing: false);
        Assert.Equal(expectedLegacy, sceneState.ActiveFogState);
        Assert.Equal(expectedLegacy, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedLegacy.BackgroundColor), renderer.backgroundColor);

        // Removing the last fog clears ActiveFogState and restores defaultBackgroundColor.
        legacyDescriptor.OnRemoved(renderer.Assets, isDisposing: false);
        Assert.Null(sceneState.ActiveFogState);
        Assert.Null(renderer.ActiveFogState);
        Assert.Equal(SharpRenderer.defaultBackgroundColor, renderer.backgroundColor);

        // Previewing both legacy AssetFOG and EvilHop FogAsset updates renderer.ActiveFogState and backgroundColor.
        var legacyHost = AssetHost.FromLegacy(legacyFog, Platform.GameCube);
        Assert.True(AssetEditorActionCoordinator.TryCreateFogPreviewState(legacyHost, out var legacyPreview));
        Assert.Equal(expectedLegacy, legacyPreview);

        Assert.True(AssetEditorToolHelper.TryPreviewFog(legacyHost, legacyFog, renderer));
        Assert.Equal(expectedLegacy, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedLegacy.BackgroundColor), renderer.backgroundColor);

        Assert.True(AssetEditorToolHelper.TryPreviewFog(evilHost, null, renderer));
        Assert.Equal(expectedEvil, renderer.ActiveFogState);
        Assert.Equal(new Color4(expectedEvil.BackgroundColor), renderer.backgroundColor);

        // Direct legacy asset fallback without host also previews via SceneFogState.
        Assert.True(AssetEditorToolHelper.TryPreviewFog(null, legacyFog, renderer));
        Assert.Equal(expectedLegacy, renderer.ActiveFogState);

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

        var legacyMinf = (AssetMINF)RuntimeHelpers.GetUninitializedObject(typeof(AssetMINF));
        legacyMinf.assetID = 0x72000010u;
        legacyMinf.References =
        [
            new MinfReference { Model = modelA.AssetID },
            new MinfReference { Model = modelB.AssetID }
        ];
        IModelResourceAdapter legacyAdapter = new MinfModelResourceAdapter(legacyMinf);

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
        legacyAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(1, modelA.DrawCalls);
        Assert.Equal(1, modelB.DrawCalls);
        Assert.Equal((1UL << 1) | (1UL << 2), legacyAdapter.GetDrawPasses(renderer));

        evilAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(2, modelA.DrawCalls);
        Assert.Equal(2, modelB.DrawCalls);
        Assert.Equal((1UL << 1) | (1UL << 2), evilAdapter.GetDrawPasses(renderer));

        // DrawOnlyFirstMinf == true: draws and resolves passes for only the first reference without affecting other instances.
        sceneState.DrawOnlyFirstMinf = true;
        Assert.False(otherSceneState.DrawOnlyFirstMinf);

        legacyAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(3, modelA.DrawCalls);
        Assert.Equal(2, modelB.DrawCalls);
        Assert.Equal(1UL << 1, legacyAdapter.GetDrawPasses(renderer));

        evilAdapter.Draw(renderer, Matrix.Identity, Vector4.One, Vector3.Zero, isSelected: false);
        Assert.Equal(4, modelA.DrawCalls);
        Assert.Equal(2, modelB.DrawCalls);
        Assert.Equal(1UL << 1, evilAdapter.GetDrawPasses(renderer));
    }

    [Fact]
    public void CameraWidgetDrawMinDistance_PropagatesThroughSceneStateService_ToLegacyAndEvilHopCamAdapters()
    {
        var sceneState = new SceneStateService();
        var otherSceneState = new SceneStateService();
        Assert.Equal(0.5f, sceneState.CameraWidgetDrawMinDistance);
        Assert.Equal(0.5f, otherSceneState.CameraWidgetDrawMinDistance);

        using var renderer = CreateIsolatedRenderer(sceneState);
        renderer.Camera.SetPosition(new Vector3(0f, 0f, 2f));

        // Legacy AssetCAM at origin (distance 2.0 from camera)
        var legacyCam = new AssetCAM("LEGACY_CAM", Vector3.Zero, AssetTemplate.Camera)
        {
            assetID = 0x73000001u,
            isSelected = true
        };
        var legacyAdapter = new CamRenderAdapter(legacyCam);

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

        // Default threshold 0.5f < 2.0f -> both draw.
        Assert.True(legacyAdapter.ShouldDraw(renderer));
        Assert.True(evilAdapter.ShouldDraw(renderer));

        // Raising threshold above 2.0f culls both widgets without affecting other SceneStateService instances.
        sceneState.CameraWidgetDrawMinDistance = 3.0f;
        Assert.Equal(0.5f, otherSceneState.CameraWidgetDrawMinDistance);
        Assert.False(legacyAdapter.ShouldDraw(renderer));
        Assert.False(evilAdapter.ShouldDraw(renderer));

        // Lowering threshold below 2.0f draws both again.
        sceneState.CameraWidgetDrawMinDistance = 1.5f;
        Assert.True(legacyAdapter.ShouldDraw(renderer));
        Assert.True(evilAdapter.ShouldDraw(renderer));
    }

    [Fact]
    public void ReflectionAudit_NoOrphanedDontRenderFieldsOrLegacyRendererFogOverloadsRemain()
    {
        const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        const BindingFlags AllMembers = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // 1. EntityAsset and all 10 legacy placeable subclasses have no static dontRender fields or DontRender properties.
        Type[] placeableTypes =
        [
            typeof(LegacyEntityAsset),
            typeof(AssetBOUL),
            typeof(AssetNPC),
            typeof(AssetPKUP),
            typeof(AssetPLAT),
            typeof(AssetPLYR),
            typeof(AssetSIMP),
            typeof(AssetTRIG),
            typeof(AssetUI),
            typeof(AssetUIFT),
            typeof(AssetVIL),
        ];

        foreach (Type type in placeableTypes)
        {
            FieldInfo[] dontRenderFields = type
                .GetFields(AllStatic)
                .Where(f => string.Equals(f.Name, "dontRender", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Assert.Empty(dontRenderFields);

            PropertyInfo dontRenderProp = type.GetProperty("DontRender", AllMembers);
            Assert.Null(dontRenderProp);
        }

        // 2. Legacy static settings removed from AssetMINF and AssetCAM.
        Assert.Null(typeof(AssetMINF).GetField("drawOnlyFirst", AllStatic));
        Assert.Null(typeof(AssetMINF).GetProperty("drawOnlyFirst", AllStatic));
        Assert.Null(typeof(AssetCAM).GetField("CameraWidgetDrawMinDistance", AllStatic));
        Assert.Null(typeof(AssetCAM).GetProperty("CameraWidgetDrawMinDistance", AllStatic));

        // 3. Renderer and helper types hold no AssetFOG fields, properties, or method parameters.
        Type[] fogFreeTypes =
        [
            typeof(IRenderContext),
            typeof(SharpRenderer),
            typeof(FogSceneStore),
            typeof(SceneStateService),
            typeof(AssetRenderer),
            typeof(FrameLightingData),
            typeof(AssetEditorToolHelper),
        ];

        foreach (Type type in fogFreeTypes)
        {
            Assert.DoesNotContain(type.GetFields(AllMembers), f => f.FieldType == typeof(AssetFOG));
            Assert.DoesNotContain(type.GetProperties(AllMembers), p => p.PropertyType == typeof(AssetFOG));
            Assert.DoesNotContain(
                type.GetMethods(AllMembers),
                m => m.ReturnType == typeof(AssetFOG) || m.GetParameters().Any(p => p.ParameterType == typeof(AssetFOG)));
        }

        // 4. SceneFogState.FromLegacy(AssetFOG) is preserved for legacy boundary conversion.
        MethodInfo fromLegacy = typeof(SceneFogState).GetMethod(
            nameof(SceneFogState.FromLegacy),
            BindingFlags.Static | BindingFlags.Public,
            binder: null,
            types: [typeof(AssetFOG)],
            modifiers: null);
        Assert.NotNull(fromLegacy);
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
