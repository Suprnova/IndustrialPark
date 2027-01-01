using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark;

public interface IAssetRenderAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    bool IsSelected { get; }
    bool IsJsp { get; }
    bool IsWidget { get; }
    bool IsUI { get; }

    /// <summary>
    /// Where this sky dome is drawn among the scene's sky domes, lowest first, or <see langword="null"/> if it isn't one.
    /// Sky domes are drawn behind everything else.
    /// </summary>
    int? SkyDomeOrder => null;

    float UiSortZ { get; }
    Matrix World { get; }

    void CalculateTransformation(SharpRenderer renderer);
    bool ShouldDraw(SharpRenderer renderer);
    void Draw(SharpRenderer renderer);
    bool SpecialBlendMode(SharpRenderer renderer);

    /// <summary>
    /// The set of <see cref="DrawPasses"/> this asset's model parts are split over, or 0 if it's always drawn as a whole.
    /// </summary>
    internal ulong GetDrawPasses(SharpRenderer renderer) => 0;

    float GetDistanceFrom(Vector3 position);
    float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward);
    void UpdateMovementPreview(double frames);
    void ResetMovementPreview();

    bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix world)
    {
        modelAssetId = 0;
        assetName = null;
        world = Matrix.Identity;
        return false;
    }
}

public interface IAssetPickAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    bool IsSelected { get; }
    bool IsUIAsset { get; }

    float? GetIntersectionPosition(SharpRenderer renderer, Ray ray);
    internal float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray) =>
        GetIntersectionPosition(renderer, ray);
    BoundingBox GetBoundingBox();
    BoundingBox GetPickingBoundingBox(SharpRenderer renderer) => GetBoundingBox();
}

public interface IModelResourceAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    string FileNameWithoutExtension { get; }
    Matrix TransformMatrix { get; }

    void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected);
    RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA);
    bool SpecialBlendMode(SharpRenderer renderer);
    void ApplyScale(Vector3 factor);

    void SetPipeline(IEnumerable<PipeInfo> piptEntries) { }
    void ResetPipeline() { }
    AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;

    internal void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected, HashSet<uint> visited) =>
        Draw(renderer, worldViewProjection, color, uvAnimOffset, isSelected);

    internal RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA, HashSet<uint> visited) =>
        GetRenderWareModelFile(rendererA);

    internal bool SpecialBlendMode(SharpRenderer renderer, HashSet<uint> visited) =>
        SpecialBlendMode(renderer);

    /// <inheritdoc cref="IAssetRenderAdapter.GetDrawPasses"/>
    internal ulong GetDrawPasses(SharpRenderer renderer, HashSet<uint> visited = null) => 0;

    internal AssetMODL ResolveExportableModl(AssetRenderer renderer, HashSet<uint> visited) =>
        ResolveExportableModl(renderer);
}

public interface ISetupableAdapter
{
    void Setup(SharpRenderer renderer);
}

public interface IAssetAdapterFactory
{
    IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext);
    IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter);
    IModelResourceAdapter CreateModelAdapter(Asset asset);
    IModelResourceAdapter CreateModelAdapter(Asset asset, AssetRenderer assetRenderer) =>
        CreateModelAdapter(asset);
    Action<SharpRenderer> CreateSetupAction(Asset asset);
    ISceneDescriptor CreateSceneDescriptor(Asset asset) => null;

    IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
        host != null && !host.IsEvilHopBacked ? CreateRenderAdapter(host.LegacyAsset, assetRenderer, archiveContext) : null;

    IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter) =>
        host != null && !host.IsEvilHopBacked ? CreatePickAdapter(host.LegacyAsset, renderAdapter) : renderAdapter as IAssetPickAdapter;

    IModelResourceAdapter CreateModelAdapter(AssetHost host) =>
        host != null && !host.IsEvilHopBacked ? CreateModelAdapter(host.LegacyAsset) : null;

    IModelResourceAdapter CreateModelAdapter(AssetHost host, AssetRenderer assetRenderer) =>
        CreateModelAdapter(host);

    Action<SharpRenderer> CreateSetupAction(AssetHost host) =>
        host != null && !host.IsEvilHopBacked ? CreateSetupAction(host.LegacyAsset) : null;

    ISceneDescriptor CreateSceneDescriptor(AssetHost host) =>
        host != null && !host.IsEvilHopBacked ? CreateSceneDescriptor(host.LegacyAsset) : null;
}

public sealed class DefaultAssetAdapterFactory : IAssetAdapterFactory
{
    public static DefaultAssetAdapterFactory Instance { get; } = new();

    public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
        asset switch
        {
            null => null,
            IndustrialPark.Assets.EntityAsset entity => EntityRenderAdapter.Create(entity, assetRenderer, archiveContext),
            AssetDUPC dupc => new DupcRenderAdapter(dupc, assetRenderer, archiveContext),
            AssetJSP jsp => new JspRenderAdapter(jsp, assetRenderer?.GpuResources),
            AssetCAM cam => new CamRenderAdapter(cam),
            AssetMVPT mvpt => new MvptRenderAdapter(mvpt),
            AssetMRKR mrkr => new MrkrRenderAdapter(mrkr),
            AssetZLIN zlin => new ZlinRenderAdapter(zlin),
            AssetVOLU volu => new VoluRenderAdapter(volu),
            AssetSFX sfx => new SfxRenderAdapter(sfx),
            AssetLITE lite => new LiteRenderAdapter(lite),
            AssetSDFX sdfx => new SdfxRenderAdapter(sdfx),
            DynaEnemy enemy => new DynaEnemyRenderAdapter(enemy),
            RenderableDynaBase dyna => RenderableDynaRenderAdapter.Create(dyna),
            _ => null
        };

    public IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext)
    {
        if (host == null)
            return null;

        if (!host.IsEvilHopBacked)
            return CreateRenderAdapter(host.LegacyAsset, assetRenderer, archiveContext);

        return host.EvilHopAsset switch
        {
            EvilHop.Assets.EntityAsset entity => EvilHopEntityRenderAdapter.Create(host, entity, assetRenderer, archiveContext),
            DuplicatorAsset dupc => new EvilHopDupcRenderAdapter(host, dupc, assetRenderer, archiveContext),
            CameraAsset cam => new EvilHopCamRenderAdapter(host, cam),
            WireframeAsset wire => new EvilHopWireRenderAdapter(host, wire, assetRenderer?.GpuResources),
            SplineAsset spln => new EvilHopSplnRenderAdapter(host, spln, assetRenderer?.GpuResources),
            NavigationMeshAsset ngms => new EvilHopNgmsRenderAdapter(host, ngms, assetRenderer?.GpuResources),
            GrassMeshAsset grsm => new EvilHopGrsmRenderAdapter(host, grsm, assetRenderer?.GpuResources),
            DashTrackAsset dtrk => new EvilHopDtrkRenderAdapter(host, dtrk, assetRenderer?.GpuResources),
            MovePointAsset mvpt => new EvilHopMvptRenderAdapter(host, mvpt, assetRenderer?.SceneState),
            MarkerAsset mrkr => new EvilHopMrkrRenderAdapter(host, mrkr),
            ZipLineAsset zlin => new EvilHopZlinRenderAdapter(host, zlin),
            VolumeAsset volu => new EvilHopVoluRenderAdapter(host, volu),
            SoundFXAsset sfx => new EvilHopSfxRenderAdapter(host, sfx),
            LightAsset lite => new EvilHopLiteRenderAdapter(host, lite),
            SoundEffectAsset sdfx => new EvilHopSdfxRenderAdapter(host, sdfx),
            EnemySBDynamicAsset enemy => new EvilHopEnemySbRenderAdapter(host, enemy),
            EnemyIN2DynamicAsset enemy => new EvilHopEnemySbRenderAdapter(host, enemy),
            EnemyRATSDynamicAsset enemy => new EvilHopEnemySbRenderAdapter(host, enemy),
            TrainCarDynamicAsset trainCar => new EvilHopEnemySbRenderAdapter(host, trainCar),
            CarryingCarryableObjectDynamicAsset carryable => new EvilHopEnemySbRenderAdapter(host, carryable),
            PointerDynamicAsset pointer => new EvilHopPointerDynaRenderAdapter(host, pointer),
            RingDynamicAsset ring => new EvilHopRingDynaRenderAdapter(host, ring, archiveContext),
            TeleportDynamicAsset teleport => new EvilHopTeleportDynaRenderAdapter(host, teleport),
            CameraPresetDynamicAsset camPreset => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(camPreset.Physical.Location.X, camPreset.Physical.Location.Y, camPreset.Physical.Location.Z),
                () => (camPreset.Physical.Yaw, camPreset.Physical.Pitch, camPreset.Physical.Roll),
                widgetScale: 0.5f,
                preRotation: Matrix.Identity,
                rotationInDegrees: false),
            InterestPointerDynamicAsset interestPointer => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(interestPointer.Physical.Position.X, interestPointer.Physical.Position.Y, interestPointer.Physical.Position.Z),
                () => (interestPointer.Physical.Yaw, interestPointer.Physical.Pitch, interestPointer.Physical.Roll),
                widgetScale: 0.5f,
                preRotation: Matrix.Identity,
                rotationInDegrees: true),
            VentDynamicAsset vent => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(vent.Physical.Location.X, vent.Physical.Location.Y, vent.Physical.Location.Z),
                () => (vent.Physical.Direction.X, vent.Physical.Direction.Y, vent.Physical.Direction.Z),
                widgetScale: 1f,
                preRotation: Matrix.RotationX(-MathUtil.PiOverTwo),
                rotationInDegrees: false),
            FreezableObjectDynamicAsset freezable => new EvilHopModelFallbackDynaRenderAdapter(
                host,
                () => freezable.Physical.ModelId.Value,
                () => new Vector3(freezable.Physical.Position.X, freezable.Physical.Position.Y, freezable.Physical.Position.Z),
                getRotation: null,
                usePyramidFallback: false,
                premultiplyModelTransform: false,
                useEntityLod: false),
            InteractionSwitchLeverDynamicAsset lever => new EvilHopModelFallbackDynaRenderAdapter(
                host,
                () => lever.Physical.ModelId.Value,
                () => new Vector3(lever.Physical.Position.X, lever.Physical.Position.Y, lever.Physical.Position.Z),
                () => (lever.Physical.Yaw, 0f, 0f),
                usePyramidFallback: true,
                premultiplyModelTransform: false,
                useEntityLod: false,
                rotationInDegrees: false),
            ContextObjectSpringboardDynamicAsset springboard => new EvilHopModelFallbackDynaRenderAdapter(
                host,
                () => springboard.Physical.ModelId.Value,
                () => new Vector3(springboard.Physical.Position.X, springboard.Physical.Position.Y, springboard.Physical.Position.Z),
                () => (springboard.Physical.Yaw, springboard.Physical.Pitch, springboard.Physical.Roll),
                usePyramidFallback: true,
                premultiplyModelTransform: true,
                useEntityLod: true,
                rotationInDegrees: false),
            INPickupDynamicAsset inPickup => new EvilHopInPickupDynaRenderAdapter(host, inPickup, assetRenderer?.SceneState),
            EffectLightDynamicAsset effectLight => new EvilHopSphereDynaRenderAdapter(
                host,
                () => new Vector3(effectLight.Physical.Center.X, effectLight.Physical.Center.Y, effectLight.Physical.Center.Z),
                () => effectLight.Physical.Radius,
                useBoundingSphere: false),
            EffectScreenWarpDynamicAsset screenWarp => new EvilHopSphereDynaRenderAdapter(
                host,
                () => new Vector3(screenWarp.Physical.Position.X, screenWarp.Physical.Position.Y, screenWarp.Physical.Position.Z),
                () => screenWarp.Physical.Radius,
                useBoundingSphere: true),
            EffectRumbleSphericalEmitterDynamicAsset rumble => new EvilHopSphereDynaRenderAdapter(
                host,
                () => new Vector3(rumble.Physical.Position.X, rumble.Physical.Position.Y, rumble.Physical.Position.Z),
                () => rumble.Physical.Radius,
                useBoundingSphere: true),
            EffectLightningDynamicAsset lightning => new EvilHopLightningDynaRenderAdapter(host, lightning),
            EffectFlamethrowerDynamicAsset flamethrower => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(flamethrower.Physical.Position.X, flamethrower.Physical.Position.Y, flamethrower.Physical.Position.Z),
                () => (flamethrower.Physical.Rotation.X, flamethrower.Physical.Rotation.Y, flamethrower.Physical.Rotation.Z),
                widgetScale: 0.5f,
                preRotation: Matrix.Identity,
                rotationInDegrees: true),
            EffectSmokeEmitterDynamicAsset smokeEmitter => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(smokeEmitter.Physical.Location.X, smokeEmitter.Physical.Location.Y, smokeEmitter.Physical.Location.Z),
                () => (smokeEmitter.Physical.Direction.X, smokeEmitter.Physical.Direction.Y, smokeEmitter.Physical.Direction.Z),
                widgetScale: 0.5f,
                preRotation: Matrix.Identity,
                rotationInDegrees: false),
            EffectParticleGeneratorDynamicAsset particleGenerator => new EvilHopPyramidDynaRenderAdapter(
                host,
                () => new Vector3(particleGenerator.Physical.Location.X, particleGenerator.Physical.Location.Y, particleGenerator.Physical.Location.Z),
                () => (particleGenerator.Physical.Yaw, particleGenerator.Physical.Pitch, particleGenerator.Physical.Roll),
                widgetScale: 1f,
                preRotation: Matrix.RotationX(-MathUtil.PiOverTwo),
                rotationInDegrees: false),
            EffectSparkEmitterDynamicAsset sparkEmitter => new EvilHopCubeDynaRenderAdapter(
                host,
                () => new Vector3(sparkEmitter.Physical.Position.X, sparkEmitter.Physical.Position.Y, sparkEmitter.Physical.Position.Z)),
            FlameEmitterDynamicAsset flameEmitter => new EvilHopCubeDynaRenderAdapter(
                host,
                () => new Vector3(flameEmitter.Physical.Location.X, flameEmitter.Physical.Location.Y, flameEmitter.Physical.Location.Z)),
            HUDCompassObjectDynamicAsset compassObj => new EvilHopCubeDynaRenderAdapter(
                host,
                () => new Vector3(compassObj.Physical.Location.X, compassObj.Physical.Location.Y, compassObj.Physical.Location.Z)),
            IncrediblesIconDynamicAsset icon => new EvilHopCubeDynaRenderAdapter(
                host,
                () => new Vector3(icon.Physical.Position.X, icon.Physical.Position.Y, icon.Physical.Position.Z),
                () => (icon.Physical.Yaw, icon.Physical.Pitch, icon.Physical.Roll),
                widgetScale: 0.5f,
                rotationInDegrees: true),
            NPCCoverPointDynamicAsset coverPoint => new EvilHopCubeDynaRenderAdapter(
                host,
                () => new Vector3(coverPoint.Physical.Location.X, coverPoint.Physical.Location.Y, coverPoint.Physical.Location.Z),
                () => (coverPoint.Physical.DirectionYaw, coverPoint.Physical.DirectionPitch, coverPoint.Physical.DirectionRoll),
                widgetScale: 0.5f,
                rotationInDegrees: true),
            _ => null
        };
    }

    public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter)
    {
        if (renderAdapter is JspRenderAdapter)
            return null;

        return renderAdapter as IAssetPickAdapter;
    }

    public IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter)
    {
        if (host == null)
            return null;

        if (!host.IsEvilHopBacked)
            return CreatePickAdapter(host.LegacyAsset, renderAdapter);

        return renderAdapter as IAssetPickAdapter;
    }

    public IModelResourceAdapter CreateModelAdapter(Asset asset) =>
        CreateModelAdapter(asset, assetRenderer: null);

    public IModelResourceAdapter CreateModelAdapter(Asset asset, AssetRenderer assetRenderer) =>
        asset switch
        {
            AssetMODL modl => new ModlModelResourceAdapter(modl, assetRenderer?.GpuResources),
            AssetMINF minf => new MinfModelResourceAdapter(minf),
            _ => null
        };

    public IModelResourceAdapter CreateModelAdapter(AssetHost host) =>
        CreateModelAdapter(host, assetRenderer: null);

    public IModelResourceAdapter CreateModelAdapter(AssetHost host, AssetRenderer assetRenderer)
    {
        if (host == null)
            return null;

        if (!host.IsEvilHopBacked)
            return CreateModelAdapter(host.LegacyAsset, assetRenderer);

        return host.EvilHopAsset switch
        {
            ModelInfoAsset minf => new EvilHopMinfModelResourceAdapter(host, minf),
            _ => null
        };
    }

    public Action<SharpRenderer> CreateSetupAction(Asset asset) =>
        asset switch
        {
            AssetMODL modl => new ModlModelResourceAdapter(modl).Setup,
            AssetJSP jsp => new JspRenderAdapter(jsp).Setup,
            _ => null
        };

    public Action<SharpRenderer> CreateSetupAction(AssetHost host)
    {
        if (host == null)
            return null;

        if (!host.IsEvilHopBacked)
            return CreateSetupAction(host.LegacyAsset);

        return host.EvilHopAsset switch
        {
            WireframeAsset wire => new EvilHopWireRenderAdapter(host, wire).Setup,
            SplineAsset spln => new EvilHopSplnRenderAdapter(host, spln).Setup,
            _ => null
        };
    }

    public ISceneDescriptor CreateSceneDescriptor(Asset asset) =>
        SceneDescriptorFactory.Create(asset);

    public ISceneDescriptor CreateSceneDescriptor(AssetHost host) =>
        SceneDescriptorFactory.Create(host);
}
