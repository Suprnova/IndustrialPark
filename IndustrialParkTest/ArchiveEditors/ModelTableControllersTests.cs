using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.ArchiveEditors;

public class ModelTableControllersTests
{
    private sealed class FakePiptTableAccess : IPiptTableAccess
    {
        public List<PipeInfo> StoredEntries { get; } = [];
        public List<bool> Notifications { get; } = [];

        public IReadOnlyList<PipeInfo> GetEntriesForModel(uint modelAssetId) =>
            StoredEntries.Where(e => e.Model == modelAssetId).ToList();

        public void AddEntry(PipeInfo entry) => StoredEntries.Add(entry);

        public void ReplaceEntriesForModel(uint modelAssetId, IReadOnlyList<PipeInfo> entries)
        {
            StoredEntries.RemoveAll(e => e.Model == modelAssetId);
            StoredEntries.AddRange(entries);
        }

        public void NotifyChanged(bool triggerRenderUpdate) => Notifications.Add(triggerRenderUpdate);
    }

    private sealed class FakeSingleEntryTableAccess<TEntry> : ISingleEntryTableAccess<TEntry> where TEntry : class
    {
        private readonly Func<TEntry, uint> getModelId;
        private readonly Dictionary<uint, TEntry> entries = [];

        public FakeSingleEntryTableAccess(Func<TEntry, uint> getModelId, bool hasTable = true)
        {
            this.getModelId = getModelId;
            HasTable = hasTable;
        }

        public bool HasTable { get; set; }
        public List<bool> Notifications { get; } = [];

        public TEntry FindEntry(uint modelAssetId) =>
            HasTable && entries.TryGetValue(modelAssetId, out TEntry entry) ? entry : null;

        public void AddOrUpdateEntry(TEntry entry, bool createTableIfMissing = false)
        {
            if (!HasTable)
            {
                if (!createTableIfMissing)
                    return;
                HasTable = true;
            }

            entries[getModelId(entry)] = entry;
        }

        public void RemoveEntry(uint modelAssetId)
        {
            if (!HasTable)
                return;
            entries.Remove(modelAssetId);
        }

        public void NotifyChanged(bool triggerRenderUpdate)
        {
            if (HasTable)
                Notifications.Add(triggerRenderUpdate);
        }
    }

    [Fact]
    public void PiptController_EmptyList_DisablesMoveUpMoveDownAndDelete()
    {
        var access = new FakePiptTableAccess();
        var controller = new ModelPiptTableController(access);

        PiptEditorViewState state = controller.Select(0x11111111u, 0);

        Assert.Null(state.CurrentEntry);
        Assert.Equal(-1, state.CurrentIndex);
        Assert.Equal(0, state.TotalCount);
        Assert.Equal("0/0 entries", state.CountLabel);
        Assert.False(state.PropertyGridEnabled);
        Assert.False(state.CanMoveUp);
        Assert.False(state.CanMoveDown);
        Assert.False(state.CanDelete);
    }

    [Fact]
    public void PiptController_CreateNavigateModifyAndDelete_UpdatesStateCorrectly()
    {
        const uint modelId = 0x12345678u;
        var access = new FakePiptTableAccess();
        var controller = new ModelPiptTableController(access);

        PiptEditorViewState first = controller.CreateEntry(modelId, GameVersion.BFBB);
        Assert.NotNull(first.CurrentEntry);
        Assert.Equal(0, first.CurrentIndex);
        Assert.Equal(1, first.TotalCount);
        Assert.Equal("1/1 entries", first.CountLabel);
        Assert.True(first.PropertyGridEnabled);
        Assert.False(first.CanMoveUp);
        Assert.False(first.CanMoveDown);
        Assert.True(first.CanDelete);

        PiptEditorViewState second = controller.CreateEntry(modelId, GameVersion.BFBB);
        Assert.Equal(1, second.CurrentIndex);
        Assert.Equal(2, second.TotalCount);
        Assert.Equal("2/2 entries", second.CountLabel);
        Assert.True(second.CanMoveUp);
        Assert.False(second.CanMoveDown);

        PiptEditorViewState movedUp = controller.MoveUp(modelId);
        Assert.Equal(0, movedUp.CurrentIndex);
        Assert.Equal("1/2 entries", movedUp.CountLabel);
        Assert.False(movedUp.CanMoveUp);
        Assert.True(movedUp.CanMoveDown);

        PiptEditorViewState movedDown = controller.MoveDown(modelId);
        Assert.Equal(1, movedDown.CurrentIndex);
        Assert.True(movedDown.CanMoveUp);
        Assert.False(movedDown.CanMoveDown);

        controller.NotifyEntryModified(modelId);
        Assert.True(access.Notifications[^1]);

        Assert.True(controller.TryDeleteCurrent(modelId, out PiptEditorViewState afterFirstDelete));
        Assert.Equal(0, afterFirstDelete.CurrentIndex);
        Assert.Equal(1, afterFirstDelete.TotalCount);
        Assert.False(afterFirstDelete.CanMoveUp);
        Assert.False(afterFirstDelete.CanMoveDown);

        Assert.True(controller.TryDeleteCurrent(modelId, out PiptEditorViewState afterLastDelete));
        Assert.Equal(-1, afterLastDelete.CurrentIndex);
        Assert.Equal(0, afterLastDelete.TotalCount);
        Assert.Equal("0/0 entries", afterLastDelete.CountLabel);
        Assert.False(afterLastDelete.CanMoveUp);
        Assert.False(afterLastDelete.CanMoveDown);
        Assert.False(afterLastDelete.CanDelete);
        Assert.False(controller.TryDeleteCurrent(modelId, out _));
    }

    [Fact]
    public void PiptController_Refresh_ClampsIndexSelectsZeroWhenPreviouslyEmptyAndClearsWhenEmpty()
    {
        const uint modelId = 0x12345679u;
        var access = new FakePiptTableAccess();
        var controller = new ModelPiptTableController(access);

        // Start empty -> Refresh stays empty (-1)
        PiptEditorViewState empty = controller.Refresh(modelId);
        Assert.Equal(-1, empty.CurrentIndex);
        Assert.Equal(0, empty.TotalCount);
        Assert.Equal("0/0 entries", empty.CountLabel);
        Assert.False(empty.PropertyGridEnabled);

        // Entries added externally while previously empty -> Refresh selects index 0
        PipeInfo first = PipeInfo.Create(GameVersion.BFBB);
        first.Model = modelId;
        first.SubObjectBits.FlagValueInt = 11;
        PipeInfo second = PipeInfo.Create(GameVersion.BFBB);
        second.Model = modelId;
        second.SubObjectBits.FlagValueInt = 22;
        PipeInfo third = PipeInfo.Create(GameVersion.BFBB);
        third.Model = modelId;
        third.SubObjectBits.FlagValueInt = 33;
        access.StoredEntries.AddRange([first, second, third]);

        PiptEditorViewState populated = controller.Refresh(modelId);
        Assert.Equal(0, populated.CurrentIndex);
        Assert.Equal(3, populated.TotalCount);
        Assert.Equal("1/3 entries", populated.CountLabel);
        Assert.Equal(11u, populated.CurrentEntry.SubObjectBits.FlagValueInt);

        // Move to last entry (index 2 of 3), then remove last entry externally -> clamps to index 1
        controller.Select(modelId, 2);
        Assert.Equal(2, controller.CurrentIndex);

        access.StoredEntries.RemoveAt(2);
        PiptEditorViewState clampedTo1 = controller.Refresh(modelId);
        Assert.Equal(1, clampedTo1.CurrentIndex);
        Assert.Equal(2, clampedTo1.TotalCount);
        Assert.Equal("2/2 entries", clampedTo1.CountLabel);
        Assert.Equal(22u, clampedTo1.CurrentEntry.SubObjectBits.FlagValueInt);
        Assert.True(clampedTo1.CanMoveUp);
        Assert.False(clampedTo1.CanMoveDown);

        // Remove another entry externally -> clamps from index 1 to index 0
        access.StoredEntries.RemoveAt(1);
        PiptEditorViewState clampedTo0 = controller.Refresh(modelId);
        Assert.Equal(0, clampedTo0.CurrentIndex);
        Assert.Equal(1, clampedTo0.TotalCount);
        Assert.Equal("1/1 entries", clampedTo0.CountLabel);
        Assert.Equal(11u, clampedTo0.CurrentEntry.SubObjectBits.FlagValueInt);
        Assert.False(clampedTo0.CanMoveUp);
        Assert.False(clampedTo0.CanMoveDown);

        // Remove remaining entry externally -> drops cleanly to empty state (-1)
        access.StoredEntries.Clear();
        PiptEditorViewState cleared = controller.Refresh(modelId);
        Assert.Equal(-1, cleared.CurrentIndex);
        Assert.Equal(0, cleared.TotalCount);
        Assert.Equal("0/0 entries", cleared.CountLabel);
        Assert.False(cleared.PropertyGridEnabled);
        Assert.False(cleared.CanDelete);
    }

    [Fact]
    public void LodtController_MissingEntry_ResetsButtonTextToCreate()
    {
        const uint modelId = 0x22222222u;
        var access = new FakeSingleEntryTableAccess<EntryLODT>(e => e.BaseModel, hasTable: false);
        var controller = new SingleEntryTableController<EntryLODT>(access);

        SingleEntryTableViewState<EntryLODT> initial = controller.Refresh(modelId);
        Assert.False(initial.HasEntry);
        Assert.Equal("Create", initial.ActionButtonText);
        Assert.False(initial.PropertyGridEnabled);

        SingleEntryTableViewState<EntryLODT> created = controller.ToggleCreateOrRemove(
            modelId,
            () => new EntryLODT(GameVersion.BFBB) { BaseModel = modelId });
        Assert.True(created.HasEntry);
        Assert.Equal("Remove", created.ActionButtonText);
        Assert.True(created.PropertyGridEnabled);

        // Removing externally and refreshing must still reset button text to "Create".
        access.RemoveEntry(modelId);
        SingleEntryTableViewState<EntryLODT> afterExternalRemove = controller.Refresh(modelId);
        Assert.False(afterExternalRemove.HasEntry);
        Assert.Equal("Create", afterExternalRemove.ActionButtonText);
        Assert.False(afterExternalRemove.PropertyGridEnabled);

        // Create and toggle remove via controller.
        controller.ToggleCreateOrRemove(modelId, () => new EntryLODT(GameVersion.BFBB) { BaseModel = modelId });
        SingleEntryTableViewState<EntryLODT> removed = controller.ToggleCreateOrRemove(
            modelId,
            () => new EntryLODT(GameVersion.BFBB) { BaseModel = modelId });
        Assert.False(removed.HasEntry);
        Assert.Equal("Create", removed.ActionButtonText);
        Assert.False(removed.PropertyGridEnabled);
    }

    [Fact]
    public void ShdwController_CreateModifyAndRemove_ProjectsExpectedStates()
    {
        const uint modelId = 0x33333333u;
        var access = new FakeSingleEntryTableAccess<EntrySHDW>(e => e.Model, hasTable: false);
        var controller = new SingleEntryTableController<EntrySHDW>(access);

        Assert.False(controller.NotifyEntryModified());

        SingleEntryTableViewState<EntrySHDW> created = controller.ToggleCreateOrRemove(
            modelId,
            () => new EntrySHDW { Model = modelId });
        Assert.True(created.HasEntry);
        Assert.Equal("Remove", created.ActionButtonText);
        Assert.True(created.PropertyGridEnabled);

        Assert.True(controller.NotifyEntryModified());
        Assert.Equal([false, true], access.Notifications);

        SingleEntryTableViewState<EntrySHDW> removed = controller.ToggleCreateOrRemove(
            modelId,
            () => new EntrySHDW { Model = modelId });
        Assert.False(removed.HasEntry);
        Assert.Equal("Create", removed.ActionButtonText);
        Assert.False(removed.PropertyGridEnabled);
    }

    [Fact]
    public void CollController_ApplyImportedCollisionModel_HandlesNullTableWithoutThrowing()
    {
        const uint modelId = 0x44444444u;
        var access = new FakeSingleEntryTableAccess<EntryCOLL>(e => e.Model, hasTable: false);
        var controller = new ModelCollTableController(access);

        var removedIds = new List<uint>();
        CollImportUpdateResult result = controller.ApplyImportedCollisionModel(
            modelId,
            importedCollisionModelId: 0x99999999u,
            removeReplacedCollisionModel: removedIds.Add);

        Assert.False(result.Updated);
        Assert.Equal(0u, result.ReplacedCollisionModelId);
        Assert.False(result.ViewState.HasEntry);
        Assert.Equal("Create", result.ViewState.ActionButtonText);
        Assert.Empty(removedIds);
        Assert.Empty(access.Notifications);
    }

    [Fact]
    public void CollController_ApplyImportedCollisionModel_ReplacesExistingCollisionModelAndNotifies()
    {
        const uint modelId = 0x55555555u;
        const uint oldCollId = 0xAAAA0001u;
        const uint newCollId = 0xBBBB0002u;

        var access = new FakeSingleEntryTableAccess<EntryCOLL>(e => e.Model, hasTable: true);
        access.AddOrUpdateEntry(new EntryCOLL { Model = modelId, CollisionModel = oldCollId });
        var controller = new ModelCollTableController(access);

        var removedIds = new List<uint>();
        CollImportUpdateResult result = controller.ApplyImportedCollisionModel(
            modelId,
            importedCollisionModelId: newCollId,
            removeReplacedCollisionModel: removedIds.Add);

        Assert.True(result.Updated);
        Assert.Equal(oldCollId, result.ReplacedCollisionModelId);
        Assert.Equal([oldCollId], removedIds);
        Assert.True(result.ViewState.HasEntry);
        Assert.Equal("Remove", result.ViewState.ActionButtonText);
        Assert.Equal((AssetID)newCollId, result.ViewState.Entry.CollisionModel);
        Assert.Equal([false], access.Notifications);
    }
}
