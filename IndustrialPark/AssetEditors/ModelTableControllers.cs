using EvilHop.Assets;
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
        AssetHost host = getTableManager()?.GetPIPTHost(false);
        if (host == null)
            return Array.Empty<PipeInfo>();

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            var result = new List<PipeInfo>();
            foreach (PipeInfoTableAsset.Entry entry in evilPipt.Entries)
            {
                if (entry.ModelId.Value == modelAssetId)
                    result.Add(ToLegacyPipeInfo(entry, host.Game));
            }
            return result;
        }

        if (host.TryGetLegacyAsset(out AssetPIPT pipt))
        {
            var result = new List<PipeInfo>();
            foreach (PipeInfo pipeInfo in pipt.Entries)
                if (pipeInfo.Model == modelAssetId)
                    result.Add(pipeInfo);
            return result;
        }

        return Array.Empty<PipeInfo>();
    }

    public void AddEntry(PipeInfo entry)
    {
        AssetHost host = getTableManager()?.GetPIPTHost(true);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            evilPipt.Entries.Add(FromLegacyPipeInfo(entry));
        }
        else if (host.TryGetLegacyAsset(out AssetPIPT pipt))
        {
            pipt.AddEntry(entry);
        }
    }

    public void ReplaceEntriesForModel(uint modelAssetId, IReadOnlyList<PipeInfo> entries)
    {
        AssetHost host = getTableManager()?.GetPIPTHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            for (int i = evilPipt.Entries.Count - 1; i >= 0; i--)
            {
                if (evilPipt.Entries[i].ModelId.Value == modelAssetId)
                    evilPipt.Entries.RemoveAt(i);
            }

            foreach (PipeInfo entry in entries)
                evilPipt.Entries.Add(FromLegacyPipeInfo(entry));
        }
        else if (host.TryGetLegacyAsset(out AssetPIPT pipt))
        {
            pipt.RemoveEntry(modelAssetId);
            pipt.AddEntries(entries is List<PipeInfo> list ? list : [.. entries]);
        }
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetPIPTHost(false)?.NotifyAssetChanged(triggerRenderUpdate);
    }

    private static PipeInfo ToLegacyPipeInfo(PipeInfoTableAsset.Entry entry, GameVersion game)
    {
        PipeInfo pipeInfo = PipeInfo.Create(game);
        pipeInfo.Model = entry.ModelId.Value;
        pipeInfo.SubObjectBits.FlagValueInt = entry.SubObjectBits;
        pipeInfo.PipeFlags = entry.Flags.Value;
        if (pipeInfo is PipeInfoMovie movie)
        {
            movie.Layer = (PIPTLayerType)(int)entry.Layer;
            movie.AlphaDiscard = entry.AlphaDiscard;
        }
        return pipeInfo;
    }

    private static PipeInfoTableAsset.Entry FromLegacyPipeInfo(PipeInfo entry)
    {
        var evilEntry = new PipeInfoTableAsset.Entry
        {
            ModelId = new AssetId(entry.Model),
            SubObjectBits = entry.SubObjectBits.FlagValueInt,
            Flags = new PipeInfoTableAsset.RenderBehavior(entry.PipeFlags)
        };
        if (entry is PipeInfoMovie movie)
        {
            evilEntry.Layer = (PipeInfoTableAsset.RenderingLayer)(int)movie.Layer;
            evilEntry.AlphaDiscard = movie.AlphaDiscard;
        }
        return evilEntry;
    }
}

internal sealed class TableManagerLodtAccess : ISingleEntryTableAccess<EntryLODT>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerLodtAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetLODTHost(false) != null;

    public EntryLODT FindEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetLODTHost(false);
        if (host == null)
            return null;

        if (host.TryGetEvilHopAsset(out LODTableAsset evilLodt))
        {
            LODTableAsset.Entry found = evilLodt.Entries.FirstOrDefault(e => e.BaseModelId.Value == modelAssetId);
            return found == null ? null : ToLegacyLodtEntry(found, host.Game);
        }

        return host.TryGetLegacyAsset(out AssetLODT lodt)
            ? lodt.Entries.FirstOrDefault(entry => entry.BaseModel == modelAssetId)
            : null;
    }

    public void AddOrUpdateEntry(EntryLODT entry, bool createTableIfMissing = false)
    {
        AssetHost host = getTableManager()?.GetLODTHost(createTableIfMissing);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out LODTableAsset evilLodt))
        {
            for (int i = evilLodt.Entries.Count - 1; i >= 0; i--)
            {
                if (evilLodt.Entries[i].BaseModelId.Value == entry.BaseModel)
                    evilLodt.Entries.RemoveAt(i);
            }
            evilLodt.Entries.Add(FromLegacyLodtEntry(entry));
        }
        else if (host.TryGetLegacyAsset(out AssetLODT lodt))
        {
            lodt.AddEntry(entry);
        }
    }

    public void RemoveEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetLODTHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out LODTableAsset evilLodt))
        {
            for (int i = evilLodt.Entries.Count - 1; i >= 0; i--)
            {
                if (evilLodt.Entries[i].BaseModelId.Value == modelAssetId)
                    evilLodt.Entries.RemoveAt(i);
            }
        }
        else if (host.TryGetLegacyAsset(out AssetLODT lodt))
        {
            lodt.RemoveEntry(modelAssetId);
        }
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetLODTHost(false)?.NotifyAssetChanged(triggerRenderUpdate);
    }

    private static EntryLODT ToLegacyLodtEntry(LODTableAsset.Entry entry, GameVersion game)
    {
        var result = new EntryLODT(game)
        {
            BaseModel = entry.BaseModelId.Value,
            MaxDistance = entry.NoRenderDistance,
            LOD1_Model = entry.Lod1ModelId.Value,
            LOD2_Model = entry.Lod2ModelId.Value,
            LOD3_Model = entry.Lod3ModelId.Value,
            LOD1_MinDistance = entry.Lod1Distance,
            LOD2_MinDistance = entry.Lod2Distance,
            LOD3_MinDistance = entry.Lod3Distance
        };
        result.Flags.FlagValueInt = entry.Flags;
        return result;
    }

    private static LODTableAsset.Entry FromLegacyLodtEntry(EntryLODT entry) =>
        new()
        {
            BaseModelId = new AssetId(entry.BaseModel),
            NoRenderDistance = entry.MaxDistance,
            Flags = entry.Flags.FlagValueInt,
            Lod1ModelId = new AssetId(entry.LOD1_Model),
            Lod2ModelId = new AssetId(entry.LOD2_Model),
            Lod3ModelId = new AssetId(entry.LOD3_Model),
            Lod1Distance = entry.LOD1_MinDistance,
            Lod2Distance = entry.LOD2_MinDistance,
            Lod3Distance = entry.LOD3_MinDistance
        };
}

internal sealed class TableManagerCollAccess : ISingleEntryTableAccess<EntryCOLL>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerCollAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetCOLLHost(false) != null;

    public EntryCOLL FindEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetCOLLHost(false);
        if (host == null)
            return null;

        if (host.TryGetEvilHopAsset(out CollisionTableAsset evilColl))
        {
            foreach (CollisionTableAsset.Entry entry in evilColl.Entries)
            {
                if (entry.ModelId.Value == modelAssetId)
                {
                    return new EntryCOLL
                    {
                        Model = entry.ModelId.Value,
                        CollisionModel = entry.CollisionModelId.Value,
                        CameraCollisionModel = entry.CameraCollisionModelId.Value
                    };
                }
            }
            return null;
        }

        return host.TryGetLegacyAsset(out AssetCOLL coll)
            ? coll.Entries.FirstOrDefault(entry => entry.Model == modelAssetId)
            : null;
    }

    public void AddOrUpdateEntry(EntryCOLL entry, bool createTableIfMissing = false)
    {
        AssetHost host = getTableManager()?.GetCOLLHost(createTableIfMissing);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out CollisionTableAsset evilColl))
        {
            for (int i = evilColl.Entries.Count - 1; i >= 0; i--)
            {
                if (evilColl.Entries[i].ModelId.Value == entry.Model)
                    evilColl.Entries.RemoveAt(i);
            }
            evilColl.Entries.Add(new CollisionTableAsset.Entry
            {
                ModelId = new AssetId(entry.Model),
                CollisionModelId = new AssetId(entry.CollisionModel),
                CameraCollisionModelId = new AssetId(entry.CameraCollisionModel)
            });
        }
        else if (host.TryGetLegacyAsset(out AssetCOLL coll))
        {
            coll.AddEntry(entry);
        }
    }

    public void RemoveEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetCOLLHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out CollisionTableAsset evilColl))
        {
            for (int i = evilColl.Entries.Count - 1; i >= 0; i--)
            {
                if (evilColl.Entries[i].ModelId.Value == modelAssetId)
                    evilColl.Entries.RemoveAt(i);
            }
        }
        else if (host.TryGetLegacyAsset(out AssetCOLL coll))
        {
            coll.RemoveEntry(modelAssetId);
        }
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetCOLLHost(false)?.NotifyAssetChanged(triggerRenderUpdate);
    }
}

internal sealed class TableManagerShdwAccess : ISingleEntryTableAccess<EntrySHDW>
{
    private readonly Func<TableAssetManager> getTableManager;

    public TableManagerShdwAccess(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    public bool HasTable => getTableManager()?.GetSHDWHost(false) != null;

    public EntrySHDW FindEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetSHDWHost(false);
        if (host == null)
            return null;

        if (host.TryGetEvilHopAsset(out SimpleShadowTableAsset evilShdw))
        {
            foreach (SimpleShadowTableAsset.Entry entry in evilShdw.Entries)
            {
                if (entry.ModelId.Value == modelAssetId)
                {
                    return new EntrySHDW
                    {
                        Model = entry.ModelId.Value,
                        ShadowModel = entry.ShadowModelId.Value,
                        Unknown = unchecked((int)entry.Unknown)
                    };
                }
            }
            return null;
        }

        return host.TryGetLegacyAsset(out AssetSHDW shdw)
            ? shdw.Entries.FirstOrDefault(entry => entry.Model == modelAssetId)
            : null;
    }

    public void AddOrUpdateEntry(EntrySHDW entry, bool createTableIfMissing = false)
    {
        AssetHost host = getTableManager()?.GetSHDWHost(createTableIfMissing);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out SimpleShadowTableAsset evilShdw))
        {
            for (int i = evilShdw.Entries.Count - 1; i >= 0; i--)
            {
                if (evilShdw.Entries[i].ModelId.Value == entry.Model)
                    evilShdw.Entries.RemoveAt(i);
            }
            evilShdw.Entries.Add(new SimpleShadowTableAsset.Entry
            {
                ModelId = new AssetId(entry.Model),
                ShadowModelId = new AssetId(entry.ShadowModel),
                Unknown = unchecked((uint)entry.Unknown)
            });
        }
        else if (host.TryGetLegacyAsset(out AssetSHDW shdw))
        {
            shdw.AddEntry(entry);
        }
    }

    public void RemoveEntry(uint modelAssetId)
    {
        AssetHost host = getTableManager()?.GetSHDWHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out SimpleShadowTableAsset evilShdw))
        {
            for (int i = evilShdw.Entries.Count - 1; i >= 0; i--)
            {
                if (evilShdw.Entries[i].ModelId.Value == modelAssetId)
                    evilShdw.Entries.RemoveAt(i);
            }
        }
        else if (host.TryGetLegacyAsset(out AssetSHDW shdw))
        {
            shdw.RemoveEntry(modelAssetId);
        }
    }

    public void NotifyChanged(bool triggerRenderUpdate)
    {
        getTableManager()?.GetSHDWHost(false)?.NotifyAssetChanged(triggerRenderUpdate);
    }
}
