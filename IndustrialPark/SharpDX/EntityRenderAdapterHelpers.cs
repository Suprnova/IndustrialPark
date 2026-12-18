using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace IndustrialPark;

internal interface IDriverEntityRenderAdapter
{
    uint AssetID { get; }
    Matrix PlatLocalRotation();
    Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited);
}

public readonly struct DriverEntityReference
{
    public uint AssetID { get; }
    public Vector3 Position { get; }
    public IndustrialPark.Assets.EntityAsset LegacyEntity { get; }
    public AssetHost EvilHopHost { get; }
    public EvilHop.Assets.EntityAsset EvilHopEntity { get; }

    public DriverEntityReference(
        uint assetID,
        Vector3 position,
        IndustrialPark.Assets.EntityAsset legacyEntity = null,
        AssetHost evilHopHost = null,
        EvilHop.Assets.EntityAsset evilHopEntity = null)
    {
        AssetID = assetID;
        Position = position;
        LegacyEntity = legacyEntity;
        EvilHopHost = evilHopHost;
        EvilHopEntity = evilHopEntity;
    }

    internal IDriverEntityRenderAdapter CreateFallbackAdapter(AssetRenderer assetRenderer, IArchiveContext archiveContext)
    {
        if (LegacyEntity != null)
        {
            var adapter = EntityRenderAdapter.Create(LegacyEntity, assetRenderer, archiveContext);
            adapter.CalculateTransformation(null);
            return adapter;
        }
        if (EvilHopHost != null && EvilHopEntity != null)
        {
            var adapter = EvilHopEntityRenderAdapter.Create(EvilHopHost, EvilHopEntity, assetRenderer, archiveContext);
            adapter.CalculateTransformation(null);
            return adapter;
        }
        return null;
    }
}

/// <summary>
/// Shared transform, bounding-box, picking, and fallback draw helpers used by both legacy
/// and EvilHop entity render adapters.
/// </summary>
public static class EntityRenderAdapterHelpers
{
    [ThreadStatic]
    private static HashSet<uint> cachedMinfVisited;

    [ThreadStatic]
    private static HashSet<uint> cachedDriverVisited;

    internal static HashSet<uint> RentMinfVisited()
    {
        var set = cachedMinfVisited;
        if (set != null)
        {
            cachedMinfVisited = null;
            return set;
        }

        return new HashSet<uint>();
    }

    internal static void ReturnMinfVisited(HashSet<uint> set)
    {
        if (set == null)
            return;

        set.Clear();
        cachedMinfVisited = set;
    }

    internal static HashSet<uint> RentDriverVisited()
    {
        var set = cachedDriverVisited;
        if (set != null)
        {
            cachedDriverVisited = null;
            return set;
        }

        return new HashSet<uint>();
    }

    internal static void ReturnDriverVisited(HashSet<uint> set)
    {
        if (set == null)
            return;

        set.Clear();
        cachedDriverVisited = set;
    }

    public static Matrix ComputeEntityWorld(
        SharpRenderer renderer,
        uint modelId,
        Vector3 scale,
        float yawRadians,
        float pitchRadians,
        float rollRadians,
        Vector3 position)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
        return (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(scale)
            * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
            * Matrix.Translation(position);
    }

    public static BoundingBox CreateEntityBoundingBox(
        SharpRenderer renderer,
        uint modelId,
        Matrix world,
        List<Vector3> fallbackVertices = null,
        float? fallbackScale = 0.5f)
    {
        var model = modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;
        if (model != null)
            return RenderGeometryMath.CreateBoundingBox(model.vertexListG, world, 1f);

        return RenderGeometryMath.CreateBoundingBox(
            fallbackVertices ?? renderer?.cubeVertices,
            world,
            fallbackScale ?? 1f);
    }

    public static Matrix ComputePickupLocalWorld(
        SharpRenderer renderer,
        uint modelId,
        Matrix localRotation,
        Vector3 scale,
        float yawRadians,
        float pitchRadians,
        float rollRadians,
        Vector3 position)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
        return (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * localRotation
            * Matrix.Scaling(scale)
            * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
            * Matrix.Translation(position);
    }

    public static Vector4 EnsureOpaqueAlpha(Vector4 color)
    {
        if (color.W == 0f)
            color.W = 1f;
        return color;
    }

    public static void DrawModelOrCube(
        SharpRenderer renderer,
        uint modelId,
        Matrix world,
        Vector4 color,
        Vector3 uvAnimOffset,
        bool isSelected,
        bool ensureOpaqueAlpha = false)
    {
        if (ensureOpaqueAlpha)
            color = EnsureOpaqueAlpha(color);

        var modelAdapter = renderer.Assets.GetModelAdapter(modelId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected);
        else
            renderer.DrawCube(world, isSelected);
    }

    public static void DrawModelOrPyramid(
        SharpRenderer renderer,
        uint modelId,
        Matrix world,
        Vector4 color,
        Vector3 uvAnimOffset,
        bool isSelected,
        bool ensureOpaqueAlpha = false)
    {
        if (ensureOpaqueAlpha)
            color = EnsureOpaqueAlpha(color);

        var modelAdapter = renderer.Assets.GetModelAdapter(modelId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected);
        else
            renderer.DrawPyramid(world, isSelected, 1f);
    }

    public static bool HasSpecialBlendMode(SharpRenderer renderer, uint modelId)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public static float? RaycastModelOrCube(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw)
    {
        if (!shouldDraw || !ray.Intersects(ref boundingBox))
            return null;

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(modelId);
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
            renderer?.cubeTriangles,
            renderer?.cubeVertices,
            world);
    }

    public static bool TryComputeNpcDetectionVolume(
        Vector3 position,
        float yawRadians,
        float fov,
        float radius,
        float height,
        float offset,
        out Matrix detectionWorld,
        out float detectionFov)
    {
        bool valid = float.IsFinite(fov) && fov > 0 &&
            float.IsFinite(radius) && radius != 0 &&
            float.IsFinite(height) && height > 0 &&
            float.IsFinite(offset) &&
            float.IsFinite(yawRadians) &&
            float.IsFinite(position.X) &&
            float.IsFinite(position.Y) &&
            float.IsFinite(position.Z);

        if (valid)
        {
            detectionFov = Math.Min(fov, 360f);
            detectionWorld = AssetNPC.DetectionVolumeWorld(position, yawRadians, radius, height, offset);
            return true;
        }

        detectionFov = 0f;
        detectionWorld = Matrix.Identity;
        return false;
    }

    public static Matrix ComputeTriggerWorld(
        TriggerShape shape,
        Vector3 min,
        Vector3 max,
        float radius,
        float height,
        Vector3 position,
        float yawRadians,
        float pitchRadians,
        float rollRadians)
    {
        if (shape == TriggerShape.Box)
        {
            Vector3 boxSize = max - min;
            Vector3 midPos = (min + max) / 2f;

            return Matrix.Scaling(boxSize)
                * Matrix.Translation(midPos)
                * Matrix.Translation(-position)
                * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
                * Matrix.Translation(position);
        }

        if (shape == TriggerShape.Sphere)
        {
            return Matrix.Scaling(radius * 2f)
                * Matrix.Translation(min)
                * Matrix.Translation(-position)
                * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
                * Matrix.Translation(position);
        }

        return Matrix.Scaling(radius * 2f, height * 2f, radius * 2f)
            * Matrix.Translation(min)
            * Matrix.Translation(-position)
            * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
            * Matrix.Translation(position);
    }

    public static BoundingSphere ComputeTriggerSphereBounds(in Matrix world, float radius, out BoundingBox boundingBox)
    {
        var sphere = new BoundingSphere(world.TranslationVector, radius);
        boundingBox = BoundingBox.FromSphere(sphere);
        return sphere;
    }

    public static Matrix ComputeUiWorld(
        SharpRenderer renderer,
        uint modelId,
        bool isModelUi,
        Vector3 scale,
        float width,
        float height,
        float yawRadians,
        float pitchRadians,
        float rollRadians,
        Vector3 position)
    {
        if (isModelUi)
        {
            var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
            Matrix world = modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity;
            return world
                * Matrix.Scaling(scale)
                * Matrix.Scaling(width, height, 1f)
                * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
                * Matrix.Translation(position.X, -position.Y, -position.Z);
        }

        return Matrix.Scaling(width, height, 1f)
            * Matrix.Translation(position.X, -position.Y, -position.Z);
    }

    public static Matrix ComputeCameraWidgetWorld(
        Vector3 left,
        Vector3 up,
        Vector3 forward,
        Vector3 position)
    {
        left.Normalize();
        up.Normalize();
        forward.Normalize();

        var rotation = new Matrix(
            left.X, left.Y, left.Z, 0,
            up.X, up.Y, up.Z, 0,
            forward.X, forward.Y, forward.Z, 0,
            0, 0, 0, 1);

        return Matrix.Translation(0f, 0f, -0.5f)
            * Matrix.Scaling(new Vector3(4f, 3f, 3f) / 8f)
            * rotation
            * Matrix.Translation(position);
    }

    public static bool TryResolveDriverEntity(IArchiveContext context, uint driverId, out DriverEntityReference driver)
    {
        driver = default;
        if (context == null || driverId == 0)
            return false;

        if (context.TryGetHost(driverId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is EvilHop.Assets.EntityAsset evilEntity)
            {
                driver = new DriverEntityReference(
                    host.AssetID,
                    new Vector3(evilEntity.Position.X, evilEntity.Position.Y, evilEntity.Position.Z),
                    evilHopHost: host,
                    evilHopEntity: evilEntity);
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is IndustrialPark.Assets.EntityAsset legacyFromHost)
            {
                driver = new DriverEntityReference(
                    legacyFromHost.assetID,
                    legacyFromHost.PositionVector,
                    legacyEntity: legacyFromHost);
                return true;
            }
        }

        if (context.TryGetAsset<IndustrialPark.Assets.EntityAsset>(driverId, out var legacyEntity) && legacyEntity != null)
        {
            driver = new DriverEntityReference(
                legacyEntity.assetID,
                legacyEntity.PositionVector,
                legacyEntity: legacyEntity);
            return true;
        }

        return false;
    }

    public static bool TryResolveSurfaceUvSpeed(IArchiveContext context, uint surfaceId, out Vector3 uvTransSpeed)
    {
        uvTransSpeed = Vector3.Zero;
        if (context == null || surfaceId == 0)
            return false;

        if (context.TryGetHost(surfaceId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is SurfaceAsset evilSurf)
            {
                if (!evilSurf.Uvfxs.IsDefaultOrEmpty && evilSurf.Uvfxs[0] != null)
                {
                    var speed = evilSurf.Uvfxs[0].TranslationSpeed;
                    uvTransSpeed = new Vector3(speed.X, speed.Y, speed.Z);
                }
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetSURF legacyFromHost)
            {
                uvTransSpeed = new Vector3(
                    legacyFromHost.zSurfUVFX.TransSpeed_X,
                    legacyFromHost.zSurfUVFX.TransSpeed_Y,
                    legacyFromHost.zSurfUVFX.TransSpeed_Z);
                return true;
            }
        }

        if (context.TryGetAsset<AssetSURF>(surfaceId, out var legacySurf) && legacySurf != null)
        {
            uvTransSpeed = new Vector3(
                legacySurf.zSurfUVFX.TransSpeed_X,
                legacySurf.zSurfUVFX.TransSpeed_Y,
                legacySurf.zSurfUVFX.TransSpeed_Z);
            return true;
        }

        return false;
    }

    public static bool TryResolveMovePointWithRadius(
        IArchiveContext context,
        uint movePointId,
        out Vector3 position,
        out float zoneRadius)
    {
        position = Vector3.Zero;
        zoneRadius = 0f;
        if (context == null || movePointId == 0)
            return false;

        var visited = new HashSet<uint>();
        return TryResolveMovePointWithRadiusCore(context, movePointId, visited, out position, out zoneRadius);
    }

    private static bool TryResolveMovePointWithRadiusCore(
        IArchiveContext context,
        uint movePointId,
        HashSet<uint> visited,
        out Vector3 position,
        out float zoneRadius)
    {
        position = Vector3.Zero;
        zoneRadius = 0f;
        if (movePointId == 0 || !visited.Add(movePointId))
            return false;

        if (context.TryGetHost(movePointId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is MovePointAsset evilMvpt)
            {
                if (evilMvpt.ZoneRadius != -1f)
                {
                    position = new Vector3(evilMvpt.Position.X, evilMvpt.Position.Y, evilMvpt.Position.Z);
                    zoneRadius = evilMvpt.ZoneRadius;
                    return true;
                }

                if (evilMvpt.SiblingIds != null)
                {
                    foreach (var siblingId in evilMvpt.SiblingIds)
                    {
                        if (TryResolveMovePointWithRadiusCore(context, siblingId.Value, visited, out position, out zoneRadius))
                            return true;
                    }
                }
                return false;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetMVPT legacyFromHost)
            {
                if (legacyFromHost.ZoneRadius != -1f)
                {
                    position = new Vector3(legacyFromHost.PositionX, legacyFromHost.PositionY, legacyFromHost.PositionZ);
                    zoneRadius = legacyFromHost.ZoneRadius;
                    return true;
                }

                if (legacyFromHost.NextMovePoints != null)
                {
                    foreach (AssetID nextId in legacyFromHost.NextMovePoints)
                    {
                        if (TryResolveMovePointWithRadiusCore(context, nextId, visited, out position, out zoneRadius))
                            return true;
                    }
                }
                return false;
            }
        }

        if (context.TryGetAsset<AssetMVPT>(movePointId, out var legacyMvpt) && legacyMvpt != null)
        {
            if (legacyMvpt.ZoneRadius != -1f)
            {
                position = new Vector3(legacyMvpt.PositionX, legacyMvpt.PositionY, legacyMvpt.PositionZ);
                zoneRadius = legacyMvpt.ZoneRadius;
                return true;
            }

            if (legacyMvpt.NextMovePoints != null)
            {
                foreach (AssetID nextId in legacyMvpt.NextMovePoints)
                {
                    if (TryResolveMovePointWithRadiusCore(context, nextId, visited, out position, out zoneRadius))
                        return true;
                }
            }
        }

        return false;
    }

    public static bool TryResolveText(IArchiveContext context, uint textId, out string text)
    {
        text = null;
        if (context == null || textId == 0)
            return false;

        if (context.TryGetHost(textId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is TextAsset evilText)
            {
                text = evilText.Text;
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetTEXT legacyFromHost)
            {
                text = legacyFromHost.Text;
                return true;
            }
        }

        if (context.TryGetAsset<AssetTEXT>(textId, out var legacyText) && legacyText != null)
        {
            text = legacyText.Text;
            return true;
        }

        return false;
    }

    internal static bool IsEvilHopLinkParamNonZero(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return false;

        return parameters[index] switch
        {
            FloatParameter fp => fp.Value != 0f,
            IntParameter ip => ip.Value != 0,
            AssetIdParameter ap => ap.Value.Value != 0,
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                (rp.Bytes[0] | rp.Bytes[1] | rp.Bytes[2] | rp.Bytes[3]) != 0,
            _ => false
        };
    }
}
