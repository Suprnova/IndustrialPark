using EvilHop.Serialization;
using IndustrialPark.Archives;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;

namespace IndustrialPark.AssetEditors;

public class EvilHopExpandableObjectConverter : ExpandableObjectConverter
{
    private readonly struct ProfileArrayKey : IEquatable<ProfileArrayKey>
    {
        private readonly FormatProfile[] profiles;
        private readonly int hashCode;

        public ProfileArrayKey(FormatProfile[] profiles)
        {
            this.profiles = profiles;
            var hash = new HashCode();
            for (int i = 0; i < profiles.Length; i++)
                hash.Add(profiles[i]);
            hashCode = hash.ToHashCode();
        }

        public bool Equals(ProfileArrayKey other)
        {
            if (hashCode != other.hashCode)
                return false;

            if (ReferenceEquals(profiles, other.profiles))
                return true;

            if (profiles == null || other.profiles == null || profiles.Length != other.profiles.Length)
                return false;

            for (int i = 0; i < profiles.Length; i++)
            {
                if (!Equals(profiles[i], other.profiles[i]))
                    return false;
            }

            return true;
        }

        public override bool Equals(object obj) => obj is ProfileArrayKey other && Equals(other);

        public override int GetHashCode() => hashCode;
    }

    private sealed class ConverterCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type ValueType, AttributeFilterKey Filter), PropertyDescriptorCollection> BaseProperties { get; } = new();
        public ConcurrentDictionary<(PropertyDescriptorCollection BaseProperties, Type ValueType, FormatProfile Profile), PropertyDescriptorCollection> SingleProfileProperties { get; } = new();
        public ConcurrentDictionary<(PropertyDescriptorCollection BaseProperties, Type ValueType, ProfileArrayKey Profiles), PropertyDescriptorCollection> MultiProfileProperties { get; } = new();
    }

    private static ConverterCache cache = new(AssetMetadataRegistry.Default.Version);

    private static ConverterCache GetCache()
    {
        long currentVersion = AssetMetadataRegistry.Default.Version;
        ConverterCache current = Volatile.Read(ref cache);
        if (current != null && current.Version == currentVersion)
            return current;

        var updated = new ConverterCache(currentVersion);
        ConverterCache previous = Interlocked.CompareExchange(ref cache, updated, current);
        if (previous == current)
            return updated;

        return previous != null && previous.Version == currentVersion ? previous : updated;
    }

    internal static void ClearCache()
    {
        Volatile.Write(ref cache, new ConverterCache(AssetMetadataRegistry.Default.Version));
    }

    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
    {
        if (value == null)
            return PropertyDescriptorCollection.Empty;

        Type valueType = value.GetType();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(valueType);

        ConverterCache currentCache = GetCache();
        PropertyDescriptorCollection baseProperties = value is ICustomTypeDescriptor
            ? TypeDescriptor.GetProperties(value, attributes)
            : currentCache.BaseProperties.GetOrAdd(
                (valueType, AttributeFilterKey.Create(attributes)),
                static (key, attrs) => TypeDescriptor.GetProperties(key.ValueType, attrs),
                attributes);

        ResolveProfiles(context, out FormatProfile singleProfile, out FormatProfile[] multiProfiles);
        if (singleProfile == null && multiProfiles == null)
            return baseProperties;

        if (multiProfiles == null)
        {
            return currentCache.SingleProfileProperties.GetOrAdd(
                (baseProperties, valueType, singleProfile),
                static key => FilterAndWrapProperties(
                    key.BaseProperties,
                    FormatProfileFieldPolicy.GetHiddenProperties(key.ValueType, key.Profile),
                    key.Profile,
                    multiProfiles: null));
        }

        var profileKey = new ProfileArrayKey(multiProfiles);
        return currentCache.MultiProfileProperties.GetOrAdd(
            (baseProperties, valueType, profileKey),
            static (key, state) =>
            {
                FrozenSet<string> hidden = FrozenSet<string>.Empty;
                FormatProfile[] profiles = state.Profiles;
                for (int i = 0; i < profiles.Length; i++)
                {
                    FrozenSet<string> itemHidden = FormatProfileFieldPolicy.GetHiddenProperties(key.ValueType, profiles[i]);
                    hidden = FormatProfileFieldPolicy.CombineHiddenProperties(hidden, itemHidden);
                }

                return FilterAndWrapProperties(key.BaseProperties, hidden, state.Primary, profiles);
            },
            (Primary: singleProfile, Profiles: multiProfiles));
    }

    private static PropertyDescriptorCollection FilterAndWrapProperties(
        PropertyDescriptorCollection baseProperties,
        FrozenSet<string> hiddenProperties,
        FormatProfile primaryProfile,
        FormatProfile[] multiProfiles)
    {
        int count = baseProperties.Count;
        int keptCount = 0;
        for (int i = 0; i < count; i++)
        {
            if (hiddenProperties.Count == 0 || !hiddenProperties.Contains(baseProperties[i].Name))
                keptCount++;
        }

        if (keptCount == 0)
            return PropertyDescriptorCollection.Empty;

        var wrapped = new PropertyDescriptor[keptCount];
        int index = 0;
        for (int i = 0; i < count; i++)
        {
            PropertyDescriptor prop = baseProperties[i];
            if (hiddenProperties.Count > 0 && hiddenProperties.Contains(prop.Name))
                continue;

            PropertyDescriptor inner = prop is FormatProfilePropertyDescriptor existing ? existing.InnerProperty : prop;
            wrapped[index++] = new FormatProfilePropertyDescriptor(inner, primaryProfile, multiProfiles);
        }

        return new PropertyDescriptorCollection(wrapped, readOnly: true);
    }

    private static void ResolveProfiles(
        ITypeDescriptorContext context,
        out FormatProfile singleProfile,
        out FormatProfile[] multiProfiles)
    {
        singleProfile = null;
        multiProfiles = null;

        if (context == null)
            return;

        object instance = context.Instance;
        if (TryExtractProfile(instance, out FormatProfile directProfile))
        {
            singleProfile = directProfile;
            return;
        }

        if (instance is object[] selected)
        {
            FormatProfile first = null;
            List<FormatProfile> distinct = null;

            for (int i = 0; i < selected.Length; i++)
            {
                if (!TryExtractProfile(selected[i], out FormatProfile itemProfile))
                    continue;

                if (first == null)
                {
                    first = itemProfile;
                }
                else if (!Equals(first, itemProfile))
                {
                    distinct ??= new List<FormatProfile> { first };
                    if (!distinct.Contains(itemProfile))
                        distinct.Add(itemProfile);
                }
            }

            if (distinct != null)
            {
                singleProfile = first;
                multiProfiles = distinct.ToArray();
                return;
            }

            if (first != null)
            {
                singleProfile = first;
                return;
            }
        }

        if (context.PropertyDescriptor is FormatProfilePropertyDescriptor profileProp)
        {
            singleProfile = profileProp.FormatProfile;
            multiProfiles = profileProp.MultiProfiles;
        }
    }

    private static bool TryExtractProfile(object item, out FormatProfile profile)
    {
        if (item is DynamicTypeDescriptor dtd && dtd.FormatProfile != null)
        {
            profile = dtd.FormatProfile;
            return true;
        }

        if (item is AssetHost host && host.FormatProfile != null)
        {
            profile = host.FormatProfile;
            return true;
        }

        profile = null;
        return false;
    }

    public override bool GetCreateInstanceSupported(ITypeDescriptorContext context)
    {
        Type targetType = GetTargetType(context);
        return targetType != null && targetType.IsValueType;
    }

    public override object CreateInstance(ITypeDescriptorContext context, IDictionary propertyValues)
    {
        ArgumentNullException.ThrowIfNull(propertyValues);

        Type targetType = GetTargetType(context);
        if (targetType == null || !targetType.IsValueType)
            return base.CreateInstance(context, propertyValues);

        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(targetType);
        object instance = Activator.CreateInstance(targetType);
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(targetType);
        foreach (DictionaryEntry entry in propertyValues)
        {
            if (entry.Key is string propName)
            {
                PropertyDescriptor prop = props[propName];
                if (prop != null && !prop.IsReadOnly)
                    prop.SetValue(instance, entry.Value);
            }
        }

        return instance;
    }

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string) && value == null)
            return "(null)";

        return base.ConvertTo(context, culture, value, destinationType);
    }

    private static Type GetTargetType(ITypeDescriptorContext context)
    {
        Type propType = context?.PropertyDescriptor?.PropertyType;
        return propType != null ? (Nullable.GetUnderlyingType(propType) ?? propType) : null;
    }
}
