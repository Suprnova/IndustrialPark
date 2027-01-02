using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilCameraAsset = EvilHop.Assets.CameraAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilFogAsset = EvilHop.Assets.FogAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.AssetEditors;

public static class AssetEditorSceneActions
{
    public static bool ApplyCameraViewPosition(AssetHost host, Vector3 position)
    {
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

    public static bool TryCreateFogPreviewState(AssetHost host, out SceneFogState state)
    {
        if (host?.EvilHopAsset is EvilFogAsset evilFog)
        {
            state = EvilHopFogSceneDescriptor.CreateState(host.AssetID, evilFog);
            return true;
        }

        state = default;
        return false;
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
}
