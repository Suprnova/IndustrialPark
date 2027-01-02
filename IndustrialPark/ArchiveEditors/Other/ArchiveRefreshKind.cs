using System;

namespace IndustrialPark.ArchiveEditors.Other;

[Flags]
public enum ArchiveRefreshKind
{
    None = 0,
    LayerList = 1,
    AssetMutations = 2,
    Layout = 4,
    LayerMetadata = 8,
    Menus = 16,
    Autocomplete = 32,
    ReferencedTransforms = 64,
    AssetReferences = 128,
    LinkAutocomplete = 256,
}
