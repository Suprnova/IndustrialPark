using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

public interface IPiptTableAccess
{
    IReadOnlyList<PipeInfo> GetEntriesForModel(uint modelAssetId);
    void AddEntry(PipeInfo entry);
    void ReplaceEntriesForModel(uint modelAssetId, IReadOnlyList<PipeInfo> entries);
    void NotifyChanged(bool triggerRenderUpdate);
}

public sealed record PiptEditorViewState(
    PipeInfo CurrentEntry,
    int CurrentIndex,
    int TotalCount,
    string CountLabel,
    bool PropertyGridEnabled,
    bool CanMoveUp,
    bool CanMoveDown,
    bool CanDelete);

public sealed class ModelPiptTableController
{
    private readonly IPiptTableAccess tableAccess;
    private readonly List<PipeInfo> entries = [];

    public ModelPiptTableController(IPiptTableAccess tableAccess)
    {
        this.tableAccess = tableAccess ?? throw new ArgumentNullException(nameof(tableAccess));
    }

    public int CurrentIndex { get; private set; } = -1;
    public IReadOnlyList<PipeInfo> Entries => entries;

    public PiptEditorViewState Select(uint modelAssetId, int index)
    {
        RefreshEntries(modelAssetId);
        return BuildViewState(index);
    }

    public PiptEditorViewState CreateEntry(uint modelAssetId, GameVersion game)
    {
        int newIndex = entries.Count;
        var entry = PipeInfo.Create(game);
        entry.Model = modelAssetId;
        entry.SetGame(game);

        tableAccess.AddEntry(entry);
        PiptEditorViewState state = Select(modelAssetId, newIndex);
        tableAccess.NotifyChanged(false);
        return state;
    }

    public bool TryDeleteCurrent(uint modelAssetId, out PiptEditorViewState state)
    {
        if (entries.Count == 0 || CurrentIndex < 0 || CurrentIndex >= entries.Count)
        {
            state = BuildViewState(CurrentIndex);
            return false;
        }

        int targetIndex = CurrentIndex < 1 ? 0 : CurrentIndex - 1;
        entries.RemoveAt(CurrentIndex);
        tableAccess.ReplaceEntriesForModel(modelAssetId, entries);
        state = Select(modelAssetId, targetIndex);
        tableAccess.NotifyChanged(false);
        return true;
    }

    public PiptEditorViewState MoveUp(uint modelAssetId)
    {
        if (CurrentIndex <= 0)
            return Select(modelAssetId, CurrentIndex);

        return Select(modelAssetId, CurrentIndex - 1);
    }

    public PiptEditorViewState MoveDown(uint modelAssetId)
    {
        if (CurrentIndex < 0 || CurrentIndex >= entries.Count - 1)
            return Select(modelAssetId, CurrentIndex);

        return Select(modelAssetId, CurrentIndex + 1);
    }

    public void NotifyEntryModified(uint modelAssetId)
    {
        if (entries.Count == 0 || CurrentIndex < 0 || CurrentIndex >= entries.Count)
            return;

        tableAccess.ReplaceEntriesForModel(modelAssetId, entries);
        tableAccess.NotifyChanged(true);
    }

    private void RefreshEntries(uint modelAssetId)
    {
        entries.Clear();
        IReadOnlyList<PipeInfo> found = tableAccess.GetEntriesForModel(modelAssetId);
        if (found != null)
            entries.AddRange(found);
    }

    private PiptEditorViewState BuildViewState(int requestedIndex)
    {
        if (entries.Count > 0 && requestedIndex >= 0 && requestedIndex < entries.Count)
        {
            CurrentIndex = requestedIndex;
            return new PiptEditorViewState(
                CurrentEntry: entries[requestedIndex],
                CurrentIndex: requestedIndex,
                TotalCount: entries.Count,
                CountLabel: $"{requestedIndex + 1}/{entries.Count} entries",
                PropertyGridEnabled: true,
                CanMoveUp: requestedIndex > 0,
                CanMoveDown: requestedIndex < entries.Count - 1,
                CanDelete: true);
        }

        CurrentIndex = -1;
        return new PiptEditorViewState(
            CurrentEntry: null,
            CurrentIndex: -1,
            TotalCount: entries.Count,
            CountLabel: "0/0 entries",
            PropertyGridEnabled: false,
            CanMoveUp: false,
            CanMoveDown: false,
            CanDelete: false);
    }
}

public interface ISingleEntryTableAccess<TEntry> where TEntry : class
{
    bool HasTable { get; }
    TEntry FindEntry(uint modelAssetId);
    void AddOrUpdateEntry(TEntry entry, bool createTableIfMissing = false);
    void RemoveEntry(uint modelAssetId);
    void NotifyChanged(bool triggerRenderUpdate);
}

public sealed record SingleEntryTableViewState<TEntry>(
    TEntry Entry,
    bool HasEntry,
    string ActionButtonText,
    bool PropertyGridEnabled) where TEntry : class;

public class SingleEntryTableController<TEntry> where TEntry : class
{
    protected readonly ISingleEntryTableAccess<TEntry> TableAccess;

    public SingleEntryTableController(ISingleEntryTableAccess<TEntry> tableAccess)
    {
        TableAccess = tableAccess ?? throw new ArgumentNullException(nameof(tableAccess));
    }

    public TEntry CurrentEntry { get; protected set; }

    public SingleEntryTableViewState<TEntry> Refresh(uint modelAssetId)
    {
        CurrentEntry = TableAccess.FindEntry(modelAssetId);
        return CreateViewState(CurrentEntry);
    }

    public SingleEntryTableViewState<TEntry> ToggleCreateOrRemove(uint modelAssetId, Func<TEntry> createEntry)
    {
        ArgumentNullException.ThrowIfNull(createEntry);

        if (CurrentEntry == null)
        {
            TEntry entry = createEntry();
            TableAccess.AddOrUpdateEntry(entry, createTableIfMissing: true);
            SingleEntryTableViewState<TEntry> state = Refresh(modelAssetId);
            TableAccess.NotifyChanged(false);
            return state;
        }
        else
        {
            TableAccess.RemoveEntry(modelAssetId);
            CurrentEntry = null;
            TableAccess.NotifyChanged(false);
            return CreateViewState(null);
        }
    }

    public bool NotifyEntryModified()
    {
        if (CurrentEntry == null || !TableAccess.HasTable)
            return false;

        TableAccess.AddOrUpdateEntry(CurrentEntry, createTableIfMissing: false);
        TableAccess.NotifyChanged(true);
        return true;
    }

    protected static SingleEntryTableViewState<TEntry> CreateViewState(TEntry entry)
    {
        bool hasEntry = entry != null;
        return new SingleEntryTableViewState<TEntry>(
            Entry: entry,
            HasEntry: hasEntry,
            ActionButtonText: hasEntry ? "Remove" : "Create",
            PropertyGridEnabled: hasEntry);
    }
}

public sealed record CollImportUpdateResult(
    bool Updated,
    SingleEntryTableViewState<EntryCOLL> ViewState,
    uint ReplacedCollisionModelId);

public sealed class ModelCollTableController : SingleEntryTableController<EntryCOLL>
{
    public ModelCollTableController(ISingleEntryTableAccess<EntryCOLL> tableAccess) : base(tableAccess)
    {
    }

    public CollImportUpdateResult ApplyImportedCollisionModel(
        uint modelAssetId,
        uint importedCollisionModelId,
        Action<uint> removeReplacedCollisionModel = null)
    {
        if (!TableAccess.HasTable)
            return new CollImportUpdateResult(Updated: false, ViewState: Refresh(modelAssetId), ReplacedCollisionModelId: 0);

        EntryCOLL entry = TableAccess.FindEntry(modelAssetId);
        if (entry == null)
            return new CollImportUpdateResult(Updated: false, ViewState: Refresh(modelAssetId), ReplacedCollisionModelId: 0);

        uint previousCollisionModelId = entry.CollisionModel;
        if (previousCollisionModelId != 0 && previousCollisionModelId != importedCollisionModelId)
            removeReplacedCollisionModel?.Invoke(previousCollisionModelId);

        entry.CollisionModel = importedCollisionModelId;
        TableAccess.AddOrUpdateEntry(entry, createTableIfMissing: false);
        CurrentEntry = entry;
        TableAccess.NotifyChanged(false);

        return new CollImportUpdateResult(
            Updated: true,
            ViewState: CreateViewState(entry),
            ReplacedCollisionModelId: previousCollisionModelId);
    }
}

internal sealed class TableManagerPiptAccess : IPiptTableAccess
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerPiptAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public IReadOnlyList<PipeInfo> GetEntriesForModel(uint modelAssetId)
    {
        AssetPIPT pipt = getTableManager()?.GetPIPT(false);
        if (pipt == null)
            return Array.Empty<PipeInfo>();

        var result = new List<PipeInfo>();
        foreach (PipeInfo pipeInfo in pipt.Entries)
            if (pipeInfo.Model == modelAssetId)
                result.Add(pipeInfo);
        return result;
    }

    public void AddEntry(PipeInfo entry)
    {
        AssetPIPT pipt = getTableManager()?.GetPIPT(true);
        pipt?.AddEntry(entry);
    }

    public void ReplaceEntriesForModel(uint modelAssetId, IReadOnlyList<PipeInfo> entries)
    {
        AssetPIPT pipt = getTableManager()?.GetPIPT(false);
        if (pipt == null)
            return;

        pipt.RemoveEntry(modelAssetId);
        pipt.AddEntries(entries is List<PipeInfo> list ? list : [.. entries]);
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetPIPT(false)?.InvokePropertyChanged(triggerRenderUpdate);
    }
}

internal sealed class TableManagerLodtAccess : ISingleEntryTableAccess<EntryLODT>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerLodtAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetLODT(false) != null;

    public EntryLODT FindEntry(uint modelAssetId)
    {
        AssetLODT lodt = getTableManager()?.GetLODT(false);
        return lodt?.Entries.FirstOrDefault(entry => entry.BaseModel == modelAssetId);
    }

    public void AddOrUpdateEntry(EntryLODT entry, bool createTableIfMissing = false)
    {
        getTableManager()?.GetLODT(createTableIfMissing)?.AddEntry(entry);
    }

    public void RemoveEntry(uint modelAssetId)
    {
        getTableManager()?.GetLODT(false)?.RemoveEntry(modelAssetId);
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetLODT(false)?.InvokePropertyChanged(triggerRenderUpdate);
    }
}

internal sealed class TableManagerCollAccess : ISingleEntryTableAccess<EntryCOLL>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerCollAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetCOLL(false) != null;

    public EntryCOLL FindEntry(uint modelAssetId)
    {
        AssetCOLL coll = getTableManager()?.GetCOLL(false);
        return coll?.Entries.FirstOrDefault(entry => entry.Model == modelAssetId);
    }

    public void AddOrUpdateEntry(EntryCOLL entry, bool createTableIfMissing = false)
    {
        getTableManager()?.GetCOLL(createTableIfMissing)?.AddEntry(entry);
    }

    public void RemoveEntry(uint modelAssetId)
    {
        getTableManager()?.GetCOLL(false)?.RemoveEntry(modelAssetId);
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetCOLL(false)?.InvokePropertyChanged(triggerRenderUpdate);
    }
}

internal sealed class TableManagerShdwAccess : ISingleEntryTableAccess<EntrySHDW>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerShdwAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetSHDW(false) != null;

    public EntrySHDW FindEntry(uint modelAssetId)
    {
        AssetSHDW shdw = getTableManager()?.GetSHDW(false);
        return shdw?.Entries.FirstOrDefault(entry => entry.Model == modelAssetId);
    }

    public void AddOrUpdateEntry(EntrySHDW entry, bool createTableIfMissing = false)
    {
        getTableManager()?.GetSHDW(createTableIfMissing)?.AddEntry(entry);
    }

    public void RemoveEntry(uint modelAssetId)
    {
        getTableManager()?.GetSHDW(false)?.RemoveEntry(modelAssetId);
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetSHDW(false)?.InvokePropertyChanged(triggerRenderUpdate);
    }
}
