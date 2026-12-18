using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Drawing;

namespace IndustrialPark;

public class EvilHopMotionEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly MotionPreviewEvaluator motionEvaluator = new();

    public EvilHopMotionEntityRenderAdapter(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, entity, assetRenderer, archiveContext)
    {
    }

    protected EvilHop.Assets.Motion ResolveMotion() =>
        entity switch
        {
            PlatformAsset plat => plat.Motion,
            ButtonAsset button => button.Motion,
            PendulumAsset pendulum => pendulum.Motion,
            _ => null
        };

    private void ConfigureMotionEvaluator()
    {
        switch (ResolveMotion())
        {
            case EntityMotion.ExtendRetract extendRetract:
                motionEvaluator.ConfigureExtendRetract(
                    new Vector3(extendRetract.RetractPosition.X, extendRetract.RetractPosition.Y, extendRetract.RetractPosition.Z),
                    new Vector3(extendRetract.ExtendOffset.X, extendRetract.ExtendOffset.Y, extendRetract.ExtendOffset.Z),
                    extendRetract.ExtendTime,
                    extendRetract.ExtendWaitTime,
                    extendRetract.RetractTime,
                    extendRetract.RetractWaitTime);
                break;

            case EntityMotion.Orbit orbit:
                motionEvaluator.ConfigureOrbit(orbit.Width, orbit.Height, orbit.Period);
                break;

            case EntityMotion.MovePoint movePoint:
                motionEvaluator.ConfigureMovePoint(movePoint.MovePointId.Value, movePoint.Speed, PositionVector);
                break;

            case EntityMotion.Mechanism mechanism:
                motionEvaluator.ConfigureMechanism(
                    (EMovementType)(byte)mechanism.Movement,
                    (EMechanismFlags)(byte)mechanism.Loop,
                    (Axis)(byte)mechanism.SlideAxis,
                    mechanism.SlideDistance,
                    mechanism.SlideTime,
                    mechanism.SlideAccelTime,
                    mechanism.SlideDecelTime,
                    (Axis)(byte)mechanism.RotateAxis,
                    mechanism.RotateDistance,
                    mechanism.RotateTime,
                    mechanism.RotateAccelTime,
                    mechanism.RotateDecelTime,
                    mechanism.ReturnDelay,
                    mechanism.PostReturnDelay);
                break;

            case EntityMotion.Pendulum pendulum:
                motionEvaluator.ConfigurePendulum(pendulum.Length, pendulum.Range, pendulum.Period);
                break;

            default:
                motionEvaluator.ConfigureNone();
                break;
        }
    }

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        ConfigureMotionEvaluator();
        motionEvaluator.Reset(ResolveArchiveContext());
    }

    public override void UpdateMovementPreview(double frames)
    {
        base.UpdateMovementPreview(frames);
        motionEvaluator.Update(frames);
    }

    public Matrix PlatLocalTranslation() => motionEvaluator.PlatLocalTranslation();

    public override Matrix PlatLocalRotation() => motionEvaluator.PlatLocalRotation();

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            if (TryBeginDriverTraversal(ref visited, out bool ownsVisited, out bool addedSelf))
            {
                try
                {
                    var driverAdapter = ResolveDriverAdapter(renderer);
                    if (driverAdapter != null)
                    {
                        return Matrix.Scaling(ScaleVector)
                            * PlatLocalRotation() * PlatLocalTranslation()
                            * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                            * Matrix.Translation(PositionVector - driver.Value.Position)
                            * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
                    }
                }
                finally
                {
                    EndDriverTraversal(visited, ownsVisited, addedSelf);
                }
            }

            if (ResolveMotion() is EntityMotion.ExtendRetract)
                return Matrix.Scaling(ScaleVector)
                    * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                    * PlatLocalTranslation();

            return Matrix.Scaling(ScaleVector)
                * PlatLocalRotation() * PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                * Matrix.Translation(PositionVector);
        }

        return world;
    }
}

public sealed class EvilHopPlatEntityRenderAdapter : EvilHopMotionEntityRenderAdapter
{
    private readonly PlatformAsset plat;
    private bool isSkyBox;
    private bool skyBoxUseY;

    public EvilHopPlatEntityRenderAdapter(
        AssetHost host,
        PlatformAsset plat,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, plat, assetRenderer, archiveContext)
    {
        this.plat = plat;
    }

    public override void ResetMovementPreview()
    {
        isSkyBox = false;
        skyBoxUseY = false;
        if (plat.Links != null)
        {
            foreach (var link in plat.Links)
            {
                if (link == null)
                    continue;

                var eventSend = (EventBFBB)unchecked((ushort)link.DestinationEvent);
                if (eventSend == EventBFBB.SetasSkydome && link.DestinationAssetId.Value == host.AssetID)
                {
                    isSkyBox = true;
                    if (IsEvilHopLinkFloatParamOne(link.Params, 1))
                        skyBoxUseY = true;
                }
            }
        }
        base.ResetMovementPreview();
    }

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            if (isSkyBox && renderer?.Camera != null)
            {
                Vector3 skyTranslation = renderer.Camera.Position;
                if (!skyBoxUseY)
                    skyTranslation.Y = plat.Position.Y;

                return base.LocalWorld(renderer, visited) * Matrix.Translation(-PositionVector) * Matrix.Translation(skyTranslation);
            }

            if (plat.Physical.PlatformType == PlatformType.MovePoint || plat.Motion is EntityMotion.MovePoint)
                return Matrix.Scaling(ScaleVector)
                    * Matrix.RotationYawPitchRoll(plat.Angle.X, plat.Angle.Y, plat.Angle.Z)
                    * PlatLocalTranslation();

            return base.LocalWorld(renderer, visited);
        }

        return world;
    }

    private static bool IsEvilHopLinkFloatParamOne(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return false;

        return parameters[index] switch
        {
            FloatParameter fp => fp.Value == 1f,
            IntParameter ip => BitConverter.Int32BitsToSingle(ip.Value) == 1f,
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                BitConverter.ToSingle(rp.Bytes.AsSpan()) == 1f,
            _ => false
        };
    }
}

public sealed class EvilHopPickupEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly PickupAsset pickup;

    public EvilHopPickupEntityRenderAdapter(
        AssetHost host,
        PickupAsset pickup,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, pickup, assetRenderer, archiveContext)
    {
        this.pickup = pickup;
    }

    protected override uint ResolveRenderModelId(SharpRenderer renderer)
    {
        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        return sceneState.TryGetPickupModel((uint)pickup.PickupHash, out uint modelId) ? modelId : 0;
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
            return false;

        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        if (!sceneState.TryGetPickupModel((uint)pickup.PickupHash, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }

    public override Matrix PlatLocalRotation() =>
        Matrix.RotationY((float)localFrameCounter * MathUtil.Pi / 60f);

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            if (TryBeginDriverTraversal(ref visited, out bool ownsVisited, out bool addedSelf))
            {
                try
                {
                    var driverAdapter = ResolveDriverAdapter(renderer);
                    if (driverAdapter != null)
                    {
                        return PlatLocalRotation() * Matrix.Scaling(ScaleVector)
                            * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                            * Matrix.Translation(PositionVector - driver.Value.Position)
                            * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
                    }
                }
                finally
                {
                    EndDriverTraversal(visited, ownsVisited, addedSelf);
                }
            }

            var modelAdapter = renderer?.Assets?.GetModelAdapter(ResolveRenderModelId(renderer));
            return (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
                * PlatLocalRotation()
                * Matrix.Scaling(ScaleVector)
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                * Matrix.Translation(PositionVector);
        }

        return world;
    }
}

public sealed class EvilHopNpcEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly NPCAsset npc;
    private Matrix detectionWorld;
    private float detectionFov;
    private bool hasDetectionVolume;

    public EvilHopNpcEntityRenderAdapter(
        AssetHost host,
        NPCAsset npc,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, npc, assetRenderer, archiveContext)
    {
        this.npc = npc;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        base.CalculateTransformation(renderer);

        hasDetectionVolume = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            PositionVector,
            npc.Angle.X,
            npc.ActivateFOV,
            npc.ActivateRadius,
            npc.DetectHeight,
            npc.DetectHeightOffset,
            out detectionWorld,
            out detectionFov);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ModelAssetId,
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);

        if (host.IsSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume)
            renderer.DrawDetectionSector(detectionWorld, detectionFov);
    }
}

public sealed class EvilHopPlayerEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopPlayerEntityRenderAdapter(
        AssetHost host,
        PlayerAsset player,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, player, assetRenderer, archiveContext)
    {
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            ModelAssetId,
            world,
            renderer?.pyramidVertices,
            fallbackScale: 1f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrPyramid(
            renderer,
            ModelAssetId,
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        if (model != null)
        {
            return PickingMath.RaycastTransformedAtomics(
                ray,
                world,
                model.vertexListG,
                model.triangleList,
                model.atomicBounds);
        }

        return RenderGeometryMath.TriangleIntersection(
            ray,
            renderer?.pyramidTriangles,
            renderer?.pyramidVertices,
            world);
    }
}

public sealed class EvilHopBoulderEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopBoulderEntityRenderAdapter(
        AssetHost host,
        BoulderAsset boulder,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, boulder, assetRenderer, archiveContext)
    {
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ModelAssetId,
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);
    }
}

public sealed class EvilHopTriggerEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly TriggerAsset trigger;
    private BoundingSphere boundingSphere;
    private Matrix pivotWorld;

    public EvilHopTriggerEntityRenderAdapter(
        AssetHost host,
        TriggerAsset trigger,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, trigger, assetRenderer, archiveContext)
    {
        this.trigger = trigger;
    }

    public override bool IsWidget => true;

    private TriggerShape ResolveTriggerShape() =>
        trigger.Kind switch
        {
            TriggerAsset.Shape.Box => TriggerShape.Box,
            TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere => TriggerShape.Sphere,
            _ => TriggerShape.Cylinder
        };

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 min = new(trigger.TriggerPosition0.X, trigger.TriggerPosition0.Y, trigger.TriggerPosition0.Z);
        Vector3 max = new(trigger.TriggerPosition1.X, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.Z);
        Vector3 pos = PositionVector;

        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            Vector3 rotatedCenter = Vector3.TransformCoordinate(
                min - pos,
                Matrix.RotationYawPitchRoll(trigger.Angle.X, trigger.Angle.Y, trigger.Angle.Z)) + pos;
            world = Matrix.Scaling(max.X * 2f) * Matrix.Translation(rotatedCenter);
        }
        else
        {
            world = EntityRenderAdapterHelpers.ComputeTriggerWorld(
                ResolveTriggerShape(),
                min,
                max,
                max.X,
                max.Y,
                pos,
                trigger.Angle.X,
                trigger.Angle.Y,
                trigger.Angle.Z);
        }

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            boundingSphere = new BoundingSphere(world.TranslationVector, trigger.TriggerPosition1.X);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
        else
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(
                trigger.Kind == TriggerAsset.Shape.Box ? renderer?.cubeVertices : renderer?.cylinderVertices,
                world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        if (trigger.Kind == TriggerAsset.Shape.Box)
            renderer.DrawCube(world, host.IsSelected, 1f);
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
        else
            renderer.DrawCylinder(world, host.IsSelected, renderer.trigColor);

        if (host.IsSelected)
            renderer.DrawCube(pivotWorld, host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;
        return false;
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        if (trigger.Kind == TriggerAsset.Shape.Box)
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            if (ray.Intersects(ref boundingSphere))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        else
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world);
        }

        return null;
    }

    public override float GetDistanceFrom(Vector3 cameraPosition)
    {
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            return Vector3.Distance(cameraPosition, boundingSphere.Center) - boundingSphere.Radius;

        return base.GetDistanceFrom(cameraPosition);
    }
}

public sealed class EvilHopUiEntityRenderAdapter : EvilHopEntityRenderAdapter, IGpuResourceOwner
{
    private readonly UIAsset ui;
    private readonly UIFontAsset uiFont;
#if DEBUG
    private ShaderResourceView image;
    private string text;
#endif

    public EvilHopUiEntityRenderAdapter(
        AssetHost host,
        UIAsset ui,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, ui, assetRenderer, archiveContext)
    {
        this.ui = ui;
    }

    public EvilHopUiEntityRenderAdapter(
        AssetHost host,
        UIFontAsset uiFont,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, uiFont, assetRenderer, archiveContext)
    {
        this.uiFont = uiFont;
    }

    public override bool IsUI => true;
    public override float UiSortZ => entity.Position.Z;
    public override bool IsUIAsset => true;

    private ushort Width => uiFont != null ? uiFont.Width : ui.Width;
    private ushort Height => uiFont != null ? uiFont.Height : ui.Height;
    private uint TextureId => uiFont != null ? uiFont.TextureId.Value : ui.TextureId.Value;
    private bool IsModelUi => uiFont == null && TextureId == 0;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (IsModelUi)
        {
            world = EntityRenderAdapterHelpers.ComputeUiWorld(
                renderer,
                ModelAssetId,
                isModelUi: true,
                ScaleVector,
                Width,
                Height,
                entity.Angle.X,
                entity.Angle.Y,
                entity.Angle.Z,
                PositionVector);
        }
        else
        {
            world = Matrix.Scaling(Width, Height, 1f)
                * Matrix.Translation(PositionVector.X, -PositionVector.Y, -PositionVector.Z);
        }

        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (IsModelUi)
            base.CreateBoundingBox(renderer);
        else
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.planeVertices, world);
    }

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (uiFont != null)
        {
            bool found = false;
            var context = ResolveArchiveContext();
            if (EntityRenderAdapterHelpers.TryResolveText(context, uiFont.TextId.Value, out var newText))
            {
                found = true;
                if (newText != text || image == null || image.IsDisposed)
                {
                    text = newText;
                    Utilities.Dispose(ref image);
                    image = TextureRenderer.CreateTextureFromBitmap(renderer.device.Device, DrawBitmapFromText(uiFont, text));
                }
            }
            if (!found)
            {
                Utilities.Dispose(ref image);
                text = null;
            }

            renderer.DrawPlaneText(world, host.IsSelected, UvAnimOffset, image);
            return;
        }
#endif
        if (IsModelUi)
            base.Draw(renderer);
        else
            renderer.DrawPlane(world, host.IsSelected, TextureId, UvAnimOffset);
    }

#if DEBUG
    private static Bitmap DrawBitmapFromText(UIFontAsset uiFont, string text)
    {
        var bmp = new Bitmap(uiFont.Width == 0 ? 1 : uiFont.Width, uiFont.Height == 0 ? 1 : uiFont.Height);
        using var g = Graphics.FromImage(bmp);
        using var font = new Font("Arial", 16);
        using var brush = new SolidBrush(System.Drawing.Color.White);
        g.DrawString(text ?? "", font, brush, new PointF(0, 0));
        return bmp;
    }
#endif

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawUi(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (IsModelUi)
            return base.GetIntersectionPosition(renderer, ray);

        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.planeTriangles, renderer?.planeVertices, world);
        return null;
    }

    public void ReleaseGpuResources()
    {
#if DEBUG
        Utilities.Dispose(ref image);
        text = null;
#endif
    }

    public void RebuildGpuResources(SharpRenderer renderer) { }
}
