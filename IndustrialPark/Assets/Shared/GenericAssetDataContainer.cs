using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets
{
    public abstract class GenericAssetDataContainer
    {
        private readonly struct AssetIdPropertyAccessor
        {
            public readonly Func<GenericAssetDataContainer, uint> Getter;
            public readonly Action<GenericAssetDataContainer, AssetID> Setter;

            public AssetIdPropertyAccessor(
                Func<GenericAssetDataContainer, uint> getter,
                Action<GenericAssetDataContainer, AssetID> setter)
            {
                Getter = getter;
                Setter = setter;
            }
        }

        private sealed class ContainerPropertyPlan
        {
            public readonly AssetIdPropertyAccessor[] AssetIds;
            public readonly Func<GenericAssetDataContainer, AssetID[]>[] AssetIdArrays;
            public readonly Func<GenericAssetDataContainer, IEnumerable<AssetID>>[] AssetIdEnumerables;
            public readonly Func<GenericAssetDataContainer, GenericAssetDataContainer>[] Containers;
            public readonly Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>[] ContainerEnumerables;
            public readonly Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>[] SetGameContainerEnumerables;
            public readonly bool OverridesGetHierarchy;

            public ContainerPropertyPlan(
                AssetIdPropertyAccessor[] assetIds,
                Func<GenericAssetDataContainer, AssetID[]>[] assetIdArrays,
                Func<GenericAssetDataContainer, IEnumerable<AssetID>>[] assetIdEnumerables,
                Func<GenericAssetDataContainer, GenericAssetDataContainer>[] containers,
                Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>[] containerEnumerables,
                Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>[] setGameContainerEnumerables,
                bool overridesGetHierarchy)
            {
                AssetIds = assetIds;
                AssetIdArrays = assetIdArrays;
                AssetIdEnumerables = assetIdEnumerables;
                Containers = containers;
                ContainerEnumerables = containerEnumerables;
                SetGameContainerEnumerables = setGameContainerEnumerables;
                OverridesGetHierarchy = overridesGetHierarchy;
            }
        }

        private static readonly ConcurrentDictionary<Type, ContainerPropertyPlan> PropertyPlanCache = new();

        private static ContainerPropertyPlan GetPropertyPlan(Type type) =>
            PropertyPlanCache.GetOrAdd(type, BuildPropertyPlan);

        private static ContainerPropertyPlan BuildPropertyPlan(Type type)
        {
            MethodInfo getHierarchyMethod = type.GetMethod(
                nameof(GetHierarchy),
                BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            bool overridesGetHierarchy = getHierarchyMethod != null
                && getHierarchyMethod.DeclaringType != typeof(GenericAssetDataContainer);

            PropertyInfo[] properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

            List<AssetIdPropertyAccessor> assetIds = null;
            List<Func<GenericAssetDataContainer, AssetID[]>> assetIdArrays = null;
            List<Func<GenericAssetDataContainer, IEnumerable<AssetID>>> assetIdEnumerables = null;
            List<Func<GenericAssetDataContainer, GenericAssetDataContainer>> containers = null;
            List<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>> containerEnumerables = null;
            List<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>> setGameContainerEnumerables = null;

            for (int i = 0; i < properties.Length; i++)
            {
                PropertyInfo prop = properties[i];
                if (!prop.CanRead || prop.GetIndexParameters().Length != 0)
                    continue;

                MethodInfo getMethod = prop.GetGetMethod(nonPublic: false);
                if (getMethod == null)
                    continue;

                Type propType = prop.PropertyType;

                if (propType == typeof(AssetID))
                {
                    MethodInfo setMethod = prop.CanWrite ? prop.GetSetMethod(nonPublic: false) : null;
                    assetIds ??= new List<AssetIdPropertyAccessor>();
                    assetIds.Add(new AssetIdPropertyAccessor(
                        CompileAssetIdGetter(type, getMethod),
                        setMethod != null ? CompileAssetIdSetter(type, setMethod) : null));
                    continue;
                }

                if (propType == typeof(AssetID[]))
                {
                    assetIdArrays ??= new List<Func<GenericAssetDataContainer, AssetID[]>>();
                    assetIdArrays.Add(CompileReferenceGetter<AssetID[]>(type, getMethod));
                    continue;
                }

                bool isContainer = typeof(GenericAssetDataContainer).IsAssignableFrom(propType);
                bool isAssetIdEnumerable = typeof(IEnumerable<AssetID>).IsAssignableFrom(propType);
                bool isContainerEnumerable = typeof(IEnumerable<GenericAssetDataContainer>).IsAssignableFrom(propType);

                if (isContainer)
                {
                    containers ??= new List<Func<GenericAssetDataContainer, GenericAssetDataContainer>>();
                    containers.Add(CompileReferenceGetter<GenericAssetDataContainer>(type, getMethod));
                }

                if (isAssetIdEnumerable)
                {
                    assetIdEnumerables ??= new List<Func<GenericAssetDataContainer, IEnumerable<AssetID>>>();
                    assetIdEnumerables.Add(CompileReferenceGetter<IEnumerable<AssetID>>(type, getMethod));
                }

                if (isContainerEnumerable)
                {
                    var getter = CompileReferenceGetter<IEnumerable<GenericAssetDataContainer>>(type, getMethod);
                    containerEnumerables ??= new List<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>>();
                    containerEnumerables.Add(getter);

                    if (!isContainer)
                    {
                        setGameContainerEnumerables ??= new List<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>>();
                        setGameContainerEnumerables.Add(getter);
                    }
                }
            }

            var containerEnumerablesArray = containerEnumerables != null
                ? containerEnumerables.ToArray()
                : Array.Empty<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>>();

            Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>[] setGameContainerEnumerablesArray;
            if (setGameContainerEnumerables == null)
                setGameContainerEnumerablesArray = Array.Empty<Func<GenericAssetDataContainer, IEnumerable<GenericAssetDataContainer>>>();
            else if (setGameContainerEnumerables.Count == containerEnumerablesArray.Length)
                setGameContainerEnumerablesArray = containerEnumerablesArray;
            else
                setGameContainerEnumerablesArray = setGameContainerEnumerables.ToArray();

            return new ContainerPropertyPlan(
                assetIds != null ? assetIds.ToArray() : Array.Empty<AssetIdPropertyAccessor>(),
                assetIdArrays != null ? assetIdArrays.ToArray() : Array.Empty<Func<GenericAssetDataContainer, AssetID[]>>(),
                assetIdEnumerables != null ? assetIdEnumerables.ToArray() : Array.Empty<Func<GenericAssetDataContainer, IEnumerable<AssetID>>>(),
                containers != null ? containers.ToArray() : Array.Empty<Func<GenericAssetDataContainer, GenericAssetDataContainer>>(),
                containerEnumerablesArray,
                setGameContainerEnumerablesArray,
                overridesGetHierarchy);
        }

        private static Func<GenericAssetDataContainer, uint> CompileAssetIdGetter(Type declaringType, MethodInfo getMethod)
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(GenericAssetDataContainer), "instance");
            UnaryExpression typedInstance = Expression.Convert(instanceParam, declaringType);
            MethodCallExpression callGet = Expression.Call(typedInstance, getMethod);
            UnaryExpression convertToUInt = Expression.Convert(callGet, typeof(uint));
            return Expression.Lambda<Func<GenericAssetDataContainer, uint>>(convertToUInt, instanceParam).Compile();
        }

        private static Action<GenericAssetDataContainer, AssetID> CompileAssetIdSetter(Type declaringType, MethodInfo setMethod)
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(GenericAssetDataContainer), "instance");
            ParameterExpression valueParam = Expression.Parameter(typeof(AssetID), "value");
            UnaryExpression typedInstance = Expression.Convert(instanceParam, declaringType);
            MethodCallExpression callSet = Expression.Call(typedInstance, setMethod, valueParam);
            return Expression.Lambda<Action<GenericAssetDataContainer, AssetID>>(callSet, instanceParam, valueParam).Compile();
        }

        private static Func<GenericAssetDataContainer, TResult> CompileReferenceGetter<TResult>(Type declaringType, MethodInfo getMethod)
            where TResult : class
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(GenericAssetDataContainer), "instance");
            UnaryExpression typedInstance = Expression.Convert(instanceParam, declaringType);
            Expression callGet = Expression.Call(typedInstance, getMethod);
            if (callGet.Type != typeof(TResult))
                callGet = Expression.Convert(callGet, typeof(TResult));
            return Expression.Lambda<Func<GenericAssetDataContainer, TResult>>(callGet, instanceParam).Compile();
        }

        [JsonProperty]
        protected GameVersion _game;

        public GameVersion game => _game;

        public void SetGame(GameVersion game)
        {
            _game = game;

            ContainerPropertyPlan plan = GetPropertyPlan(GetType());

            var containers = plan.Containers;
            for (int i = 0; i < containers.Length; i++)
            {
                containers[i](this)?.SetGame(game);
            }

            var containerEnumerables = plan.SetGameContainerEnumerables;
            for (int i = 0; i < containerEnumerables.Length; i++)
            {
                IEnumerable<GenericAssetDataContainer> gadcs = containerEnumerables[i](this);
                if (gadcs == null)
                    continue;

                if (gadcs is GenericAssetDataContainer[] array)
                {
                    for (int j = 0; j < array.Length; j++)
                        array[j]?.SetGame(game);
                }
                else if (gadcs is IReadOnlyList<GenericAssetDataContainer> list)
                {
                    for (int j = 0; j < list.Count; j++)
                        list[j]?.SetGame(game);
                }
                else
                {
                    foreach (var gadc in gadcs)
                        gadc?.SetGame(game);
                }
            }
        }

        public abstract void Serialize(EndianWriter writer);

        public byte[] Serialize(Endianness endianness)
        {
            using var writer = EndianIO.CreateWriter(endianness);
            Serialize(writer);
            return writer.ToArray();
        }

        public virtual bool HasReference(uint assetID)
        {
            ContainerPropertyPlan plan = GetPropertyPlan(GetType());

            var assetIds = plan.AssetIds;
            for (int i = 0; i < assetIds.Length; i++)
            {
                if (assetIds[i].Getter(this) == assetID)
                    return true;
            }

            var assetIdArrays = plan.AssetIdArrays;
            for (int i = 0; i < assetIdArrays.Length; i++)
            {
                AssetID[] array = assetIdArrays[i](this);
                if (array == null)
                    continue;

                for (int j = 0; j < array.Length; j++)
                {
                    if ((uint)array[j] == assetID)
                        return true;
                }
            }

            var assetIdEnumerables = plan.AssetIdEnumerables;
            for (int i = 0; i < assetIdEnumerables.Length; i++)
            {
                IEnumerable<AssetID> ids = assetIdEnumerables[i](this);
                if (ids == null)
                    continue;

                if (ids is IReadOnlyList<AssetID> list)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        if ((uint)list[j] == assetID)
                            return true;
                    }
                }
                else
                {
                    foreach (var id in ids)
                    {
                        if ((uint)id == assetID)
                            return true;
                    }
                }
            }

            var containers = plan.Containers;
            for (int i = 0; i < containers.Length; i++)
            {
                GenericAssetDataContainer container = containers[i](this);
                if (container != null && container.HasReference(assetID))
                    return true;
            }

            var containerEnumerables = plan.ContainerEnumerables;
            for (int i = 0; i < containerEnumerables.Length; i++)
            {
                IEnumerable<GenericAssetDataContainer> gadcs = containerEnumerables[i](this);
                if (gadcs == null)
                    continue;

                if (gadcs is GenericAssetDataContainer[] array)
                {
                    for (int j = 0; j < array.Length; j++)
                    {
                        GenericAssetDataContainer container = array[j];
                        if (container != null && container.HasReference(assetID))
                            return true;
                    }
                }
                else if (gadcs is IReadOnlyList<GenericAssetDataContainer> list)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        GenericAssetDataContainer container = list[j];
                        if (container != null && container.HasReference(assetID))
                            return true;
                    }
                }
                else
                {
                    foreach (var container in gadcs)
                    {
                        if (container != null && container.HasReference(assetID))
                            return true;
                    }
                }
            }

            return false;
        }

        public virtual List<uint> GetHierarchy()
        {
            var hierarchy = new List<uint>();
            var seen = new HashSet<uint>();
            CollectHierarchy(hierarchy, seen);
            return hierarchy;
        }

        private void CollectHierarchy(List<uint> hierarchy, HashSet<uint> seen) =>
            CollectHierarchy(hierarchy, seen, GetPropertyPlan(GetType()));

        private void CollectHierarchy(List<uint> hierarchy, HashSet<uint> seen, ContainerPropertyPlan plan)
        {
            var assetIds = plan.AssetIds;
            for (int i = 0; i < assetIds.Length; i++)
            {
                uint id = assetIds[i].Getter(this);
                if (seen.Add(id))
                    hierarchy.Add(id);
            }

            var assetIdArrays = plan.AssetIdArrays;
            for (int i = 0; i < assetIdArrays.Length; i++)
            {
                AssetID[] array = assetIdArrays[i](this);
                if (array == null)
                    continue;

                for (int j = 0; j < array.Length; j++)
                {
                    uint id = array[j];
                    if (seen.Add(id))
                        hierarchy.Add(id);
                }
            }

            var assetIdEnumerables = plan.AssetIdEnumerables;
            for (int i = 0; i < assetIdEnumerables.Length; i++)
            {
                IEnumerable<AssetID> ids = assetIdEnumerables[i](this);
                if (ids == null)
                    continue;

                if (ids is IReadOnlyList<AssetID> list)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        uint id = list[j];
                        if (seen.Add(id))
                            hierarchy.Add(id);
                    }
                }
                else
                {
                    foreach (var id in ids)
                    {
                        uint rawId = id;
                        if (seen.Add(rawId))
                            hierarchy.Add(rawId);
                    }
                }
            }

            var containers = plan.Containers;
            for (int i = 0; i < containers.Length; i++)
            {
                GenericAssetDataContainer container = containers[i](this);
                if (container != null)
                    CollectChildHierarchy(container, hierarchy, seen);
            }

            var containerEnumerables = plan.ContainerEnumerables;
            for (int i = 0; i < containerEnumerables.Length; i++)
            {
                IEnumerable<GenericAssetDataContainer> gadcs = containerEnumerables[i](this);
                if (gadcs == null)
                    continue;

                if (gadcs is GenericAssetDataContainer[] array)
                {
                    for (int j = 0; j < array.Length; j++)
                    {
                        GenericAssetDataContainer container = array[j];
                        if (container != null)
                            CollectChildHierarchy(container, hierarchy, seen);
                    }
                }
                else if (gadcs is IReadOnlyList<GenericAssetDataContainer> list)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        GenericAssetDataContainer container = list[j];
                        if (container != null)
                            CollectChildHierarchy(container, hierarchy, seen);
                    }
                }
                else
                {
                    foreach (var container in gadcs)
                    {
                        if (container != null)
                            CollectChildHierarchy(container, hierarchy, seen);
                    }
                }
            }
        }

        private static void CollectChildHierarchy(GenericAssetDataContainer child, List<uint> hierarchy, HashSet<uint> seen)
        {
            ContainerPropertyPlan childPlan = GetPropertyPlan(child.GetType());
            if (!childPlan.OverridesGetHierarchy)
            {
                child.CollectHierarchy(hierarchy, seen, childPlan);
                return;
            }

            List<uint> childHierarchy = child.GetHierarchy();
            if (childHierarchy == null)
                return;

            for (int i = 0; i < childHierarchy.Count; i++)
            {
                uint id = childHierarchy[i];
                if (seen.Add(id))
                    hierarchy.Add(id);
            }
        }

        public virtual bool ReplaceReferences(uint oldAssetId, uint newAssetId)
        {
            if (oldAssetId == 0)
                return false;

            bool result = false;
            ContainerPropertyPlan plan = GetPropertyPlan(GetType());

            var assetIds = plan.AssetIds;
            for (int i = 0; i < assetIds.Length; i++)
            {
                ref readonly AssetIdPropertyAccessor accessor = ref assetIds[i];
                if (accessor.Setter != null && accessor.Getter(this) == oldAssetId)
                {
                    result = true;
                    accessor.Setter(this, new AssetID(newAssetId));
                }
            }

            var containers = plan.Containers;
            for (int i = 0; i < containers.Length; i++)
            {
                GenericAssetDataContainer container = containers[i](this);
                if (container != null)
                    result |= container.ReplaceReferences(oldAssetId, newAssetId);
            }

            var assetIdArrays = plan.AssetIdArrays;
            for (int i = 0; i < assetIdArrays.Length; i++)
            {
                AssetID[] array = assetIdArrays[i](this);
                if (array == null)
                    continue;

                for (int j = 0; j < array.Length; j++)
                {
                    if ((uint)array[j] == oldAssetId)
                    {
                        result = true;
                        array[j] = newAssetId;
                    }
                }
            }

            var containerEnumerables = plan.ContainerEnumerables;
            for (int i = 0; i < containerEnumerables.Length; i++)
            {
                IEnumerable<GenericAssetDataContainer> gadcs = containerEnumerables[i](this);
                if (gadcs == null)
                    continue;

                if (gadcs is GenericAssetDataContainer[] array)
                {
                    for (int j = 0; j < array.Length; j++)
                    {
                        GenericAssetDataContainer container = array[j];
                        if (container != null)
                            result |= container.ReplaceReferences(oldAssetId, newAssetId);
                    }
                }
                else if (gadcs is IReadOnlyList<GenericAssetDataContainer> list)
                {
                    for (int j = 0; j < list.Count; j++)
                    {
                        GenericAssetDataContainer container = list[j];
                        if (container != null)
                            result |= container.ReplaceReferences(oldAssetId, newAssetId);
                    }
                }
                else
                {
                    foreach (var container in gadcs)
                    {
                        if (container != null)
                            result |= container.ReplaceReferences(oldAssetId, newAssetId);
                    }
                }
            }

            return result;
        }

        public virtual void Verify(ref List<string> result)
        {
            Verify(AssetServices.VerificationService, result);
        }

        public virtual void Verify(IAssetVerificationService verificationService, List<string> result)
        {
            (verificationService ?? AssetServices.VerificationService).VerifyAsset(this, result);
        }

        protected static void Verify(uint assetID, string propName, bool validReferenceRequired, ref List<string> result)
        {
            AssetServices.VerificationService.VerifyAssetReference(assetID, propName, validReferenceRequired, result);
        }

        protected static void Verify(IAssetVerificationService verificationService, uint assetID, string propName, bool validReferenceRequired, List<string> result)
        {
            (verificationService ?? AssetServices.VerificationService).VerifyAssetReference(assetID, propName, validReferenceRequired, result);
        }

        public virtual void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
        }

        protected static FlagBitmask ByteFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(8, flagNames);

        protected static FlagBitmask ShortFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(16, flagNames);

        protected static FlagBitmask IntFlagsDescriptor(params string[] flagNames) => FlagsDescriptor(32, flagNames);

        private static FlagBitmask FlagsDescriptor(int bitSize, params string[] flagNames) => new FlagBitmask(bitSize, flagNames);
    }
}
