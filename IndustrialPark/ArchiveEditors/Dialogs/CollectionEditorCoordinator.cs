using EvilHop.Assets;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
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

        public readonly record struct RemoveResult(bool Changed, int NewSelectedIndex);

        public static RemoveResult RemoveItems(
            IList<object> allItems,
            IList<object> visibleItems,
            IEnumerable<int> selectedVisibleIndices)
        {
            ArgumentNullException.ThrowIfNull(allItems);
            ArgumentNullException.ThrowIfNull(visibleItems);

            if (selectedVisibleIndices == null || visibleItems.Count == 0)
                return new RemoveResult(false, -1);

            var selectedSet = new SortedSet<int>();
            foreach (int index in selectedVisibleIndices)
            {
                if (index >= 0 && index < visibleItems.Count)
                    selectedSet.Add(index);
            }

            if (selectedSet.Count == 0)
                return new RemoveResult(false, -1);

            var selected = new List<int>(selectedSet);
            int firstSelected = selected[0];

            int[] visibleToAll = MapVisibleToAllIndices(allItems, visibleItems);
            var allIndicesToRemove = new SortedSet<int>();
            for (int i = 0; i < selected.Count; i++)
            {
                int allIndex = visibleToAll[selected[i]];
                if (allIndex >= 0)
                    allIndicesToRemove.Add(allIndex);
            }

            for (int i = selected.Count - 1; i >= 0; i--)
                visibleItems.RemoveAt(selected[i]);

            if (!ReferenceEquals(allItems, visibleItems) && allIndicesToRemove.Count > 0)
            {
                var sortedAllIndices = new List<int>(allIndicesToRemove);
                for (int i = sortedAllIndices.Count - 1; i >= 0; i--)
                    allItems.RemoveAt(sortedAllIndices[i]);
            }

            int newSelectedIndex = visibleItems.Count > 0
                ? Math.Min(firstSelected, visibleItems.Count - 1)
                : -1;

            return new RemoveResult(true, newSelectedIndex);
        }

        private static int[] MapVisibleToAllIndices(IList<object> allItems, IList<object> visibleItems)
        {
            var indexMap = new Dictionary<object, Queue<int>>(allItems.Count, ReferenceEqualityComparer.Instance);
            Queue<int> nullIndices = null;
            for (int i = 0; i < allItems.Count; i++)
            {
                var item = allItems[i];
                if (item == null)
                {
                    nullIndices ??= new Queue<int>();
                    nullIndices.Enqueue(i);
                    continue;
                }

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
                if (item == null)
                    visibleToAll[i] = nullIndices != null && nullIndices.Count > 0 ? nullIndices.Dequeue() : -1;
                else if (indexMap.TryGetValue(item, out var queue) && queue.Count > 0)
                    visibleToAll[i] = queue.Dequeue();
                else
                    visibleToAll[i] = -1;
            }

            return visibleToAll;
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
            int[] visibleToAll = MapVisibleToAllIndices(allItems, visibleItems);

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
            Func<Type, IEnumerable, (object selected, bool ok)> enumChooser = null,
            Platform? platform = null,
            IEnumerable existingItems = null)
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

            if (type == typeof(SoundInfoAsset.SoundHeader))
            {
                Platform? resolvedPlatform = platform ?? InferSoundHeaderPlatform(existingItems);
                return () =>
                {
                    if (resolvedPlatform.HasValue && TryCreateEvilHopSoundHeader(resolvedPlatform.Value, out var header))
                        return header;

                    if (enumChooser == null)
                        return null;

                    Platform[] allowedPlatforms = [Platform.GameCube, Platform.Xbox, Platform.PlayStation2];
                    var (selected, ok) = enumChooser(typeof(Platform), allowedPlatforms);
                    return ok ? CreateEvilHopSoundHeader((Platform)selected) : null;
                };
            }

            return () => CreateDefaultItem(type, game);
        }

        internal static Platform? InferSoundHeaderPlatform(IEnumerable existingItems)
        {
            if (existingItems == null)
                return null;

            foreach (object item in existingItems)
            {
                object unwrapped = UnwrapItemIfNeeded(item);
                if (unwrapped is SoundInfoAsset.DspHeader)
                    return Platform.GameCube;
                if (unwrapped is SoundInfoAsset.WaveHeader)
                    return Platform.Xbox;
                if (unwrapped is SoundInfoAsset.VagHeader)
                    return Platform.PlayStation2;
            }

            return null;
        }

        public static SoundInfoAsset.SoundHeader CreateEvilHopSoundHeader(Platform platform) =>
            TryCreateEvilHopSoundHeader(platform, out var header)
                ? header
                : throw new ArgumentException($"Unsupported SoundHeader platform: {platform}", nameof(platform));

        private static bool TryCreateEvilHopSoundHeader(Platform platform, out SoundInfoAsset.SoundHeader header)
        {
            header = platform switch
            {
                Platform.GameCube => new SoundInfoAsset.DspHeader(),
                Platform.Xbox => new SoundInfoAsset.WaveHeader(),
                Platform.PlayStation2 => new SoundInfoAsset.VagHeader(),
                _ => null
            };
            return header != null;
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

        private static readonly JsonSerializerSettings ClipboardJsonSettings = new()
        {
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            TypeNameHandling = TypeNameHandling.Auto,
            SerializationBinder = AllowlistedClipboardSerializationBinder.Instance,
            ContractResolver = EvilHopClipboardContractResolver.Instance
        };

        public static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems)
        {
            ArgumentNullException.ThrowIfNull(type);
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            if (isGenericAssetData)
            {
                object[] items = selectedItems
                    .Select(x => (object)((GenericAssetDataContainer)UnwrapItemIfNeeded(x)).Serialize(Endianness.Little))
                    .ToArray();
                return JsonConvert.SerializeObject(items);
            }

            List<object> unwrappedItems = selectedItems.Select(UnwrapItemIfNeeded).ToList();
            Array typedItems = Array.CreateInstance(type, unwrappedItems.Count);
            for (int i = 0; i < unwrappedItems.Count; i++)
                typedItems.SetValue(unwrappedItems[i], i);

            return JsonConvert.SerializeObject(typedItems, type.MakeArrayType(), ClipboardJsonSettings);
        }

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText)
        {
            ArgumentNullException.ThrowIfNull(type);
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
                var clipboard = (IEnumerable)JsonConvert.DeserializeObject(
                    clipboardText,
                    typeof(IEnumerable<>).MakeGenericType(type),
                    ClipboardJsonSettings);
                if (clipboard == null)
                    throw new InvalidOperationException("Clipboard does not contain valid items.");
                foreach (var item in clipboard)
                    pastedItems.Add(item);
            }
            return pastedItems;
        }

        private sealed class EvilHopClipboardContractResolver : DefaultContractResolver
        {
            public static readonly EvilHopClipboardContractResolver Instance = new();

            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
            {
                JsonProperty property = base.CreateProperty(member, memberSerialization);
                if (string.Equals(property.PropertyName, "Physical", StringComparison.Ordinal) &&
                    AssetTypeDescriptionProvider.IsEvilHopType(member.DeclaringType))
                {
                    property.Ignored = true;
                    property.ShouldSerialize = static _ => false;
                }
                return property;
            }
        }

        private sealed class AllowlistedClipboardSerializationBinder : ISerializationBinder
        {
            public static readonly AllowlistedClipboardSerializationBinder Instance = new();

            private static readonly Type[] AllowedTypes =
            [
                typeof(UIMotionCommand.Move),
                typeof(UIMotionCommand.Scale),
                typeof(UIMotionCommand.Rotate),
                typeof(UIMotionCommand.Opacity),
                typeof(UIMotionCommand.AbsoluteScale),
                typeof(UIMotionCommand.Brightness),
                typeof(UIMotionCommand.Color),
                typeof(UIMotionCommand.UVScroll),
                typeof(SoundInfoAsset.DspHeader),
                typeof(SoundInfoAsset.WaveHeader),
                typeof(SoundInfoAsset.VagHeader)
            ];

            private static readonly Dictionary<string, Type> AllowedByFullName =
                AllowedTypes.ToDictionary(t => t.FullName!, StringComparer.Ordinal);

            public Type BindToType(string assemblyName, string typeName)
            {
                if (!string.IsNullOrWhiteSpace(typeName) && AllowedByFullName.TryGetValue(typeName, out Type allowed))
                {
                    if (string.IsNullOrWhiteSpace(assemblyName) ||
                        string.Equals(assemblyName, allowed.Assembly.GetName().Name, StringComparison.Ordinal) ||
                        string.Equals(assemblyName, allowed.Assembly.FullName, StringComparison.Ordinal))
                    {
                        return allowed;
                    }
                }

                throw new JsonSerializationException($"Type '{typeName}' is not allowed in collection editor clipboard data.");
            }

            public void BindToName(Type serializedType, out string assemblyName, out string typeName)
            {
                if (serializedType != null &&
                    serializedType.FullName != null &&
                    AllowedByFullName.ContainsKey(serializedType.FullName))
                {
                    assemblyName = serializedType.Assembly.GetName().Name;
                    typeName = serializedType.FullName;
                    return;
                }

                throw new JsonSerializationException($"Type '{serializedType?.FullName}' is not allowed for polymorphic clipboard serialization.");
            }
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
