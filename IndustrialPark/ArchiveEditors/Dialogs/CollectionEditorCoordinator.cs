using EvilHop.Assets;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace IndustrialPark.ArchiveEditors
{
    public static class CollectionEditorCoordinator
    {
        public static string GetFormTitle(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            var result = type.ToString().Replace("IndustrialPark.", "");
            if (result == "AssetIdWrapper")
                result = "Asset ID";
            return result + " Collection Editor";
        }

        public static bool MatchesFilter(object item, string searchText)
        {
            string search = searchText?.Trim() ?? string.Empty;
            return search.Length == 0 || (item?.ToString()?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);
        }

        public static List<object> FilterItems(IReadOnlyList<object> items, string searchText)
        {
            var filtered = new List<object>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (MatchesFilter(item, searchText))
                    filtered.Add(item);
            }
            return filtered;
        }

        public static List<int> AddItemsWithFilter(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<object> itemsToAdd,
            string searchText)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            var addedVisibleIndices = new List<int>();
            if (itemsToAdd == null)
                return addedVisibleIndices;

            foreach (var item in itemsToAdd)
            {
                allItems.Add(item);
                if (MatchesFilter(item, searchText))
                {
                    addedVisibleIndices.Add(visibleItems.Count);
                    visibleItems.Add(item);
                }
            }

            return addedVisibleIndices;
        }

        internal static CollectionEditor.ReorderResult ReorderItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices,
            bool moveUp)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            if (selectedVisibleIndices == null || visibleItems.Count == 0)
                return new CollectionEditor.ReorderResult(false, []);

            var selectedSet = new SortedSet<int>();
            foreach (int index in selectedVisibleIndices)
            {
                if (index >= 0 && index < visibleItems.Count)
                    selectedSet.Add(index);
            }

            if (selectedSet.Count == 0)
                return new CollectionEditor.ReorderResult(false, []);

            var selected = new List<int>(selectedSet);

            var indexMap = new Dictionary<object, Queue<int>>(allItems.Count, ReferenceEqualityComparer.Instance);
            for (int i = 0; i < allItems.Count; i++)
            {
                var item = allItems[i];
                if (item == null)
                    continue;

                if (!indexMap.TryGetValue(item, out var queue))
                {
                    queue = new Queue<int>();
                    indexMap[item] = queue;
                }
                queue.Enqueue(i);
            }

            int[] visibleToAll = new int[visibleItems.Count];
            for (int i = 0; i < visibleItems.Count; i++)
            {
                var item = visibleItems[i];
                if (item != null && indexMap.TryGetValue(item, out var queue) && queue.Count > 0)
                    visibleToAll[i] = queue.Dequeue();
                else
                    visibleToAll[i] = -1;
            }

            bool changed = false;
            var newSelected = new List<int>(selected.Count);

            if (moveUp)
            {
                int minMovable = 0;
                foreach (int i in selected)
                {
                    if (i > minMovable)
                    {
                        int target = i - 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        int allTarget = visibleToAll[target];
                        int allCurrent = visibleToAll[i];
                        if (allTarget >= 0 && allCurrent >= 0)
                            (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);

                        newSelected.Add(target);
                        minMovable = target + 1;
                        changed = true;
                    }
                    else
                    {
                        newSelected.Add(i);
                        minMovable = i + 1;
                    }
                }
            }
            else
            {
                int maxMovable = visibleItems.Count - 1;
                for (int s = selected.Count - 1; s >= 0; s--)
                {
                    int i = selected[s];
                    if (i < maxMovable)
                    {
                        int target = i + 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        int allTarget = visibleToAll[target];
                        int allCurrent = visibleToAll[i];
                        if (allTarget >= 0 && allCurrent >= 0)
                            (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);

                        newSelected.Add(target);
                        maxMovable = target - 1;
                        changed = true;
                    }
                    else
                    {
                        newSelected.Add(i);
                        maxMovable = i - 1;
                    }
                }
                newSelected.Reverse();
            }

            return new CollectionEditor.ReorderResult(changed, newSelected);
        }

        public static Func<object> CreateItemFactory(
            Type type,
            GameVersion game,
            Func<Type, IEnumerable, (object selected, bool ok)> enumChooser = null)
        {
            ArgumentNullException.ThrowIfNull(type);

            if (type == typeof(ParticleCommand))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(ParticleCommandType), Enum.GetValues(typeof(ParticleCommandType)));
                    return ok ? AssetPARS.CreateEntry((ParticleCommandType)selected, game) : null;
                };
            }

            if (type == typeof(Shrapnel))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(IShrapnelType), AssetSHRP.GetValidShrpTypes(game));
                    return ok ? AssetSHRP.CreateEntry((IShrapnelType)selected, game) : null;
                };
            }

            if (type == typeof(UIMCommand))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(UIMCommandType), Enum.GetValues(typeof(UIMCommandType)));
                    return ok ? AssetUIM.CreateEntry((UIMCommandType)selected) : null;
                };
            }

            if (type == typeof(ShrapnelAsset.Fragment))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(ShrapnelAsset.FragmentKind), GetValidEvilHopShrapnelKinds(game));
                    return ok ? CreateEvilHopShrapnelFragment((ShrapnelAsset.FragmentKind)selected) : null;
                };
            }

            if (type == typeof(UIMotionCommand))
            {
                return () =>
                {
                    if (enumChooser == null)
                        return null;
                    var (selected, ok) = enumChooser(typeof(UIMotionCommand.Command), Enum.GetValues(typeof(UIMotionCommand.Command)));
                    return ok ? CreateEvilHopUIMotionCommand((UIMotionCommand.Command)selected) : null;
                };
            }

            return () => CreateDefaultItem(type, game);
        }

        public static List<ShrapnelAsset.FragmentKind> GetValidEvilHopShrapnelKinds(GameVersion game)
        {
            List<ShrapnelAsset.FragmentKind> result =
            [
                ShrapnelAsset.FragmentKind.Particle,
                ShrapnelAsset.FragmentKind.Projectile,
                ShrapnelAsset.FragmentKind.Lightning,
                ShrapnelAsset.FragmentKind.Sound,
            ];

            if (game >= GameVersion.Incredibles)
            {
                result.AddRange(
                [
                    ShrapnelAsset.FragmentKind.Shockwave,
                    ShrapnelAsset.FragmentKind.Explosion,
                    ShrapnelAsset.FragmentKind.Distortion,
                    ShrapnelAsset.FragmentKind.Fire,
                ]);
            }

            if (game >= GameVersion.ROTU)
            {
                result.AddRange(
                [
                    ShrapnelAsset.FragmentKind.Light,
                    ShrapnelAsset.FragmentKind.Smoke,
                    ShrapnelAsset.FragmentKind.Goo,
                ]);
            }

            return result;
        }

        public static ShrapnelAsset.Fragment CreateEvilHopShrapnelFragment(ShrapnelAsset.FragmentKind kind) =>
            new()
            {
                Kind = kind,
                Data = []
            };

        public static UIMotionCommand CreateEvilHopUIMotionCommand(UIMotionCommand.Command commandType) =>
            commandType switch
            {
                UIMotionCommand.Command.Move => new UIMotionCommand.Move(),
                UIMotionCommand.Command.Scale => new UIMotionCommand.Scale(),
                UIMotionCommand.Command.Rotate => new UIMotionCommand.Rotate(),
                UIMotionCommand.Command.Opacity => new UIMotionCommand.Opacity(),
                UIMotionCommand.Command.AbsoluteScale => new UIMotionCommand.AbsoluteScale(),
                UIMotionCommand.Command.Brightness => new UIMotionCommand.Brightness(),
                UIMotionCommand.Command.Color => new UIMotionCommand.Color(),
                UIMotionCommand.Command.UVScroll => new UIMotionCommand.UVScroll(),
                _ => throw new ArgumentException($"Unsupported UIMotion command: {commandType}", nameof(commandType))
            };

        public static object CreateDefaultItem(Type type, GameVersion game)
        {
            if (type == typeof(PipeInfo))
                return PipeInfo.Create(game);

            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            ConstructorInfo constructor = isGenericAssetData
                ? type.GetConstructor([typeof(GameVersion)]) ?? type.GetConstructor(Type.EmptyTypes)
                : type.GetConstructor(Type.EmptyTypes);
            if (constructor != null)
            {
                object[] args = constructor.GetParameters().Length == 0 ? [] : [game];
                return constructor.Invoke(args);
            }

            if (!isGenericAssetData)
            {
                ConstructorInfo optionalCtor = type.GetConstructors()
                    .FirstOrDefault(c => c.GetParameters().All(p => p.HasDefaultValue));
                if (optionalCtor != null)
                {
                    object[] args = optionalCtor.GetParameters().Select(p => p.DefaultValue).ToArray();
                    return optionalCtor.Invoke(args);
                }
            }

            if (type.IsValueType)
                return Activator.CreateInstance(type);

            throw new ArgumentException("Unable to create new item of type.");
        }

        public static object WrapItemIfNeeded(object item, bool isGenericAssetData)
        {
            if (item != null)
            {
                AssetMetadataRegistration.EnsureRegistered();
                AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(item.GetType());
            }

            return isGenericAssetData && item != null ? DynamicTypeDescriptor.Create(item) : item;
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

        public static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems)
        {
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            object[] items = isGenericAssetData
                ? selectedItems.Select(x => ((GenericAssetDataContainer)UnwrapItemIfNeeded(x)).Serialize(Endianness.Little)).ToArray()
                : selectedItems.Select(UnwrapItemIfNeeded).ToArray();
            return JsonConvert.SerializeObject(items);
        }

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText)
        {
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            var pastedItems = new List<object>();
            if (isGenericAssetData)
            {
                var clipboard = JsonConvert.DeserializeObject<byte[][]>(clipboardText);
                if (clipboard == null)
                    throw new InvalidOperationException("Clipboard does not contain valid items.");
                foreach (var item in clipboard)
                    pastedItems.Add(WrapItemIfNeeded(CreatePastedInstance(type, game, item), true));
            }
            else
            {
                var clipboard = (IEnumerable)JsonConvert.DeserializeObject(clipboardText, typeof(IEnumerable<>).MakeGenericType(type));
                if (clipboard == null)
                    throw new InvalidOperationException("Clipboard does not contain valid items.");
                foreach (var item in clipboard)
                    pastedItems.Add(item);
            }
            return pastedItems;
        }

        private static object CreatePastedInstance(Type type, GameVersion game, byte[] item)
        {
            using (var reader = new EndianBinaryReader(item, Endianness.Little))
            {
                if (type == typeof(PipeInfo))
                    return PipeInfo.Read(reader, game);
                ConstructorInfo constructor = type.GetConstructor([typeof(EndianBinaryReader), typeof(GameVersion)]);
                if (constructor != null)
                    return constructor.Invoke([reader, game]);

                constructor = type.GetConstructor([typeof(EndianBinaryReader)]);
                if (constructor != null)
                    return constructor.Invoke([reader]);
            }
            throw new InvalidOperationException("Unable to create pasted item of type.");
        }
    }
}
