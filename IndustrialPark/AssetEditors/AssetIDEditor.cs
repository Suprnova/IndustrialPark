using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors
{
    public class AssetIDEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            uint rawId = value switch
            {
                AssetID assetID => assetID,
                AssetId evilHopAssetId => evilHopAssetId.Value,
                uint rawUInt => rawUInt,
                _ => 0
            };

            if (rawId != 0)
            {
                var editorService = provider?.GetService(typeof(IAssetEditorService)) as IAssetEditorService
                    ?? AssetServices.EditorService;
                editorService?.OpenAssetEditor(rawId);
            }

            return value;
        }
    }
}
