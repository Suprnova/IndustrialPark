using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Gizmos;

public sealed class GizmoPlacementCalculator
{
    private readonly IRenderContext renderContext;
    private readonly IAssetTransformAdapterFactory transformAdapterFactory;
    private readonly PositionGizmo[] positionGizmos;
    private readonly BoxTrigPositionGizmo[] triggerPositionGizmos;
    private readonly RotationGizmo[] rotationGizmos;
    private readonly ScaleGizmo[] scaleGizmos;

    private readonly List<AssetHost> selectedHosts = [];
    private readonly List<IAssetTransformAdapter> selectedTargets = [];
    private readonly List<IAssetTransformAdapter> selectedMovableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedRotatableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedScalableTargets = [];
    private readonly List<IAssetTransformAdapter> selectedCameraTargets = [];
    private readonly List<IAssetTransformAdapter> selectedBoxBoundTargets = [];

    private GizmoBase[] activeGizmos;
    private GizmoMode activeMode = GizmoMode.None;
    private int selectionVersion;
    private bool hasCachedPlacement;
    private GizmoMode cachedMode = GizmoMode.None;
    private Vector3 cachedCameraPosition;
    private int cachedSelectionVersion = -1;
    private bool cachedSortByCameraDistance = true;
    private IAssetTransformAdapter cachedScaleTarget;
    private bool cachedScaleWasBox;
    private Vector3 cachedScalePosition;
    private Matrix cachedScaleRotation;

    public IReadOnlyList<AssetHost> SelectedHosts => selectedHosts;
    public IReadOnlyList<IAssetTransformAdapter> SelectedTargets => selectedTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedMovableTargets => selectedMovableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedRotatableTargets => selectedRotatableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedScalableTargets => selectedScalableTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedCameraTargets => selectedCameraTargets;
    public IReadOnlyList<IAssetTransformAdapter> SelectedBoxBoundTargets => selectedBoxBoundTargets;

    // Legacy projection properties preserved for backward compatibility with existing callers/tests.
    public IReadOnlyList<Asset> SelectedAssets => selectedHosts.Select(h => h.LegacyAsset).Where(a => a != null).ToList();
    public IReadOnlyList<IPositionableAsset> SelectedClickableAssets => selectedHosts.Select(h => h.LegacyAsset).OfType<IPositionableAsset>().ToList();
    public IReadOnlyList<IRotatableAsset> SelectedRotatableAssets => selectedHosts.Select(h => h.LegacyAsset).OfType<IRotatableAsset>().ToList();
    public IReadOnlyList<IScalableAsset> SelectedScalableAssets => selectedHosts.Select(h => h.LegacyAsset).OfType<IScalableAsset>().ToList();
    public IReadOnlyList<AssetCAM> SelectedCameras => selectedHosts.Select(h => h.LegacyAsset).OfType<AssetCAM>().ToList();
    public IReadOnlyList<AssetVOLU> SelectedVolumes => selectedHosts.Select(h => h.LegacyAsset).OfType<AssetVOLU>().ToList();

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
        this.transformAdapterFactory = transformAdapterFactory ?? DefaultAssetTransformAdapterFactory.Instance;
        this.positionGizmos = positionGizmos;
        this.triggerPositionGizmos = triggerPositionGizmos;
        this.rotationGizmos = rotationGizmos;
        this.scaleGizmos = scaleGizmos;
    }

    public void RefreshSelectedHosts(IEnumerable<AssetHost> hosts)
    {
        selectedHosts.Clear();
        selectedTargets.Clear();
        selectedMovableTargets.Clear();
        selectedRotatableTargets.Clear();
        selectedScalableTargets.Clear();
        selectedCameraTargets.Clear();
        selectedBoxBoundTargets.Clear();
        selectionVersion++;
        hasCachedPlacement = false;
        cachedScaleTarget = null;

        if (hosts == null)
            return;

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            selectedHosts.Add(host);

            var adapter = transformAdapterFactory.CreateTransformAdapter(host);
            if (adapter == null)
                continue;

            selectedTargets.Add(adapter);

            if (adapter.CanMove)
                selectedMovableTargets.Add(adapter);
            if (adapter.CanRotate)
                selectedRotatableTargets.Add(adapter);
            if (adapter.CanScale)
                selectedScalableTargets.Add(adapter);
            if (adapter.IsCamera)
                selectedCameraTargets.Add(adapter);
            if (adapter.HasBoxBounds)
                selectedBoxBoundTargets.Add(adapter);
        }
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
        hasCachedPlacement = false;
        cachedScaleTarget = null;
    }

    public void InvalidatePlacementCache()
    {
        hasCachedPlacement = false;
        cachedScaleTarget = null;
    }

    public GizmoBase[] UpdateActiveGizmos(GizmoMode mode, Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        if (hasCachedPlacement &&
            mode == cachedMode &&
            cameraPosition == cachedCameraPosition &&
            selectionVersion == cachedSelectionVersion &&
            (mode != GizmoMode.Scale || IsScaleCacheStillValid()))
        {
            sortByCameraDistance = cachedSortByCameraDistance;
            return activeGizmos;
        }

        sortByCameraDistance = true;
        GizmoBase[] result = mode switch
        {
            GizmoMode.Position => UpdatePositionGizmos(cameraPosition),
            GizmoMode.Rotation => UpdateRotationGizmos(cameraPosition, out sortByCameraDistance),
            GizmoMode.Scale => UpdateScaleGizmos(cameraPosition),
            GizmoMode.PositionLocal => UpdatePositionLocalGizmos(cameraPosition),
            _ => null
        };

        if (result == null)
        {
            activeGizmos = null;
            activeMode = GizmoMode.None;
            IsTriggerGizmo = false;
        }
        else
        {
            activeGizmos = result;
            activeMode = mode;
            if (mode is GizmoMode.Position or GizmoMode.Rotation)
                IsTriggerGizmo = false;
        }

        cachedMode = mode;
        cachedCameraPosition = cameraPosition;
        cachedSelectionVersion = selectionVersion;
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

    private BoundingBox GetAssetBoundingBox(IAssetTransformAdapter target)
    {
        if (renderContext is SharpRenderer sr && sr.Assets != null && sr.Assets.TryGetBoundingBox(target.AssetID, out BoundingBox box))
            return box;

        return target.GetFallbackBoundingBox();
    }

    private GizmoBase[] UpdatePositionGizmos(Vector3 cameraPosition)
    {
        int movableCount = 0;
        IAssetTransformAdapter firstMovable = null;
        BoundingBox boundingBox = default;

        for (int i = 0; i < selectedMovableTargets.Count; i++)
        {
            var target = selectedMovableTargets[i];
            if (!target.CanMove)
                continue;

            if (movableCount == 0)
            {
                firstMovable = target;
                boundingBox = GetAssetBoundingBox(target);
            }
            else
            {
                boundingBox = BoundingBox.Merge(boundingBox, GetAssetBoundingBox(target));
            }
            movableCount++;
        }

        if (movableCount == 0)
            return null;

        var gizmoPosition = movableCount > 1
            ? boundingBox.Center
            : firstMovable.Position;
        float distance = Vector3.Distance(cameraPosition, gizmoPosition);

        for (int i = 0; i < positionGizmos.Length; i++)
            positionGizmos[i].SetPosition(gizmoPosition, distance, Matrix.Identity);

        return positionGizmos;
    }

    private GizmoBase[] UpdateRotationGizmos(Vector3 cameraPosition, out bool sortByCameraDistance)
    {
        sortByCameraDistance = true;
        Vector3 gizmoPosition;
        Matrix gizmoRotation;

        if (selectedCameraTargets.Count != 0)
        {
            var target = selectedCameraTargets[0];
            gizmoRotation = target.GetRotationMatrix();
            gizmoPosition = target.Position;
        }
        else
        {
            if (selectedRotatableTargets.Count == 0)
                return null;

            var target = selectedRotatableTargets[0];
            gizmoRotation = target.GetRotationMatrix();
            gizmoPosition = target.Position;
        }

        float distance = Vector3.Distance(cameraPosition, gizmoPosition);

        for (int i = 0; i < rotationGizmos.Length; i++)
            rotationGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);

        sortByCameraDistance = false;
        return rotationGizmos;
    }

    private bool IsScaleCacheStillValid()
    {
        if (cachedScaleTarget == null)
        {
            for (int i = 0; i < selectedTargets.Count; i++)
            {
                var target = selectedTargets[i];
                if (target.HasBoxBounds || target.CanScale)
                    return false;
            }
            return true;
        }

        if (cachedScaleTarget.HasBoxBounds != cachedScaleWasBox)
            return false;

        if (!cachedScaleWasBox && !cachedScaleTarget.CanScale)
            return false;

        Vector3 currentPosition = cachedScaleWasBox
            ? GetAssetBoundingBox(cachedScaleTarget).Center
            : cachedScaleTarget.GetScaleGizmoPosition();
        if (currentPosition != cachedScalePosition)
            return false;

        Matrix currentRotation = cachedScaleWasBox || cachedScaleTarget.CanRotate
            ? cachedScaleTarget.GetRotationMatrix()
            : Matrix.Identity;
        return currentRotation == cachedScaleRotation;
    }

    private GizmoBase[] UpdateScaleGizmos(Vector3 cameraPosition)
    {
        IsTriggerGizmo = false;
        cachedScaleTarget = null;
        cachedScaleWasBox = false;

        // Resolve a single consistent primary target in selection order so center
        // and rotation always belong to the same entity.
        for (int i = 0; i < selectedTargets.Count; i++)
        {
            var target = selectedTargets[i];

            if (target.HasBoxBounds)
            {
                IsTriggerGizmo = true;
                Vector3 gizmoPosition = GetAssetBoundingBox(target).Center;
                Matrix gizmoRotation = target.GetRotationMatrix();
                cachedScaleTarget = target;
                cachedScaleWasBox = true;
                cachedScalePosition = gizmoPosition;
                cachedScaleRotation = gizmoRotation;
                float distance = Vector3.Distance(cameraPosition, gizmoPosition);
                for (int g = 0; g < scaleGizmos.Length; g++)
                    scaleGizmos[g].SetPosition(gizmoPosition, distance, gizmoRotation);
                return scaleGizmos;
            }

            if (target.CanScale)
            {
                Vector3 gizmoPosition = target.GetScaleGizmoPosition();
                Matrix gizmoRotation = target.CanRotate ? target.GetRotationMatrix() : Matrix.Identity;
                cachedScaleTarget = target;
                cachedScaleWasBox = false;
                cachedScalePosition = gizmoPosition;
                cachedScaleRotation = gizmoRotation;
                float distance = Vector3.Distance(cameraPosition, gizmoPosition);
                for (int g = 0; g < scaleGizmos.Length; g++)
                    scaleGizmos[g].SetPosition(gizmoPosition, distance, gizmoRotation);
                return scaleGizmos;
            }
        }

        return null;
    }

    private GizmoBase[] UpdatePositionLocalGizmos(Vector3 cameraPosition)
    {
        IAssetTransformAdapter target = null;
        int movableCount = 0;
        for (int i = 0; i < selectedMovableTargets.Count; i++)
        {
            var candidate = selectedMovableTargets[i];
            if (!candidate.CanMove)
                continue;

            target = candidate;
            movableCount++;
            if (movableCount > 1)
                return null;
        }

        if (movableCount != 1)
            return null;

        IsTriggerGizmo = target.HasBoxBounds;
        Matrix gizmoRotation = target.GetRotationMatrix();

        if (IsTriggerGizmo)
        {
            var (min, max) = target.BoxBounds;
            Vector3 halfExtents = (max - min) / 2f;
            Vector3 center = GetAssetBoundingBox(target).Center;
            float distance = Vector3.Distance(cameraPosition, center);

            for (int i = 0; i < triggerPositionGizmos.Length; i++)
                triggerPositionGizmos[i].SetPosition(center, halfExtents, distance, gizmoRotation);
            return triggerPositionGizmos;
        }
        else
        {
            Vector3 gizmoPosition = target.Position;
            float distance = Vector3.Distance(cameraPosition, gizmoPosition);

            for (int i = 0; i < positionGizmos.Length; i++)
                positionGizmos[i].SetPosition(gizmoPosition, distance, gizmoRotation);
            return positionGizmos;
        }
    }
}
