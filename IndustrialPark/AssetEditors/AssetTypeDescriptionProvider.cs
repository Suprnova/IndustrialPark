using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Threading;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark;

public sealed class AssetTypeDescriptionProvider : TypeDescriptionProvider
{
    private readonly AssetMetadataRegistry registry;

    public AssetTypeDescriptionProvider(TypeDescriptionProvider parent, AssetMetadataRegistry registry = null)
        : base(parent)
    {
        this.registry = registry ?? AssetMetadataRegistry.Default;
    }

    public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object instance)
    {
        ICustomTypeDescriptor baseDescriptor = base.GetTypeDescriptor(objectType, instance);
        Type effectiveType = instance?.GetType() ?? objectType;
        if (effectiveType == null)
            return baseDescriptor;

        return new AssetRegistryCustomTypeDescriptor(baseDescriptor, effectiveType, registry);
    }

    private sealed class AssetRegistryCustomTypeDescriptor : CustomTypeDescriptor
    {
        private readonly Type targetType;
        private readonly AssetMetadataRegistry registry;

        public AssetRegistryCustomTypeDescriptor(ICustomTypeDescriptor parent, Type targetType, AssetMetadataRegistry registry)
            : base(parent)
        {
            this.targetType = targetType;
            this.registry = registry;
        }

        public override AttributeCollection GetAttributes()
        {
            AttributeCollection baseAttrs = base.GetAttributes();
            if (!registry.TryGetTypeOverride(targetType, out var typeOverride))
                return baseAttrs;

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

        public override TypeConverter GetConverter()
        {
            if (registry.TryGetTypeOverride(targetType, out var typeOverride) && typeOverride.TypeConverterType != null)
                return (TypeConverter)Activator.CreateInstance(typeOverride.TypeConverterType);

            return base.GetConverter();
        }

        public override object GetEditor(Type editorBaseType)
        {
            if (editorBaseType != null &&
                registry.TryGetTypeOverride(targetType, out var typeOverride) &&
                typeOverride.EditorType != null &&
                editorBaseType.IsAssignableFrom(typeOverride.EditorBaseType ?? typeof(UITypeEditor)))
            {
                return Activator.CreateInstance(typeOverride.EditorType);
            }

            return base.GetEditor(editorBaseType);
        }

        public override PropertyDescriptorCollection GetProperties() => GetProperties(null);

        public override PropertyDescriptorCollection GetProperties(Attribute[] attributes)
        {
            PropertyDescriptorCollection baseProps = base.GetProperties();
            var result = new List<PropertyDescriptor>(baseProps.Count);

            foreach (PropertyDescriptor prop in baseProps)
            {
                PropertyDescriptor effectiveProp = prop;
                bool hasPropOverride = registry.TryGetPropertyOverride(targetType, prop.Name, out var propOverride);
                bool hasPropTypeOverride = registry.TryGetTypeOverride(prop.PropertyType, out var propTypeOverride);

                if (hasPropOverride || hasPropTypeOverride)
                    effectiveProp = new MetadataOverlayPropertyDescriptor(prop, propOverride, propTypeOverride);

                if (MatchesAttributeFilter(effectiveProp, attributes))
                    result.Add(effectiveProp);
            }

            return new PropertyDescriptorCollection(result.ToArray());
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
    }

    private sealed class MetadataOverlayPropertyDescriptor : PropertyDescriptor
    {
        private readonly PropertyDescriptor inner;
        private readonly PropertyMetadataOverride propOverride;
        private readonly TypeMetadataOverride propTypeOverride;
        private readonly bool hasDeclaredTypeConverter;
        private readonly bool hasDeclaredEditor;
        private readonly AttributeCollection mergedAttributes;
        private TypeConverter cachedConverter;

        public MetadataOverlayPropertyDescriptor(
            PropertyDescriptor inner,
            PropertyMetadataOverride propOverride,
            TypeMetadataOverride propTypeOverride)
            : base(inner)
        {
            this.inner = inner;
            this.propOverride = propOverride;
            this.propTypeOverride = propTypeOverride;
            hasDeclaredTypeConverter = HasDeclaredPropertyAttribute(inner.ComponentType, inner.Name, typeof(TypeConverterAttribute));
            hasDeclaredEditor = HasDeclaredPropertyAttribute(inner.ComponentType, inner.Name, typeof(EditorAttribute));
            mergedAttributes = BuildMergedAttributes(
                inner.Attributes,
                propOverride,
                propTypeOverride,
                hasDeclaredTypeConverter,
                hasDeclaredEditor);
        }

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

            var attrs = new List<Attribute>(baseAttrs.Count + 6);
            foreach (Attribute attr in baseAttrs)
            {
                if (propOverride?.Category != null && attr is CategoryAttribute) continue;
                if (propOverride?.DisplayName != null && attr is DisplayNameAttribute) continue;
                if (propOverride?.Description != null && attr is DescriptionAttribute) continue;
                if (propOverride?.IsBrowsable != null && attr is BrowsableAttribute) continue;
                if (propOverride?.IsReadOnly != null && attr is ReadOnlyAttribute) continue;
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
                    cachedConverter = (TypeConverter)Activator.CreateInstance(converterType);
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
                    return Activator.CreateInstance(propOverride.EditorType);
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
                    return Activator.CreateInstance(propTypeOverride.EditorType);
                }
            }

            return inner.GetEditor(editorBaseType);
        }

        public override bool CanResetValue(object component) => inner.CanResetValue(component);
        public override object GetValue(object component) => inner.GetValue(component);
        public override void ResetValue(object component) => inner.ResetValue(component);
        public override void SetValue(object component, object value) => inner.SetValue(component, value);
        public override bool ShouldSerializeValue(object component) => inner.ShouldSerializeValue(component);
    }
}
