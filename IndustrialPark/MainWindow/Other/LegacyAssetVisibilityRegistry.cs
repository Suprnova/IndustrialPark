using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using IndustrialPark.Rendering;

namespace IndustrialPark.MainWindow.Other;

public sealed class LegacyAssetVisibilityRegistry : IAssetVisibilityRegistry
{
    private readonly record struct VisibilityAccessor(Func<bool> GetHidden, Action<bool> SetHidden);

    private static readonly Lazy<LegacyAssetVisibilityRegistry> SharedInstance =
        new(() => new LegacyAssetVisibilityRegistry(AssetVisibilityState.Default));

    public static LegacyAssetVisibilityRegistry Instance => SharedInstance.Value;

    private readonly AssetVisibilityState state;
    private readonly Dictionary<AssetKind, VisibilityAccessor> accessors;
    private readonly AssetKind[] orderedKinds;

    public LegacyAssetVisibilityRegistry()
        : this(new AssetVisibilityState())
    {
    }

    public LegacyAssetVisibilityRegistry(AssetVisibilityState state)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state));
        orderedKinds = AssetVisibilityState.DefaultAssetKinds;
    }

    public LegacyAssetVisibilityRegistry(IReadOnlyDictionary<AssetKind, (Func<bool> GetHidden, Action<bool> SetHidden)> customAccessors)
    {
        ArgumentNullException.ThrowIfNull(customAccessors);

        accessors = new Dictionary<AssetKind, VisibilityAccessor>(customAccessors.Count);
        orderedKinds = new AssetKind[customAccessors.Count];
        int index = 0;
        foreach (var (kind, pair) in customAccessors)
        {
            accessors[kind] = new VisibilityAccessor(pair.GetHidden, pair.SetHidden);
            orderedKinds[index++] = kind;
        }
    }

    public IReadOnlyCollection<AssetKind> RegisteredAssetKinds =>
        state != null ? state.RegisteredAssetKinds : orderedKinds;

    public bool Contains(AssetKind assetKind) =>
        state != null ? state.Contains(assetKind) : accessors.ContainsKey(assetKind);

    public bool IsHidden(AssetKind assetKind)
    {
        if (state != null)
            return state.IsHidden(assetKind);

        return accessors.TryGetValue(assetKind, out var accessor) && accessor.GetHidden();
    }

    public bool IsVisible(AssetKind assetKind) => !IsHidden(assetKind);

    public void SetHidden(AssetKind assetKind, bool hidden)
    {
        if (state != null)
        {
            state.SetHidden(assetKind, hidden);
            return;
        }

        if (accessors.TryGetValue(assetKind, out var accessor))
            accessor.SetHidden(hidden);
    }

    public void SetVisible(AssetKind assetKind, bool visible) => SetHidden(assetKind, !visible);

    public bool ToggleHidden(AssetKind assetKind)
    {
        if (state != null)
            return state.ToggleHidden(assetKind);

        if (!accessors.TryGetValue(assetKind, out var accessor))
            return false;
        bool nextHidden = !accessor.GetHidden();
        accessor.SetHidden(nextHidden);
        return nextHidden;
    }

    public void SetAllVisible()
    {
        if (state != null)
        {
            state.SetAllVisible();
            return;
        }

        for (int i = 0; i < orderedKinds.Length; i++)
            accessors[orderedKinds[i]].SetHidden(false);
    }

    public Dictionary<string, bool> ExportDontRenderFlags()
    {
        if (state != null)
            return state.ExportDontRenderFlags();

        var result = new Dictionary<string, bool>(orderedKinds.Length);
        for (int i = 0; i < orderedKinds.Length; i++)
        {
            AssetKind kind = orderedKinds[i];
            result[LegacyAssetNameTable.GetLegacyName(kind)] = accessors[kind].GetHidden();
        }
        return result;
    }

    public void ImportDontRenderFlags(IReadOnlyDictionary<string, bool> dontRenderFlags, bool defaultHidden = true)
    {
        if (state != null)
        {
            state.ImportDontRenderFlags(dontRenderFlags, defaultHidden);
            return;
        }

        if (dontRenderFlags == null)
            return;

        for (int i = 0; i < orderedKinds.Length; i++)
        {
            AssetKind kind = orderedKinds[i];
            string legacyKey = LegacyAssetNameTable.GetLegacyName(kind);

            bool value = dontRenderFlags.TryGetValue(legacyKey, out bool v) ? v
                : LegacyAssetNameTable.TryGetUnambiguousCanonicalName(kind, out string canonicalKey)
                  && dontRenderFlags.TryGetValue(canonicalKey, out v) ? v
                : defaultHidden;

            accessors[kind].SetHidden(value);
        }
    }
}
