using IndustrialPark.Archives;
using System.Collections.Generic;

namespace IndustrialPark.MainWindow.Other;

public interface IAssetVisibilityRegistry
{
    IReadOnlyCollection<AssetKind> RegisteredAssetKinds { get; }

    bool Contains(AssetKind assetKind);

    /// <summary>
    /// Returns true if assets of the given kind are currently hidden (dontRender == true).
    /// </summary>
    bool IsHidden(AssetKind assetKind);

    /// <summary>
    /// Returns true if assets of the given kind are currently visible (dontRender == false).
    /// </summary>
    bool IsVisible(AssetKind assetKind);

    void SetHidden(AssetKind assetKind, bool hidden);

    void SetVisible(AssetKind assetKind, bool visible);

    /// <summary>
    /// Toggles visibility for the given asset kind and returns the new IsHidden (dontRender) value.
    /// </summary>
    bool ToggleHidden(AssetKind assetKind);

    void SetAllVisible();

    /// <summary>
    /// Exports all registered asset visibility flags keyed by legacy Industrial Park asset names
    /// for ProjectJson.dontRender serialization.
    /// </summary>
    Dictionary<string, bool> ExportDontRenderFlags();

    /// <summary>
    /// Applies dontRender flags from a project file, matching legacy names first and falling back to canonical names.
    /// </summary>
    void ImportDontRenderFlags(IReadOnlyDictionary<string, bool> dontRenderFlags, bool defaultHidden = true);
}
