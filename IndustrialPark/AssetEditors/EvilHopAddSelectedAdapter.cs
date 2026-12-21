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
            RingControlDynamicAsset or
            RubbleGeneratorDynamicAsset;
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
            RubbleGeneratorDynamicAsset => "models",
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

            RubbleGeneratorDynamicAsset rubble => rubble.Models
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
                ReplaceEntriesByKey(
                    coll.Entries,
                    selectedIds,
                    static e => e.ModelId.Value,
                    static id => new CollisionTableAsset.Entry { ModelId = new AssetId(id) });
                host.NotifyAssetChanged(true);
                return true;
            }

            case LODTableAsset lodt:
            {
                ReplaceEntriesByKey(
                    lodt.Entries,
                    selectedIds,
                    static e => e.BaseModelId.Value,
                    static id => new LODTableAsset.Entry
                    {
                        BaseModelId = new AssetId(id),
                        NoRenderDistance = 100f
                    });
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
                ReplaceEntriesByKey(
                    shdw.Entries,
                    selectedIds,
                    static e => e.ModelId.Value,
                    static id => new SimpleShadowTableAsset.Entry { ModelId = new AssetId(id) });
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

            case RubbleGeneratorDynamicAsset rubble:
            {
                var existing = new HashSet<uint>(rubble.Models.Select(id => id.Value));
                foreach (uint id in ids)
                {
                    if (id != 0 && existing.Add(id))
                        rubble.Models.Add(new AssetId(id));
                }
                host.NotifyAssetChanged(true);
                return true;
            }

            default:
                return false;
        }
    }

    private static void ReplaceEntriesByKey<T>(
        IList<T> entries,
        IEnumerable<uint> selectedIds,
        Func<T, uint> keySelector,
        Func<uint, T> entryFactory)
    {
        if (entries == null || selectedIds == null)
            return;

        List<uint> nonZeroIds = null;
        foreach (uint id in selectedIds)
        {
            if (id != 0)
            {
                nonZeroIds ??= selectedIds is ICollection<uint> collection
                    ? new List<uint>(collection.Count)
                    : new List<uint>();
                nonZeroIds.Add(id);
            }
        }

        if (nonZeroIds == null)
            return;

        // Deduplicate incoming IDs backward in place so [A, B, A] yields [B, A],
        // preserving last-occurrence-wins tail ordering from sequential remove-and-append.
        var replaceKeys = new HashSet<uint>(nonZeroIds.Count);
        int tailWriteIndex = nonZeroIds.Count - 1;
        for (int i = nonZeroIds.Count - 1; i >= 0; i--)
        {
            uint id = nonZeroIds[i];
            if (replaceKeys.Add(id))
            {
                if (tailWriteIndex != i)
                    nonZeroIds[tailWriteIndex] = id;
                tailWriteIndex--;
            }
        }

        int distinctStartIndex = tailWriteIndex + 1;
        int distinctCount = nonZeroIds.Count - distinctStartIndex;

        int writeIndex = 0;
        for (int readIndex = 0; readIndex < entries.Count; readIndex++)
        {
            T entry = entries[readIndex];
            if (!replaceKeys.Contains(keySelector(entry)))
            {
                if (writeIndex != readIndex)
                    entries[writeIndex] = entry;
                writeIndex++;
            }
        }

        int removeCount = entries.Count - writeIndex;
        if (removeCount > 0)
        {
            if (entries is List<T> concreteList)
            {
                concreteList.RemoveRange(writeIndex, removeCount);
            }
            else
            {
                for (int i = entries.Count - 1; i >= writeIndex; i--)
                    entries.RemoveAt(i);
            }
        }

        if (entries is List<T> list)
            list.EnsureCapacity(list.Count + distinctCount);

        for (int i = distinctStartIndex; i < nonZeroIds.Count; i++)
            entries.Add(entryFactory(nonZeroIds[i]));
    }
}
