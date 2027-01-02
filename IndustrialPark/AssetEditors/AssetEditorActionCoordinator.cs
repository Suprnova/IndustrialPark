using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilCameraAsset = EvilHop.Assets.CameraAsset;
using EvilDashTrackAsset = EvilHop.Assets.DashTrackAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilFogAsset = EvilHop.Assets.FogAsset;
using EvilGrassMeshAsset = EvilHop.Assets.GrassMeshAsset;
using EvilLightAsset = EvilHop.Assets.LightAsset;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilNavigationMeshAsset = EvilHop.Assets.NavigationMeshAsset;
using EvilScriptAsset = EvilHop.Assets.ScriptAsset;
using EvilSoundFXAsset = EvilHop.Assets.SoundFXAsset;
using EvilTeleportDynamicAsset = EvilHop.Assets.TeleportDynamicAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using EvilVolumeAsset = EvilHop.Assets.VolumeAsset;
using EvilWireframeAsset = EvilHop.Assets.WireframeAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.ArchiveEditors;

public readonly record struct JspInfoGenerationInput(
    AssetJSP_INFO TargetAsset,
    GameVersion Game,
    Platform Platform,
    IReadOnlyList<byte[]> JspData);

public readonly record struct CutsceneExportInput(
    AssetCSN TargetAsset,
    string AssetName,
    Endianness Endianness,
    CutsceneExtractionSnapshot Snapshot);

public static class AssetEditorActionCoordinator
{
    public static bool CanSetupCam(AssetHost host) =>
        host?.LegacyAsset is AssetCAM || host?.EvilHopAsset is EvilCameraAsset;

    public static bool CanSetupAddSelected(AssetHost host) =>
        EvilHopAddSelectedAdapter.CanSetupAddSelected(host);

    public static bool CanSetupScrp(AssetHost host) =>
        host?.EvilHopAsset is EvilScriptAsset;

    public static bool CanSetupWire(AssetHost host) =>
        host?.EvilHopAsset is EvilWireframeAsset;

    public static bool CanSetupFog(AssetHost host) =>
        host?.LegacyAsset is AssetFOG || host?.EvilHopAsset is EvilFogAsset;

    public static bool CanSetupCopyPasteTransformation(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
            return host.LegacyAsset is IAssetCopyPasteTransformation;

        if (host.EvilHopAsset is EvilCameraAsset or EvilVolumeAsset or EvilDashTrackAsset or EvilGrassMeshAsset or EvilNavigationMeshAsset)
            return false;

        return DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host) != null;
    }

    public static bool CanSetupBakeScaleRot(AssetHost host)
    {
        if (host == null)
            return false;

        bool isEntity = host.LegacyAsset is EntityAsset || host.EvilHopAsset is EvilEntityAsset;
        if (!isEntity)
            return false;

        return host.AssetType is not (
            AssetType.Trigger or
            AssetType.Pickup or
            AssetType.Player or
            AssetType.UI or
            AssetType.UIFont);
    }

    public static bool ApplyCameraViewPosition(AssetHost host, Vector3 position)
    {
        if (host?.LegacyAsset is AssetCAM legacyCam)
        {
            legacyCam.SetPosition(position);
            legacyCam.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilCameraAsset evilCam)
        {
            evilCam.Position = new NumVector3(position.X, position.Y, position.Z);
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    public static bool ApplyCameraViewDirection(AssetHost host, Vector3 forward, Vector3 up, Vector3 right)
    {
        if (host?.LegacyAsset is AssetCAM legacyCam)
        {
            legacyCam.SetNormalizedForward(forward);
            legacyCam.SetNormalizedUp(up);
            legacyCam.SetNormalizedLeft(right);
            legacyCam.InvokePropertyChanged(true);
            return true;
        }

        if (host?.EvilHopAsset is EvilCameraAsset evilCam)
        {
            evilCam.Forward = new NumVector3(forward.X, forward.Y, forward.Z);
            evilCam.Up = new NumVector3(up.X, up.Y, up.Z);
            evilCam.Left = new NumVector3(-right.X, -right.Y, -right.Z);
            host.NotifyAssetChanged(true);
            return true;
        }

        return false;
    }

    public static string GetAddSelectedItemsText(AssetHost host) =>
        EvilHopAddSelectedAdapter.GetItemsText(host);

    public static List<uint> GetAddSelectedItems(AssetHost host) =>
        EvilHopAddSelectedAdapter.GetItems(host);

    public static bool AddSelectedItemsToHost(AssetHost host, IEnumerable<uint> selectedIds) =>
        EvilHopAddSelectedAdapter.AddItems(host, selectedIds);

    public static AssetTransformation GetHostTransformation(AssetHost host)
    {
        if (host == null)
            return null;

        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
            return legacy.GetTransformation();

        if (host.EvilHopAsset is EvilTriggerAsset trig)
        {
            if (trig.Kind == EvilTriggerAsset.Shape.Box)
            {
                AssetServices.NotifyWarning("Cannot copy transformation for box triggers");
                return null;
            }

            var trigTransformation = new AssetTransformation
            {
                _positionX = trig.TriggerPosition0.X,
                _positionY = trig.TriggerPosition0.Y,
                _positionZ = trig.TriggerPosition0.Z,
                _scaleX = trig.TriggerPosition1.X,
                _scaleY = trig.TriggerPosition1.X,
                _scaleZ = trig.TriggerPosition1.X,
                _scaleSingle = trig.TriggerPosition1.X,
                _scaleSfxMin = trig.TriggerPosition1.X,
                _scaleSfxMax = trig.TriggerPosition1.X,
            };

            if (trig.Kind == EvilTriggerAsset.Shape.Cylinder)
                trigTransformation._scaleSfxMax = trig.TriggerPosition1.Y;

            return trigTransformation;
        }

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null)
            return null;

        var pos = adapter.Position;
        var transformation = new AssetTransformation
        {
            _positionX = pos.X,
            _positionY = pos.Y,
            _positionZ = pos.Z,
        };

        if (adapter.CanRotate)
        {
            var eulerDeg = adapter.RotationEulerDegrees;
            transformation._yaw = MathUtil.DegreesToRadians(eulerDeg.X);
            transformation._pitch = MathUtil.DegreesToRadians(eulerDeg.Y);
            transformation._roll = MathUtil.DegreesToRadians(eulerDeg.Z);
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            transformation._scaleSingle = sfx.InnerRadius;
            transformation._scaleSfxMin = sfx.InnerRadius;
            transformation._scaleSfxMax = sfx.OuterRadius;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            transformation._scaleSingle = mvpt.ArenaRadius;
        }
        else if (host.EvilHopAsset is EvilLightAsset lite)
        {
            transformation._scaleX = lite.Radius;
            transformation._scaleY = lite.Radius;
            transformation._scaleZ = lite.Radius;
            transformation._scaleSingle = lite.Radius;
            transformation._scaleSfxMin = lite.Radius;
            transformation._scaleSfxMax = lite.Radius;
        }
        else if (adapter.CanScale)
        {
            var scale = adapter.Scale;
            transformation._scaleX = scale.X;
            transformation._scaleY = scale.Y;
            transformation._scaleZ = scale.Z;
        }

        return transformation;
    }

    public static bool SetHostTransformation(AssetHost host, AssetTransformation transformation)
    {
        if (host == null || transformation == null)
            return false;

        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
        {
            legacy.SetTransformation(transformation);
            ((Asset)legacy).InvokePropertyChanged(true);
            return true;
        }

        if (host.EvilHopAsset is EvilTriggerAsset trig)
        {
            if (trig.Kind == EvilTriggerAsset.Shape.Box)
            {
                AssetServices.NotifyWarning("Cannot paste transformation for box triggers");
                return false;
            }

            var trigPos = new NumVector3(transformation._positionX, transformation._positionY, transformation._positionZ);
            trig.Position = trigPos;
            trig.TriggerPosition0 = trigPos;
            float maxY = trig.Kind == EvilTriggerAsset.Shape.Cylinder
                ? transformation._scaleSfxMax
                : trig.TriggerPosition1.Y;
            trig.TriggerPosition1 = new NumVector3(transformation._scaleSingle, maxY, trig.TriggerPosition1.Z);

            host.NotifyAssetChanged(true);
            return true;
        }

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
        if (adapter == null)
            return false;

        adapter.Position = new Vector3(transformation._positionX, transformation._positionY, transformation._positionZ);

        if (adapter.CanRotate)
        {
            adapter.RotationEulerDegrees = new Vector3(
                MathUtil.RadiansToDegrees(transformation._yaw),
                MathUtil.RadiansToDegrees(transformation._pitch),
                MathUtil.RadiansToDegrees(transformation._roll));
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            sfx.InnerRadius = transformation._scaleSfxMin;
            sfx.OuterRadius = transformation._scaleSfxMax;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            mvpt.ArenaRadius = transformation._scaleSingle;
        }
        else if (host.EvilHopAsset is EvilLightAsset lite)
        {
            lite.Radius = transformation._scaleSingle;
        }
        else if (adapter.CanScale && host.AssetType != AssetType.Player && host.AssetType != AssetType.Pickup)
        {
            adapter.Scale = new Vector3(transformation._scaleX, transformation._scaleY, transformation._scaleZ);
        }

        host.NotifyAssetChanged(true);
        if (host.IsEvilHopBacked &&
            host.EvilHopAsset is EvilTeleportDynamicAsset teleport &&
            EvilHopHostLookups.TryGetMarkerHost(host, teleport.MarkerId.Value, out AssetHost markerHost))
        {
            markerHost.NotifyAssetChanged(true);
        }
        return true;
    }

    private static bool TryBeginBakeTransactionScope(
        AssetHost entityHost,
        uint modelAssetId,
        bool isRotation,
        IArchiveHost archiveHost,
        out IDisposable transactionScope)
    {
        transactionScope = null;
        var effectiveHost = archiveHost ?? ArchiveHostDefaults.Current;
        var undoHost = effectiveHost?.Undo;
        if (undoHost == null)
            return true;

        object entityOwner = undoHost.GetTransactionOwner(entityHost);
        if (entityOwner is ArchiveEditor entityEditor && entityEditor.IsBusyOrClosing)
            return false;

        object modelOwner = null;
        bool resolvedModelArchive = isRotation
            ? ArchiveModelBakeService.TryResolveBakeRotationTargetArchive(modelAssetId, effectiveHost, out Archive modelArchive)
            : ArchiveModelBakeService.TryResolveBakeScaleTargetArchive(modelAssetId, effectiveHost, out modelArchive);

        if (resolvedModelArchive && modelArchive != null)
        {
            modelOwner = undoHost.GetTransactionOwner(modelArchive);
            if (modelOwner is ArchiveEditor modelEditor && modelEditor.IsBusyOrClosing)
                return false;
        }

        var owners = new List<object>(2);
        if (entityOwner != null)
            owners.Add(entityOwner);
        if (modelOwner != null && !ReferenceEquals(modelOwner, entityOwner))
            owners.Add(modelOwner);

        if (owners.Count > 0)
            transactionScope = undoHost.BeginMultiArchiveTransactionScope(owners);

        return true;
    }

    public static bool ApplyHostBakeRotation(AssetHost host, IArchiveHost archiveHost = null)
    {
        if (host?.LegacyAsset is EntityAsset legacyEntity)
        {
            if (!TryBeginBakeTransactionScope(host, legacyEntity.Model, isRotation: true, archiveHost, out var txScope))
                return false;

            using (txScope)
            {
                legacyEntity.ApplyBakeRotation();
                legacyEntity.InvokePropertyChanged(txScope == null);
            }
            return true;
        }

        if (host?.EvilHopAsset is EvilEntityAsset evilEntity)
        {
            uint currentModel = evilEntity.Physical.ModelId.Value;
            if (!TryBeginBakeTransactionScope(host, currentModel, isRotation: true, archiveHost, out var txScope))
                return false;

            using (txScope)
            {
                uint newValue = ArchiveModelTransformer.ApplyBakeRotation(
                    currentModel,
                    evilEntity.Angle.X,
                    evilEntity.Angle.Y,
                    evilEntity.Angle.Z,
                    archiveHost);
                if (newValue != currentModel)
                {
                    evilEntity.Physical.ModelId = new EvilAssetId(newValue);
                    evilEntity.Angle = NumVector3.Zero;
                }
                host.NotifyAssetChanged(txScope == null);
            }
            return true;
        }

        return false;
    }

    public static bool ApplyHostBakeScale(AssetHost host, IArchiveHost archiveHost = null)
    {
        if (host?.LegacyAsset is EntityAsset legacyEntity)
        {
            if (!TryBeginBakeTransactionScope(host, legacyEntity.Model, isRotation: false, archiveHost, out var txScope))
                return false;

            using (txScope)
            {
                legacyEntity.ApplyBakeScale();
                legacyEntity.InvokePropertyChanged(txScope == null);
            }
            return true;
        }

        if (host?.EvilHopAsset is EvilEntityAsset evilEntity)
        {
            uint currentModel = evilEntity.Physical.ModelId.Value;
            if (!TryBeginBakeTransactionScope(host, currentModel, isRotation: false, archiveHost, out var txScope))
                return false;

            using (txScope)
            {
                uint newValue = ArchiveModelTransformer.ApplyBakeScale(
                    host.AssetName,
                    currentModel,
                    new Vector3(evilEntity.Scale.X, evilEntity.Scale.Y, evilEntity.Scale.Z),
                    archiveHost);
                if (newValue != currentModel)
                {
                    evilEntity.Physical.ModelId = new EvilAssetId(newValue);
                    evilEntity.Scale = NumVector3.One;
                }
                host.NotifyAssetChanged(txScope == null);
            }
            return true;
        }

        return false;
    }

    public static bool TryCreateFogPreviewState(AssetHost host, out SceneFogState state)
    {
        if (host?.EvilHopAsset is EvilFogAsset evilFog)
        {
            state = EvilHopFogSceneDescriptor.CreateState(host.AssetID, evilFog);
            return true;
        }

        if (host?.LegacyAsset is AssetFOG legacyFog)
        {
            state = SceneFogState.FromLegacy(legacyFog);
            return true;
        }

        state = default;
        return false;
    }

    public static bool TryCreateFogPreviewState(Asset legacyAsset, out SceneFogState state)
    {
        if (legacyAsset is AssetFOG legacyFog)
        {
            state = SceneFogState.FromLegacy(legacyFog);
            return true;
        }

        state = default;
        return false;
    }

    public static bool TryPrepareJspInfoGeneration(
        Func<AssetJSP_INFO> getCurrentAsset,
        Func<GameVersion> getGame,
        Func<Platform> getPlatform,
        Func<IEnumerable<Asset>> getArchiveAssets,
        out JspInfoGenerationInput input,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getCurrentAsset);
        ArgumentNullException.ThrowIfNull(getGame);
        ArgumentNullException.ThrowIfNull(getPlatform);
        ArgumentNullException.ThrowIfNull(getArchiveAssets);

        try
        {
            var currentAsset = getCurrentAsset() ?? throw new InvalidOperationException("Current asset is not a JSPInfo asset.");
            var game = getGame();
            var platform = getPlatform();
            var jspIds = currentAsset.JSP_AssetIDs;
            var archiveAssets = getArchiveAssets() ?? Array.Empty<Asset>();
            var jspData = jspIds == null
                ? Array.Empty<byte[]>()
                : archiveAssets
                    .OfType<AssetJSP>()
                    .Where(a => jspIds.Contains(a.assetID))
                    .Select(a => a.Data?.ToArray())
                    .ToArray();

            input = new JspInfoGenerationInput(currentAsset, game, platform, jspData);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            input = default;
            error = ex;
            return false;
        }
    }

    public static bool TryPrepareCutsceneExport(
        Func<AssetCSN> getCurrentAsset,
        Func<Platform?> getPlatform,
        out CutsceneExportInput input,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getCurrentAsset);
        ArgumentNullException.ThrowIfNull(getPlatform);

        try
        {
            var currentAsset = getCurrentAsset() ?? throw new InvalidOperationException("Current asset is not a cutscene asset.");
            var platform = getPlatform() ?? throw new InvalidOperationException("Archive platform is not available.");
            var endianness = platform.Endianness();
            var snapshot = currentAsset.CaptureExtractionSnapshot(endianness);

            input = new CutsceneExportInput(currentAsset, currentAsset.assetName ?? string.Empty, endianness, snapshot);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            input = default;
            error = ex;
            return false;
        }
    }

    public static bool TryCopyHostTransformation(
        AssetHost host,
        Action<string> setClipboardText,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(setClipboardText);

        error = null;
        if (host == null)
            return false;

        try
        {
            if (GetHostTransformation(host) is not AssetTransformation transformation)
                return false;

            setClipboardText(JsonConvert.SerializeObject(transformation));
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    public static bool TryPasteHostTransformation(
        AssetHost host,
        Func<string> getClipboardText,
        out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getClipboardText);

        error = null;
        if (host == null)
            return false;

        try
        {
            string text = getClipboardText();
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("no transformation found");

            AssetTransformation transformation = JsonConvert.DeserializeObject<AssetTransformation>(text)
                ?? throw new InvalidOperationException("no transformation found");

            return SetHostTransformation(host, transformation);
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    public static string FormatPasteTransformationError(string errorMessage) =>
        $"There was an error pasting the transformation from clipboard: {errorMessage}. Are you sure you have a transformation copied?";
}
