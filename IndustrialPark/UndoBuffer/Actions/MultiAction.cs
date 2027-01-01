using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IndustrialPark.Undo;

public class MultiAction : IReversibleAction
{
    public readonly ArchiveEditor archiveEditor;
    private List<IReversibleAction> actions;

    public MultiAction(ArchiveEditor archiveEditor, IEnumerable<IReversibleAction> actions)
    {
        this.archiveEditor = archiveEditor;
        this.actions = [..actions];
    }

    public void Undo()
    {
        bool anyCompleted = false;
        try
        {
            for (int i = actions.Count - 1; i >= 0; i--)
            {
                actions[i].Undo();
                anyCompleted = true;
            }
        }
        finally
        {
            if (anyCompleted)
                archiveEditor?.NotifyArchiveStateChanged();
        }
    }

    public void Redo()
    {
        bool anyCompleted = false;
        try
        {
            for (int i = 0; i < actions.Count; i++)
            {
                actions[i].Redo();
                anyCompleted = true;
            }
        }
        finally
        {
            if (anyCompleted)
                archiveEditor?.NotifyArchiveStateChanged();
        }
    }

    public override string ToString()
    {
        var fileName = Path.GetFileName(archiveEditor?.archive?.CurrentFilePath);
        if (actions.Count == 1)
            return $"[{fileName}] {actions.FirstOrDefault()}";

        var result = new StringBuilder();
        result.AppendLine($"[{fileName}]");
        foreach (var action in actions)
        {
            var str = action.ToString();
            if (!str.IsWhiteSpace())
                result.AppendLine($"\t{action.ToString()}");
        }
        return result.ToString();
    }

    public bool IsEmpty => actions.Count == 0;

    public List<IReversibleAction> GetActions => [.. actions];

    public long EstimateSerializedBytes()
    {
        long total = 0;
        foreach (var action in actions)
        {
            total += action switch
            {
                AssetDataSwappedAction swap => (swap.PreviousData?.LongLength ?? 0) + (swap.NewData?.LongLength ?? 0),
                AssetAddedAction added => added.AssetData?.LongLength ?? 0,
                MultiAction nested => nested.EstimateSerializedBytes(),
                _ => 0
            };
        }
        return total;
    }

    public void ConsolidateActions()
    {
        actions = ConsolidateActions(archiveEditor?.archive, actions);
    }

    private readonly record struct TrackedAssetAction(
        int Index,
        IReversibleAction Action,
        int PairedRemovedIndex = -1,
        AssetAddedAction PairedRemovedAction = null)
    {
        public bool HasPairedRemoved => PairedRemovedAction != null;
    }

    private static bool HasMatchingMetadata(AssetRecord first, AssetRecord second) =>
        first != null &&
        second != null &&
        first.AssetKind == second.AssetKind &&
        first.Flags == second.Flags &&
        string.Equals(first.AssetName, second.AssetName, StringComparison.Ordinal) &&
        string.Equals(first.AssetFileName, second.AssetFileName, StringComparison.Ordinal) &&
        first.Checksum == second.Checksum &&
        string.Equals(first.CustomAssetTypeCode, second.CustomAssetTypeCode, StringComparison.Ordinal) &&
        first.Alignment == second.Alignment &&
        first.Game == second.Game &&
        first.Platform == second.Platform;

    internal static List<IReversibleAction> ConsolidateActions(Archive archive, List<IReversibleAction> actions)
    {
        var result = new List<IReversibleAction>();
        var assetActions = new Dictionary<uint, TrackedAssetAction>();

        foreach (var action in actions)
        {
            uint assetID = action switch
            {
                AssetAddedAction added => added.AssetID,
                AssetDataSwappedAction swapped => swapped.AssetID,
                _ => 0
            };

            if (action is not AssetAddedAction && action is not AssetDataSwappedAction)
            {
                result.Add(action);
                continue;
            }

            if (!assetActions.TryGetValue(assetID, out var previous))
            {
                assetActions[assetID] = new TrackedAssetAction(result.Count, action);
                result.Add(action);
                continue;
            }

            switch (previous.Action, action)
            {
                // Added -> Removed: discard both (or clear added and revert to paired removed).
                case (AssetAddedAction { AssetRemoved: false }, AssetAddedAction { AssetRemoved: true }):
                    result[previous.Index] = null;
                    if (previous.HasPairedRemoved)
                        assetActions[assetID] = new TrackedAssetAction(previous.PairedRemovedIndex, previous.PairedRemovedAction);
                    else
                        assetActions.Remove(assetID);
                    break;

                // Added -> Added: replace active addition, or collapse paired overwrite into a data swap
                // if archive is available and the newer addition matches the original removed metadata.
                case (AssetAddedAction { AssetRemoved: false }, AssetAddedAction { AssetRemoved: false } added):
                    if (previous.HasPairedRemoved && archive != null && HasMatchingMetadata(previous.PairedRemovedAction.Record, added.Record))
                    {
                        var swap = new AssetDataSwappedAction(archive, assetID, previous.PairedRemovedAction.AssetData, added.AssetData, archive.Game, archive.Platform);
                        result[previous.Index] = null;
                        result[previous.PairedRemovedIndex] = swap;
                        assetActions[assetID] = new TrackedAssetAction(previous.PairedRemovedIndex, swap);
                    }
                    else
                    {
                        result[previous.Index] = added;
                        assetActions[assetID] = previous with { Action = added };
                    }
                    break;

                // Removed -> Added: collapse into a data swap only when archive is available and
                // all AssetRecord metadata matches; otherwise keep [removed, added] paired.
                case (AssetAddedAction { AssetRemoved: true } removed, AssetAddedAction { AssetRemoved: false } added):
                    if (archive != null && HasMatchingMetadata(removed.Record, added.Record))
                    {
                        var swap = new AssetDataSwappedAction(archive, assetID, removed.AssetData, added.AssetData, archive.Game, archive.Platform);
                        result[previous.Index] = swap;
                        assetActions[assetID] = new TrackedAssetAction(previous.Index, swap);
                    }
                    else
                    {
                        int addedIndex = result.Count;
                        result.Add(added);
                        assetActions[assetID] = new TrackedAssetAction(addedIndex, added, previous.Index, removed);
                    }
                    break;

                // Added -> Modified (including paired Removed -> Added -> Modified): keep addition with final data.
                case (AssetAddedAction { AssetRemoved: false } added, AssetDataSwappedAction swapped):
                    added.UpdateAssetData(swapped.NewData);
                    break;

                // Removed -> Modified: discard modification.
                case (AssetAddedAction { AssetRemoved: true }, AssetDataSwappedAction):
                    break;

                // Modified -> Modified: preserve first and last data.
                case (AssetDataSwappedAction previousSwap, AssetDataSwappedAction nextSwap):
                    previousSwap.NewData = nextSwap.NewData;
                    break;

                // Modified -> Removed: replace with removal preserving pre-modification data.
                case (AssetDataSwappedAction previousSwap, AssetAddedAction { AssetRemoved: true } removed):
                    removed.UpdateAssetData(previousSwap.PreviousData);
                    result[previous.Index] = removed;
                    assetActions[assetID] = new TrackedAssetAction(previous.Index, removed);
                    break;

                // Modified -> Added: replace with a data swap.
                case (AssetDataSwappedAction previousSwap, AssetAddedAction { AssetRemoved: false } added):
                    previousSwap.NewData = added.AssetData;
                    break;
            }
        }

        return result.Where(a => a != null).ToList();
    }
}
