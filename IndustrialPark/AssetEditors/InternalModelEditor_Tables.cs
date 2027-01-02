using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Windows.Forms;
using IndustrialPark.AssetEditors.Wrappers;

namespace IndustrialPark.AssetEditors
{
    public partial class InternalModelEditor
    {
        private void OnTrackedTableChanged(AssetType tableType)
        {
            if (asset.assetType != AssetType.Model)
                return;

            MarshalToUiThread(() =>
            {
                if (Lifecycle.IsClosed || IsDisposed)
                    return;

                ReloadTableBox(tableType);
            });
        }

        private IDisposable SuppressTableSync(AssetType tableType) =>
            tableSyncCoordinator?.SuppressNotifications(tableType);

        private void ReloadAllTableBoxes()
        {
            RefreshPiptBox();
            SetupLodtBox();
            SetupCollBox();
            SetupShdwBox();
        }

        private void ReloadTableBox(AssetType tableType)
        {
            switch (tableType)
            {
                case AssetType.PipeInfoTable:
                    RefreshPiptBox();
                    RefreshGridIfAlive(propertyGridPipeInfo);
                    break;
                case AssetType.LODTable:
                    SetupLodtBox();
                    RefreshGridIfAlive(propertyGridLevelOfDetail);
                    break;
                case AssetType.CollisionTable:
                    SetupCollBox();
                    RefreshGridIfAlive(propertyGridCollision);
                    break;
                case AssetType.SimpleShadowTable:
                    SetupShdwBox();
                    RefreshGridIfAlive(propertyGridShadow);
                    break;
            }
        }

        private static void RefreshGridIfAlive(PropertyGrid grid)
        {
            if (grid != null && !grid.IsDisposed && !grid.Disposing)
                grid.Refresh();
        }

        private void ApplyPiptViewState(PiptEditorViewState state)
        {
            if (state.CurrentEntry != null)
            {
                propertyGridPipeInfo.Enabled = state.PropertyGridEnabled;
                var descriptor = DynamicTypeDescriptor.Create(state.CurrentEntry);
                descriptor.RemoveProperty(nameof(PipeInfo.Model));
                propertyGridPipeInfo.SelectedObject = descriptor;
            }
            else
            {
                propertyGridPipeInfo.SelectedObject = null;
                propertyGridPipeInfo.Enabled = false;
            }

            labelPipeInfos.Text = state.CountLabel;
            buttonArrowUp.Enabled = state.CanMoveUp;
            buttonArrowDown.Enabled = state.CanMoveDown;
            buttonDeletePipeInfo.Enabled = state.CanDelete;
        }

        private void SetupPiptBox(int index)
        {
            ApplyPiptViewState(piptController.Select(GetAssetID(), index));
        }

        private void RefreshPiptBox()
        {
            ApplyPiptViewState(piptController.Refresh(GetAssetID()));
        }

        private bool TryBeginTablePropertyEdit(AssetType tableType)
        {
            if (CanStartEditorAction(requireArchive: true))
                return true;

            if (ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(
                    Lifecycle.IsClosed,
                    IsDisposed,
                    Disposing,
                    assetHost,
                    archiveEditor?.archive))
            {
                ReloadTableBox(tableType);
            }

            return false;
        }

        private void buttonCreatePipeInfo_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            using (archiveEditor.BeginTransactionScope())
            using (SuppressTableSync(AssetType.PipeInfoTable))
            {
                ApplyPiptViewState(piptController.CreateEntry(GetAssetID(), asset.game));
            }
        }

        private void buttonDeletePipeInfo_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            using (archiveEditor.BeginTransactionScope())
            using (SuppressTableSync(AssetType.PipeInfoTable))
            {
                if (piptController.TryDeleteCurrent(GetAssetID(), out PiptEditorViewState state))
                    ApplyPiptViewState(state);
            }
        }

        private void buttonArrowUp_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            ApplyPiptViewState(piptController.MoveUp(GetAssetID()));
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            ApplyPiptViewState(piptController.MoveDown(GetAssetID()));
        }

        private void propertyGridPipeInfo_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (!TryBeginTablePropertyEdit(AssetType.PipeInfoTable))
                return;

            using (SuppressTableSync(AssetType.PipeInfoTable))
            {
                piptController.NotifyEntryModified(GetAssetID());
            }
        }

        private void ApplyLodtViewState(SingleEntryTableViewState<EntryLODT> state)
        {
            buttonCreateLevelOfDetail.Text = state.ActionButtonText;
            propertyGridLevelOfDetail.Enabled = state.PropertyGridEnabled;
            propertyGridLevelOfDetail.SelectedObject = state.HasEntry ? new LodtWrapper(state.Entry) : null;
        }

        private void SetupLodtBox()
        {
            ApplyLodtViewState(lodtController.Refresh(GetAssetID()));
        }

        private void buttonCreateLevelOfDetail_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true) || archiveEditor?.archive is not Archive archive)
                return;

            using (archiveEditor.BeginTransactionScope())
            using (SuppressTableSync(AssetType.LODTable))
            {
                ApplyLodtViewState(lodtController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntryLODT(archive.Game)
                    {
                        BaseModel = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridLevelOfDetail_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (!TryBeginTablePropertyEdit(AssetType.LODTable))
                return;
            if (propertyGridLevelOfDetail.SelectedObject == null)
                return;
            using (SuppressTableSync(AssetType.LODTable))
            {
                lodtController.NotifyEntryModified();
            }
        }

        private void ApplyCollViewState(SingleEntryTableViewState<EntryCOLL> state)
        {
            buttonCreateCollision.Text = state.ActionButtonText;
            propertyGridCollision.Enabled = state.PropertyGridEnabled;
            propertyGridCollision.SelectedObject = state.HasEntry ? new CollWrapper(state.Entry) : null;
            buttonImportColl.Enabled = state.HasEntry;
        }

        private void SetupCollBox()
        {
            ApplyCollViewState(collController.Refresh(GetAssetID()));
        }

        private void buttonCreateCollision_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            using (archiveEditor.BeginTransactionScope())
            using (SuppressTableSync(AssetType.CollisionTable))
            {
                ApplyCollViewState(collController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntryCOLL()
                    {
                        Model = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridCollision_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (!TryBeginTablePropertyEdit(AssetType.CollisionTable))
                return;
            if (propertyGridCollision.SelectedObject == null)
                return;
            using (SuppressTableSync(AssetType.CollisionTable))
            {
                collController.NotifyEntryModified();
            }
        }

        private void ApplyShdwViewState(SingleEntryTableViewState<EntrySHDW> state)
        {
            buttonCreateShadow.Text = state.ActionButtonText;
            propertyGridShadow.Enabled = state.PropertyGridEnabled;
            propertyGridShadow.SelectedObject = state.HasEntry ? new ShdwWrapper(state.Entry) : null;
        }

        private void SetupShdwBox()
        {
            ApplyShdwViewState(shdwController.Refresh(GetAssetID()));
        }

        private void buttonCreateShadow_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: true))
                return;

            using (archiveEditor.BeginTransactionScope())
            using (SuppressTableSync(AssetType.SimpleShadowTable))
            {
                ApplyShdwViewState(shdwController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntrySHDW()
                    {
                        Model = GetAssetID()
                    };
                    entry.SetGame(asset.game);
                    return entry;
                }));
            }
        }

        private void propertyGridShadow_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            if (!TryBeginTablePropertyEdit(AssetType.SimpleShadowTable))
                return;
            if (propertyGridShadow.SelectedObject == null)
                return;
            using (SuppressTableSync(AssetType.SimpleShadowTable))
            {
                shdwController.NotifyEntryModified();
            }
        }
    }
}
