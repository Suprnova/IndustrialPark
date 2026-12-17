using IndustrialPark.Assets;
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
