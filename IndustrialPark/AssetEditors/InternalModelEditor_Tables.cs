using IndustrialPark.Assets;
using System;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalModelEditor
    {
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

        private void buttonCreatePipeInfo_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyPiptViewState(piptController.CreateEntry(GetAssetID(), asset.game));
            }
        }

        private void buttonDeletePipeInfo_Click(object sender, EventArgs e)
        {
            using (archiveEditor.BeginTransactionScope())
            {
                if (piptController.TryDeleteCurrent(GetAssetID(), out PiptEditorViewState state))
                    ApplyPiptViewState(state);
            }
        }

        private void buttonArrowUp_Click(object sender, EventArgs e)
        {
            ApplyPiptViewState(piptController.MoveUp(GetAssetID()));
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            ApplyPiptViewState(piptController.MoveDown(GetAssetID()));
        }

        private void propertyGridPipeInfo_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            piptController.NotifyEntryModified(GetAssetID());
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
            using (archiveEditor.BeginTransactionScope())
            {
                ApplyLodtViewState(lodtController.ToggleCreateOrRemove(GetAssetID(), () =>
                {
                    var entry = new EntryLODT(archiveEditor.archive.Game)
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
            if (propertyGridLevelOfDetail.SelectedObject == null)
                return;
            lodtController.NotifyEntryModified();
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
            using (archiveEditor.BeginTransactionScope())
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
            if (propertyGridCollision.SelectedObject == null)
                return;
            collController.NotifyEntryModified();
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
            using (archiveEditor.BeginTransactionScope())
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
            if (propertyGridShadow.SelectedObject == null)
                return;
            shdwController.NotifyEntryModified();
        }
    }
}
