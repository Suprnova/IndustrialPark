using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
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
}
