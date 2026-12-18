using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

/// <summary>
/// Adapts <see cref="IAssetAddSelected"/> toolbar operations ("Select ... assets" and
/// "Add selected to ...") for EvilHop-backed <see cref="AssetHost"/> instances while
/// preserving legacy <see cref="IAssetAddSelected"/> behavior and fallback semantics.
/// </summary>
internal static class EvilHopAddSelectedAdapter
{
    private const int AnimationListSlotCount = 10;

    internal static bool CanSetupAddSelected(AssetHost host)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset is IAssetAddSelected)
            return true;

        return host.EvilHopAsset is
            GroupAsset or
            CollisionTableAsset or
            LODTableAsset or
            PipeInfoTableAsset or
            SimpleShadowTableAsset or
            SoundGroupAsset or
            MovePointAsset or
            AnimationListAsset or
            RingControlDynamicAsset;
    }

    internal static string GetItemsText(AssetHost host)
    {
        if (host?.LegacyAsset is IAssetAddSelected legacy)
            return legacy.GetItemsText;

        return host?.EvilHopAsset switch
        {
            GroupAsset => "group",
            CollisionTableAsset => "entries",
            LODTableAsset => "entries",
            PipeInfoTableAsset => "entries",
            SimpleShadowTableAsset => "entries",
            SoundGroupAsset => "entries",
            MovePointAsset => "next",
            AnimationListAsset => "entries",
            RingControlDynamicAsset => "rings",
            _ => "items"
        };
    }

    internal static List<uint> GetItems(AssetHost host)
    {
        if (host?.LegacyAsset is IAssetAddSelected legacy)
            return legacy.GetItems();

        return host?.EvilHopAsset switch
        {
            GroupAsset group => group.Items
                .Select(id => id.Value)
                .Where(id => id != 0)
                .ToList(),

            CollisionTableAsset coll => coll.Entries
                .SelectMany(e => new[] { e.ModelId.Value, e.CollisionModelId.Value, e.CameraCollisionModelId.Value })
                .Where(id => id != 0)
                .ToList(),

            LODTableAsset lodt => lodt.Entries
                .SelectMany(e => new[] { e.BaseModelId.Value, e.Lod1ModelId.Value, e.Lod2ModelId.Value, e.Lod3ModelId.Value })
                .Where(id => id != 0)
                .ToList(),

            PipeInfoTableAsset pipt => pipt.Entries
                .Select(e => e.ModelId.Value)
                .Where(id => id != 0)
                .Distinct()
                .ToList(),

            SimpleShadowTableAsset shdw => shdw.Entries
                .SelectMany(e => new[] { e.ModelId.Value, e.ShadowModelId.Value })
                .Where(id => id != 0)
                .ToList(),

            SoundGroupAsset sgrp => sgrp.Entries
                .Select(e => e.SoundId.Value)
                .Where(id => id != 0)
                .ToList(),

            MovePointAsset mvpt => mvpt.SiblingIds
                .Select(id => id.Value)
                .Where(id => id != 0)
                .ToList(),

            AnimationListAsset alst => alst.Ids.IsDefault
                ? []
                : alst.Ids.Select(id => id.Value).Where(id => id != 0).ToList(),

            RingControlDynamicAsset ringControl => ringControl.Rings
                .Select(id => id.Value)
                .Where(id => id != 0)
                .ToList(),

            _ => []
        };
    }

    internal static bool AddItems(AssetHost host, IEnumerable<uint> selectedIds)
    {
        if (host == null)
            return false;

        if (host.LegacyAsset is IAssetAddSelected legacy)
        {
            legacy.AddItems(selectedIds != null ? [.. selectedIds] : []);
            ((IndustrialPark.Assets.Asset)legacy).InvokePropertyChanged(true);
            return true;
        }

        var ids = selectedIds ?? [];

        switch (host.EvilHopAsset)
        {
            case GroupAsset group:
            {
                var existing = new HashSet<uint>(group.Items.Select(id => id.Value));
                foreach (uint id in ids)
                {
                    if (id != 0 && existing.Add(id))
                        group.Items.Add(new AssetId(id));
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case CollisionTableAsset coll:
            {
                foreach (uint id in ids)
                {
                    if (id == 0)
                        continue;
                    RemoveWhere(coll.Entries, e => e.ModelId.Value == id);
                    coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(id) });
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case LODTableAsset lodt:
            {
                foreach (uint id in ids)
                {
                    if (id == 0)
                        continue;
                    RemoveWhere(lodt.Entries, e => e.BaseModelId.Value == id);
                    lodt.Entries.Add(new LODTableAsset.Entry
                    {
                        BaseModelId = new AssetId(id),
                        NoRenderDistance = 100f
                    });
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case PipeInfoTableAsset pipt:
            {
                var existing = new HashSet<uint>(pipt.Entries.Select(e => e.ModelId.Value));
                foreach (uint id in ids)
                {
                    if (id == 0 || !existing.Add(id))
                        continue;
                    pipt.Entries.Add(new PipeInfoTableAsset.Entry
                    {
                        ModelId = new AssetId(id),
                        SubObjectBits = 0xFFFFFFFFu,
                        Flags = new PipeInfoTableAsset.RenderBehavior((uint)PiptPreset.AlphaBlend)
                    });
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case SimpleShadowTableAsset shdw:
            {
                foreach (uint id in ids)
                {
                    if (id == 0)
                        continue;
                    RemoveWhere(shdw.Entries, e => e.ModelId.Value == id);
                    shdw.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(id) });
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case SoundGroupAsset sgrp:
            {
                var existing = new HashSet<uint>(sgrp.Entries.Select(e => e.SoundId.Value));
                foreach (uint id in ids)
                {
                    if (id == 0 || !existing.Add(id))
                        continue;
                    sgrp.Entries.Add(new SoundGroupAsset.Entry
                    {
                        SoundId = new AssetId(id),
                        Volume = 0.8f
                    });
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case MovePointAsset mvpt:
            {
                var existing = new HashSet<uint>(mvpt.SiblingIds.Select(id => id.Value));
                foreach (uint id in ids)
                {
                    if (id != 0 && existing.Add(id))
                        mvpt.SiblingIds.Add(new AssetId(id));
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            case AnimationListAsset alst:
            {
                var slots = new AssetId[AnimationListSlotCount];
                if (!alst.Ids.IsDefault)
                {
                    int copyCount = Math.Min(alst.Ids.Length, AnimationListSlotCount);
                    for (int i = 0; i < copyCount; i++)
                        slots[i] = alst.Ids[i];
                }

                var incoming = ids.Where(id => id != 0).ToList();
                int incomingIndex = 0;
                for (int i = 0; i < slots.Length && incomingIndex < incoming.Count; i++)
                {
                    if (slots[i].Value == 0)
                        slots[i] = new AssetId(incoming[incomingIndex++]);
                }

                alst.Ids = ImmutableArray.Create(slots);
                host.NotifyAssetChanged(true);
                return true;
            }

            case RingControlDynamicAsset ringControl:
            {
                var existing = new HashSet<uint>(ringControl.Rings.Select(id => id.Value));
                foreach (uint id in ids)
                {
                    if (id != 0 && existing.Add(id))
                        ringControl.Rings.Add(new AssetId(id));
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            default:
                return false;
        }
    }

    private static void RemoveWhere<T>(IList<T> list, Predicate<T> match)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (match(list[i]))
                list.RemoveAt(i);
        }
    }
}
