using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public enum TriggerShape
{
    Box = 0,
    Sphere = 1,
    Cylinder = 2
}

/// <summary>
/// Shared transform, bounding-box, picking, and fallback draw helpers used by
/// EvilHop entity render adapters.
/// </summary>
public static partial class EntityRenderAdapterHelpers
{
    public static bool MovementPreview { get; set; }

    public static Matrix PremultiplyModelTransform(IModelResourceAdapter modelAdapter, in Matrix entityWorld) =>
        modelAdapter != null ? modelAdapter.TransformMatrix * entityWorld : entityWorld;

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
        Matrix entityWorld = Matrix.Scaling(scale)
            * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
            * Matrix.Translation(position);
        return PremultiplyModelTransform(modelAdapter, in entityWorld);
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static bool IsFiniteMatrix(in Matrix m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14) &&
        float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24) &&
        float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34) &&
        float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);

    internal static bool TryTransformLocalBoundingBox(in BoundingBox localBox, in Matrix world, out BoundingBox worldBox)
    {
        if (!IsFinite(localBox.Minimum) || !IsFinite(localBox.Maximum) || !IsFiniteMatrix(in world))
        {
            worldBox = default;
            return false;
        }

        if (localBox.Minimum == localBox.Maximum)
        {
            Vector3 transformed = Vector3.TransformCoordinate(localBox.Minimum, world);
            if (!IsFinite(transformed))
            {
                worldBox = default;
                return false;
            }

            worldBox = new BoundingBox(transformed, transformed);
            return true;
        }

        worldBox = BoundingBoxMath.TransformBoundingBox(in localBox, in world);
        return PickingMath.IsValidBoundingBox(in worldBox);
    }

    internal static bool TryTransformModelBoundingBox(RenderWareModelFile model, in Matrix world, out BoundingBox worldBox)
    {
        if (model == null || !model.TryComputeBoundingBox(out BoundingBox localBox))
        {
            worldBox = default;
            return false;
        }

        return TryTransformLocalBoundingBox(in localBox, in world, out worldBox);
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
            return TryTransformModelBoundingBox(model, in world, out BoundingBox worldBox) ? worldBox : default;

        if (!IsFiniteMatrix(in world))
            return default;

        return RenderGeometryMath.CreateBoundingBox(
            fallbackVertices ?? renderer?.cubeVertices,
            world,
            fallbackScale ?? 1f);
    }

    public static BoundingBox CreateEntityLocalBoundingBox(
        SharpRenderer renderer,
        uint modelId,
        List<Vector3> fallbackVertices = null,
        float? fallbackScale = 0.5f)
    {
        var model = modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;
        if (model != null)
            return model.ComputeBoundingBox();

        return CreateFallbackLocalBoundingBox(fallbackVertices ?? renderer?.cubeVertices, fallbackScale ?? 1f);
    }

    public static void CreateEntityBoundingBoxes(
        SharpRenderer renderer,
        uint modelId,
        Matrix world,
        out BoundingBox worldBox,
        out BoundingBox localBox,
        List<Vector3> fallbackVertices = null,
        float? fallbackScale = 0.5f)
    {
        var model = modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;
        if (model != null)
        {
            if (model.TryComputeBoundingBox(out localBox))
                TryTransformLocalBoundingBox(in localBox, in world, out worldBox);
            else
                worldBox = default;
            return;
        }

        var vertices = fallbackVertices ?? renderer?.cubeVertices;
        float scale = fallbackScale ?? 1f;
        localBox = CreateFallbackLocalBoundingBox(vertices, scale);
        worldBox = IsFiniteMatrix(in world)
            ? RenderGeometryMath.CreateBoundingBox(vertices, world, scale)
            : default;
    }

    private static BoundingBox CreateFallbackLocalBoundingBox(List<Vector3> vertices, float scale)
    {
        if (vertices == null || vertices.Count == 0)
            return default;

        BoundingBox localBox = BoundingBoxMath.ComputeBoundingBox(vertices, 0, vertices.Count, out bool hasGeometry);
        if (!hasGeometry)
            return default;

        if (scale == 1f)
            return localBox;

        Vector3 min = localBox.Minimum * scale;
        Vector3 max = localBox.Maximum * scale;
        return new BoundingBox(Vector3.Min(min, max), Vector3.Max(min, max));
    }

    public static Matrix ComputePickupLocalWorld(
        SharpRenderer renderer,
        uint modelId,
        Matrix localRotation,
        Vector3 scale,
        float yawRadians,
        float pitchRadians,
        float rollRadians,
        Vector3 position) =>
        ComputePickupLocalWorld(
            renderer?.Assets?.GetModelAdapter(modelId),
            localRotation,
            scale,
            yawRadians,
            pitchRadians,
            rollRadians,
            position);

    public static Matrix ComputePickupLocalWorld(
        IModelResourceAdapter modelAdapter,
        Matrix localRotation,
        Vector3 scale,
        float yawRadians,
        float pitchRadians,
        float rollRadians,
        Vector3 position)
    {
        Matrix entityWorld = localRotation
            * Matrix.Scaling(scale)
            * Matrix.RotationYawPitchRoll(yawRadians, pitchRadians, rollRadians)
            * Matrix.Translation(position);
        return PremultiplyModelTransform(modelAdapter, in entityWorld);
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
        bool ensureOpaqueAlpha = false) =>
        DrawModelOrCube(
            renderer,
            renderer?.Assets?.GetModelAdapter(modelId),
            world,
            color,
            uvAnimOffset,
            isSelected,
            ensureOpaqueAlpha);

    public static void DrawModelOrCube(
        SharpRenderer renderer,
        IModelResourceAdapter modelAdapter,
        Matrix world,
        Vector4 color,
        Vector3 uvAnimOffset,
        bool isSelected,
        bool ensureOpaqueAlpha = false)
    {
        if (ensureOpaqueAlpha)
            color = EnsureOpaqueAlpha(color);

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
        bool ensureOpaqueAlpha = false) =>
        DrawModelOrPyramid(
            renderer,
            renderer?.Assets?.GetModelAdapter(modelId),
            world,
            color,
            uvAnimOffset,
            isSelected,
            ensureOpaqueAlpha);

    public static void DrawModelOrPyramid(
        SharpRenderer renderer,
        IModelResourceAdapter modelAdapter,
        Matrix world,
        Vector4 color,
        Vector3 uvAnimOffset,
        bool isSelected,
        bool ensureOpaqueAlpha = false)
    {
        if (ensureOpaqueAlpha)
            color = EnsureOpaqueAlpha(color);

        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, color, uvAnimOffset, isSelected);
        else
            renderer.DrawPyramid(world, isSelected, 1f);
    }

    public static bool HasSpecialBlendMode(SharpRenderer renderer, uint modelId) =>
        HasSpecialBlendMode(renderer, renderer?.Assets?.GetModelAdapter(modelId));

    public static bool HasSpecialBlendMode(SharpRenderer renderer, IModelResourceAdapter modelAdapter) =>
        modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);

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
            detectionWorld = DetectionVolumeWorld(position, yawRadians, radius, height, offset);
            return true;
        }

        detectionFov = 0f;
        detectionWorld = Matrix.Identity;
        return false;
    }

    internal static Matrix DetectionVolumeWorld(Vector3 position, float yaw, float radius, float height, float offset) =>
        Matrix.Scaling(Math.Abs(radius), height, Math.Abs(radius))
        * Matrix.RotationY(yaw)
        * Matrix.Translation(position + new Vector3(0, offset, 0));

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
}
