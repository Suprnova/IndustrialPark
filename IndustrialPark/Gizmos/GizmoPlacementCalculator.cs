using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

public sealed class GizmoPlacementCalculator
{
    private readonly IRenderContext renderContext;
    private readonly GizmoSelectionState selectionState;
    private readonly PositionGizmoPlacementStrategy positionStrategy;
    private readonly RotationGizmoPlacementStrategy rotationStrategy;
    private readonly ScaleGizmoPlacementStrategy scaleStrategy;
    private readonly PositionLocalGizmoPlacementStrategy positionLocalStrategy;
    private readonly Func<IAssetTransformAdapter, BoundingBox> getAssetBoundingBox;

    private GizmoBase[] activeGizmos;
    private GizmoMode activeMode = GizmoMode.None;
    private bool hasCachedPlacement;
    private GizmoMode cachedMode = GizmoMode.None;
    private Vector3 cachedCameraPosition;
    private int cachedSelectionVersion = -1;
    private bool cachedSortByCameraDistance = true;

    public IReadOnlyList<AssetHost> SelectedHosts => selectionState.SelectedHosts;
    public IReadOnlyList<IAssetTransformAdapter> SelectedTargets => selectionState.SelectedTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedMovableTargets => selectionState.SelectedMovableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedRotatableTargets => selectionState.SelectedRotatableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedScalableTargets => selectionState.SelectedScalableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedCameraTargets => selectionState.SelectedCameraTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedBoxBoundTargets => selectionState.SelectedBoxBoundTargets;

    // Legacy projection properties preserved for backward compatibility with existing callers/tests.
    public IReadOnlyList<Asset> SelectedAssets => selectionState.SelectedAssets;
    public IReadOnlyList<IPositionableAsset> SelectedClickableAssets => selectionState.SelectedClickableAssets;
    public IReadOnlyList<IRotatableAsset> SelectedRotatableAssets => selectionState.SelectedRotatableAssets;
    public IReadOnlyList<IScalableAsset> SelectedScalableAssets => selectionState.SelectedScalableAssets;
    public IReadOnlyList<AssetCAM> SelectedCameras => selectionState.SelectedCameras;
    public IReadOnlyList<AssetVOLU> SelectedVolumes => selectionState.SelectedVolumes;

    public bool IsTriggerGizmo { get; private set; }

    public GizmoPlacementCalculator(
        IRenderContext renderContext = null,
        IAssetTransformAdapterFactory transformAdapterFactory = null)
        : this(
            [
                new PositionGizmo(GizmoType.X, renderContext),
                new PositionGizmo(GizmoType.Y, renderContext),
                new PositionGizmo(GizmoType.Z, renderContext)
            ],
            [
                new BoxTrigPositionGizmo(GizmoType.X, renderContext),
                new BoxTrigPositionGizmo(GizmoType.Y, renderContext),
                new BoxTrigPositionGizmo(GizmoType.Z, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinX, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinY, renderContext),
                new BoxTrigPositionGizmo(GizmoType.MinZ, renderContext)
            ],
            [
                new RotationGizmo(GizmoType.Yaw, renderContext),
                new RotationGizmo(GizmoType.Pitch, renderContext),
                new RotationGizmo(GizmoType.Roll, renderContext)
            ],
            [
                new ScaleGizmo(GizmoType.ScaleX, renderContext),
                new ScaleGizmo(GizmoType.ScaleY, renderContext),
                new ScaleGizmo(GizmoType.ScaleZ, renderContext),
                new ScaleGizmo(GizmoType.ScaleAll, renderContext)
            ],
            renderContext,
            transformAdapterFactory)
    {
    }

    public GizmoPlacementCalculator(
        PositionGizmo[] positionGizmos,
        BoxTrigPositionGizmo[] triggerPositionGizmos,
        RotationGizmo[] rotationGizmos,
        ScaleGizmo[] scaleGizmos,
        IRenderContext renderContext = null,
        IAssetTransformAdapterFactory transformAdapterFactory = null)
    {
        this.renderContext = renderContext;
        selectionState = new GizmoSelectionState(transformAdapterFactory);
        positionStrategy = new PositionGizmoPlacementStrategy(positionGizmos);
        rotationStrategy = new RotationGizmoPlacementStrategy(rotationGizmos);
        scaleStrategy = new ScaleGizmoPlacementStrategy(scaleGizmos);
        positionLocalStrategy = new PositionLocalGizmoPlacementStrategy(positionGizmos, triggerPositionGizmos);
        getAssetBoundingBox = GetAssetBoundingBox;
    }

    public void RefreshSelectedHosts(IEnumerable<AssetHost> hosts)
    {
        selectionState.RefreshSelectedHosts(hosts);
        ResetPlacementCache();
    }

    public void RefreshSelectedAssets(IEnumerable<Asset> assets)
    {
        if (assets == null)
        {
            RefreshSelectedHosts(null);
            return;
        }

        RefreshSelectedHosts(assets
            .Where(a => a != null)
            .Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment)));
    }

    public void ClearActiveGizmos()
    {
        activeGizmos = null;
        activeMode = GizmoMode.None;
        IsTriggerGizmo = false;
        ResetPlacementCache();
    }

    public void InvalidatePlacementCache()
    {
        selectionState.RefreshTargetCapabilities();
        ResetPlacementCache();
    }

    public void InvalidatePlacementTransform()
    {
        ResetPlacementCache();
    }

    private void ResetPlacementCache()
    {
        hasCachedPlacement = false;
        positionStrategy.ResetCache();
        rotationStrategy.ResetCache();
        scaleStrategy.ResetCache();
        positionLocalStrategy.ResetCache();
    }

    public GizmoBase[] UpdateActiveGizmos(GizmoMode mode, Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        IGizmoPlacementStrategy strategy = GetStrategy(mode);

        if (hasCachedPlacement &&
            mode == cachedMode &&
            selectionState.SelectionVersion == cachedSelectionVersion &&
            (strategy == null || strategy.IsCacheValid(selectionState)))
        {
            if (cameraPosition != cachedCameraPosition)
            {
                if (activeGizmos != null)
                    strategy?.UpdateCameraPosition(cameraPosition);

                cachedCameraPosition = cameraPosition;
            }

            sortByCameraDistance = cachedSortByCameraDistance;
            return activeGizmos;
        }

        GizmoPlacementResult result = strategy != null
            ? strategy.ComputePlacement(selectionState, cameraPosition, getAssetBoundingBox)
            : new GizmoPlacementResult(null, SortByCameraDistance: true, IsTriggerGizmo: false);

        sortByCameraDistance = result.SortByCameraDistance;

        if (result.ActiveGizmos == null)
        {
            activeGizmos = null;
            activeMode = GizmoMode.None;
            IsTriggerGizmo = false;
        }
        else
        {
            activeGizmos = result.ActiveGizmos;
            activeMode = mode;
            IsTriggerGizmo = result.IsTriggerGizmo;
        }

        cachedMode = mode;
        cachedCameraPosition = cameraPosition;
        cachedSelectionVersion = selectionState.SelectionVersion;
        cachedSortByCameraDistance = sortByCameraDistance;
        hasCachedPlacement = true;

        return activeGizmos;
    }

    public GizmoBase[] GetSelectableGizmos(GizmoMode mode)
    {
        if (activeGizmos == null || activeMode != mode)
            return [];

        return activeGizmos;
    }

    public static GizmoBase GetIntersectedGizmo(GizmoBase[] gizmos, Ray ray)
    {
        if (gizmos == null)
            return null;

        GizmoBase result = null;
        float dist = float.PositiveInfinity;
        for (int i = 0; i < gizmos.Length; i++)
        {
            var gizmo = gizmos[i];
            float? distance = gizmo.IntersectsWith(ray);
            if (distance != null && distance < dist)
            {
                dist = distance.Value;
                result = gizmo;
            }
        }
        return result;
    }

    public static Matrix GetRotationMatrix(float yaw, float pitch, float roll) =>
        Matrix.RotationYawPitchRoll(
            MathUtil.DegreesToRadians(yaw),
            MathUtil.DegreesToRadians(pitch),
            MathUtil.DegreesToRadians(roll));

    private IGizmoPlacementStrategy GetStrategy(GizmoMode mode) => mode switch
    {
        GizmoMode.Position => positionStrategy,
        GizmoMode.Rotation => rotationStrategy,
        GizmoMode.Scale => scaleStrategy,
        GizmoMode.PositionLocal => positionLocalStrategy,
        _ => null
    };

    private BoundingBox GetAssetBoundingBox(IAssetTransformAdapter target)
    {
        if (renderContext is SharpRenderer sr && sr.Assets != null && sr.Assets.TryGetBoundingBox(target.AssetID, out BoundingBox box))
            return box;

        return target.GetFallbackBoundingBox();
    }
}
