using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

internal static class EvilHopReferenceTraversal
{
    internal readonly record struct VisitKey(object Instance, Type ViewType);

    internal sealed class VisitKeyComparer : IEqualityComparer<VisitKey>
    {
        public static VisitKeyComparer Instance { get; } = new();

        public bool Equals(VisitKey x, VisitKey y) =>
            ReferenceEquals(x.Instance, y.Instance) && x.ViewType == y.ViewType;

        public int GetHashCode(VisitKey obj) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(obj.Instance), obj.ViewType);
    }

    internal static IEnumerable<PropertyInfo> GetPropertiesForView(Type viewType)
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

            return filtered;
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
        return props;
    }

    private static bool IsReadablePhysicalInterfaceProperty(PropertyInfo prop) =>
        ResolveNestedViewType(prop) != null
        && prop.CanRead
        && prop.GetGetMethod(nonPublic: false) != null
        && prop.GetIndexParameters().Length == 0;

    internal static Type ResolveNestedViewType(PropertyInfo prop) =>
        prop.Name == "Physical" && prop.PropertyType.IsInterface ? prop.PropertyType : null;

    internal static bool ShouldSkipProperty(object instance, PropertyInfo prop)
    {
        if (!prop.CanRead || prop.GetGetMethod(nonPublic: false) == null || prop.GetIndexParameters().Length != 0)
            return true;

        if (instance is EvilAsset && prop.Name is nameof(EvilAsset.Id)
            or nameof(EvilAsset.Type)
            or nameof(EvilAsset.Name)
            or nameof(EvilAsset.FileName)
            or nameof(EvilAsset.Layer)
            or nameof(EvilAsset.Support)
            or "ComputedChecksum")
            return true;

        if (instance is EvilHop.Assets.Physical.IAsset && prop.Name is
            nameof(EvilHop.Assets.Physical.IAsset.Type)
            or nameof(EvilHop.Assets.Physical.IAsset.Alignment)
            or nameof(EvilHop.Assets.Physical.IAsset.Flags)
            or nameof(EvilHop.Assets.Physical.IAsset.Checksum)
            or nameof(EvilHop.Assets.Physical.IBaseAsset.BaseId)
            or nameof(EvilHop.Assets.Physical.IDuplicatorAsset.TemplateBaseId)
            or nameof(EvilHop.Assets.Physical.IEnemySBDynamicAsset.EntityBaseId)
            or nameof(EvilHop.Assets.Physical.ISoundInfoAsset.SoundInfoId)
            or nameof(EvilHop.Assets.Physical.ICreditsAsset.CreditsId)
            or nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId)
            or nameof(EvilHop.Assets.Physical.ISurfaceMapperAsset.SelfId))
            return true;

        if (instance is EvilHop.Assets.Physical.ICutsceneHeader && prop.Name == nameof(EvilHop.Assets.Physical.ICutsceneHeader.AssetId))
            return true;

        return false;
    }

    internal static bool IsDefaultImmutableArray(object value)
    {
        if (value == null)
            return false;

        Type type = value.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ImmutableArray<>))
            return false;

        PropertyInfo isDefaultProp = type.GetProperty("IsDefault");
        return isDefaultProp != null && (bool)isDefaultProp.GetValue(value)!;
    }
}
