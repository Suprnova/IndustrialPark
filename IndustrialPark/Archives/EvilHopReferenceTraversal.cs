using EvilHop.Assets;
using EvilHop.Common;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

internal static class EvilHopReferenceTraversal
{
    [Flags]
    internal enum PropertySkipFlags : byte
    {
        None = 0,
        SkipIfEvilAsset = 1 << 0,
        SkipIfPhysicalAsset = 1 << 1,
        SkipIfCutsceneHeader = 1 << 2,
        SkipIfShrapnelAsset = 1 << 3,
    }

    internal readonly struct PropertyPlan
    {
        public PropertyPlan(
            PropertyInfo property,
            Type unwrappedPropertyType,
            Type nestedViewType,
            PropertySkipFlags skipFlags,
            bool isSkippedByteCollection,
            bool isImmutableArray,
            Type immutableArrayElementType,
            bool isSkippedReferenceTraversalProperty,
            bool isGenericAssetDataContainer,
            bool isEnumerable)
        {
            Property = property;
            Name = property.Name;
            PropertyType = property.PropertyType;
            UnwrappedPropertyType = unwrappedPropertyType;
            NestedViewType = nestedViewType;
            SkipFlags = skipFlags;
            CanWrite = property.CanWrite;
            IsString = property.PropertyType == typeof(string);
            IsAssetId = unwrappedPropertyType == typeof(EvilHop.Common.AssetId);
            IsLegacyAssetID = unwrappedPropertyType == typeof(Assets.AssetID);
            IsUInt32 = unwrappedPropertyType == typeof(uint);
            IsSkippedByteCollection = isSkippedByteCollection;
            IsImmutableArray = isImmutableArray;
            ImmutableArrayElementType = immutableArrayElementType;
            IsSkippedReferenceTraversalProperty = isSkippedReferenceTraversalProperty;
            IsGenericAssetDataContainer = isGenericAssetDataContainer;
            IsEnumerable = isEnumerable;
            IsModelIdProperty = Name == nameof(EvilHop.Assets.IHasModel.ModelId);
            IsSurfaceIdProperty = Name == nameof(EvilHop.Assets.IHasSurface.SurfaceId);
            IsAnimListIdProperty = Name == nameof(EvilHop.Assets.IHasAnimList.AnimListId);
            IsRingControlSoundsName = Name == nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.Sounds);
        }

        public PropertyInfo Property { get; }
        public string Name { get; }
        public Type PropertyType { get; }
        public Type UnwrappedPropertyType { get; }
        public Type NestedViewType { get; }
        public PropertySkipFlags SkipFlags { get; }
        public bool CanWrite { get; }
        public bool IsString { get; }
        public bool IsAssetId { get; }
        public bool IsLegacyAssetID { get; }
        public bool IsUInt32 { get; }
        public bool IsSkippedByteCollection { get; }
        public bool IsImmutableArray { get; }
        public Type ImmutableArrayElementType { get; }
        public bool IsSkippedReferenceTraversalProperty { get; }
        public bool IsGenericAssetDataContainer { get; }
        public bool IsEnumerable { get; }
        public bool IsModelIdProperty { get; }
        public bool IsSurfaceIdProperty { get; }
        public bool IsAnimListIdProperty { get; }
        public bool IsRingControlSoundsName { get; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ShouldSkip(object instance)
        {
            PropertySkipFlags flags = SkipFlags;
            if (flags == PropertySkipFlags.None)
                return false;

            if ((flags & PropertySkipFlags.SkipIfEvilAsset) != 0 && instance is EvilAsset)
                return true;

            if ((flags & PropertySkipFlags.SkipIfPhysicalAsset) != 0 && instance is EvilHop.Assets.Physical.IAsset)
                return true;

            if ((flags & PropertySkipFlags.SkipIfCutsceneHeader) != 0 && instance is EvilHop.Assets.Physical.ICutsceneHeader)
                return true;

            if ((flags & PropertySkipFlags.SkipIfShrapnelAsset) != 0 && instance is EvilHop.Assets.Physical.IShrapnelAsset)
                return true;

            return false;
        }
    }

    internal readonly record struct VisitKey(object Instance, Type ViewType);

    internal sealed class VisitKeyComparer : IEqualityComparer<VisitKey>
    {
        public static VisitKeyComparer Instance { get; } = new();

        public bool Equals(VisitKey x, VisitKey y) =>
            ReferenceEquals(x.Instance, y.Instance) && x.ViewType == y.ViewType;

        public int GetHashCode(VisitKey obj) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Instance), obj.ViewType);
    }

    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> ViewPropertiesCache = new();
    private static readonly ConcurrentDictionary<Type, PropertyPlan[]> ViewPropertyPlansCache = new();
    private static readonly ConcurrentDictionary<Type, Func<object, bool>> DefaultImmutableArrayCheckCache = new();
    private static readonly MethodInfo IsDefaultImmutableArrayHelperMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(
            nameof(IsDefaultImmutableArrayCore),
            BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static PropertyInfo[] GetPropertiesForView(Type viewType) =>
        ViewPropertiesCache.GetOrAdd(viewType, BuildPropertiesForView);

    internal static PropertyPlan[] GetPropertyPlansForView(Type viewType) =>
        ViewPropertyPlansCache.GetOrAdd(viewType, BuildPropertyPlansForView);

    private static PropertyInfo[] BuildPropertiesForView(Type viewType)
    {
        if (!viewType.IsInterface)
        {
            PropertyInfo[] allProps = viewType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
            List<PropertyInfo> physicalProps = null;
            foreach (PropertyInfo prop in allProps)
            {
                if (IsReadablePhysicalInterfaceProperty(prop))
                {
                    physicalProps ??= new List<PropertyInfo>();
                    physicalProps.Add(prop);
                }
            }

            if (physicalProps == null || physicalProps.Count <= 1)
                return allProps;

            var filtered = new List<PropertyInfo>(allProps.Length);
            var keptPhysicalTypes = new HashSet<Type>();
            foreach (PropertyInfo prop in allProps)
            {
                if (!IsReadablePhysicalInterfaceProperty(prop))
                {
                    filtered.Add(prop);
                    continue;
                }

                Type physicalInterface = prop.PropertyType;
                bool coveredByMoreDerived = false;
                foreach (PropertyInfo other in physicalProps)
                {
                    if (ReferenceEquals(other, prop))
                        continue;

                    Type otherInterface = other.PropertyType;
                    if (otherInterface != physicalInterface && physicalInterface.IsAssignableFrom(otherInterface))
                    {
                        coveredByMoreDerived = true;
                        break;
                    }

                    if (otherInterface == physicalInterface
                        && prop.DeclaringType != null
                        && other.DeclaringType != null
                        && prop.DeclaringType != other.DeclaringType
                        && prop.DeclaringType.IsAssignableFrom(other.DeclaringType))
                    {
                        coveredByMoreDerived = true;
                        break;
                    }
                }

                if (!coveredByMoreDerived && keptPhysicalTypes.Add(physicalInterface))
                    filtered.Add(prop);
            }

            return filtered.ToArray();
        }

        var props = new List<PropertyInfo>();
        var seen = new HashSet<PropertyInfo>();
        foreach (var p in viewType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (seen.Add(p))
                props.Add(p);
        }
        foreach (var iface in viewType.GetInterfaces())
        {
            foreach (var p in iface.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (seen.Add(p))
                    props.Add(p);
            }
        }
        return props.ToArray();
    }

    private static PropertyPlan[] BuildPropertyPlansForView(Type viewType)
    {
        PropertyInfo[] properties = GetPropertiesForView(viewType);
        bool isKnownEvilAsset = typeof(EvilAsset).IsAssignableFrom(viewType);
        bool isKnownPhysicalAsset = typeof(EvilHop.Assets.Physical.IAsset).IsAssignableFrom(viewType);
        bool isKnownCutsceneHeader = typeof(EvilHop.Assets.Physical.ICutsceneHeader).IsAssignableFrom(viewType);
        bool isKnownShrapnelAsset = typeof(EvilHop.Assets.Physical.IShrapnelAsset).IsAssignableFrom(viewType);

        var plans = new List<PropertyPlan>(properties.Length);
        foreach (PropertyInfo prop in properties)
        {
            if (!IsReadablePublicNonIndexer(prop))
                continue;

            PropertySkipFlags skipFlags = GetSkipFlagsForPropertyName(prop.Name);
            if ((isKnownEvilAsset && (skipFlags & PropertySkipFlags.SkipIfEvilAsset) != 0)
                || (isKnownPhysicalAsset && (skipFlags & PropertySkipFlags.SkipIfPhysicalAsset) != 0)
                || (isKnownCutsceneHeader && (skipFlags & PropertySkipFlags.SkipIfCutsceneHeader) != 0)
                || (isKnownShrapnelAsset && (skipFlags & PropertySkipFlags.SkipIfShrapnelAsset) != 0))
            {
                continue;
            }

            Type propType = prop.PropertyType;
            Type unwrappedType = Nullable.GetUnderlyingType(propType) ?? propType;
            Type nestedViewType = ResolveNestedViewType(prop);
            bool isImmutableArray = propType.IsGenericType && propType.GetGenericTypeDefinition() == typeof(ImmutableArray<>);
            Type immutableElementType = isImmutableArray ? propType.GetGenericArguments()[0] : null;
            bool isSkippedByteCollection = IsSkippedByteCollectionType(propType);
            bool isSkippedReferenceTraversalProperty = isSkippedByteCollection
                || ((unwrappedType.IsValueType || unwrappedType.IsSealed) && IsSkippedReferenceTraversalType(unwrappedType));

            plans.Add(new PropertyPlan(
                prop,
                unwrappedType,
                nestedViewType,
                skipFlags,
                isSkippedByteCollection,
                isImmutableArray,
                immutableElementType,
                isSkippedReferenceTraversalProperty,
                typeof(Assets.GenericAssetDataContainer).IsAssignableFrom(propType),
                typeof(IEnumerable).IsAssignableFrom(propType)));
        }

        return plans.Count == 0 ? Array.Empty<PropertyPlan>() : plans.ToArray();
    }

    private static bool IsReadablePublicNonIndexer(PropertyInfo prop) =>
        prop.CanRead
        && prop.GetGetMethod(nonPublic: false) != null
        && prop.GetIndexParameters().Length == 0;

    private static bool IsReadablePhysicalInterfaceProperty(PropertyInfo prop) =>
        ResolveNestedViewType(prop) != null
        && IsReadablePublicNonIndexer(prop);

    internal static Type ResolveNestedViewType(PropertyInfo prop) =>
        prop.Name == "Physical" && prop.PropertyType.IsInterface ? prop.PropertyType : null;

    private static PropertySkipFlags GetSkipFlagsForPropertyName(string propName)
    {
        PropertySkipFlags flags = PropertySkipFlags.None;

        if (propName is nameof(EvilAsset.Id)
            or nameof(EvilAsset.Type)
            or nameof(EvilAsset.Name)
            or nameof(EvilAsset.FileName)
            or nameof(EvilAsset.Layer)
            or nameof(EvilAsset.Support)
            or "ComputedChecksum")
        {
            flags |= PropertySkipFlags.SkipIfEvilAsset;
        }

        if (propName is
            nameof(EvilHop.Assets.Physical.IAsset.Type)
            or nameof(EvilHop.Assets.Physical.IAsset.Alignment)
            or nameof(EvilHop.Assets.Physical.IAsset.Flags)
            or nameof(EvilHop.Assets.Physical.IAsset.Checksum)
            or nameof(EvilHop.Assets.Physical.IBaseAsset.BaseId)
            or nameof(EvilHop.Assets.Physical.IDuplicatorAsset.TemplateBaseId)
            or nameof(EvilHop.Assets.Physical.IEnemySBDynamicAsset.EntityBaseId)
            or nameof(EvilHop.Assets.Physical.ISoundInfoAsset.SoundInfoId)
            or nameof(EvilHop.Assets.Physical.ICreditsAsset.CreditsId)
            or nameof(EvilHop.Assets.Physical.ISurfaceMapperAsset.SelfId))
        {
            flags |= PropertySkipFlags.SkipIfPhysicalAsset;
        }

        if (propName == nameof(EvilHop.Assets.Physical.ICutsceneHeader.AssetId))
        {
            flags |= PropertySkipFlags.SkipIfCutsceneHeader;
        }

        if (propName == nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId))
        {
            flags |= PropertySkipFlags.SkipIfShrapnelAsset;
        }

        return flags;
    }

    internal static bool IsSkippedReferenceTraversalType(Type type)
    {
        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        if (unwrapped == typeof(EvilHop.Common.AssetId))
            return false;

        if (unwrapped.IsPrimitive
            || unwrapped.IsEnum
            || unwrapped == typeof(string)
            || unwrapped == typeof(decimal)
            || unwrapped == typeof(DateTime)
            || unwrapped == typeof(DateTimeOffset)
            || unwrapped == typeof(TimeSpan)
            || unwrapped == typeof(Guid)
            || unwrapped == typeof(Type)
            || unwrapped == typeof(EvilHop.Assets.Layer)
            || unwrapped == typeof(EvilHop.Primitives.Rgba))
            return true;

        string ns = unwrapped.Namespace;
        if (ns != null && (ns.StartsWith("System.Numerics", StringComparison.Ordinal) || ns == "System.Memory"))
            return true;

        if (unwrapped == typeof(ReadOnlyMemory<byte>) || unwrapped == typeof(Memory<byte>))
            return true;

        return false;
    }

    internal static bool IsSkippedByteCollectionType(Type type) =>
        type == typeof(byte[])
        || type == typeof(ImmutableArray<byte>)
        || type == typeof(System.Collections.ObjectModel.Collection<byte>)
        || type == typeof(List<byte>);

    internal static bool ShouldSkipProperty(object instance, PropertyInfo prop)
    {
        if (!IsReadablePublicNonIndexer(prop))
            return true;

        PropertySkipFlags flags = GetSkipFlagsForPropertyName(prop.Name);
        if (flags == PropertySkipFlags.None)
            return false;

        if ((flags & PropertySkipFlags.SkipIfEvilAsset) != 0 && instance is EvilAsset)
            return true;

        if ((flags & PropertySkipFlags.SkipIfPhysicalAsset) != 0 && instance is EvilHop.Assets.Physical.IAsset)
            return true;

        if ((flags & PropertySkipFlags.SkipIfCutsceneHeader) != 0 && instance is EvilHop.Assets.Physical.ICutsceneHeader)
            return true;

        if ((flags & PropertySkipFlags.SkipIfShrapnelAsset) != 0 && instance is EvilHop.Assets.Physical.IShrapnelAsset)
            return true;

        return false;
    }

    internal static bool IsDefaultImmutableArray(object value)
    {
        if (value == null)
            return false;

        Type type = value.GetType();
        if (!type.IsValueType)
            return false;

        Func<object, bool> checker = DefaultImmutableArrayCheckCache.GetOrAdd(type, CreateDefaultImmutableArrayChecker);
        return checker != null && checker(value);
    }

    private static Func<object, bool> CreateDefaultImmutableArrayChecker(Type type)
    {
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ImmutableArray<>))
            return null;

        Type elementType = type.GetGenericArguments()[0];
        MethodInfo closedMethod = IsDefaultImmutableArrayHelperMethod.MakeGenericMethod(elementType);
        return (Func<object, bool>)closedMethod.CreateDelegate(typeof(Func<object, bool>));
    }

    private static bool IsDefaultImmutableArrayCore<T>(object value) =>
        ((ImmutableArray<T>)value).IsDefault;

    internal enum TraversalStepKind : byte
    {
        UInt32Reference = 0,
        NullableUInt32Reference = 1,
        AssetIdImmutableArray = 2,
        AssetIdArray = 3,
        AssetIdList = 4,
        AssetIdIList = 5,
        AssetIdIReadOnlyList = 6,
        TypedCollection = 7,
        GeneralEnumerable = 8,
        NestedObject = 9,
    }

    internal sealed class TypedCollectionHandler(
        Func<object, uint, HashSet<VisitKey>, PlanCacheSnapshot, bool> hasReference,
        Action<object, List<uint>, HashSet<uint>, HashSet<VisitKey>, PlanCacheSnapshot> collectHierarchy,
        Func<object, uint, uint, HashSet<VisitKey>, PlanCacheSnapshot, bool> replaceReferences,
        Func<object, IReadOnlyDictionary<uint, uint>, HashSet<VisitKey>, PlanCacheSnapshot, bool> replaceReferencesBatch)
    {
        public Func<object, uint, HashSet<VisitKey>, PlanCacheSnapshot, bool> HasReference { get; } = hasReference;
        public Action<object, List<uint>, HashSet<uint>, HashSet<VisitKey>, PlanCacheSnapshot> CollectHierarchy { get; } = collectHierarchy;
        public Func<object, uint, uint, HashSet<VisitKey>, PlanCacheSnapshot, bool> ReplaceReferences { get; } = replaceReferences;
        public Func<object, IReadOnlyDictionary<uint, uint>, HashSet<VisitKey>, PlanCacheSnapshot, bool> ReplaceReferencesBatch { get; } = replaceReferencesBatch;
    }

    private interface IReferenceReplacementLookup
    {
        bool TryReplace(uint currentId, out uint newAssetId);
        bool ReplaceInTypedCollection(TypedCollectionHandler handler, object instance, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot);
    }

    private readonly struct SingleIdReplacementLookup(uint oldAssetId, uint newAssetId) : IReferenceReplacementLookup
    {
        private readonly uint _oldAssetId = oldAssetId;
        private readonly uint _newAssetId = newAssetId;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReplace(uint currentId, out uint newAssetId)
        {
            if (currentId == _oldAssetId)
            {
                newAssetId = _newAssetId;
                return true;
            }
            newAssetId = 0;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReplaceInTypedCollection(TypedCollectionHandler handler, object instance, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot) =>
            handler.ReplaceReferences(instance, _oldAssetId, _newAssetId, visited, snapshot);
    }

    private readonly struct ConcreteDictionaryReplacementLookup(Dictionary<uint, uint> replacements) : IReferenceReplacementLookup
    {
        private readonly Dictionary<uint, uint> _replacements = replacements;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReplace(uint currentId, out uint newAssetId)
        {
            if (currentId != 0 && _replacements.TryGetValue(currentId, out uint candidate) && candidate != currentId)
            {
                newAssetId = candidate;
                return true;
            }
            newAssetId = 0;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReplaceInTypedCollection(TypedCollectionHandler handler, object instance, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot) =>
            handler.ReplaceReferencesBatch(instance, _replacements, visited, snapshot);
    }

    private readonly struct ReadOnlyDictionaryReplacementLookup(IReadOnlyDictionary<uint, uint> replacements) : IReferenceReplacementLookup
    {
        private readonly IReadOnlyDictionary<uint, uint> _replacements = replacements;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReplace(uint currentId, out uint newAssetId)
        {
            if (currentId != 0 && _replacements.TryGetValue(currentId, out uint candidate) && candidate != currentId)
            {
                newAssetId = candidate;
                return true;
            }
            newAssetId = 0;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ReplaceInTypedCollection(TypedCollectionHandler handler, object instance, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot) =>
            handler.ReplaceReferencesBatch(instance, _replacements, visited, snapshot);
    }

    internal readonly struct TraversalStep(
        TraversalStepKind kind,
        Type nestedViewType,
        bool canBeDefaultImmutableArray,
        bool canBeEnumerableAtRuntime,
        Delegate getter,
        Delegate setter,
        TypedCollectionHandler collectionHandler)
    {
        public TraversalStepKind Kind { get; } = kind;
        public Type NestedViewType { get; } = nestedViewType;
        public bool CanBeDefaultImmutableArray { get; } = canBeDefaultImmutableArray;
        public bool CanBeEnumerableAtRuntime { get; } = canBeEnumerableAtRuntime;
        public Delegate Getter { get; } = getter;
        public Delegate Setter { get; } = setter;
        public TypedCollectionHandler CollectionHandler { get; } = collectionHandler;
    }

    internal sealed class TypeTraversalPlan(
        bool isSkippedType,
        bool isValueType,
        bool checkModel,
        bool checkSurface,
        bool checkAnimList,
        bool isTextAsset,
        TraversalStep[] steps)
    {
        public bool IsSkippedType { get; } = isSkippedType;
        public bool IsValueType { get; } = isValueType;
        public bool CheckModel { get; } = checkModel;
        public bool CheckSurface { get; } = checkSurface;
        public bool CheckAnimList { get; } = checkAnimList;
        public bool IsTextAsset { get; } = isTextAsset;
        public bool HasRootInterfaceChecks { get; } = checkModel || checkSurface || checkAnimList;
        public TraversalStep[] Steps { get; } = steps;
        public bool IsNoOp => IsSkippedType || (!HasRootInterfaceChecks && !IsTextAsset && Steps.Length == 0);
    }

    internal sealed class PlanCacheSnapshot(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type InstanceType, Type ViewType), TypeTraversalPlan> Plans { get; } = new();
    }

    private const int MaxRetainedSetCapacity = 1024;

    [ThreadStatic]
    private static HashSet<VisitKey> reusableVisited;

    [ThreadStatic]
    private static HashSet<uint> reusableSeenIds;

    private static PlanCacheSnapshot currentSnapshot;

    // Compiled accessors depend only on PropertyInfo / Type (never on metadata overrides),
    // so they survive AssetMetadataRegistry.Default.Version invalidations without recompilation.
    private static readonly ConcurrentDictionary<Type, Type> EnumerableElementTypeCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, uint>> UInt32GetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, uint?>> NullableUInt32GetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Action<object, uint>> UInt32SetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, object>> ObjectGetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Action<object, object>> ObjectSetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Delegate> TypedGetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Delegate> TypedSetterCache = new();
    private static readonly ConcurrentDictionary<PropertyInfo, TypedCollectionHandler> TypedCollectionHandlerCache = new();

    private static readonly MethodInfo CreateImmutableArrayHandlerMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(nameof(CreateImmutableArrayHandler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CreateListHandlerMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(nameof(CreateListHandler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CreateArrayHandlerMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(nameof(CreateArrayHandler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CreateIListHandlerMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(nameof(CreateIListHandler), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CreateIReadOnlyListHandlerMethod =
        typeof(EvilHopReferenceTraversal).GetMethod(nameof(CreateIReadOnlyListHandler), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConstructorInfo AssetIdCtor =
        typeof(AssetId).GetConstructor([typeof(uint)])!;

    internal static HashSet<VisitKey> RentVisitedSet()
    {
        HashSet<VisitKey> visited = reusableVisited;
        if (visited != null)
        {
            reusableVisited = null;
            return visited;
        }

        return new HashSet<VisitKey>(VisitKeyComparer.Instance);
    }

    internal static void ReturnVisitedSet(HashSet<VisitKey> visited)
    {
        visited.Clear();
        if (visited.Capacity <= MaxRetainedSetCapacity)
            reusableVisited = visited;
    }

    internal static HashSet<uint> RentSeenIdsSet()
    {
        HashSet<uint> seenIds = reusableSeenIds;
        if (seenIds != null)
        {
            reusableSeenIds = null;
            return seenIds;
        }

        return new HashSet<uint>();
    }

    internal static void ReturnSeenIdsSet(HashSet<uint> seenIds)
    {
        seenIds.Clear();
        if (seenIds.Capacity <= MaxRetainedSetCapacity)
            reusableSeenIds = seenIds;
    }

    internal static TypeTraversalPlan GetTraversalPlan(Type instanceType, Type viewType) =>
        GetTraversalPlan(instanceType, viewType, GetCurrentSnapshot());

    private static TypeTraversalPlan GetTraversalPlan(Type instanceType, Type viewType, PlanCacheSnapshot snapshot)
    {
        var key = (instanceType, viewType);
        if (snapshot.Plans.TryGetValue(key, out TypeTraversalPlan plan))
            return plan;

        return snapshot.Plans.GetOrAdd(
            key,
            static (k, snap) => BuildTypeTraversalPlan(k.InstanceType, k.ViewType, snap, inProgressValueTypes: null),
            snapshot);
    }

    private static PlanCacheSnapshot GetCurrentSnapshot()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        PlanCacheSnapshot snapshot = Volatile.Read(ref currentSnapshot);
        if (snapshot != null && snapshot.Version == currentVersion)
            return snapshot;

        var updated = new PlanCacheSnapshot(currentVersion);
        PlanCacheSnapshot previous = Interlocked.CompareExchange(ref currentSnapshot, updated, snapshot);
        if (previous == snapshot)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal static bool HasReference(object instance, uint targetAssetId, HashSet<VisitKey> visited, Type viewType = null) =>
        HasReferenceCore(instance, targetAssetId, visited, GetCurrentSnapshot(), viewType);

    private static bool HasReferenceCore(object instance, uint targetAssetId, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot, Type viewType = null)
    {
        if (instance == null)
            return false;

        if (instance is AssetId directId)
            return directId.Value == targetAssetId;

        TypeTraversalPlan typePlan = GetTraversalPlan(instance.GetType(), viewType, snapshot);
        if (typePlan.IsNoOp)
            return false;

        if (!typePlan.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return false;

        if (typePlan.IsTextAsset)
        {
            string text = ((TextAsset)instance).Text;
            if (!string.IsNullOrEmpty(text))
            {
                IReadOnlyList<string> assetNames = Assets.TextMarkupReferenceParser.ExtractAssetNames(text);
                for (int i = 0; i < assetNames.Count; i++)
                {
                    string name = assetNames[i];
                    if (BKDRHash.Calculate(name) == targetAssetId
                        || BKDRHash.Calculate(name + ".RW3") == targetAssetId)
                        return true;
                }
            }
        }

        if (typePlan.HasRootInterfaceChecks)
        {
            if (typePlan.CheckModel && ((IHasModel)instance).ModelId.Value == targetAssetId)
                return true;
            if (typePlan.CheckSurface && ((IHasSurface)instance).SurfaceId.Value == targetAssetId)
                return true;
            if (typePlan.CheckAnimList && ((IHasAnimList)instance).AnimListId.Value == targetAssetId)
                return true;
        }

        TraversalStep[] steps = typePlan.Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            ref readonly TraversalStep step = ref steps[i];
            switch (step.Kind)
            {
                case TraversalStepKind.UInt32Reference:
                    if (((Func<object, uint>)step.Getter)(instance) == targetAssetId)
                        return true;
                    break;

                case TraversalStepKind.NullableUInt32Reference:
                {
                    uint? value = ((Func<object, uint?>)step.Getter)(instance);
                    if (value.HasValue && value.Value == targetAssetId)
                        return true;
                    break;
                }

                case TraversalStepKind.AssetIdImmutableArray:
                {
                    ImmutableArray<AssetId> array = ((Func<object, ImmutableArray<AssetId>>)step.Getter)(instance);
                    if (!array.IsDefault)
                    {
                        for (int j = 0; j < array.Length; j++)
                        {
                            if (array[j].Value == targetAssetId)
                                return true;
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdArray:
                {
                    AssetId[] array = ((Func<object, AssetId[]>)step.Getter)(instance);
                    if (array != null)
                    {
                        for (int j = 0; j < array.Length; j++)
                        {
                            if (array[j].Value == targetAssetId)
                                return true;
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdList:
                {
                    List<AssetId> list = ((Func<object, List<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        for (int j = 0; j < list.Count; j++)
                        {
                            if (list[j].Value == targetAssetId)
                                return true;
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIList:
                {
                    IList<AssetId> list = ((Func<object, IList<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        int count = list.Count;
                        for (int j = 0; j < count; j++)
                        {
                            if (list[j].Value == targetAssetId)
                                return true;
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIReadOnlyList:
                {
                    IReadOnlyList<AssetId> list = ((Func<object, IReadOnlyList<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        int count = list.Count;
                        for (int j = 0; j < count; j++)
                        {
                            if (list[j].Value == targetAssetId)
                                return true;
                        }
                    }
                    break;
                }

                case TraversalStepKind.TypedCollection:
                    if (step.CollectionHandler.HasReference(instance, targetAssetId, visited, snapshot))
                        return true;
                    break;

                case TraversalStepKind.GeneralEnumerable:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;
                    if (step.CanBeDefaultImmutableArray && IsDefaultImmutableArray(propValue))
                        break;
                    if (propValue is IEnumerable enumerable && HasReferenceInEnumerable(enumerable, targetAssetId, visited, snapshot))
                        return true;
                    break;
                }

                case TraversalStepKind.NestedObject:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;

                    if (step.CanBeEnumerableAtRuntime)
                    {
                        if (propValue is AssetId assetId)
                        {
                            if (assetId.Value == targetAssetId)
                                return true;
                            break;
                        }
                        if (IsDefaultImmutableArray(propValue))
                            break;
                        if (propValue is IEnumerable enumerable)
                        {
                            if (IsSkippedByteCollectionType(propValue.GetType()))
                                break;
                            if (HasReferenceInEnumerable(enumerable, targetAssetId, visited, snapshot))
                                return true;
                            break;
                        }
                    }

                    if (HasReferenceCore(propValue, targetAssetId, visited, snapshot, step.NestedViewType))
                        return true;
                    break;
                }
            }
        }

        return false;
    }

    private static bool HasReferenceInEnumerable(IEnumerable enumerable, uint targetAssetId, HashSet<VisitKey> visited, PlanCacheSnapshot snapshot)
    {
        if (enumerable is IList list)
        {
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                object item = list[i];
                if (item == null)
                    continue;
                if (item is AssetId itemId)
                {
                    if (itemId.Value == targetAssetId)
                        return true;
                }
                else if (HasReferenceCore(item, targetAssetId, visited, snapshot))
                {
                    return true;
                }
            }
            return false;
        }

        foreach (object item in enumerable)
        {
            if (item == null)
                continue;
            if (item is AssetId itemId)
            {
                if (itemId.Value == targetAssetId)
                    return true;
            }
            else if (HasReferenceCore(item, targetAssetId, visited, snapshot))
            {
                return true;
            }
        }

        return false;
    }

    internal static void CollectHierarchy(
        object instance,
        List<uint> hierarchy,
        HashSet<uint> seenIds,
        HashSet<VisitKey> visited,
        Type viewType = null) =>
        CollectHierarchyCore(instance, hierarchy, seenIds, visited, GetCurrentSnapshot(), viewType);

    private static void CollectHierarchyCore(
        object instance,
        List<uint> hierarchy,
        HashSet<uint> seenIds,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot,
        Type viewType = null)
    {
        if (instance == null)
            return;

        if (instance is AssetId directId)
        {
            if (seenIds.Add(directId.Value) && hierarchy != null)
                hierarchy.Add(directId.Value);
            return;
        }

        TypeTraversalPlan typePlan = GetTraversalPlan(instance.GetType(), viewType, snapshot);
        if (typePlan.IsNoOp)
            return;

        if (!typePlan.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return;

        if (typePlan.IsTextAsset)
        {
            string text = ((TextAsset)instance).Text;
            if (!string.IsNullOrEmpty(text))
            {
                IReadOnlyList<string> assetNames = Assets.TextMarkupReferenceParser.ExtractAssetNames(text);
                for (int i = 0; i < assetNames.Count; i++)
                {
                    string name = assetNames[i];
                    uint rw3Hash = BKDRHash.Calculate(name + ".RW3");
                    if (seenIds.Add(rw3Hash) && hierarchy != null)
                        hierarchy.Add(rw3Hash);

                    uint rawHash = BKDRHash.Calculate(name);
                    if (seenIds.Add(rawHash) && hierarchy != null)
                        hierarchy.Add(rawHash);
                }
            }
        }

        if (typePlan.HasRootInterfaceChecks)
        {
            if (typePlan.CheckModel)
            {
                uint id = ((IHasModel)instance).ModelId.Value;
                if (seenIds.Add(id) && hierarchy != null)
                    hierarchy.Add(id);
            }
            if (typePlan.CheckSurface)
            {
                uint id = ((IHasSurface)instance).SurfaceId.Value;
                if (seenIds.Add(id) && hierarchy != null)
                    hierarchy.Add(id);
            }
            if (typePlan.CheckAnimList)
            {
                uint id = ((IHasAnimList)instance).AnimListId.Value;
                if (seenIds.Add(id) && hierarchy != null)
                    hierarchy.Add(id);
            }
        }

        TraversalStep[] steps = typePlan.Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            ref readonly TraversalStep step = ref steps[i];
            switch (step.Kind)
            {
                case TraversalStepKind.UInt32Reference:
                {
                    uint id = ((Func<object, uint>)step.Getter)(instance);
                    if (seenIds.Add(id) && hierarchy != null)
                        hierarchy.Add(id);
                    break;
                }

                case TraversalStepKind.NullableUInt32Reference:
                {
                    uint? value = ((Func<object, uint?>)step.Getter)(instance);
                    if (value.HasValue && seenIds.Add(value.Value) && hierarchy != null)
                        hierarchy.Add(value.Value);
                    break;
                }

                case TraversalStepKind.AssetIdImmutableArray:
                {
                    ImmutableArray<AssetId> array = ((Func<object, ImmutableArray<AssetId>>)step.Getter)(instance);
                    if (!array.IsDefault)
                    {
                        for (int j = 0; j < array.Length; j++)
                        {
                            uint id = array[j].Value;
                            if (seenIds.Add(id) && hierarchy != null)
                                hierarchy.Add(id);
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdArray:
                {
                    AssetId[] array = ((Func<object, AssetId[]>)step.Getter)(instance);
                    if (array != null)
                    {
                        for (int j = 0; j < array.Length; j++)
                        {
                            uint id = array[j].Value;
                            if (seenIds.Add(id) && hierarchy != null)
                                hierarchy.Add(id);
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdList:
                {
                    List<AssetId> list = ((Func<object, List<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        for (int j = 0; j < list.Count; j++)
                        {
                            uint id = list[j].Value;
                            if (seenIds.Add(id) && hierarchy != null)
                                hierarchy.Add(id);
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIList:
                {
                    IList<AssetId> list = ((Func<object, IList<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        int count = list.Count;
                        for (int j = 0; j < count; j++)
                        {
                            uint id = list[j].Value;
                            if (seenIds.Add(id) && hierarchy != null)
                                hierarchy.Add(id);
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIReadOnlyList:
                {
                    IReadOnlyList<AssetId> list = ((Func<object, IReadOnlyList<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        int count = list.Count;
                        for (int j = 0; j < count; j++)
                        {
                            uint id = list[j].Value;
                            if (seenIds.Add(id) && hierarchy != null)
                                hierarchy.Add(id);
                        }
                    }
                    break;
                }

                case TraversalStepKind.TypedCollection:
                    step.CollectionHandler.CollectHierarchy(instance, hierarchy, seenIds, visited, snapshot);
                    break;

                case TraversalStepKind.GeneralEnumerable:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;
                    if (step.CanBeDefaultImmutableArray && IsDefaultImmutableArray(propValue))
                        break;
                    if (propValue is IEnumerable enumerable)
                        CollectHierarchyFromEnumerable(enumerable, hierarchy, seenIds, visited, snapshot);
                    break;
                }

                case TraversalStepKind.NestedObject:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;

                    if (step.CanBeEnumerableAtRuntime)
                    {
                        if (propValue is AssetId assetId)
                        {
                            if (seenIds.Add(assetId.Value) && hierarchy != null)
                                hierarchy.Add(assetId.Value);
                            break;
                        }
                        if (IsDefaultImmutableArray(propValue))
                            break;
                        if (propValue is IEnumerable enumerable)
                        {
                            if (!IsSkippedByteCollectionType(propValue.GetType()))
                                CollectHierarchyFromEnumerable(enumerable, hierarchy, seenIds, visited, snapshot);
                            break;
                        }
                    }

                    CollectHierarchyCore(propValue, hierarchy, seenIds, visited, snapshot, step.NestedViewType);
                    break;
                }
            }
        }
    }

    private static void CollectHierarchyFromEnumerable(
        IEnumerable enumerable,
        List<uint> hierarchy,
        HashSet<uint> seenIds,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
    {
        if (enumerable is IList list)
        {
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                object item = list[i];
                if (item == null)
                    continue;
                if (item is AssetId itemId)
                {
                    if (seenIds.Add(itemId.Value) && hierarchy != null)
                        hierarchy.Add(itemId.Value);
                }
                else
                {
                    CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            }
            return;
        }

        foreach (object item in enumerable)
        {
            if (item == null)
                continue;
            if (item is AssetId itemId)
            {
                if (seenIds.Add(itemId.Value) && hierarchy != null)
                    hierarchy.Add(itemId.Value);
            }
            else
            {
                CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
            }
        }
    }

    internal static bool ReplaceReferences(
        object instance,
        uint oldAssetId,
        uint newAssetId,
        HashSet<VisitKey> visited,
        Type viewType = null)
    {
        var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
        return ReplaceReferencesCore(instance, in lookup, visited, GetCurrentSnapshot(), viewType);
    }

    internal static bool ReplaceReferences(
        object instance,
        IReadOnlyDictionary<uint, uint> replacements,
        HashSet<VisitKey> visited,
        Type viewType = null)
    {
        if (instance == null || replacements == null || replacements.Count == 0)
            return false;

        PlanCacheSnapshot snapshot = GetCurrentSnapshot();
        if (replacements is Dictionary<uint, uint> concreteDictionary)
        {
            var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
            return ReplaceReferencesCore(instance, in lookup, visited, snapshot, viewType);
        }

        var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
        return ReplaceReferencesCore(instance, in readOnlyLookup, visited, snapshot, viewType);
    }

    private static bool ReplaceReferencesCore<TLookup>(
        object instance,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot,
        Type viewType = null)
        where TLookup : struct, IReferenceReplacementLookup
    {
        if (instance == null)
            return false;

        TypeTraversalPlan typePlan = GetTraversalPlan(instance.GetType(), viewType, snapshot);
        if (typePlan.IsNoOp)
            return false;

        if (!typePlan.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return false;

        bool replaced = false;

        if (typePlan.HasRootInterfaceChecks)
        {
            if (typePlan.CheckModel)
            {
                var hasModel = (IHasModel)instance;
                if (lookup.TryReplace(hasModel.ModelId.Value, out uint newModelId))
                {
                    hasModel.ModelId = new AssetId(newModelId);
                    replaced = true;
                }
            }
            if (typePlan.CheckSurface)
            {
                var hasSurface = (IHasSurface)instance;
                if (lookup.TryReplace(hasSurface.SurfaceId.Value, out uint newSurfaceId))
                {
                    hasSurface.SurfaceId = new AssetId(newSurfaceId);
                    replaced = true;
                }
            }
            if (typePlan.CheckAnimList)
            {
                var hasAnimList = (IHasAnimList)instance;
                if (lookup.TryReplace(hasAnimList.AnimListId.Value, out uint newAnimListId))
                {
                    hasAnimList.AnimListId = new AssetId(newAnimListId);
                    replaced = true;
                }
            }
        }

        TraversalStep[] steps = typePlan.Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            ref readonly TraversalStep step = ref steps[i];
            switch (step.Kind)
            {
                case TraversalStepKind.UInt32Reference:
                    if (step.Setter != null && lookup.TryReplace(((Func<object, uint>)step.Getter)(instance), out uint newAssetId))
                    {
                        ((Action<object, uint>)step.Setter)(instance, newAssetId);
                        replaced = true;
                    }
                    break;

                case TraversalStepKind.NullableUInt32Reference:
                    if (step.Setter != null)
                    {
                        uint? value = ((Func<object, uint?>)step.Getter)(instance);
                        if (value.HasValue && lookup.TryReplace(value.Value, out uint newNullableAssetId))
                        {
                            ((Action<object, uint>)step.Setter)(instance, newNullableAssetId);
                            replaced = true;
                        }
                    }
                    break;

                case TraversalStepKind.AssetIdImmutableArray:
                    if (step.Setter != null)
                    {
                        ImmutableArray<AssetId> array = ((Func<object, ImmutableArray<AssetId>>)step.Getter)(instance);
                        if (!array.IsDefault && TryReplaceAssetIdImmutableArray(array, in lookup, out ImmutableArray<AssetId> updated))
                        {
                            ((Action<object, ImmutableArray<AssetId>>)step.Setter)(instance, updated);
                            replaced = true;
                        }
                    }
                    break;

                case TraversalStepKind.AssetIdArray:
                {
                    AssetId[] array = ((Func<object, AssetId[]>)step.Getter)(instance);
                    if (array != null)
                    {
                        for (int j = 0; j < array.Length; j++)
                        {
                            if (lookup.TryReplace(array[j].Value, out uint newItemId))
                            {
                                array[j] = new AssetId(newItemId);
                                replaced = true;
                            }
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdList:
                {
                    List<AssetId> list = ((Func<object, List<AssetId>>)step.Getter)(instance);
                    if (list != null)
                    {
                        for (int j = 0; j < list.Count; j++)
                        {
                            if (lookup.TryReplace(list[j].Value, out uint newItemId))
                            {
                                list[j] = new AssetId(newItemId);
                                replaced = true;
                            }
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIList:
                {
                    IList<AssetId> list = ((Func<object, IList<AssetId>>)step.Getter)(instance);
                    if (list != null && !list.IsReadOnly)
                    {
                        int count = list.Count;
                        for (int j = 0; j < count; j++)
                        {
                            if (lookup.TryReplace(list[j].Value, out uint newItemId))
                            {
                                list[j] = new AssetId(newItemId);
                                replaced = true;
                            }
                        }
                    }
                    break;
                }

                case TraversalStepKind.AssetIdIReadOnlyList:
                    break;

                case TraversalStepKind.TypedCollection:
                    if (lookup.ReplaceInTypedCollection(step.CollectionHandler, instance, visited, snapshot))
                        replaced = true;
                    break;

                case TraversalStepKind.GeneralEnumerable:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;
                    if (step.CanBeDefaultImmutableArray && IsDefaultImmutableArray(propValue))
                        break;
                    if (ReplaceReferencesInDynamicCollection(instance, propValue, step.Setter, in lookup, visited, snapshot))
                        replaced = true;
                    break;
                }

                case TraversalStepKind.NestedObject:
                {
                    object propValue = ((Func<object, object>)step.Getter)(instance);
                    if (propValue == null)
                        break;

                    if (step.CanBeEnumerableAtRuntime)
                    {
                        if (propValue is AssetId assetId)
                        {
                            if (step.Setter != null && lookup.TryReplace(assetId.Value, out uint newBoxedId))
                            {
                                ((Action<object, object>)step.Setter)(instance, new AssetId(newBoxedId));
                                replaced = true;
                            }
                            break;
                        }
                        if (IsDefaultImmutableArray(propValue))
                            break;
                        if (propValue is IEnumerable)
                        {
                            if (!IsSkippedByteCollectionType(propValue.GetType())
                                && ReplaceReferencesInDynamicCollection(instance, propValue, step.Setter, in lookup, visited, snapshot))
                            {
                                replaced = true;
                            }
                            break;
                        }
                    }

                    if (ReplaceReferencesCore(propValue, in lookup, visited, snapshot, step.NestedViewType))
                    {
                        replaced = true;
                        if (propValue.GetType().IsValueType && step.Setter != null)
                            ((Action<object, object>)step.Setter)(instance, propValue);
                    }
                    break;
                }
            }
        }

        return replaced;
    }

    private static bool TryReplaceAssetIdImmutableArray<TLookup>(
        ImmutableArray<AssetId> array,
        in TLookup lookup,
        out ImmutableArray<AssetId> updated)
        where TLookup : struct, IReferenceReplacementLookup
    {
        int firstMatch = -1;
        uint firstReplacement = 0;
        for (int i = 0; i < array.Length; i++)
        {
            if (lookup.TryReplace(array[i].Value, out firstReplacement))
            {
                firstMatch = i;
                break;
            }
        }

        if (firstMatch < 0)
        {
            updated = default;
            return false;
        }

        var buffer = new AssetId[array.Length];
        for (int i = 0; i < firstMatch; i++)
            buffer[i] = array[i];

        buffer[firstMatch] = new AssetId(firstReplacement);
        for (int i = firstMatch + 1; i < array.Length; i++)
        {
            buffer[i] = lookup.TryReplace(array[i].Value, out uint newAssetId)
                ? new AssetId(newAssetId)
                : array[i];
        }

        updated = ImmutableCollectionsMarshal.AsImmutableArray(buffer);
        return true;
    }

    private static bool ReplaceReferencesInDynamicCollection<TLookup>(
        object parent,
        object propValue,
        Delegate objectSetter,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        if (propValue is ImmutableArray<AssetId> immutableAssetIds)
        {
            if (objectSetter != null && TryReplaceAssetIdImmutableArray(immutableAssetIds, in lookup, out ImmutableArray<AssetId> updated))
            {
                ((Action<object, object>)objectSetter)(parent, updated);
                return true;
            }
            return false;
        }

        if (propValue is IList list)
        {
            bool replaced = false;
            bool isReadOnly = list.IsReadOnly;
            for (int i = 0; i < list.Count; i++)
            {
                object item = list[i];
                if (item == null)
                    continue;

                if (item is AssetId itemId)
                {
                    if (!isReadOnly && lookup.TryReplace(itemId.Value, out uint newItemId))
                    {
                        list[i] = new AssetId(newItemId);
                        replaced = true;
                    }
                }
                else if (ReplaceReferencesCore(item, in lookup, visited, snapshot))
                {
                    replaced = true;
                    if (item.GetType().IsValueType && !isReadOnly)
                        list[i] = item;
                }
            }
            return replaced;
        }

        if (propValue is IEnumerable enumerable)
        {
            bool replaced = false;
            foreach (object item in enumerable)
            {
                if (item != null && item is not AssetId)
                    replaced |= ReplaceReferencesCore(item, in lookup, visited, snapshot);
            }
            return replaced;
        }

        return false;
    }

    private static TypeTraversalPlan BuildTypeTraversalPlan(
        Type instanceType,
        Type viewType,
        PlanCacheSnapshot snapshot,
        HashSet<Type> inProgressValueTypes)
    {
        if (IsSkippedReferenceTraversalType(instanceType))
        {
            return new TypeTraversalPlan(
                isSkippedType: true,
                isValueType: instanceType.IsValueType,
                checkModel: false,
                checkSurface: false,
                checkAnimList: false,
                isTextAsset: false,
                steps: Array.Empty<TraversalStep>());
        }

        bool checkModel = viewType == null && typeof(IHasModel).IsAssignableFrom(instanceType);
        bool checkSurface = viewType == null && typeof(IHasSurface).IsAssignableFrom(instanceType);
        bool checkAnimList = viewType == null && typeof(IHasAnimList).IsAssignableFrom(instanceType);
        bool isTextAsset = viewType == null && typeof(TextAsset).IsAssignableFrom(instanceType);

        bool isEvilAsset = typeof(EvilAsset).IsAssignableFrom(instanceType);
        bool isPhysicalAsset = typeof(EvilHop.Assets.Physical.IAsset).IsAssignableFrom(instanceType);
        bool isCutsceneHeader = typeof(EvilHop.Assets.Physical.ICutsceneHeader).IsAssignableFrom(instanceType);
        bool isShrapnelAsset = typeof(EvilHop.Assets.Physical.IShrapnelAsset).IsAssignableFrom(instanceType);

        PropertyPlan[] rawPlans = GetPropertyPlansForView(viewType ?? instanceType);
        var steps = new List<TraversalStep>(rawPlans.Length);

        for (int i = 0; i < rawPlans.Length; i++)
        {
            ref readonly PropertyPlan plan = ref rawPlans[i];
            if (ShouldSkipForInstanceType(plan.SkipFlags, isEvilAsset, isPhysicalAsset, isCutsceneHeader, isShrapnelAsset))
                continue;

            PropertyInfo prop = plan.Property;
            Type propType = plan.PropertyType;
            Type unwrappedType = plan.UnwrappedPropertyType;

            if (plan.IsUInt32)
            {
                if (AssetReferenceMetadataResolver.IsAssetReference(instanceType, viewType, prop))
                {
                    bool isNullable = propType != unwrappedType;
                    steps.Add(new TraversalStep(
                        isNullable ? TraversalStepKind.NullableUInt32Reference : TraversalStepKind.UInt32Reference,
                        nestedViewType: null,
                        canBeDefaultImmutableArray: false,
                        canBeEnumerableAtRuntime: false,
                        getter: isNullable ? GetOrCompileNullableUInt32Getter(prop) : GetOrCompileUInt32Getter(prop),
                        setter: plan.CanWrite ? GetOrCompileUInt32Setter(prop) : null,
                        collectionHandler: null));
                }
                continue;
            }

            if (plan.IsSkippedReferenceTraversalProperty)
                continue;

            if (plan.IsAssetId)
            {
                bool isNullable = propType != unwrappedType;
                steps.Add(new TraversalStep(
                    isNullable ? TraversalStepKind.NullableUInt32Reference : TraversalStepKind.UInt32Reference,
                    nestedViewType: null,
                    canBeDefaultImmutableArray: false,
                    canBeEnumerableAtRuntime: false,
                    getter: isNullable ? GetOrCompileNullableUInt32Getter(prop) : GetOrCompileUInt32Getter(prop),
                    setter: plan.CanWrite ? GetOrCompileUInt32Setter(prop) : null,
                    collectionHandler: null));
                continue;
            }

            if (plan.IsImmutableArray)
            {
                Type elementType = plan.ImmutableArrayElementType;
                if (elementType == typeof(AssetId))
                {
                    steps.Add(new TraversalStep(
                        TraversalStepKind.AssetIdImmutableArray,
                        nestedViewType: null,
                        canBeDefaultImmutableArray: false,
                        canBeEnumerableAtRuntime: false,
                        getter: GetOrCompileTypedGetter<ImmutableArray<AssetId>>(prop),
                        setter: plan.CanWrite ? GetOrCompileTypedSetter<ImmutableArray<AssetId>>(prop) : null,
                        collectionHandler: null));
                    continue;
                }

                if (IsSkippedReferenceTraversalType(elementType))
                    continue;

                if (elementType.IsValueType && IsNoOpValueType(elementType, snapshot, inProgressValueTypes))
                    continue;

                TypedCollectionHandler immutableHandler = GetOrCompileTypedCollectionHandler(prop, propType, elementType);
                steps.Add(new TraversalStep(
                    TraversalStepKind.TypedCollection,
                    nestedViewType: null,
                    canBeDefaultImmutableArray: false,
                    canBeEnumerableAtRuntime: false,
                    getter: null,
                    setter: null,
                    collectionHandler: immutableHandler));
                continue;
            }

            if (TryGetEnumerableElementType(propType, out Type enumerableElementType))
            {
                if (enumerableElementType == typeof(AssetId))
                {
                    if (propType == typeof(AssetId[]))
                    {
                        steps.Add(new TraversalStep(
                            TraversalStepKind.AssetIdArray,
                            nestedViewType: null,
                            canBeDefaultImmutableArray: false,
                            canBeEnumerableAtRuntime: false,
                            getter: GetOrCompileTypedGetter<AssetId[]>(prop),
                            setter: null,
                            collectionHandler: null));
                        continue;
                    }

                    if (propType == typeof(List<AssetId>))
                    {
                        steps.Add(new TraversalStep(
                            TraversalStepKind.AssetIdList,
                            nestedViewType: null,
                            canBeDefaultImmutableArray: false,
                            canBeEnumerableAtRuntime: false,
                            getter: GetOrCompileTypedGetter<List<AssetId>>(prop),
                            setter: null,
                            collectionHandler: null));
                        continue;
                    }

                    if (typeof(IList<AssetId>).IsAssignableFrom(propType))
                    {
                        steps.Add(new TraversalStep(
                            TraversalStepKind.AssetIdIList,
                            nestedViewType: null,
                            canBeDefaultImmutableArray: false,
                            canBeEnumerableAtRuntime: false,
                            getter: GetOrCompileTypedGetter<IList<AssetId>>(prop),
                            setter: null,
                            collectionHandler: null));
                        continue;
                    }

                    if (typeof(IReadOnlyList<AssetId>).IsAssignableFrom(propType))
                    {
                        steps.Add(new TraversalStep(
                            TraversalStepKind.AssetIdIReadOnlyList,
                            nestedViewType: null,
                            canBeDefaultImmutableArray: false,
                            canBeEnumerableAtRuntime: false,
                            getter: GetOrCompileTypedGetter<IReadOnlyList<AssetId>>(prop),
                            setter: null,
                            collectionHandler: null));
                        continue;
                    }
                }

                if (enumerableElementType != typeof(object))
                {
                    if (IsSkippedReferenceTraversalType(enumerableElementType))
                        continue;

                    if (enumerableElementType.IsValueType && IsNoOpValueType(enumerableElementType, snapshot, inProgressValueTypes))
                        continue;
                }

                TypedCollectionHandler typedHandler = GetOrCompileTypedCollectionHandler(prop, propType, enumerableElementType);
                if (typedHandler != null)
                {
                    steps.Add(new TraversalStep(
                        TraversalStepKind.TypedCollection,
                        nestedViewType: null,
                        canBeDefaultImmutableArray: false,
                        canBeEnumerableAtRuntime: false,
                        getter: null,
                        setter: null,
                        collectionHandler: typedHandler));
                }
                else
                {
                    bool canWriteDynamic = plan.CanWrite && (propType.IsInterface || propType == typeof(object));
                    steps.Add(new TraversalStep(
                        TraversalStepKind.GeneralEnumerable,
                        nestedViewType: null,
                        canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                        canBeEnumerableAtRuntime: false,
                        getter: GetOrCompileObjectGetter(prop),
                        setter: canWriteDynamic ? GetOrCompileObjectSetter(prop) : null,
                        collectionHandler: null));
                }
                continue;
            }

            if (plan.IsEnumerable)
            {
                bool canWriteDynamic = plan.CanWrite && (propType.IsInterface || propType == typeof(object));
                steps.Add(new TraversalStep(
                    TraversalStepKind.GeneralEnumerable,
                    nestedViewType: null,
                    canBeDefaultImmutableArray: propType.IsInterface || propType == typeof(object) || propType.IsValueType,
                    canBeEnumerableAtRuntime: false,
                    getter: GetOrCompileObjectGetter(prop),
                    setter: canWriteDynamic ? GetOrCompileObjectSetter(prop) : null,
                    collectionHandler: null));
                continue;
            }

            if (unwrappedType.IsValueType && plan.NestedViewType == null && IsNoOpValueType(unwrappedType, snapshot, inProgressValueTypes))
                continue;

            bool canBeEnumerableAtRuntime = propType == typeof(object) || propType.IsInterface;
            bool needsWriteBackSetter = plan.CanWrite && (propType.IsValueType || canBeEnumerableAtRuntime);

            steps.Add(new TraversalStep(
                TraversalStepKind.NestedObject,
                nestedViewType: plan.NestedViewType,
                canBeDefaultImmutableArray: canBeEnumerableAtRuntime,
                canBeEnumerableAtRuntime: canBeEnumerableAtRuntime,
                getter: GetOrCompileObjectGetter(prop),
                setter: needsWriteBackSetter ? GetOrCompileObjectSetter(prop) : null,
                collectionHandler: null));
        }

        return new TypeTraversalPlan(
            isSkippedType: false,
            isValueType: instanceType.IsValueType,
            checkModel: checkModel,
            checkSurface: checkSurface,
            checkAnimList: checkAnimList,
            isTextAsset: isTextAsset,
            steps: steps.Count == 0 ? Array.Empty<TraversalStep>() : steps.ToArray());
    }

    private static bool IsNoOpValueType(Type valueType, PlanCacheSnapshot snapshot, HashSet<Type> inProgressValueTypes)
    {
        if (valueType == typeof(AssetId))
            return false;

        if (IsSkippedReferenceTraversalType(valueType))
            return true;

        if (snapshot.Plans.TryGetValue((valueType, null), out TypeTraversalPlan existing))
            return existing.IsNoOp;

        inProgressValueTypes ??= new HashSet<Type>();
        if (!inProgressValueTypes.Add(valueType))
            return false;

        try
        {
            TypeTraversalPlan built = BuildTypeTraversalPlan(valueType, null, snapshot, inProgressValueTypes);
            TypeTraversalPlan stored = snapshot.Plans.GetOrAdd((valueType, null), built);
            return stored.IsNoOp;
        }
        finally
        {
            inProgressValueTypes.Remove(valueType);
        }
    }

    private static bool ShouldSkipForInstanceType(
        PropertySkipFlags flags,
        bool isEvilAsset,
        bool isPhysicalAsset,
        bool isCutsceneHeader,
        bool isShrapnelAsset)
    {
        if (flags == PropertySkipFlags.None)
            return false;

        if ((flags & PropertySkipFlags.SkipIfEvilAsset) != 0 && isEvilAsset)
            return true;
        if ((flags & PropertySkipFlags.SkipIfPhysicalAsset) != 0 && isPhysicalAsset)
            return true;
        if ((flags & PropertySkipFlags.SkipIfCutsceneHeader) != 0 && isCutsceneHeader)
            return true;
        if ((flags & PropertySkipFlags.SkipIfShrapnelAsset) != 0 && isShrapnelAsset)
            return true;

        return false;
    }

    private static MethodInfo ResolveSetMethod(PropertyInfo prop)
    {
        MethodInfo setMethod = prop.GetSetMethod(nonPublic: true);
        if (setMethod != null)
            return setMethod;

        Type baseType = prop.DeclaringType?.BaseType;
        while (baseType != null)
        {
            PropertyInfo baseProp = baseType.GetProperty(prop.Name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            setMethod = baseProp?.GetSetMethod(nonPublic: true);
            if (setMethod != null)
                return setMethod;
            baseType = baseType.BaseType;
        }

        return null;
    }

    private static Expression CreateSetterTargetExpression(ParameterExpression instanceParam, Type declaringType) =>
        declaringType.IsValueType
            ? Expression.Unbox(instanceParam, declaringType)
            : Expression.Convert(instanceParam, declaringType);

    private static Func<object, uint> GetOrCompileUInt32Getter(PropertyInfo prop) =>
        UInt32GetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);

            Expression uintExpr;
            if (p.PropertyType == typeof(uint))
                uintExpr = propAccess;
            else if (p.PropertyType == typeof(AssetId))
                uintExpr = Expression.Property(propAccess, nameof(AssetId.Value));
            else
                throw new InvalidOperationException($"Unsupported non-nullable UInt32 reference property type: {p.PropertyType}");

            return Expression.Lambda<Func<object, uint>>(uintExpr, instanceParam).Compile();
        });

    private static Func<object, uint?> GetOrCompileNullableUInt32Getter(PropertyInfo prop) =>
        NullableUInt32GetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);

            Expression body;
            if (p.PropertyType == typeof(uint?))
            {
                body = propAccess;
            }
            else if (p.PropertyType == typeof(AssetId?))
            {
                ParameterExpression temp = Expression.Variable(typeof(AssetId?), "v");
                Expression assign = Expression.Assign(temp, propAccess);
                Expression hasValue = Expression.Property(temp, nameof(Nullable<AssetId>.HasValue));
                Expression value = Expression.Property(Expression.Property(temp, nameof(Nullable<AssetId>.Value)), nameof(AssetId.Value));
                Expression condition = Expression.Condition(
                    hasValue,
                    Expression.Convert(value, typeof(uint?)),
                    Expression.Constant(null, typeof(uint?)));
                body = Expression.Block([temp], assign, condition);
            }
            else
            {
                throw new InvalidOperationException($"Unsupported nullable UInt32 reference property type: {p.PropertyType}");
            }

            return Expression.Lambda<Func<object, uint?>>(body, instanceParam).Compile();
        });

    private static Action<object, uint> GetOrCompileUInt32Setter(PropertyInfo prop) =>
        UInt32SetterCache.GetOrAdd(prop, static p =>
        {
            MethodInfo setMethod = ResolveSetMethod(p);
            if (setMethod == null)
                return null;

            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            ParameterExpression valueParam = Expression.Parameter(typeof(uint), "value");
            Expression target = CreateSetterTargetExpression(instanceParam, setMethod.DeclaringType!);

            Expression convertedValue;
            if (p.PropertyType == typeof(uint))
                convertedValue = valueParam;
            else if (p.PropertyType == typeof(uint?))
                convertedValue = Expression.Convert(valueParam, typeof(uint?));
            else if (p.PropertyType == typeof(AssetId))
                convertedValue = Expression.New(AssetIdCtor, valueParam);
            else if (p.PropertyType == typeof(AssetId?))
                convertedValue = Expression.Convert(Expression.New(AssetIdCtor, valueParam), typeof(AssetId?));
            else
                throw new InvalidOperationException($"Unsupported UInt32 reference setter property type: {p.PropertyType}");

            Expression call = Expression.Call(target, setMethod, convertedValue);
            return Expression.Lambda<Action<object, uint>>(call, instanceParam, valueParam).Compile();
        });

    private static Func<object, object> GetOrCompileObjectGetter(PropertyInfo prop) =>
        ObjectGetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);
            Expression converted = p.PropertyType == typeof(object)
                ? propAccess
                : Expression.Convert(propAccess, typeof(object));
            return Expression.Lambda<Func<object, object>>(converted, instanceParam).Compile();
        });

    private static Action<object, object> GetOrCompileObjectSetter(PropertyInfo prop) =>
        ObjectSetterCache.GetOrAdd(prop, static p =>
        {
            MethodInfo setMethod = ResolveSetMethod(p);
            if (setMethod == null)
                return null;

            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            ParameterExpression valueParam = Expression.Parameter(typeof(object), "value");
            Expression target = CreateSetterTargetExpression(instanceParam, setMethod.DeclaringType!);
            Expression convertedValue = p.PropertyType == typeof(object)
                ? valueParam
                : Expression.Convert(valueParam, p.PropertyType);
            Expression call = Expression.Call(target, setMethod, convertedValue);
            return Expression.Lambda<Action<object, object>>(call, instanceParam, valueParam).Compile();
        });

    private static Func<object, T> GetOrCompileTypedGetter<T>(PropertyInfo prop) =>
        (Func<object, T>)TypedGetterCache.GetOrAdd(prop, static p =>
        {
            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            Expression typedInstance = Expression.Convert(instanceParam, p.DeclaringType!);
            Expression propAccess = Expression.Property(typedInstance, p);
            Expression converted = p.PropertyType == typeof(T)
                ? propAccess
                : Expression.Convert(propAccess, typeof(T));
            return Expression.Lambda<Func<object, T>>(converted, instanceParam).Compile();
        });

    private static Action<object, T> GetOrCompileTypedSetter<T>(PropertyInfo prop) =>
        (Action<object, T>)TypedSetterCache.GetOrAdd(prop, static p =>
        {
            MethodInfo setMethod = ResolveSetMethod(p);
            if (setMethod == null)
                return null;

            ParameterExpression instanceParam = Expression.Parameter(typeof(object), "instance");
            ParameterExpression valueParam = Expression.Parameter(typeof(T), "value");
            Expression target = CreateSetterTargetExpression(instanceParam, setMethod.DeclaringType!);
            Expression convertedValue = p.PropertyType == typeof(T)
                ? valueParam
                : Expression.Convert(valueParam, p.PropertyType);
            Expression call = Expression.Call(target, setMethod, convertedValue);
            return Expression.Lambda<Action<object, T>>(call, instanceParam, valueParam).Compile();
        });

    private static TypedCollectionHandler GetOrCompileTypedCollectionHandler(
        PropertyInfo prop,
        Type propType,
        Type elementType)
    {
        if (propType.IsGenericType)
        {
            Type genericDef = propType.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>))
            {
                return TypedCollectionHandlerCache.GetOrAdd(prop, p =>
                    (TypedCollectionHandler)CreateImmutableArrayHandlerMethod.MakeGenericMethod(elementType).Invoke(null, [p])!);
            }

            if (genericDef == typeof(List<>))
            {
                return TypedCollectionHandlerCache.GetOrAdd(prop, p =>
                    (TypedCollectionHandler)CreateListHandlerMethod.MakeGenericMethod(elementType).Invoke(null, [p])!);
            }
        }

        if (propType.IsArray && propType.GetArrayRank() == 1)
        {
            return TypedCollectionHandlerCache.GetOrAdd(prop, p =>
                (TypedCollectionHandler)CreateArrayHandlerMethod.MakeGenericMethod(elementType).Invoke(null, [p])!);
        }

        if (typeof(IList<>).MakeGenericType(elementType).IsAssignableFrom(propType))
        {
            return TypedCollectionHandlerCache.GetOrAdd(prop, p =>
                (TypedCollectionHandler)CreateIListHandlerMethod.MakeGenericMethod(elementType).Invoke(null, [p])!);
        }

        if (typeof(IReadOnlyList<>).MakeGenericType(elementType).IsAssignableFrom(propType))
        {
            return TypedCollectionHandlerCache.GetOrAdd(prop, p =>
                (TypedCollectionHandler)CreateIReadOnlyListHandlerMethod.MakeGenericMethod(elementType).Invoke(null, [p])!);
        }

        return null;
    }

    private static bool ReplaceImmutableArrayCore<T, TLookup>(
        object instance,
        Func<object, ImmutableArray<T>> getter,
        Action<object, ImmutableArray<T>> setter,
        bool isValueType,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        ImmutableArray<T> array = getter(instance);
        if (array.IsDefault || array.Length == 0)
            return false;

        if (!isValueType)
        {
            bool anyChanged = false;
            for (int i = 0; i < array.Length; i++)
            {
                T item = array[i];
                if (item != null && ReplaceReferencesCore(item, in lookup, visited, snapshot))
                    anyChanged = true;
            }
            return anyChanged;
        }

        bool changed = false;
        T[] updated = null;
        for (int i = 0; i < array.Length; i++)
        {
            object boxed = array[i];
            if (boxed != null && ReplaceReferencesCore(boxed, in lookup, visited, snapshot))
            {
                changed = true;
                if (setter != null)
                {
                    if (updated == null)
                    {
                        updated = new T[array.Length];
                        for (int j = 0; j < i; j++)
                            updated[j] = array[j];
                    }
                    updated[i] = (T)boxed;
                }
            }
            else if (updated != null)
            {
                updated[i] = array[i];
            }
        }

        if (changed && updated != null && setter != null)
            setter(instance, ImmutableCollectionsMarshal.AsImmutableArray(updated));

        return changed;
    }

    private static bool ReplaceListCore<T, TLookup>(
        object instance,
        Func<object, List<T>> getter,
        bool isValueType,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        List<T> list = getter(instance);
        if (list == null)
            return false;

        bool replaced = false;
        for (int i = 0; i < list.Count; i++)
        {
            if (!isValueType)
            {
                T item = list[i];
                if (item != null && ReplaceReferencesCore(item, in lookup, visited, snapshot))
                    replaced = true;
            }
            else
            {
                object boxed = list[i];
                if (boxed != null && ReplaceReferencesCore(boxed, in lookup, visited, snapshot))
                {
                    list[i] = (T)boxed;
                    replaced = true;
                }
            }
        }
        return replaced;
    }

    private static bool ReplaceArrayCore<T, TLookup>(
        object instance,
        Func<object, T[]> getter,
        bool isValueType,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        T[] array = getter(instance);
        if (array == null)
            return false;

        bool replaced = false;
        for (int i = 0; i < array.Length; i++)
        {
            if (!isValueType)
            {
                T item = array[i];
                if (item != null && ReplaceReferencesCore(item, in lookup, visited, snapshot))
                    replaced = true;
            }
            else
            {
                object boxed = array[i];
                if (boxed != null && ReplaceReferencesCore(boxed, in lookup, visited, snapshot))
                {
                    array[i] = (T)boxed;
                    replaced = true;
                }
            }
        }
        return replaced;
    }

    private static bool ReplaceIListCore<T, TLookup>(
        object instance,
        Func<object, IList<T>> getter,
        bool isValueType,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        IList<T> list = getter(instance);
        if (list == null)
            return false;

        bool replaced = false;
        bool isReadOnly = list.IsReadOnly;
        int count = list.Count;
        for (int i = 0; i < count; i++)
        {
            if (!isValueType)
            {
                T item = list[i];
                if (item != null && ReplaceReferencesCore(item, in lookup, visited, snapshot))
                    replaced = true;
            }
            else
            {
                object boxed = list[i];
                if (boxed != null && ReplaceReferencesCore(boxed, in lookup, visited, snapshot))
                {
                    if (!isReadOnly)
                        list[i] = (T)boxed;
                    replaced = true;
                }
            }
        }
        return replaced;
    }

    private static bool ReplaceIReadOnlyListCore<T, TLookup>(
        object instance,
        Func<object, IReadOnlyList<T>> getter,
        bool isValueType,
        in TLookup lookup,
        HashSet<VisitKey> visited,
        PlanCacheSnapshot snapshot)
        where TLookup : struct, IReferenceReplacementLookup
    {
        IReadOnlyList<T> list = getter(instance);
        if (list == null)
            return false;

        bool replaced = false;
        int count = list.Count;
        for (int i = 0; i < count; i++)
        {
            if (!isValueType)
            {
                T item = list[i];
                if (item != null && ReplaceReferencesCore(item, in lookup, visited, snapshot))
                    replaced = true;
            }
            else
            {
                object boxed = list[i];
                if (boxed != null && ReplaceReferencesCore(boxed, in lookup, visited, snapshot))
                    replaced = true;
            }
        }
        return replaced;
    }

    private static TypedCollectionHandler CreateImmutableArrayHandler<T>(PropertyInfo prop)
    {
        Func<object, ImmutableArray<T>> getter = GetOrCompileTypedGetter<ImmutableArray<T>>(prop);
        Action<object, ImmutableArray<T>> setter = prop.CanWrite ? GetOrCompileTypedSetter<ImmutableArray<T>>(prop) : null;
        bool isValueType = typeof(T).IsValueType;

        return new TypedCollectionHandler(
            hasReference: (instance, targetAssetId, visited, snapshot) =>
            {
                ImmutableArray<T> array = getter(instance);
                if (array.IsDefault)
                    return false;

                for (int i = 0; i < array.Length; i++)
                {
                    T item = array[i];
                    if (item != null && HasReferenceCore(item, targetAssetId, visited, snapshot))
                        return true;
                }
                return false;
            },
            collectHierarchy: (instance, hierarchy, seenIds, visited, snapshot) =>
            {
                ImmutableArray<T> array = getter(instance);
                if (array.IsDefault)
                    return;

                for (int i = 0; i < array.Length; i++)
                {
                    T item = array[i];
                    if (item != null)
                        CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            },
            replaceReferences: (instance, oldAssetId, newAssetId, visited, snapshot) =>
            {
                var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
                return ReplaceImmutableArrayCore(instance, getter, setter, isValueType, in lookup, visited, snapshot);
            },
            replaceReferencesBatch: (instance, replacements, visited, snapshot) =>
            {
                if (replacements is Dictionary<uint, uint> concreteDictionary)
                {
                    var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
                    return ReplaceImmutableArrayCore(instance, getter, setter, isValueType, in lookup, visited, snapshot);
                }
                var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
                return ReplaceImmutableArrayCore(instance, getter, setter, isValueType, in readOnlyLookup, visited, snapshot);
            });
    }

    private static TypedCollectionHandler CreateListHandler<T>(PropertyInfo prop)
    {
        Func<object, List<T>> getter = GetOrCompileTypedGetter<List<T>>(prop);
        bool isValueType = typeof(T).IsValueType;

        return new TypedCollectionHandler(
            hasReference: (instance, targetAssetId, visited, snapshot) =>
            {
                List<T> list = getter(instance);
                if (list == null)
                    return false;

                for (int i = 0; i < list.Count; i++)
                {
                    T item = list[i];
                    if (item != null && HasReferenceCore(item, targetAssetId, visited, snapshot))
                        return true;
                }
                return false;
            },
            collectHierarchy: (instance, hierarchy, seenIds, visited, snapshot) =>
            {
                List<T> list = getter(instance);
                if (list == null)
                    return;

                for (int i = 0; i < list.Count; i++)
                {
                    T item = list[i];
                    if (item != null)
                        CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            },
            replaceReferences: (instance, oldAssetId, newAssetId, visited, snapshot) =>
            {
                var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
                return ReplaceListCore(instance, getter, isValueType, in lookup, visited, snapshot);
            },
            replaceReferencesBatch: (instance, replacements, visited, snapshot) =>
            {
                if (replacements is Dictionary<uint, uint> concreteDictionary)
                {
                    var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
                    return ReplaceListCore(instance, getter, isValueType, in lookup, visited, snapshot);
                }
                var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
                return ReplaceListCore(instance, getter, isValueType, in readOnlyLookup, visited, snapshot);
            });
    }

    private static TypedCollectionHandler CreateArrayHandler<T>(PropertyInfo prop)
    {
        Func<object, T[]> getter = GetOrCompileTypedGetter<T[]>(prop);
        bool isValueType = typeof(T).IsValueType;

        return new TypedCollectionHandler(
            hasReference: (instance, targetAssetId, visited, snapshot) =>
            {
                T[] array = getter(instance);
                if (array == null)
                    return false;

                for (int i = 0; i < array.Length; i++)
                {
                    T item = array[i];
                    if (item != null && HasReferenceCore(item, targetAssetId, visited, snapshot))
                        return true;
                }
                return false;
            },
            collectHierarchy: (instance, hierarchy, seenIds, visited, snapshot) =>
            {
                T[] array = getter(instance);
                if (array == null)
                    return;

                for (int i = 0; i < array.Length; i++)
                {
                    T item = array[i];
                    if (item != null)
                        CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            },
            replaceReferences: (instance, oldAssetId, newAssetId, visited, snapshot) =>
            {
                var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
                return ReplaceArrayCore(instance, getter, isValueType, in lookup, visited, snapshot);
            },
            replaceReferencesBatch: (instance, replacements, visited, snapshot) =>
            {
                if (replacements is Dictionary<uint, uint> concreteDictionary)
                {
                    var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
                    return ReplaceArrayCore(instance, getter, isValueType, in lookup, visited, snapshot);
                }
                var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
                return ReplaceArrayCore(instance, getter, isValueType, in readOnlyLookup, visited, snapshot);
            });
    }

    private static TypedCollectionHandler CreateIListHandler<T>(PropertyInfo prop)
    {
        Func<object, IList<T>> getter = GetOrCompileTypedGetter<IList<T>>(prop);
        bool isValueType = typeof(T).IsValueType;

        return new TypedCollectionHandler(
            hasReference: (instance, targetAssetId, visited, snapshot) =>
            {
                IList<T> list = getter(instance);
                if (list == null)
                    return false;

                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    T item = list[i];
                    if (item != null && HasReferenceCore(item, targetAssetId, visited, snapshot))
                        return true;
                }
                return false;
            },
            collectHierarchy: (instance, hierarchy, seenIds, visited, snapshot) =>
            {
                IList<T> list = getter(instance);
                if (list == null)
                    return;

                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    T item = list[i];
                    if (item != null)
                        CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            },
            replaceReferences: (instance, oldAssetId, newAssetId, visited, snapshot) =>
            {
                var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
                return ReplaceIListCore(instance, getter, isValueType, in lookup, visited, snapshot);
            },
            replaceReferencesBatch: (instance, replacements, visited, snapshot) =>
            {
                if (replacements is Dictionary<uint, uint> concreteDictionary)
                {
                    var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
                    return ReplaceIListCore(instance, getter, isValueType, in lookup, visited, snapshot);
                }
                var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
                return ReplaceIListCore(instance, getter, isValueType, in readOnlyLookup, visited, snapshot);
            });
    }

    private static TypedCollectionHandler CreateIReadOnlyListHandler<T>(PropertyInfo prop)
    {
        Func<object, IReadOnlyList<T>> getter = GetOrCompileTypedGetter<IReadOnlyList<T>>(prop);
        bool isValueType = typeof(T).IsValueType;

        return new TypedCollectionHandler(
            hasReference: (instance, targetAssetId, visited, snapshot) =>
            {
                IReadOnlyList<T> list = getter(instance);
                if (list == null)
                    return false;

                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    T item = list[i];
                    if (item != null && HasReferenceCore(item, targetAssetId, visited, snapshot))
                        return true;
                }
                return false;
            },
            collectHierarchy: (instance, hierarchy, seenIds, visited, snapshot) =>
            {
                IReadOnlyList<T> list = getter(instance);
                if (list == null)
                    return;

                int count = list.Count;
                for (int i = 0; i < count; i++)
                {
                    T item = list[i];
                    if (item != null)
                        CollectHierarchyCore(item, hierarchy, seenIds, visited, snapshot);
                }
            },
            replaceReferences: (instance, oldAssetId, newAssetId, visited, snapshot) =>
            {
                var lookup = new SingleIdReplacementLookup(oldAssetId, newAssetId);
                return ReplaceIReadOnlyListCore(instance, getter, isValueType, in lookup, visited, snapshot);
            },
            replaceReferencesBatch: (instance, replacements, visited, snapshot) =>
            {
                if (replacements is Dictionary<uint, uint> concreteDictionary)
                {
                    var lookup = new ConcreteDictionaryReplacementLookup(concreteDictionary);
                    return ReplaceIReadOnlyListCore(instance, getter, isValueType, in lookup, visited, snapshot);
                }
                var readOnlyLookup = new ReadOnlyDictionaryReplacementLookup(replacements);
                return ReplaceIReadOnlyListCore(instance, getter, isValueType, in readOnlyLookup, visited, snapshot);
            });
    }

    private static bool TryGetEnumerableElementType(Type type, out Type elementType)
    {
        if (type == null)
        {
            elementType = null;
            return false;
        }

        elementType = EnumerableElementTypeCache.GetOrAdd(type, ComputeEnumerableElementType);
        return elementType != null;
    }

    private static Type ComputeEnumerableElementType(Type type)
    {
        if (type.IsArray)
            return type.GetElementType();

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            return type.GenericTypeArguments[0];

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                return iface.GenericTypeArguments[0];
        }

        return null;
    }
}
