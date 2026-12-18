using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public static class AssetTransformer
{
    public static void SetAssetPositionsPreserveRelative(IEnumerable<IPositionableAsset> assets, Vector3 position)
    {
        if (assets == null || !assets.Any())
            return;

        assets = assets.ToList();

        Vector3 center = Vector3.Zero;

        foreach (var ca in assets)
            center += new Vector3(ca.PositionX, ca.PositionY, ca.PositionZ);
        
        center /= assets.Count();

        if (assets.Count() > 1 && Vector3.Distance(center, Vector3.Zero) < 0.001f)
            center = Vector3.Zero;

        foreach (var ca in assets)
        {
            Vector3 groupDelta = (assets.Count() == 1) ? Vector3.Zero : (new Vector3(ca.PositionX, ca.PositionY, ca.PositionZ) - center);

            ca.PositionX = position.X + groupDelta.X;
            ca.PositionY = position.Y + groupDelta.Y;
            ca.PositionZ = position.Z + groupDelta.Z;

            if (ca is AssetTRIG trig)
            {
                Vector3 trigDelta = position - new Vector3(ca.PositionX, ca.PositionY, ca.PositionZ);
                if (trig.Shape == TriggerShape.Box)
                {
                    trig.SetPositions(
                        trig.MinimumX + trigDelta.X + groupDelta.X,
                        trig.MinimumY + trigDelta.Y + groupDelta.Y,
                        trig.MinimumZ + trigDelta.Z + groupDelta.Z,
                        trig.MaximumX + trigDelta.X + groupDelta.X,
                        trig.MaximumY + trigDelta.Y + groupDelta.Y,
                        trig.MaximumZ + trigDelta.Z + groupDelta.Z);
                }
                else
                {
                    trig.MinimumX = position.X + groupDelta.X;
                    trig.MinimumY = position.Y + groupDelta.Y;
                    trig.MinimumZ = position.Z + groupDelta.Z;
                }
            }
            else if (ca is AssetVOLU volu && volu.VolumeShape is VolumeBox box)
            {
                Vector3 trigDelta = position - new Vector3(ca.PositionX, ca.PositionY, ca.PositionZ);
                box.SetPositions(
                    box.MinimumX + trigDelta.X + groupDelta.X,
                    box.MinimumY + trigDelta.Y + groupDelta.Y,
                    box.MinimumZ + trigDelta.Z + groupDelta.Z,
                    box.MaximumX + trigDelta.X + groupDelta.X,
                    box.MaximumY + trigDelta.Y + groupDelta.Y,
                    box.MaximumZ + trigDelta.Z + groupDelta.Z);
            }
        }
    }

    public static void SetAssetPositionsPreserveRelative(IEnumerable<AssetHost> hosts, Vector3 position)
    {
        if (hosts == null)
            return;

        var adapters = new List<IAssetTransformAdapter>();
        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
                adapters.Add(adapter);
        }

        if (adapters.Count == 0)
            return;

        Vector3 center = Vector3.Zero;
        foreach (var adapter in adapters)
            center += adapter.Position;

        center /= adapters.Count;

        if (adapters.Count > 1 && Vector3.Distance(center, Vector3.Zero) < 0.001f)
            center = Vector3.Zero;

        foreach (var adapter in adapters)
        {
            Vector3 oldPos = adapter.Position;
            Vector3 groupDelta = adapters.Count == 1 ? Vector3.Zero : (oldPos - center);
            Vector3 newPos = position + groupDelta;
            Vector3 moveDelta = newPos - oldPos;
            var oldBoxBounds = adapter.HasBoxBounds ? adapter.BoxBounds : default;

            adapter.Position = newPos;

            if (adapter.HasBoxBounds)
            {
                var (min, max) = oldBoxBounds;
                adapter.SetBoxAxisBounds(GizmoType.X, min.X + moveDelta.X, max.X + moveDelta.X);
                adapter.SetBoxAxisBounds(GizmoType.Y, min.Y + moveDelta.Y, max.Y + moveDelta.Y);
                adapter.SetBoxAxisBounds(GizmoType.Z, min.Z + moveDelta.Z, max.Z + moveDelta.Z);
            }
            else if (adapter.SyncTriggerMinimumWithPosition)
            {
                adapter.SetTriggerMinimum(newPos);
            }
        }
    }

    public static void DropAssets(IRaycastProvider raycastProvider, IUndoTransactionHost undoHost, IEnumerable<AssetHost> hosts)
    {
        if (hosts == null)
            return;

        var candidates = new List<(AssetHost Host, IAssetTransformAdapter Adapter)>();
        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
                candidates.Add((host, adapter));
        }

        if (candidates.Count == 0)
            return;

        var beganTransaction = new HashSet<object>();

        try
        {
            foreach (var (host, adapter) in candidates.OrderBy(item => item.Adapter.Position.Y))
            {
                if (host.AssetType is AssetType.Trigger or AssetType.Volume ||
                    host.LegacyAsset is AssetTRIG or AssetVOLU ||
                    host.EvilHopAsset is EvilHop.Assets.TriggerAsset or EvilHop.Assets.VolumeAsset)
                {
                    continue;
                }

                Vector3 currentPos = adapter.Position;
                Vector3 hitPosition = raycastProvider.GetRayIntersectionPosition(
                    new Ray(currentPos, new Vector3(0f, -1f, 0f)),
                    host.AssetID);

                adapter.Position = new Vector3(currentPos.X, hitPosition.Y, currentPos.Z);

                var owner = undoHost?.GetTransactionOwner(host);
                if (owner != null && beganTransaction.Add(owner))
                    undoHost.BeginTransaction(owner);
                host.NotifyAssetChanged(false);

                if (host.IsEvilHopBacked &&
                    host.EvilHopAsset is EvilHop.Assets.TeleportDynamicAsset teleport &&
                    EvilHopHostLookups.TryGetMarkerHost(host, teleport.MarkerId.Value, out AssetHost markerHost))
                {
                    var markerOwner = undoHost?.GetTransactionOwner(markerHost);
                    if (markerOwner != null && beganTransaction.Add(markerOwner))
                        undoHost.BeginTransaction(markerOwner);
                    markerHost.NotifyAssetChanged(false);
                }
            }
        }
        finally
        {
            foreach (var owner in beganTransaction)
                undoHost.EndTransaction(owner);
        }
    }

    public static void DropAssets(IRaycastProvider raycastProvider, IUndoTransactionHost undoHost, List<IClickableAsset> assets) =>
        DropAssets(raycastProvider, undoHost, (IEnumerable<IPositionableAsset>)assets);

    public static void DropAssets(IRaycastProvider raycastProvider, IUndoTransactionHost undoHost, IEnumerable<IPositionableAsset> assets)
    {
        var beganTransaction = new HashSet<object>();

        try
        {
            foreach (var asset in assets.OrderBy(a => (float)a.PositionY))
            {
                if (asset is AssetTRIG || asset is AssetVOLU)
                    continue;

                var position = raycastProvider.GetRayIntersectionPosition(
                    new Ray(new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ), new Vector3(0f, -1f, 0f)),
                    asset.assetID);

                asset.PositionY = position.Y;

                var assetasset = (Asset)asset;
                var owner = undoHost?.GetTransactionOwner(assetasset);
                if (owner != null && beganTransaction.Add(owner))
                    undoHost.BeginTransaction(owner);
                assetasset.InvokePropertyChanged(false);
            }
        }
        finally
        {
            foreach (var owner in beganTransaction)
                undoHost.EndTransaction(owner);
        }
    }
}
