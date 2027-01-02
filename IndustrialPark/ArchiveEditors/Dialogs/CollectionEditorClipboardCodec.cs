using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal static class CollectionEditorClipboardCodec
    {
        private static readonly JsonSerializerSettings ClipboardJsonSettings = new()
        {
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            TypeNameHandling = TypeNameHandling.Auto,
            SerializationBinder = AllowlistedClipboardSerializationBinder.Instance,
            ContractResolver = EvilHopClipboardContractResolver.Instance
        };

        public static bool TrySerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems, out string json)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (selectedItems == null)
            {
                json = null;
                return false;
            }

            List<object> items = selectedItems is ICollection<object> collection
                ? new List<object>(collection)
                : selectedItems.ToList();
            if (items.Count == 0)
            {
                json = null;
                return false;
            }

            json = SerializeItemsForClipboardCore(type, items);
            return true;
        }

        public static string SerializeItemsForClipboard(Type type, IEnumerable<object> selectedItems)
        {
            ArgumentNullException.ThrowIfNull(type);
            List<object> items = selectedItems == null ? [] : selectedItems.ToList();
            return SerializeItemsForClipboardCore(type, items);
        }

        private static string SerializeItemsForClipboardCore(Type type, List<object> selectedItems)
        {
            bool isGenericAssetData = typeof(GenericAssetDataContainer).IsAssignableFrom(type);
            if (isGenericAssetData)
            {
                object[] items = selectedItems
                    .Select(x => (object)((GenericAssetDataContainer)CollectionEditorCoordinator.UnwrapItemIfNeeded(x)).Serialize(Endianness.Little))
                    .ToArray();
                return JsonConvert.SerializeObject(items);
            }

            Array typedItems = Array.CreateInstance(type, selectedItems.Count);
            for (int i = 0; i < selectedItems.Count; i++)
                typedItems.SetValue(CollectionEditorCoordinator.UnwrapItemIfNeeded(selectedItems[i]), i);

            return JsonConvert.SerializeObject(typedItems, type.MakeArrayType(), ClipboardJsonSettings);
        }

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText) =>
            DeserializeItemsFromClipboard(type, game, clipboardText, formatProfile: null);

        public static List<object> DeserializeItemsFromClipboard(Type type, GameVersion game, string clipboardText, FormatProfile formatProfile)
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
                    pastedItems.Add(CollectionEditorCoordinator.WrapItemIfNeeded(CollectionEditorItemFactory.CreatePastedInstance(type, game, item), true, formatProfile));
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
                    pastedItems.Add(CollectionEditorCoordinator.WrapItemIfNeeded(item, false, formatProfile));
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
                typeof(SoundInfoAsset.VagHeader),
                typeof(AnimationTableAsset.EffectData.Sound),
                typeof(AnimationTableAsset.EffectData.SoundGroup),
                typeof(AnimationTableAsset.EffectData.Raw)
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
    }
}
