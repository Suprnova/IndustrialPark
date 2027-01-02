using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Represents a single trackable nested type encountered while walking a dotted <see cref="FieldPath"/>.
/// </summary>
internal readonly record struct NestedSegmentStep(
    Type ParentTrackableType,
    Type NestedType,
    string PathPrefix,
    string MemberName,
    bool IsPhysicalMember);

/// <summary>
/// Pure CLR reflection and path-parsing helpers for mapping <see cref="FieldPath"/> strings onto
/// asset and nested property types.
/// </summary>
internal static class FormatProfilePathReflection
{
    internal static IReadOnlyList<NestedSegmentStep> WalkNestedSegments(
        Type rootType,
        string path,
        FieldSurface surface)
    {
        if (rootType == null || string.IsNullOrEmpty(path))
            return Array.Empty<NestedSegmentStep>();

        string[] segments = path.Split('.');
        if (segments.Length < 2)
            return Array.Empty<NestedSegmentStep>();

        List<NestedSegmentStep> steps = null;
        Type currentType = rootType;
        Type previousTrackableType = rootType;
        string prefix = string.Empty;

        for (int i = 0; i < segments.Length - 1; i++)
        {
            string segment = segments[i];
            bool isIndexed = segment.EndsWith("[]", StringComparison.Ordinal);
            string propertyName = isIndexed ? segment[..^2] : segment;

            PropertyInfo prop = FindProperty(currentType, propertyName);
            if (prop == null)
                break;

            Type nextType = isIndexed
                ? GetCollectionElementType(prop.PropertyType)
                : prop.PropertyType;

            if (nextType == null)
                break;

            prefix = prefix.Length == 0 ? segment + "." : prefix + segment + ".";
            currentType = nextType;

            if (IsTrackableNestedType(currentType))
            {
                string nextSegment = StripIndexerSuffix(segments[i + 1]);
                bool isPhysicalMember = surface == FieldSurface.Physical &&
                    string.Equals(nextSegment, nameof(Asset.Physical), StringComparison.Ordinal) &&
                    i + 2 < segments.Length;

                string memberName = isPhysicalMember
                    ? StripIndexerSuffix(segments[i + 2])
                    : nextSegment;

                steps ??= new List<NestedSegmentStep>(2);
                steps.Add(new NestedSegmentStep(
                    previousTrackableType,
                    currentType,
                    prefix,
                    memberName,
                    isPhysicalMember));

                previousTrackableType = currentType;
            }
        }

        return steps ?? (IReadOnlyList<NestedSegmentStep>)Array.Empty<NestedSegmentStep>();
    }

    internal static bool IsTrackableNestedType(Type type)
    {
        if (type == null || type == typeof(object) || type == typeof(ValueType) || type.IsInterface || type.IsPrimitive || type.IsEnum || type == typeof(string))
            return false;

        return !typeof(Asset).IsAssignableFrom(type);
    }

    internal static PropertyInfo FindProperty(Type type, string name)
    {
        if (type == null || string.IsNullOrEmpty(name))
            return null;

        if (type.IsInterface)
        {
            PropertyInfo direct = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (direct != null)
                return direct;

            foreach (Type iface in type.GetInterfaces())
            {
                PropertyInfo inherited = iface.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (inherited != null)
                    return inherited;
            }

            return null;
        }

        for (Type current = type; current != null; current = current.BaseType)
        {
            PropertyInfo prop = current.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (prop != null)
                return prop;
        }

        return null;
    }

    internal static Type GetCollectionElementType(Type collectionType)
    {
        if (collectionType == null || collectionType == typeof(string))
            return null;

        if (collectionType.IsArray)
            return collectionType.GetElementType();

        if (collectionType.IsGenericType)
        {
            Type genericDef = collectionType.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) ||
                genericDef == typeof(IList<>) ||
                genericDef == typeof(List<>) ||
                genericDef == typeof(IReadOnlyList<>))
            {
                return collectionType.GetGenericArguments()[0];
            }
        }

        foreach (Type iface in collectionType.GetInterfaces())
        {
            if (iface.IsGenericType)
            {
                Type genericDef = iface.GetGenericTypeDefinition();
                if (genericDef == typeof(IList<>) || genericDef == typeof(IReadOnlyList<>))
                    return iface.GetGenericArguments()[0];
            }
        }

        return null;
    }

    internal static string ExtractFirstSegment(string path) => ExtractFirstSegment(path.AsSpan());

    internal static string ExtractFirstSegment(ReadOnlySpan<char> path)
    {
        int dotIndex = path.IndexOf('.');
        ReadOnlySpan<char> segment = dotIndex >= 0 ? path[..dotIndex] : path;
        if (segment.EndsWith("[]", StringComparison.Ordinal))
            segment = segment[..^2];

        return segment.ToString();
    }

    internal static string StripIndexerSuffix(string segment) =>
        !string.IsNullOrEmpty(segment) && segment.EndsWith("[]", StringComparison.Ordinal)
            ? segment[..^2]
            : segment;
}
