using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.Undo.Actions;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors;

public class AssetHistoryManager : IDisposable
{
    private readonly Archive archive;
    private readonly UndoBuffer undoBuffer;
    private readonly Dictionary<uint, byte[]> history;

    public AssetHistoryManager(Archive archive, UndoBuffer undoBuffer = null)
    {
        this.archive = archive;
        this.undoBuffer = undoBuffer ?? Program.UndoBuffer;
        history = new Dictionary<uint, byte[]>();
        if (this.undoBuffer != null)
        {
            this.undoBuffer.ActionAdded += UndoBuffer_ActionAdded;
            this.undoBuffer.ActionUndone += UndoBuffer_ActionUndone;
            this.undoBuffer.ActionRedone += UndoBuffer_ActionRedone;
        }
    }

    public void AddAsset(Asset asset)
    {
        history[asset.assetID] = asset.Serialize(archive.Platform.Endianness());
    }

    public void AddAsset(AssetHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (TrySerializeHost(host, out byte[] data))
            history[host.AssetID] = data;
        else
            history.Remove(host.AssetID);
    }

    public void AddAsset(uint assetID, byte[] data)
    {
        history[assetID] = data;
    }

    public void RemoveAsset(uint assetID)
    {
        history.Remove(assetID);
    }

    public void RefreshFromArchive()
    {
        history.Clear();
        if (archive == null)
            return;

        foreach (var host in archive.Hosts)
        {
            if (host == null)
                continue;

            if (TrySerializeHost(host, out byte[] data))
                history[host.AssetID] = data;
        }
    }

    public void FlushChangesToUndoBuffer(ArchiveEditor archiveEditor, Asset asset, bool hard = false)
    {
        if (!history.TryGetValue(asset.assetID, out byte[] previous))
            return;

        var next = asset.Serialize(archive.Platform.Endianness());

        if (Enumerable.SequenceEqual(previous, next))
            return;

        RecordSwapAction(archiveEditor, asset.assetID, previous, next, asset.game, hard);
    }

    public void FlushChangesToUndoBuffer(ArchiveEditor archiveEditor, AssetHost host, bool hard = false)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!history.TryGetValue(host.AssetID, out byte[] previous))
            return;

        if (!TrySerializeHost(host, out byte[] next))
            return;

        if (Enumerable.SequenceEqual(previous, next))
            return;

        RecordSwapAction(archiveEditor, host.AssetID, previous, next, host.Game, hard);
    }

    private bool TrySerializeHost(AssetHost host, out byte[] data)
    {
        try
        {
            data = SerializeHost(host);
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or OverflowException)
        {
            data = null;
            return false;
        }
    }

    private byte[] SerializeHost(AssetHost host) =>
        archive != null
            ? host.ToAssetRecord(archive.Game, archive.Platform).Data
            : host.ToAssetRecord().Data;

    private void RecordSwapAction(ArchiveEditor archiveEditor, uint assetID, byte[] previous, byte[] next, GameVersion game, bool hard)
    {
        if (undoBuffer == null)
            return;

        var action = new AssetDataSwappedAction(archive, assetID, previous, next, game, archive.Platform);

        if (hard)
            undoBuffer.AddAction(new MultiAction(archiveEditor, [action]));
        else
            undoBuffer.AddActionToTransaction(archiveEditor, action);
    }

    private void UndoBuffer_ActionAdded(MultiAction action)
    {
        ApplyForwardAction(action);
    }

    private void UndoBuffer_ActionRedone(MultiAction action)
    {
        ApplyForwardAction(action);
    }

    private void UndoBuffer_ActionUndone(MultiAction action)
    {
        if (action == null)
            return;

        if (!action.TargetsArchive(archive))
            return;

        var actions = action.GetActions;
        for (int i = actions.Count - 1; i >= 0; i--)
        {
            var a = actions[i];
            if (a is AssetAddedAction add && MatchesArchive(add))
            {
                if (add.AssetRemoved)
                    history[add.AssetID] = add.AssetData;
                else
                    history.Remove(add.AssetID);
            }
            else if (a is AssetDataSwappedAction s && MatchesArchive(s))
            {
                if (history.ContainsKey(s.AssetID) || (archive != null && archive.ContainsAsset(s.AssetID)))
                    history[s.AssetID] = s.PreviousData;
            }
        }
    }

    private void ApplyForwardAction(MultiAction action)
    {
        if (action == null)
            return;

        if (!action.TargetsArchive(archive))
            return;

        foreach (var a in action.GetActions)
        {
            if (a is AssetAddedAction add && MatchesArchive(add))
            {
                if (add.AssetRemoved)
                    history.Remove(add.AssetID);
                else
                    history[add.AssetID] = add.AssetData;
            }
            else if (a is AssetDataSwappedAction s && MatchesArchive(s))
            {
                if (history.ContainsKey(s.AssetID) || (archive != null && archive.ContainsAsset(s.AssetID)))
                    history[s.AssetID] = s.NewData;
            }
        }
    }

    private bool MatchesArchive(AssetAddedAction action) =>
        archive != null
            ? archive.OwnsRepository(action.TargetRepository)
            : history.ContainsKey(action.AssetID);

    private bool MatchesArchive(AssetDataSwappedAction action) =>
        archive != null
            ? ReferenceEquals(action.TargetArchive, archive)
            : history.ContainsKey(action.AssetID);

    public void Dispose()
    {
        if (undoBuffer != null)
        {
            undoBuffer.ActionAdded -= UndoBuffer_ActionAdded;
            undoBuffer.ActionUndone -= UndoBuffer_ActionUndone;
            undoBuffer.ActionRedone -= UndoBuffer_ActionRedone;
        }
    }
}
