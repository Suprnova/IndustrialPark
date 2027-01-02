using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.MainWindow.Other
{
    public enum ToolbarArchiveUpdateKind
    {
        None,
        RefreshArchives,
        RefreshLayers
    }

    public readonly record struct ToolbarLayerDropdownState(bool Enabled, string ToolTipText);

    public static class ToolbarStateCoordinator
    {
        public const int MaxToolbarAssetTypes = 10;

        public static readonly AssetKind[] DefaultToolbarAssetTypes =
        [
            AssetType.Trigger,
            AssetType.Volume,
            AssetType.MovePoint,
            AssetType.SoundFX,
            AssetType.SoundEffect,
        ];

        public static IEnumerable<AssetKind> ParseToolbarAssetTypes(IEnumerable<string> names, IAssetVisibilityRegistry registry = null)
        {
            if (names == null)
                yield break;

            var activeRegistry = registry ?? LegacyAssetVisibilityRegistry.Instance;
            foreach (var name in names)
            {
                if (LegacyAssetNameTable.TryParse(name, out AssetKind assetKind) && activeRegistry.Contains(assetKind))
                    yield return assetKind;
            }
        }

        public static List<AssetKind> NormalizeToolbarAssetTypes(
            IEnumerable<AssetKind> assetTypes,
            IAssetVisibilityRegistry registry)
        {
            if (assetTypes == null || registry == null)
                return [];

            return assetTypes
                .Where(registry.Contains)
                .Distinct()
                .Take(MaxToolbarAssetTypes)
                .ToList();
        }

        public static bool TryToggleToolbarAssetType(
            IReadOnlyList<AssetKind> currentTypes,
            AssetKind assetType,
            bool isChecked,
            out List<AssetKind> updatedTypes)
        {
            var current = currentTypes ?? [];

            if (!isChecked)
            {
                updatedTypes = current.Where(t => t != assetType).ToList();
                return true;
            }

            if (current.Contains(assetType))
            {
                updatedTypes = current.ToList();
                return true;
            }

            if (current.Count >= MaxToolbarAssetTypes)
            {
                updatedTypes = null;
                return false;
            }

            updatedTypes = current.Append(assetType).ToList();
            return true;
        }

        public static string FormatAssetTypeCountLabel(int selectedCount) =>
            selectedCount >= MaxToolbarAssetTypes
                ? $"{MaxToolbarAssetTypes} of {MaxToolbarAssetTypes} selected (untick one to add another)"
                : $"{selectedCount} of {MaxToolbarAssetTypes} selected";

        public static string FormatVisibilityButtonTooltip(string assetTypeName, bool isHidden) =>
            (isHidden ? "Show " : "Hide ") + assetTypeName;

        public static ToolbarLayerDropdownState ResolveLayerDropdownState(bool hasArchive, bool autoLayers)
        {
            if (!hasArchive || autoLayers)
            {
                return new ToolbarLayerDropdownState(
                    Enabled: false,
                    ToolTipText: autoLayers ? "This archive has no layers" : "No active archive");
            }

            return new ToolbarLayerDropdownState(
                Enabled: true,
                ToolTipText: "Active layer of the target archive: templates and pasted assets are placed here");
        }

        public static ToolbarArchiveUpdateKind DetermineArchiveUpdateKind(bool senderTargeted, bool senderIsCurrentlyActive)
        {
            if (senderTargeted && !senderIsCurrentlyActive)
                return ToolbarArchiveUpdateKind.RefreshArchives;

            if (senderIsCurrentlyActive)
                return senderTargeted
                    ? ToolbarArchiveUpdateKind.RefreshLayers
                    : ToolbarArchiveUpdateKind.RefreshArchives;

            return ToolbarArchiveUpdateKind.None;
        }

        public static string ResolveArchiveDisplayName(string filePath, string fallbackText) =>
            string.IsNullOrEmpty(filePath) ? fallbackText ?? string.Empty : Path.GetFileName(filePath);
    }
}
