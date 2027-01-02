using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Reflection;

namespace IndustrialPark.AssetEditors;

internal sealed class MetadataOverlayPropertyDescriptor : PropertyDescriptor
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
        bool needConverterCheck = propOverride?.TypeConverterType == null && propTypeOverride?.TypeConverterType != null;
        bool needEditorCheck = propOverride?.EditorType == null && propTypeOverride?.EditorType != null;
        (hasDeclaredTypeConverter, hasDeclaredEditor) = ResolveDeclaredPropertyAttributes(
            inner.ComponentType,
            inner.Name,
            needConverterCheck,
            needEditorCheck);
        mergedAttributes = BuildMergedAttributes(
            inner.Attributes,
            propOverride,
            propTypeOverride,
            hasDeclaredTypeConverter,
            hasDeclaredEditor);
    }

    internal Type TargetType => targetType;
    internal AssetTypeDescriptionProvider Provider => provider;

    private static (bool HasDeclaredTypeConverter, bool HasDeclaredEditor) ResolveDeclaredPropertyAttributes(
        Type componentType,
        string propertyName,
        bool checkTypeConverter,
        bool checkEditor)
    {
        if (!checkTypeConverter && !checkEditor)
            return (false, false);

        const BindingFlags Flags =
            BindingFlags.DeclaredOnly |
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        for (Type current = componentType; current != null; current = current.BaseType)
        {
            PropertyInfo propInfo = current.GetProperty(propertyName, Flags);
            if (propInfo != null)
            {
                return (
                    checkTypeConverter && propInfo.IsDefined(typeof(TypeConverterAttribute), inherit: true),
                    checkEditor && propInfo.IsDefined(typeof(EditorAttribute), inherit: true));
            }
        }

        return (false, false);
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

    public override void SetValue(object component, object value) =>
        SetValueCore(component, value, (component as DynamicTypeDescriptor)?.FormatProfile);

    internal void SetValue(object component, object value, FormatProfile formatProfile) =>
        SetValueCore(component, value, formatProfile ?? (component as DynamicTypeDescriptor)?.FormatProfile);

    private void SetValueCore(object component, object value, FormatProfile formatProfile)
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
        propOverride?.AfterSetValueWithProfile?.Invoke(target, effectiveValue, formatProfile);
    }

    public override bool ShouldSerializeValue(object component) => inner.ShouldSerializeValue(component);
}
