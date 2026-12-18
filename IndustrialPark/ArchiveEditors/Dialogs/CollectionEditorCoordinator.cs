using EvilHop.Assets;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

            int visibleCount = visibleItems.Count;
            if (selectedVisibleIndices == null || visibleCount == 0)
                return new RemoveResult(false, -1);

            bool[] visibleRemoveMask = new bool[visibleCount];
            int selectedCount = 0;
            int firstSelected = int.MaxValue;

            if (selectedVisibleIndices is IList<int> selectedList)
            {
                for (int i = 0; i < selectedList.Count; i++)
                {
                    int index = selectedList[i];
                    if ((uint)index < (uint)visibleCount && !visibleRemoveMask[index])
                    {
                        visibleRemoveMask[index] = true;
                        selectedCount++;
                        if (index < firstSelected)
                            firstSelected = index;
                    }
                }
            }
            else
            {
                foreach (int index in selectedVisibleIndices)
                {
                    if ((uint)index < (uint)visibleCount && !visibleRemoveMask[index])
                    {
                        visibleRemoveMask[index] = true;
                        selectedCount++;
                        if (index < firstSelected)
                            firstSelected = index;
                    }
                }
            }

            if (selectedCount == 0)
                return new RemoveResult(false, -1);

            if (ReferenceEquals(allItems, visibleItems))
            {
                CompactListInPlace(visibleItems, visibleRemoveMask);
            }
            else if (AreListsAligned(allItems, visibleItems))
            {
                CompactListInPlace(visibleItems, visibleRemoveMask);
                CompactListInPlace(allItems, visibleRemoveMask);
            }
            else
            {
                int[] visibleToAll = MapVisibleToAllIndices(allItems, visibleItems);
                bool[] allRemoveMask = new bool[allItems.Count];
                bool anyAllRemoved = false;

                for (int i = 0; i < visibleCount; i++)
                {
                    if (visibleRemoveMask[i])
                    {
                        int allIndex = visibleToAll[i];
                        if (allIndex >= 0)
                        {
                            allRemoveMask[allIndex] = true;
                            anyAllRemoved = true;
                        }
                    }
                }

                CompactListInPlace(visibleItems, visibleRemoveMask);
                if (anyAllRemoved)
                    CompactListInPlace(allItems, allRemoveMask);
            }

            int newSelectedIndex = visibleItems.Count > 0
                ? Math.Min(firstSelected, visibleItems.Count - 1)
                : -1;

            return new RemoveResult(true, newSelectedIndex);
        }

        private static bool AreListsAligned(IList<object> allItems, IList<object> visibleItems)
        {
            if (ReferenceEquals(allItems, visibleItems))
                return true;

            int count = allItems.Count;
            if (count != visibleItems.Count)
                return false;

            for (int i = 0; i < count; i++)
            {
                if (!ReferenceEquals(allItems[i], visibleItems[i]))
                    return false;
            }

            return true;
        }

        private static void CompactListInPlace(IList<object> list, bool[] removeMask)
        {
            int count = list.Count;
            int writeIndex = 0;

            for (int readIndex = 0; readIndex < count; readIndex++)
            {
                if (!removeMask[readIndex])
                {
                    if (writeIndex != readIndex)
                        list[writeIndex] = list[readIndex];
                    writeIndex++;
                }
            }

            int removedCount = count - writeIndex;
            if (removedCount <= 0)
                return;

            if (list is List<object> concreteList)
            {
                concreteList.RemoveRange(writeIndex, removedCount);
            }
            else
            {
                for (int i = count - 1; i >= writeIndex; i--)
                    list.RemoveAt(i);
            }
        }

        private static int[] MapVisibleToAllIndices(IList<object> allItems, IList<object> visibleItems)
        {
            int allCount = allItems.Count;
            int visibleCount = visibleItems.Count;
            int[] visibleToAll = new int[visibleCount];
            if (visibleCount == 0)
                return visibleToAll;

            if (allCount == 0)
            {
                Array.Fill(visibleToAll, -1);
                return visibleToAll;
            }

            var headByItem = new Dictionary<object, int>(allCount, ReferenceEqualityComparer.Instance);
            int[] nextIndex = new int[allCount];
            int nullHead = -1;

            for (int i = allCount - 1; i >= 0; i--)
            {
                object item = allItems[i];
                if (item == null)
                {
                    nextIndex[i] = nullHead;
                    nullHead = i;
                }
                else
                {
                    ref int head = ref CollectionsMarshal.GetValueRefOrAddDefault(headByItem, item, out bool exists);
                    nextIndex[i] = exists ? head : -1;
                    head = i;
                }
            }

            for (int i = 0; i < visibleCount; i++)
            {
                object item = visibleItems[i];
                if (item == null)
                {
                    if (nullHead >= 0)
                    {
                        visibleToAll[i] = nullHead;
                        nullHead = nextIndex[nullHead];
                    }
                    else
                    {
                        visibleToAll[i] = -1;
                    }
                }
                else
                {
                    ref int head = ref CollectionsMarshal.GetValueRefOrNullRef(headByItem, item);
                    if (!Unsafe.IsNullRef(ref head) && head >= 0)
                    {
                        visibleToAll[i] = head;
                        head = nextIndex[head];
                    }
                    else
                    {
                        visibleToAll[i] = -1;
                    }
                }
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

            int visibleCount = visibleItems.Count;
            if (selectedVisibleIndices == null || visibleCount == 0)
                return new CollectionEditor.ReorderResult(false, []);

            bool[] selectedMask = new bool[visibleCount];
            int selectedCount = 0;
            int minSelected = int.MaxValue;
            int maxSelected = -1;

            if (selectedVisibleIndices is IList<int> selectedList)
            {
                for (int i = 0; i < selectedList.Count; i++)
                {
                    int index = selectedList[i];
                    if ((uint)index < (uint)visibleCount && !selectedMask[index])
                    {
                        selectedMask[index] = true;
                        selectedCount++;
                        if (index < minSelected)
                            minSelected = index;
                        if (index > maxSelected)
                            maxSelected = index;
                    }
                }
            }
            else
            {
                foreach (int index in selectedVisibleIndices)
                {
                    if ((uint)index < (uint)visibleCount && !selectedMask[index])
                    {
                        selectedMask[index] = true;
                        selectedCount++;
                        if (index < minSelected)
                            minSelected = index;
                        if (index > maxSelected)
                            maxSelected = index;
                    }
                }
            }

            if (selectedCount == 0)
                return new CollectionEditor.ReorderResult(false, []);

            bool canMove = moveUp
                ? maxSelected >= selectedCount
                : minSelected < visibleCount - selectedCount;
            if (!canMove)
            {
                int[] unchangedSelection = new int[selectedCount];
                int start = moveUp ? 0 : visibleCount - selectedCount;
                for (int i = 0; i < selectedCount; i++)
                    unchangedSelection[i] = start + i;
                return new CollectionEditor.ReorderResult(false, unchangedSelection);
            }

            bool sameList = ReferenceEquals(allItems, visibleItems);
            bool aligned = sameList || AreListsAligned(allItems, visibleItems);
            int[] visibleToAll = aligned ? null : MapVisibleToAllIndices(allItems, visibleItems);

            int[] newSelected = new int[selectedCount];

            if (moveUp)
            {
                int minMovable = 0;
                int writePos = 0;
                for (int i = minSelected; i <= maxSelected; i++)
                {
                    if (!selectedMask[i])
                        continue;

                    if (i > minMovable)
                    {
                        int target = i - 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        if (!sameList)
                        {
                            if (aligned)
                            {
                                (allItems[target], allItems[i]) = (allItems[i], allItems[target]);
                            }
                            else
                            {
                                int allTarget = visibleToAll[target];
                                int allCurrent = visibleToAll[i];
                                if (allTarget >= 0 && allCurrent >= 0)
                                    (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);
                            }
                        }

                        newSelected[writePos++] = target;
                        minMovable = target + 1;
                    }
                    else
                    {
                        newSelected[writePos++] = i;
                        minMovable = i + 1;
                    }
                }
            }
            else
            {
                int maxMovable = visibleCount - 1;
                int writePos = selectedCount;
                for (int i = maxSelected; i >= minSelected; i--)
                {
                    if (!selectedMask[i])
                        continue;

                    if (i < maxMovable)
                    {
                        int target = i + 1;
                        (visibleItems[target], visibleItems[i]) = (visibleItems[i], visibleItems[target]);
                        if (!sameList)
                        {
                            if (aligned)
                            {
                                (allItems[target], allItems[i]) = (allItems[i], allItems[target]);
                            }
                            else
                            {
                                int allTarget = visibleToAll[target];
                                int allCurrent = visibleToAll[i];
                                if (allTarget >= 0 && allCurrent >= 0)
                                    (allItems[allTarget], allItems[allCurrent]) = (allItems[allCurrent], allItems[allTarget]);
                            }
                        }

                        newSelected[--writePos] = target;
                        maxMovable = target - 1;
                    }
                    else
                    {
                        newSelected[--writePos] = i;
                        maxMovable = i - 1;
                    }
                }
            }

            return new CollectionEditor.ReorderResult(true, newSelected);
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
                    return ok ? EvilHopParticleCommandAdapter.CreateEntry((ParticleCommandType)selected, game) : null;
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
            using (var reader = EndianIO.CreateReader(item, Endianness.Little))
            {
                if (type == typeof(PipeInfo))
                    return PipeInfo.Read(reader, game);
                ConstructorInfo constructor = type.GetConstructor([typeof(EndianReader), typeof(GameVersion)]);
                if (constructor != null)
                    return constructor.Invoke([reader, game]);

                constructor = type.GetConstructor([typeof(EndianReader)]);
                if (constructor != null)
                    return constructor.Invoke([reader]);
            }
            throw new InvalidOperationException("Unable to create pasted item of type.");
        }
    }
}
