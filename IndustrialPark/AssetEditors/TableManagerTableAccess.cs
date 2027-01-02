using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.ArchiveEditors;

internal abstract class TableManagerAccessBase
{
    private readonly Func<TableAssetManager> getTableManager;

    protected TableManagerAccessBase(Func<TableAssetManager> getTableManager)
    {
        this.getTableManager = getTableManager ?? throw new ArgumentNullException(nameof(getTableManager));
    }

    protected AssetHost GetHost(bool createIfMissing)
    {
        TableAssetManager manager = getTableManager();
        return manager != null ? ResolveHost(manager, createIfMissing) : null;
    }

    protected abstract AssetHost ResolveHost(TableAssetManager manager, bool createIfMissing);

    public void NotifyChanged(bool triggerRenderUpdate) =>
        GetHost(false)?.NotifyAssetChanged(triggerRenderUpdate);

    protected static void RemoveMatching<TItem>(IList<TItem> items, Func<TItem, bool> predicate)
    {
        for (int i = items.Count - 1; i >= 0; i--)
            if (predicate(items[i]))
                items.RemoveAt(i);
    }
}

internal abstract class SingleEntryTableManagerAccessBase<TEvilHopAsset, TEvilHopEntry, TEntry>
    : TableManagerAccessBase, ISingleEntryTableAccess<TEntry>
    where TEvilHopAsset : EvilAsset
    where TEntry : class
{
    protected SingleEntryTableManagerAccessBase(Func<TableAssetManager> getTableManager) : base(getTableManager) { }

    public bool HasTable => GetHost(false) != null;

    public TEntry FindEntry(uint modelAssetId)
    {
        AssetHost host = GetHost(false);
        if (host == null)
            return null;

        if (host.TryGetEvilHopAsset(out TEvilHopAsset evilAsset))
        {
            foreach (TEvilHopEntry entry in GetEvilHopEntries(evilAsset))
                if (GetEvilHopModelId(entry) == modelAssetId)
                    return ToLegacyEntry(entry, host.Game);
        }

        return null;
    }

    public void AddOrUpdateEntry(TEntry entry, bool createTableIfMissing = false)
    {
        AssetHost host = GetHost(createTableIfMissing);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out TEvilHopAsset evilAsset))
        {
            IList<TEvilHopEntry> entries = GetEvilHopEntries(evilAsset);
            uint modelId = GetEntryModelId(entry);
            RemoveMatching(entries, e => GetEvilHopModelId(e) == modelId);
            entries.Add(FromLegacyEntry(entry));
        }
    }

    public void RemoveEntry(uint modelAssetId)
    {
        AssetHost host = GetHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out TEvilHopAsset evilAsset))
            RemoveMatching(GetEvilHopEntries(evilAsset), e => GetEvilHopModelId(e) == modelAssetId);
    }

    protected abstract IList<TEvilHopEntry> GetEvilHopEntries(TEvilHopAsset asset);
    protected abstract uint GetEvilHopModelId(TEvilHopEntry entry);
    protected abstract uint GetEntryModelId(TEntry entry);
    protected abstract TEntry ToLegacyEntry(TEvilHopEntry entry, GameVersion game);
    protected abstract TEvilHopEntry FromLegacyEntry(TEntry entry);
}

internal sealed class TableManagerPiptAccess : TableManagerAccessBase, IPiptTableAccess
{
    public TableManagerPiptAccess(Func<TableAssetManager> getTableManager) : base(getTableManager) { }

    protected override AssetHost ResolveHost(TableAssetManager manager, bool createIfMissing) =>
        manager.GetPIPTHost(createIfMissing);

    public IReadOnlyList<PipeInfo> GetEntriesForModel(uint modelAssetId)
    {
        AssetHost host = GetHost(false);
        if (host == null)
            return Array.Empty<PipeInfo>();

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            var result = new List<PipeInfo>();
            foreach (PipeInfoTableAsset.Entry entry in evilPipt.Entries)
                if (entry.ModelId.Value == modelAssetId)
                    result.Add(ToLegacyPipeInfo(entry, host.Game));
            return result;
        }

        return Array.Empty<PipeInfo>();
    }

    public void AddEntry(PipeInfo entry)
    {
        AssetHost host = GetHost(true);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
            evilPipt.Entries.Add(FromLegacyPipeInfo(entry));
    }

    public void ReplaceEntriesForModel(uint modelAssetId, IReadOnlyList<PipeInfo> entries)
    {
        AssetHost host = GetHost(false);
        if (host == null)
            return;

        if (host.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            RemoveMatching(evilPipt.Entries, e => e.ModelId.Value == modelAssetId);
            foreach (PipeInfo entry in entries)
                evilPipt.Entries.Add(FromLegacyPipeInfo(entry));
        }
    }

    internal static PipeInfo ToLegacyPipeInfo(PipeInfoTableAsset.Entry entry, GameVersion game)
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

internal sealed class TableManagerLodtAccess
    : SingleEntryTableManagerAccessBase<LODTableAsset, LODTableAsset.Entry, EntryLODT>
{
    public TableManagerLodtAccess(Func<TableAssetManager> getTableManager) : base(getTableManager) { }

    protected override AssetHost ResolveHost(TableAssetManager manager, bool createIfMissing) => manager.GetLODTHost(createIfMissing);
    protected override IList<LODTableAsset.Entry> GetEvilHopEntries(LODTableAsset asset) => asset.Entries;
    protected override uint GetEvilHopModelId(LODTableAsset.Entry entry) => entry.BaseModelId.Value;
    protected override uint GetEntryModelId(EntryLODT entry) => entry.BaseModel;

    protected override EntryLODT ToLegacyEntry(LODTableAsset.Entry entry, GameVersion game)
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

    protected override LODTableAsset.Entry FromLegacyEntry(EntryLODT entry) => new()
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

internal sealed class TableManagerCollAccess
    : SingleEntryTableManagerAccessBase<CollisionTableAsset, CollisionTableAsset.Entry, EntryCOLL>
{
    public TableManagerCollAccess(Func<TableAssetManager> getTableManager) : base(getTableManager) { }

    protected override AssetHost ResolveHost(TableAssetManager manager, bool createIfMissing) => manager.GetCOLLHost(createIfMissing);
    protected override IList<CollisionTableAsset.Entry> GetEvilHopEntries(CollisionTableAsset asset) => asset.Entries;
    protected override uint GetEvilHopModelId(CollisionTableAsset.Entry entry) => entry.ModelId.Value;
    protected override uint GetEntryModelId(EntryCOLL entry) => entry.Model;

    protected override EntryCOLL ToLegacyEntry(CollisionTableAsset.Entry entry, GameVersion game) => new()
    {
        Model = entry.ModelId.Value,
        CollisionModel = entry.CollisionModelId.Value,
        CameraCollisionModel = entry.CameraCollisionModelId.Value
    };

    protected override CollisionTableAsset.Entry FromLegacyEntry(EntryCOLL entry) => new()
    {
        ModelId = new AssetId(entry.Model),
        CollisionModelId = new AssetId(entry.CollisionModel),
        CameraCollisionModelId = new AssetId(entry.CameraCollisionModel)
    };
}

internal sealed class TableManagerShdwAccess
    : SingleEntryTableManagerAccessBase<SimpleShadowTableAsset, SimpleShadowTableAsset.Entry, EntrySHDW>
{
    public TableManagerShdwAccess(Func<TableAssetManager> getTableManager) : base(getTableManager) { }

    protected override AssetHost ResolveHost(TableAssetManager manager, bool createIfMissing) => manager.GetSHDWHost(createIfMissing);
    protected override IList<SimpleShadowTableAsset.Entry> GetEvilHopEntries(SimpleShadowTableAsset asset) => asset.Entries;
    protected override uint GetEvilHopModelId(SimpleShadowTableAsset.Entry entry) => entry.ModelId.Value;
    protected override uint GetEntryModelId(EntrySHDW entry) => entry.Model;

    protected override EntrySHDW ToLegacyEntry(SimpleShadowTableAsset.Entry entry, GameVersion game) => new()
    {
        Model = entry.ModelId.Value,
        ShadowModel = entry.ShadowModelId.Value,
        Unknown = unchecked((int)entry.Unknown)
    };

    protected override SimpleShadowTableAsset.Entry FromLegacyEntry(EntrySHDW entry) => new()
    {
        ModelId = new AssetId(entry.Model),
        ShadowModelId = new AssetId(entry.ShadowModel),
        Unknown = unchecked((uint)entry.Unknown)
    };
}
