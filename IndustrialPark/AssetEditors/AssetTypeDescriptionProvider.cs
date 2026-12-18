using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark;

internal readonly struct AttributeFilterKey : IEquatable<AttributeFilterKey>
{
    private enum FilterKind : byte
    {
        Unfiltered = 0,
        BrowsableYes = 1,
        Custom = 2,
    }

    private readonly FilterKind kind;
    private readonly Attribute[] attributes;
    private readonly int hashCode;

    public static AttributeFilterKey Unfiltered => new(FilterKind.Unfiltered, null, 0);
    public static AttributeFilterKey BrowsableYes => new(FilterKind.BrowsableYes, null, 1);

    private AttributeFilterKey(FilterKind kind, Attribute[] attributes, int hashCode)
    {
        this.kind = kind;
        this.attributes = attributes;
        this.hashCode = hashCode;
    }

    public bool IsUnfiltered => kind == FilterKind.Unfiltered;
    public bool IsBrowsableYes => kind == FilterKind.BrowsableYes;
    public Attribute[] Attributes => attributes;

    public static AttributeFilterKey Create(Attribute[] attributes)
    {
        if (attributes == null || attributes.Length == 0)
            return Unfiltered;

        if (attributes.Length == 1)
        {
            Attribute single = attributes[0];
            if (single == null)
                return Unfiltered;
            if (single is BrowsableAttribute browsable && browsable.Browsable)
                return BrowsableYes;

            var singleCopy = new[] { single };
            return new AttributeFilterKey(FilterKind.Custom, singleCopy, ComputeHashCode(singleCopy));
        }

        int nonNullCount = 0;
        Attribute onlyAttribute = null;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attr = attributes[i];
            if (attr != null)
            {
                nonNullCount++;
                onlyAttribute = attr;
            }
        }

        if (nonNullCount == 0)
            return Unfiltered;

        if (nonNullCount == 1 && onlyAttribute is BrowsableAttribute singleBrowsable && singleBrowsable.Browsable)
            return BrowsableYes;

        var copy = new Attribute[nonNullCount];
        int dest = 0;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attr = attributes[i];
            if (attr != null)
                copy[dest++] = attr;
        }

        return new AttributeFilterKey(FilterKind.Custom, copy, ComputeHashCode(copy));
    }

    private static int ComputeHashCode(Attribute[] attributes)
    {
        var hash = new HashCode();
        hash.Add((byte)FilterKind.Custom);
        for (int i = 0; i < attributes.Length; i++)
            hash.Add(attributes[i]);
        return hash.ToHashCode();
    }

    public bool Equals(AttributeFilterKey other)
    {
        if (kind != other.kind)
            return false;

        if (kind != FilterKind.Custom)
            return true;

        if (hashCode != other.hashCode)
            return false;

        Attribute[] left = attributes;
        Attribute[] right = other.attributes;
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null || left.Length != right.Length)
            return false;

        for (int i = 0; i < left.Length; i++)
        {
            if (!Equals(left[i], right[i]))
                return false;
        }

        return true;
    }

    public override bool Equals(object obj) => obj is AttributeFilterKey other && Equals(other);

    public override int GetHashCode() => hashCode;
}

public class EvilHopExpandableObjectConverter : ExpandableObjectConverter
{
    public override bool GetPropertiesSupported(ITypeDescriptorContext context) => true;

    public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
    {
        if (value == null)
            return PropertyDescriptorCollection.Empty;

        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(value.GetType());
        return TypeDescriptor.GetProperties(value, attributes);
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

public sealed record EvilHopPolymorphicSubtypeOption(
    string DisplayName,
    Type Subtype,
    Func<object> Factory);

internal interface IEvilHopPolymorphicSubtypeConverter
{
    object ResolveValueForSet(object existingValue, object incomingValue);
}

public abstract class EvilHopPolymorphicSubtypeConverter<TBase> : EvilHopExpandableObjectConverter, IEvilHopPolymorphicSubtypeConverter
    where TBase : class
{
    public const string NullDisplayLabel = "(None)";

    private static readonly ConditionalWeakTable<object, EvilHopPolymorphicSubtypeOption> ConvertedSelections = new();

    private readonly EvilHopPolymorphicSubtypeOption[] options;
    private readonly StandardValuesCollection standardValues;

    protected EvilHopPolymorphicSubtypeConverter(params EvilHopPolymorphicSubtypeOption[] options)
    {
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        var names = new string[this.options.Length];
        for (int i = 0; i < this.options.Length; i++)
            names[i] = this.options[i].DisplayName;
        standardValues = new StandardValuesCollection(names);
    }

    public IReadOnlyList<EvilHopPolymorphicSubtypeOption> Options => options;

    public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;

    public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) => true;

    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) => standardValues;

    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
    {
        if (value is TBase typed)
            return typed;

        if (value is string text)
        {
            string trimmed = text.Trim();
            for (int i = 0; i < options.Length; i++)
            {
                if (string.Equals(options[i].DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    object created = options[i].Factory();
                    if (created != null)
                        ConvertedSelections.AddOrUpdate(created, options[i]);
                    return created;
                }
            }

            throw new FormatException($"Unknown {typeof(TBase).Name} subtype '{text}'.");
        }

        return base.ConvertFrom(context, culture, value);
    }

    object IEvilHopPolymorphicSubtypeConverter.ResolveValueForSet(object existingValue, object incomingValue)
    {
        if (incomingValue == null || !ConvertedSelections.TryGetValue(incomingValue, out EvilHopPolymorphicSubtypeOption option))
            return incomingValue;

        if (existingValue != null && existingValue.GetType() == option.Subtype)
            return existingValue;

        return option.Factory();
    }

    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string))
        {
            if (value == null)
                return NullDisplayLabel;

            if (value is string text)
                return text;

            Type valueType = value.GetType();
            for (int i = 0; i < options.Length; i++)
            {
                if (options[i].Subtype == valueType)
                    return options[i].DisplayName;
            }

            return valueType.Name;
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }
}

public sealed class EvilHopParticleAttachDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData>
{
    public EvilHopParticleAttachDataConverter()
        : base(
            new("Fixed", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Fixed), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Fixed()),
            new("Entity", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Entity), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.Entity()),
            new("EntityTag", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.EntityTag), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData.EntityTag()))
    {
    }
}

public sealed class EvilHopParticleMotionDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData>
{
    public EvilHopParticleMotionDataConverter()
        : base(
            new("None", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.None), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.None()),
            new("Spiral", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.Spiral), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData.Spiral()))
    {
    }
}

public sealed class EvilHopParticleVolumeDataConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData>
{
    public EvilHopParticleVolumeDataConverter()
        : base(
            new("Point", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Point), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Point()),
            new("Sphere", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Sphere), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Sphere()),
            new("Circle", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Circle), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Circle()),
            new("Line", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Line), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Line()),
            new("Model", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Model), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Model()),
            new("Box", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Box), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData.Box()))
    {
    }
}

public sealed class EvilHopParticleSystemSettingsConverter : EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings>
{
    public EvilHopParticleSystemSettingsConverter()
        : base(
            new("Dummy", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Dummy()),
            new("Waterfall", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Waterfall()),
            new("WaterfallMist", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallMist()),
            new("WaterfallSplash", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.WaterfallSplash()),
            new("Snow", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Snow), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Snow()),
            new("Rain", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Rain), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Rain()),
            new("EarthDust", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.EarthDust()),
            new("Pop", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Pop), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Pop()),
            new("BurrowKickup", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.BurrowKickup()),
            new("Puffer", typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer), static () => new EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings.Puffer()))
    {
    }
}

public sealed class AssetTypeDescriptionProvider : TypeDescriptionProvider
{
    private static readonly TypeMetadataOverride ConventionEvilHopTypeOverride = new()
    {
        TypeConverterType = typeof(EvilHopExpandableObjectConverter)
    };

    private static readonly TypeMetadataOverride ConventionEvilHopCollectionEditorOverride = new()
    {
        EditorType = typeof(AssetPropertyCollectionEditor),
        EditorBaseType = typeof(UITypeEditor)
    };

    private static readonly PropertyMetadataOverride ConventionEvilHopPhysicalOverride = new()
    {
        IsBrowsable = true,
        TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
    };

    private readonly AssetMetadataRegistry registry;

    public AssetTypeDescriptionProvider(TypeDescriptionProvider parent, AssetMetadataRegistry registry = null)
        : base(parent)
    {
        this.registry = registry ?? AssetMetadataRegistry.Default;
    }

    internal AssetMetadataRegistry.ProviderCache GetCache() => registry.GetProviderCache();

    private TypeConverter GetOrCreateConverter(Type converterType) =>
        GetCache().Converters.GetOrAdd(converterType, static type => (TypeConverter)Activator.CreateInstance(type));

    private object GetOrCreateEditor(Type editorType) =>
        GetCache().Editors.GetOrAdd(editorType, static type => Activator.CreateInstance(type));

    private PropertyDescriptor[] GetOrCreateUnfilteredProperties(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor) =>
        currentCache.UnfilteredProperties.GetOrAdd(targetType, _ => BuildUnfilteredProperties(baseDescriptor, targetType));

    private PropertyDescriptorCollection GetOrCreateUnfilteredPropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor) =>
        currentCache.UnfilteredPropertyCollections.GetOrAdd(
            targetType,
            t => new PropertyDescriptorCollection(GetOrCreateUnfilteredProperties(currentCache, t, baseDescriptor), readOnly: true));

    private PropertyDescriptorCollection GetOrCreateProperties(
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        Attribute[] attributes)
    {
        AssetMetadataRegistry.ProviderCache currentCache = GetCache();
        AttributeFilterKey filterKey = AttributeFilterKey.Create(attributes);

        if (filterKey.IsUnfiltered)
            return GetOrCreateUnfilteredPropertyCollection(currentCache, targetType, baseDescriptor);

        if (filterKey.IsBrowsableYes)
        {
            return currentCache.BrowsablePropertyCollections.GetOrAdd(
                targetType,
                t => BuildBrowsablePropertyCollection(currentCache, t, baseDescriptor));
        }

        return currentCache.FilteredPropertyCollections.GetOrAdd(
            (targetType, filterKey),
            key => BuildFilteredPropertyCollection(currentCache, key.TargetType, baseDescriptor, key.Filter.Attributes));
    }

    private PropertyDescriptorCollection BuildBrowsablePropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor)
    {
        PropertyDescriptor[] allProps = GetOrCreateUnfilteredProperties(currentCache, targetType, baseDescriptor);
        var result = new List<PropertyDescriptor>(allProps.Length);
        for (int i = 0; i < allProps.Length; i++)
        {
            PropertyDescriptor prop = allProps[i];
            if (prop.IsBrowsable)
                result.Add(prop);
        }

        return new PropertyDescriptorCollection(result.ToArray(), readOnly: true);
    }

    private PropertyDescriptorCollection BuildFilteredPropertyCollection(
        AssetMetadataRegistry.ProviderCache currentCache,
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        Attribute[] filter)
    {
        PropertyDescriptor[] allProps = GetOrCreateUnfilteredProperties(currentCache, targetType, baseDescriptor);
        var result = new List<PropertyDescriptor>(allProps.Length);
        for (int i = 0; i < allProps.Length; i++)
        {
            PropertyDescriptor prop = allProps[i];
            if (MatchesAttributeFilter(prop, filter))
                result.Add(prop);
        }

        return new PropertyDescriptorCollection(result.ToArray(), readOnly: true);
    }

    private AttributeCollection GetOrCreateAttributes(
        Type targetType,
        ICustomTypeDescriptor baseDescriptor,
        TypeMetadataOverride typeOverride)
    {
        AssetMetadataRegistry.ProviderCache currentCache = GetCache();
        return currentCache.Attributes.GetOrAdd(
            targetType,
            _ => BuildMergedTypeAttributes(baseDescriptor?.GetAttributes() ?? AttributeCollection.Empty, typeOverride));
    }

    private static AttributeCollection BuildMergedTypeAttributes(
        AttributeCollection baseAttrs,
        TypeMetadataOverride typeOverride)
    {
        var list = new List<Attribute>(baseAttrs.Count + 2);
        foreach (Attribute attr in baseAttrs)
        {
            if (typeOverride.TypeConverterType != null && attr is TypeConverterAttribute)
                continue;
            if (typeOverride.EditorType != null && attr is EditorAttribute)
                continue;
            list.Add(attr);
        }

        if (typeOverride.TypeConverterType != null)
            list.Add(new TypeConverterAttribute(typeOverride.TypeConverterType));
        if (typeOverride.EditorType != null)
            list.Add(new EditorAttribute(typeOverride.EditorType, typeOverride.EditorBaseType ?? typeof(UITypeEditor)));

        return new AttributeCollection(list.ToArray());
    }

    private static bool MatchesAttributeFilter(PropertyDescriptor prop, Attribute[] filter)
    {
        if (filter == null || filter.Length == 0)
            return true;

        foreach (Attribute required in filter)
        {
            if (required == null)
                continue;

            if (required is BrowsableAttribute browsableFilter)
            {
                if (prop.IsBrowsable != browsableFilter.Browsable)
                    return false;
                continue;
            }

            if (required is ReadOnlyAttribute readOnlyFilter)
            {
                if (prop.IsReadOnly != readOnlyFilter.IsReadOnly)
                    return false;
                continue;
            }

            Attribute existing = prop.Attributes[required.GetType()];
            if (existing == null)
            {
                if (!required.IsDefaultAttribute())
                    return false;
            }
            else if (!existing.Match(required))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsEvilHopType(Type type)
    {
        if (type == null)
            return false;

        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        string ns = unwrapped.Namespace;
        return ns != null &&
            (ns.Equals("EvilHop", StringComparison.Ordinal) || ns.StartsWith("EvilHop.", StringComparison.Ordinal));
    }

    internal static bool IsConventionEvilHopCollectionType(Type type)
    {
        if (type == null || type == typeof(string) || type == typeof(byte[]))
            return false;

        if (type.IsGenericType)
        {
            Type genericDef = type.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) || genericDef == typeof(IList<>))
                return true;
        }

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IList<>))
                return true;
        }

        return false;
    }

    internal static bool IsConventionExpandableEvilHopType(Type type)
    {
        if (type == null)
            return false;

        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;

        if (unwrapped.IsPrimitive || unwrapped.IsEnum || unwrapped == typeof(string))
            return false;

        if (unwrapped == typeof(EvilHop.Assets.Layer))
            return false;

        if (unwrapped.IsInterface || unwrapped.IsArray)
            return false;

        if (typeof(IEnumerable).IsAssignableFrom(unwrapped) || typeof(IList).IsAssignableFrom(unwrapped))
            return false;

        if (unwrapped.IsGenericType)
        {
            Type genericDef = unwrapped.GetGenericTypeDefinition();
            if (genericDef == typeof(ImmutableArray<>) ||
                genericDef == typeof(ReadOnlyMemory<>) ||
                genericDef == typeof(Memory<>))
            {
                return false;
            }
        }

        return IsEvilHopType(unwrapped);
    }

    private PropertyDescriptor[] BuildUnfilteredProperties(ICustomTypeDescriptor baseDescriptor, Type targetType)
    {
        PropertyDescriptorCollection baseProps = baseDescriptor.GetProperties();
        var result = new PropertyDescriptor[baseProps.Count];
        bool isEvilHopTarget = IsEvilHopType(targetType);
        bool isEvilHopAsset = typeof(EvilAsset).IsAssignableFrom(targetType);

        for (int i = 0; i < baseProps.Count; i++)
        {
            PropertyDescriptor prop = baseProps[i];
            bool hasPropOverride = registry.TryGetPropertyOverrideWithOwner(
                targetType,
                prop.Name,
                out var propOverride,
                out var declaringOverrideType);
            bool hasPropTypeOverride = registry.TryGetTypeOverride(prop.PropertyType, out var propTypeOverride);

            if (isEvilHopAsset &&
                string.Equals(prop.Name, nameof(EvilAsset.Physical), StringComparison.Ordinal) &&
                prop.PropertyType.IsInterface &&
                hasPropOverride &&
                propOverride.IsBrowsable == false &&
                (declaringOverrideType == typeof(EvilAsset) || declaringOverrideType == typeof(EvilBaseAsset)) &&
                EvilHopPhysicalPropertyPolicy.HasExposedPhysicalProperties(targetType, prop.PropertyType, registry))
            {
                propOverride = ConventionEvilHopPhysicalOverride;
                hasPropOverride = true;
            }

            if (!hasPropTypeOverride && propOverride?.EditorType == null)
            {
                if (propOverride?.TypeConverterType == null &&
                    IsConventionExpandableEvilHopType(prop.PropertyType))
                {
                    propTypeOverride = ConventionEvilHopTypeOverride;
                    hasPropTypeOverride = true;
                }
                else if (isEvilHopTarget &&
                    (propOverride?.IsBrowsable ?? prop.IsBrowsable) &&
                    IsConventionEvilHopCollectionType(prop.PropertyType))
                {
                    propTypeOverride = ConventionEvilHopCollectionEditorOverride;
                    hasPropTypeOverride = true;
                }
            }

            result[i] = (hasPropOverride || hasPropTypeOverride)
                ? new MetadataOverlayPropertyDescriptor(prop, propOverride, propTypeOverride, this, targetType)
                : prop;
        }

        return result;
    }

    public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object instance)
    {
        ICustomTypeDescriptor baseDescriptor = base.GetTypeDescriptor(objectType, instance);
        Type effectiveType = instance?.GetType() ?? objectType;
        if (effectiveType == null)
            return baseDescriptor;

        return new AssetRegistryCustomTypeDescriptor(baseDescriptor, effectiveType, registry, this);
    }

    private sealed class AssetRegistryCustomTypeDescriptor : CustomTypeDescriptor
    {
        private readonly ICustomTypeDescriptor parent;
        private readonly Type targetType;
        private readonly AssetMetadataRegistry registry;
        private readonly AssetTypeDescriptionProvider provider;

        public AssetRegistryCustomTypeDescriptor(
            ICustomTypeDescriptor parent,
            Type targetType,
            AssetMetadataRegistry registry,
            AssetTypeDescriptionProvider provider)
            : base(parent)
        {
            this.parent = parent;
            this.targetType = targetType;
            this.registry = registry;
            this.provider = provider;
        }

        public override AttributeCollection GetAttributes()
        {
            if (!registry.TryGetTypeOverride(targetType, out var typeOverride))
                return base.GetAttributes();

            return provider.GetOrCreateAttributes(targetType, parent, typeOverride);
        }

        public override TypeConverter GetConverter()
        {
            if (registry.TryGetTypeOverride(targetType, out var typeOverride) && typeOverride.TypeConverterType != null)
                return provider.GetOrCreateConverter(typeOverride.TypeConverterType);

            return base.GetConverter();
        }

        public override object GetEditor(Type editorBaseType)
        {
            if (editorBaseType != null &&
                registry.TryGetTypeOverride(targetType, out var typeOverride) &&
                typeOverride.EditorType != null &&
                editorBaseType.IsAssignableFrom(typeOverride.EditorBaseType ?? typeof(UITypeEditor)))
            {
                return provider.GetOrCreateEditor(typeOverride.EditorType);
            }

            return base.GetEditor(editorBaseType);
        }

        public override PropertyDescriptorCollection GetProperties() => GetProperties(null);

        public override PropertyDescriptorCollection GetProperties(Attribute[] attributes) =>
            provider.GetOrCreateProperties(targetType, parent, attributes);
    }

    internal static PropertyDescriptor CreateOverlayPropertyDescriptor(
        PropertyDescriptor inner,
        PropertyMetadataOverride propOverride,
        Type targetType,
        AssetMetadataRegistry registry = null)
    {
        if (inner == null || propOverride == null)
            return inner;

        AssetMetadataRegistry effectiveRegistry = registry ?? AssetMetadataRegistry.Default;
        effectiveRegistry.TryGetTypeOverride(inner.PropertyType, out var propTypeOverride);
        var provider = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(targetType ?? inner.ComponentType), effectiveRegistry);
        return new MetadataOverlayPropertyDescriptor(inner, propOverride, propTypeOverride, provider, targetType);
    }

    internal static Type GetOverlayTargetType(PropertyDescriptor property)
    {
        while (property is DynamicTypeDescriptor.DynamicProperty dynamicProperty)
            property = dynamicProperty.InnerProperty;

        return property is MetadataOverlayPropertyDescriptor overlay ? overlay.TargetType : null;
    }

    private sealed class MetadataOverlayPropertyDescriptor : PropertyDescriptor
    {
        private readonly PropertyDescriptor inner;
        private readonly PropertyMetadataOverride propOverride;
        private readonly TypeMetadataOverride propTypeOverride;
        private readonly AssetTypeDescriptionProvider provider;
        private readonly Type targetType;
        private readonly bool hasDeclaredTypeConverter;
        private readonly bool hasDeclaredEditor;
        private readonly AttributeCollection mergedAttributes;
        private TypeConverter cachedConverter;

        public MetadataOverlayPropertyDescriptor(
            PropertyDescriptor inner,
            PropertyMetadataOverride propOverride,
            TypeMetadataOverride propTypeOverride,
            AssetTypeDescriptionProvider provider,
            Type targetType = null)
            : base(inner)
        {
            this.inner = inner;
            this.propOverride = propOverride;
            this.propTypeOverride = propTypeOverride;
            this.provider = provider;
            this.targetType = targetType ?? inner.ComponentType;
            hasDeclaredTypeConverter = HasDeclaredPropertyAttribute(inner.ComponentType, inner.Name, typeof(TypeConverterAttribute));
            hasDeclaredEditor = HasDeclaredPropertyAttribute(inner.ComponentType, inner.Name, typeof(EditorAttribute));
            mergedAttributes = BuildMergedAttributes(
                inner.Attributes,
                propOverride,
                propTypeOverride,
                hasDeclaredTypeConverter,
                hasDeclaredEditor);
        }

        internal Type TargetType => targetType;

        private static bool HasDeclaredPropertyAttribute(Type componentType, string propertyName, Type attributeType)
        {
            const System.Reflection.BindingFlags Flags =
                System.Reflection.BindingFlags.DeclaredOnly |
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic;

            for (Type current = componentType; current != null; current = current.BaseType)
            {
                var propInfo = current.GetProperty(propertyName, Flags);
                if (propInfo != null)
                    return propInfo.IsDefined(attributeType, inherit: true);
            }

            return false;
        }

        private static AttributeCollection BuildMergedAttributes(
            AttributeCollection baseAttrs,
            PropertyMetadataOverride propOverride,
            TypeMetadataOverride propTypeOverride,
            bool hasDeclaredTypeConverter,
            bool hasDeclaredEditor)
        {
            bool applyTypeConverterOverride = propOverride?.TypeConverterType != null ||
                (!hasDeclaredTypeConverter && propTypeOverride?.TypeConverterType != null);
            bool applyEditorOverride = propOverride?.EditorType != null ||
                (!hasDeclaredEditor && propTypeOverride?.EditorType != null);

            var attrs = new List<Attribute>(baseAttrs.Count + 9);
            foreach (Attribute attr in baseAttrs)
            {
                if (propOverride?.Category != null && attr is CategoryAttribute) continue;
                if (propOverride?.DisplayName != null && attr is DisplayNameAttribute) continue;
                if (propOverride?.Description != null && attr is DescriptionAttribute) continue;
                if (propOverride?.IsBrowsable != null && attr is BrowsableAttribute) continue;
                if (propOverride?.IsReadOnly != null && attr is ReadOnlyAttribute) continue;
                if (propOverride?.IsValidReferenceRequired != null && attr is ValidReferenceRequiredAttribute) continue;
                if (propOverride?.IgnoreVerification != null && attr is IgnoreVerificationAttribute) continue;
                if (propOverride?.IgnoreReferenceDisplay != null && attr is IgnoreReferenceDisplayAttribute) continue;
                if (applyTypeConverterOverride && attr is TypeConverterAttribute) continue;
                if (applyEditorOverride && attr is EditorAttribute) continue;
                attrs.Add(attr);
            }

            if (propOverride?.Category != null)
                attrs.Add(new CategoryAttribute(propOverride.Category));
            if (propOverride?.DisplayName != null)
                attrs.Add(new DisplayNameAttribute(propOverride.DisplayName));
            if (propOverride?.Description != null)
                attrs.Add(new DescriptionAttribute(propOverride.Description));
            if (propOverride?.IsBrowsable != null)
                attrs.Add(new BrowsableAttribute(propOverride.IsBrowsable.Value));
            if (propOverride?.IsReadOnly != null)
                attrs.Add(new ReadOnlyAttribute(propOverride.IsReadOnly.Value));
            if (propOverride?.IsValidReferenceRequired == true)
                attrs.Add(new ValidReferenceRequiredAttribute());
            if (propOverride?.IgnoreVerification == true)
                attrs.Add(new IgnoreVerificationAttribute());
            if (propOverride?.IgnoreReferenceDisplay == true)
                attrs.Add(new IgnoreReferenceDisplayAttribute());

            if (applyTypeConverterOverride)
            {
                Type converterType = propOverride?.TypeConverterType ?? propTypeOverride?.TypeConverterType;
                if (converterType != null)
                    attrs.Add(new TypeConverterAttribute(converterType));
            }

            if (applyEditorOverride)
            {
                Type editorType = propOverride?.EditorType ?? propTypeOverride?.EditorType;
                Type editorBaseType = propOverride?.EditorType != null
                    ? (propOverride.EditorBaseType ?? typeof(UITypeEditor))
                    : (propTypeOverride?.EditorBaseType ?? typeof(UITypeEditor));
                if (editorType != null)
                    attrs.Add(new EditorAttribute(editorType, editorBaseType));
            }

            if (propOverride?.AdditionalAttributes != null)
                attrs.AddRange(propOverride.AdditionalAttributes);

            return new AttributeCollection(attrs.ToArray());
        }

        public override AttributeCollection Attributes => mergedAttributes;
        public override Type ComponentType => inner.ComponentType;
        public override Type PropertyType => inner.PropertyType;
        public override string Category => propOverride?.Category ?? inner.Category;
        public override string DisplayName => propOverride?.DisplayName ?? inner.DisplayName;
        public override string Description => propOverride?.Description ?? inner.Description;
        public override bool IsBrowsable => propOverride?.IsBrowsable ?? inner.IsBrowsable;
        public override bool IsReadOnly => propOverride?.IsReadOnly ?? inner.IsReadOnly;

        public override TypeConverter Converter
        {
            get
            {
                if (cachedConverter != null)
                    return cachedConverter;

                Type converterType = propOverride?.TypeConverterType ??
                    (!hasDeclaredTypeConverter ? propTypeOverride?.TypeConverterType : null);
                if (converterType != null)
                {
                    cachedConverter = provider.GetOrCreateConverter(converterType);
                    return cachedConverter;
                }

                return inner.Converter;
            }
        }

        public override object GetEditor(Type editorBaseType)
        {
            if (editorBaseType != null)
            {
                if (propOverride?.EditorType != null &&
                    editorBaseType.IsAssignableFrom(propOverride.EditorBaseType ?? typeof(UITypeEditor)))
                {
                    return provider.GetOrCreateEditor(propOverride.EditorType);
                }

                if (hasDeclaredEditor)
                {
                    var declaredEditor = inner.GetEditor(editorBaseType);
                    if (declaredEditor != null)
                        return declaredEditor;
                }

                if (propTypeOverride?.EditorType != null &&
                    editorBaseType.IsAssignableFrom(propTypeOverride.EditorBaseType ?? typeof(UITypeEditor)))
                {
                    return provider.GetOrCreateEditor(propTypeOverride.EditorType);
                }
            }

            return inner.GetEditor(editorBaseType);
        }

        public override bool CanResetValue(object component) => inner.CanResetValue(component);
        public override object GetValue(object component) => inner.GetValue(component);
        public override void ResetValue(object component) => inner.ResetValue(component);
        public override void SetValue(object component, object value)
        {
            object effectiveValue = value;
            if (effectiveValue != null && Converter is IEvilHopPolymorphicSubtypeConverter polymorphicConverter)
            {
                object existingValue = inner.GetValue(component);
                effectiveValue = polymorphicConverter.ResolveValueForSet(existingValue, effectiveValue);
            }

            inner.SetValue(component, effectiveValue);
            object target = component is ICustomTypeDescriptor ctd ? ctd.GetPropertyOwner(this) ?? component : component;
            propOverride?.AfterSetValue?.Invoke(target, effectiveValue);
        }
        public override bool ShouldSerializeValue(object component) => inner.ShouldSerializeValue(component);
    }
}
