using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public static class CollectionEditorCoordinator
    {
        public static string GetFormTitle(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (type == typeof(AssetIdWrapper))
                return "Asset ID Collection Editor";
            if (type == typeof(Vector3Wrapper))
                return "Vector3 Collection Editor";
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PrimitiveValueWrapper<>))
            {
                Type innerType = type.GetGenericArguments()[0];
                string innerName = innerType.ToString().Replace("System.", "").Replace("IndustrialPark.", "");
                return innerName + " Collection Editor";
            }

            var result = type.ToString().Replace("IndustrialPark.", "");
            if (result == "AssetIdWrapper")
                result = "Asset ID";
            return result + " Collection Editor";
        }

        public static bool MatchesFilter(object item, string searchText) =>
            CollectionEditorListOperations.MatchesFilter(item, searchText);

        internal static bool MatchesFilter(object item, string searchText, CollectionEditorDisplayTextCache displayTextCache) =>
            CollectionEditorListOperations.MatchesFilter(item, searchText, displayTextCache);

        public static List<object> FilterItems(IReadOnlyList<object> items, string searchText) =>
            CollectionEditorListOperations.FilterItems(items, searchText);

        internal static List<object> FilterItems(
            IReadOnlyList<object> items,
            string searchText,
            CollectionEditorDisplayTextCache displayTextCache) =>
            CollectionEditorListOperations.FilterItems(items, searchText, displayTextCache);

        public static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText) =>
            CollectionEditorListOperations.AddItemsWithFilter(allItems, visibleItems, itemsToAdd, searchText);

        public static bool TrySwapItems(
            IList<object> allItems,
            IList<object> visibleItems,
            int index1,
            int index2) =>
            CollectionEditorListOperations.TrySwapItems(allItems, visibleItems, index1, index2);

        public readonly record struct RemoveResult(bool Changed, int NewSelectedIndex);

        public readonly record struct ReorderResult(bool Changed, IReadOnlyList<int> NewSelectedIndices);

        public static RemoveResult RemoveItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices) =>
            CollectionEditorListOperations.RemoveItems(allItems, visibleItems, selectedVisibleIndices);

        public static ReorderResult ReorderItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices,
            bool moveUp) =>
            CollectionEditorListOperations.ReorderItems(allItems, visibleItems, selectedVisibleIndices, moveUp);

        public static Func<object> CreateItemFactory(
            Type type,
            GameVersion game,
            Func<Type, IEnumerable, (object selected, bool ok)> enumChooser = null,
            Platform? platform = null,
            IEnumerable existingItems = null) =>
            CollectionEditorItemFactory.CreateItemFactory(type, game, enumChooser, platform, existingItems);

        internal static Platform? InferSoundHeaderPlatform(IEnumerable existingItems) =>
            CollectionEditorItemFactory.InferSoundHeaderPlatform(existingItems);

        public static SoundInfoAsset.SoundHeader CreateEvilHopSoundHeader(Platform platform) =>
            CollectionEditorItemFactory.CreateEvilHopSoundHeader(platform);

        public static List<ShrapnelAsset.FragmentKind> GetValidEvilHopShrapnelKinds(GameVersion game) =>
            CollectionEditorItemFactory.GetValidEvilHopShrapnelKinds(game);

        public static ShrapnelAsset.Fragment CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind kind, GameVersion game) =>
            CollectionEditorItemFactory.CreateEvilHopShrapnelFragment(kind, game);

        public static UIMotionCommand CreateEvilHopUIMotionCommand(UIMotionCommand.Command commandType) =>
            CollectionEditorItemFactory.CreateEvilHopUIMotionCommand(commandType);

        public static object CreateDefaultItem(Type type, GameVersion game) =>
            CollectionEditorItemFactory.CreateDefaultItem(type, game);

        public static object WrapItemIfNeeded(object item, bool isGenericAssetData) =>
            WrapItemIfNeeded(item, isGenericAssetData, formatProfile: null);

        public static object WrapItemIfNeeded(object item, bool isGenericAssetData, FormatProfile formatProfile)
        {
            if (item != null)
            {
                AssetMetadataRegistration.EnsureRegistered();
                AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(item.GetType());
            }

            return item != null && (
                isGenericAssetData ||
                FormatProfileFieldPolicy.NeedsProfileContext(item.GetType(), formatProfile) ||
                (formatProfile != null && item is AnimationTableAsset.Effect))
                ? DynamicTypeDescriptor.Create(item, formatProfile)
                : item;
        }

        public static object UnwrapItemIfNeeded(object item) =>
            item is DynamicTypeDescriptor descriptor ? descriptor.Component : item;

        public static Array BuildResultArray(Type type, IReadOnlyList<object> items)
        {
            Array result = Array.CreateInstance(type, items.Count);
            for (int i = 0; i < items.Count; i++)
                result.SetValue(UnwrapItemIfNeeded(items[i]), i);
            return result;
        }

        public static bool TrySerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems, out string json) =>
            CollectionEditorClipboardCodec.TrySerializeItemsForClipboard(type, selectedItems, out json);

        public static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems) =>
            CollectionEditorClipboardCodec.SerializeItemsForClipboard(type, selectedItems);

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText) =>
            CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(type, game, clipboardText);

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText, FormatProfile formatProfile) =>
            CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(type, game, clipboardText, formatProfile);

        internal static IAssetPropertyChangeNotifier CreatePropertyChangeNotifier(
            Action refreshSelectedItems,
            Action refreshGrid) =>
            new CollectionItemPropertyChangeNotifier(refreshSelectedItems, refreshGrid);

        private sealed class CollectionItemPropertyChangeNotifier(
            Action refreshSelectedItems,
            Action refreshGrid) : IAssetPropertyChangeNotifier
        {
            public void NotifyPropertyChanged()
            {
                refreshSelectedItems?.Invoke();
                refreshGrid?.Invoke();
            }
        }
    }
}
