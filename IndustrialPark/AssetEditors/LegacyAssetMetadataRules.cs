using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System.ComponentModel;
using System.Drawing.Design;
using System.Numerics;

namespace IndustrialPark.AssetEditors;

internal static class LegacyAssetMetadataRules
{
    internal const string BaseCategory = "\t\t\t\t\tBase";
    internal const string EntityReferencesCategory = "\t\t\t\tEntity References";
    internal const string EntityFlagsCategory = "\t\t\tEntity Flags";
    internal const string EntityPlacementCategory = "\t\tEntity Placement";
    internal const string EntityColorCategory = "\tEntity Color";
    internal const string ScaleDescription = "(X, Y, Z) scale must be uniform on all 3 axes for solid objects, otherwise risking collision glitches. To circumvent this, use the 'Bake Scale' function to create a copy of the model with a non-uniform scale applied.";

    internal static void Register(AssetMetadataRegistry registry)
    {
        // Core ID, Vector & Color types mapped to converters & editors in the UI descriptor layer
        registry.RegisterType(typeof(AssetID), typeof(HexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetId), typeof(AssetIdHexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetColor), typeof(AssetColorTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(Vector2), typeof(Vector2TypeConverter));
        registry.RegisterType(typeof(Vector3), typeof(Vector3TypeConverter));
        registry.RegisterType(typeof(Vector4), typeof(Vector4TypeConverter));
        registry.RegisterType(typeof(Rgba), typeof(EvilHopRgbaTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(Rgb), typeof(EvilHopRgbTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));

        // CutsceneDataData relocated ByteArrayEditor bindings
        registry.RegisterProperty(typeof(CutsceneDataData), nameof(CutsceneDataData.ExportData), new PropertyMetadataOverride
        {
            EditorType = typeof(ByteArrayEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(CutsceneDataData), nameof(CutsceneDataData.ImportData), new PropertyMetadataOverride
        {
            EditorType = typeof(ByteArrayEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // GenericAssetDataContainer
        registry.RegisterType(typeof(GenericAssetDataContainer), typeof(ExpandableObjectConverter));
        registry.RegisterProperty(typeof(GenericAssetDataContainer), nameof(GenericAssetDataContainer.game), new PropertyMetadataOverride { IsBrowsable = false });

        // Asset
        registry.RegisterProperty(typeof(Asset), nameof(Asset.isSelected), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.SkipBuildTesting), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.assetID), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetKind), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.IsJspInfo), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetInfo), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetInfoLinks), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.TypeString), new PropertyMetadataOverride { IsBrowsable = false });

        // BaseAsset
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.BaseAssetType), new PropertyMetadataOverride { Category = BaseCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.BaseFlags), new PropertyMetadataOverride { Category = BaseCategory, IsBrowsable = false });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.EnabledOnStart), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            DisplayName = "Enabled On Start",
            Description = "If true, asset is enabled on start. If false, it starts disabled. Enabled assets can send and receive events. Disabled assets cannot. Use the Enable and Disable events to control this at runtime."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.StateIsPersistent), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            DisplayName = "Persistent",
            Description = "Asset state, such as Enabled/Disabled and certain other fields for specific types, is saved to the save file and persists after deaths and reloads. All non persistent assets are reset on loads and player respawns."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.UnknownAlwaysTrue), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            DisplayName = "Unknown",
            Description = "Always true"
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.VisibleDuringCutscenes), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            DisplayName = "Visible During Cutscenes",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.ReceiveShadows), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            DisplayName = "Receive Shadows",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.Links), new PropertyMetadataOverride
        {
            Category = BaseCategory,
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
    }
}
