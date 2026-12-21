using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles shuffling positions of markers, pointers, and teleport box markers.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class PositionAssetPass
    {
        private readonly IRandomizerArchiveContext context;

        public PositionAssetPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool ShufflePositionAssets(bool markers, bool pointers, bool teleBox)
        {
            var positionHosts = new List<AssetHost>();

            if (markers && context.Game == GameVersion.BFBB)
            {
                foreach (var name in GetMarkerNamesBfbb(context.LevelName))
                {
                    if (context.TryGetHost(BKDRHash.Calculate(name), out var markerHost))
                        positionHosts.Add(markerHost);
                }
            }

            if (context.Game == GameVersion.BFBB && context.LevelName == "sm02")
            {
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_01"), 0.5f, positionHosts);
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_02"), 0.5f, positionHosts);
            }

            if (pointers && context.Game.IsIncrediblesOrTssm())
            {
                foreach (var host in context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Pointer)))
                {
                    if (VerifyPointer(host))
                        positionHosts.Add(host);
                }
            }

            if (teleBox)
            {
                foreach (var teleHost in context.GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Teleport)))
                {
                    if (TryGetTeleportMarkerId(teleHost, out var markerId) && context.TryGetHost(markerId, out var markerHost))
                        positionHosts.Add(markerHost);
                }
            }

            var positionableHosts = new List<AssetHost>(positionHosts.Count);
            var positions = new List<Vector3>(positionHosts.Count);
            foreach (var host in positionHosts)
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                {
                    positionableHosts.Add(host);
                    positions.Add(pos);
                }
            }

            var positionPool = new IndexedRemovalPool<Vector3>(positions);
            foreach (var host in positionableHosts)
            {
                int value = context.Random.Next(0, positionPool.RemainingCount);
                SetPositionableHostPosition(host, positionPool.TakeAt(value));
            }

            context.CommitAssetHosts(positionableHosts);
            return positionableHosts.Count != 0;
        }

        private void OffsetMarkerY(uint markerId, float deltaY, List<AssetHost> activeList)
        {
            var existing = activeList.FirstOrDefault(h => h.AssetID == markerId);
            if (existing != null)
            {
                if (TryGetPositionableHostPosition(existing, out var pos))
                    SetPositionableHostPosition(existing, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
            }
            else if (context.TryGetHost(markerId, out var host))
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                {
                    SetPositionableHostPosition(host, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
                    context.CommitAssetHost(host);
                }
            }
        }

        private static bool TryGetTeleportMarkerId(AssetHost host, out uint markerId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TeleportDynamicAsset tele))
            {
                markerId = tele.MarkerId.Value;
                return true;
            }

            markerId = 0;
            return false;
        }

        private static bool TryGetPositionableHostPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    position = marker.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    position = pointer.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    position = entity.Position;
                    return true;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                position = new Vector3(legacyPos.PositionX, legacyPos.PositionY, legacyPos.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetPositionableHostPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    marker.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    pointer.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    entity.Position = position;
                    return;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                legacyPos.PositionX = position.X;
                legacyPos.PositionY = position.Y;
                legacyPos.PositionZ = position.Z;
            }
        }

        private bool VerifyPointer(AssetHost pointer)
        {
            if (context.Game.IsIncrediblesOrTssm())
            {
                switch (context.LevelName)
                {
                    case "bb03":
                    case "jk01":
                        if (pointer.AssetName.Contains("RINGRACE_POINTER"))
                            return false;
                        break;
                    case "tt01":
                        if (pointer.AssetName.Contains("SONICGUITAR_POINTER"))
                            return false;
                        break;
                    case "pt03":
                        if (pointer.AssetName.Contains("GGTOKEN_POINTER"))
                            return false;
                        break;
                }
            }
            return true;
        }
    }
}
