using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace IndustrialPark.Undo.Actions;

public class MultiAction : IReversibleAction
{
    public readonly ArchiveEditor archiveEditor;
    private readonly ArchiveEditor[] archiveEditors;
    private List<IReversibleAction> actions;

    public IReadOnlyList<ArchiveEditor> ArchiveEditors => archiveEditors;

    [OverloadResolutionPriority(1)]
    public MultiAction(ArchiveEditor archiveEditor, IEnumerable<IReversibleAction> actions)
    {
        this.archiveEditor = archiveEditor;
        this.archiveEditors = archiveEditor != null ? [archiveEditor] : [];
        this.actions = [.. actions];
    }

    public MultiAction(IEnumerable<ArchiveEditor> archiveEditors, IEnumerable<IReversibleAction> actions)
    {
        var participants = new List<ArchiveEditor>();
        if (archiveEditors != null)
        {
            foreach (var editor in archiveEditors)
            {
                if (editor != null && !participants.Contains(editor))
                    participants.Add(editor);
            }
        }

        this.archiveEditors = participants.ToArray();
        this.archiveEditor = this.archiveEditors.Length > 0 ? this.archiveEditors[0] : null;
        this.actions = [.. actions];
    }

    public bool TargetsArchiveEditor(ArchiveEditor editor) =>
        editor == null
            ? archiveEditors.Length == 0
            : Array.IndexOf(archiveEditors, editor) >= 0;

    public bool TargetsArchive(Archive archive)
    {
        if (archiveEditors.Length == 0)
            return true;

        for (int i = 0; i < archiveEditors.Length; i++)
        {
            if (ReferenceEquals(archiveEditors[i].archive, archive))
                return true;
        }

        return false;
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
            {
                for (int i = 0; i < archiveEditors.Length; i++)
                    archiveEditors[i].NotifyArchiveStateChanged();
            }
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
            {
                for (int i = 0; i < archiveEditors.Length; i++)
                    archiveEditors[i].NotifyArchiveStateChanged();
            }
        }
    }

    public override string ToString()
    {
        var header = archiveEditors.Length <= 1
            ? Path.GetFileName(archiveEditor?.archive?.CurrentFilePath)
            : string.Join(", ", archiveEditors.Select(ae => Path.GetFileName(ae.archive?.CurrentFilePath)));

        if (actions.Count == 1)
            return $"[{header}] {actions.FirstOrDefault()}";

        var result = new StringBuilder();
        result.AppendLine($"[{header}]");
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
        Archive[] knownArchives = null;
        if (archiveEditors.Length > 0)
        {
            var list = new List<Archive>(archiveEditors.Length);
            for (int i = 0; i < archiveEditors.Length; i++)
            {
                var arch = archiveEditors[i].archive;
                if (arch != null && !list.Contains(arch))
                    list.Add(arch);
            }
            knownArchives = list.ToArray();
        }

        actions = ConsolidateActions(knownArchives, actions);
    }

    private readonly record struct TrackedAssetAction(
        int Index,
        IReversibleAction Action,
        int PairedRemovedIndex = -1,
        AssetAddedAction PairedRemovedAction = null)
    {
        public bool HasPairedRemoved => PairedRemovedAction != null;
    }

    private readonly record struct ConsolidationKey(object Owner, uint AssetID);

    private sealed class ConsolidationKeyComparer : IEqualityComparer<ConsolidationKey>
    {
        public static readonly ConsolidationKeyComparer Instance = new();

        public bool Equals(ConsolidationKey x, ConsolidationKey y) =>
            x.AssetID == y.AssetID && ReferenceEquals(x.Owner, y.Owner);

        public int GetHashCode(ConsolidationKey obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Owner), obj.AssetID);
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

    [OverloadResolutionPriority(1)]
    internal static List<IReversibleAction> ConsolidateActions(Archive archive, List<IReversibleAction> actions) =>
        ConsolidateActions(archive != null ? [archive] : null, actions);

    internal static List<IReversibleAction> ConsolidateActions(IReadOnlyList<Archive> archives, List<IReversibleAction> actions)
    {
        var result = new List<IReversibleAction>();
        var assetActions = new Dictionary<ConsolidationKey, TrackedAssetAction>(ConsolidationKeyComparer.Instance);

        var explicitArchives = new List<Archive>();
        if (archives != null)
        {
            for (int i = 0; i < archives.Count; i++)
            {
                var arch = archives[i];
                if (arch != null && !explicitArchives.Contains(arch))
                    explicitArchives.Add(arch);
            }
        }

        var keyArchives = new List<Archive>(explicitArchives);
        foreach (var action in actions)
        {
            if (action is AssetDataSwappedAction swapped && swapped.TargetArchive != null && !keyArchives.Contains(swapped.TargetArchive))
                keyArchives.Add(swapped.TargetArchive);
        }

        Archive ResolveArchiveFromList(List<Archive> list, AssetAddedAction added)
        {
            var repo = added.TargetRepository;
            if (repo != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].OwnsRepository(repo))
                        return list[i];
                }
            }

            return list.Count == 1 && repo == null ? list[0] : null;
        }

        foreach (var action in actions)
        {
            uint assetID;
            object owner;
            Archive ownerArchive;

            if (action is AssetAddedAction addedAction)
            {
                assetID = addedAction.AssetID;
                ownerArchive = ResolveArchiveFromList(explicitArchives, addedAction);
                owner = (object)ResolveArchiveFromList(keyArchives, addedAction) ?? addedAction.TargetRepository;
            }
            else if (action is AssetDataSwappedAction swappedAction)
            {
                assetID = swappedAction.AssetID;
                ownerArchive = explicitArchives.Contains(swappedAction.TargetArchive) ? swappedAction.TargetArchive : null;
                owner = swappedAction.TargetArchive;
            }
            else
            {
                result.Add(action);
                continue;
            }

            var key = new ConsolidationKey(owner, assetID);

            if (!assetActions.TryGetValue(key, out var previous))
            {
                assetActions[key] = new TrackedAssetAction(result.Count, action);
                result.Add(action);
                continue;
            }

            switch (previous.Action, action)
            {
                // Added -> Removed: discard both (or clear added and revert to paired removed).
                case (AssetAddedAction { AssetRemoved: false }, AssetAddedAction { AssetRemoved: true }):
                    result[previous.Index] = null;
                    if (previous.HasPairedRemoved)
                        assetActions[key] = new TrackedAssetAction(previous.PairedRemovedIndex, previous.PairedRemovedAction);
                    else
                        assetActions.Remove(key);
                    break;

                // Added -> Added: replace active addition, or collapse paired overwrite into a data swap
                // if archive is available and the newer addition matches the original removed metadata.
                case (AssetAddedAction { AssetRemoved: false }, AssetAddedAction { AssetRemoved: false } added):
                    if (previous.HasPairedRemoved && ownerArchive != null && HasMatchingMetadata(previous.PairedRemovedAction.Record, added.Record))
                    {
                        var swap = new AssetDataSwappedAction(ownerArchive, assetID, previous.PairedRemovedAction.AssetData, added.AssetData, ownerArchive.Game, ownerArchive.Platform);
                        result[previous.Index] = null;
                        result[previous.PairedRemovedIndex] = swap;
                        assetActions[key] = new TrackedAssetAction(previous.PairedRemovedIndex, swap);
                    }
                    else
                    {
                        result[previous.Index] = added;
                        assetActions[key] = previous with { Action = added };
                    }
                    break;

                // Removed -> Added: collapse into a data swap only when archive is available and
                // all AssetRecord metadata matches; otherwise keep [removed, added] paired.
                case (AssetAddedAction { AssetRemoved: true } removed, AssetAddedAction { AssetRemoved: false } added):
                    if (ownerArchive != null && HasMatchingMetadata(removed.Record, added.Record))
                    {
                        var swap = new AssetDataSwappedAction(ownerArchive, assetID, removed.AssetData, added.AssetData, ownerArchive.Game, ownerArchive.Platform);
                        result[previous.Index] = swap;
                        assetActions[key] = new TrackedAssetAction(previous.Index, swap);
                    }
                    else
                    {
                        int addedIndex = result.Count;
                        result.Add(added);
                        assetActions[key] = new TrackedAssetAction(addedIndex, added, previous.Index, removed);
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
                    assetActions[key] = new TrackedAssetAction(previous.Index, removed);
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
