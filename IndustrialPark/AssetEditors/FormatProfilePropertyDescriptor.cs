using EvilHop.Serialization;
using System;
using System.ComponentModel;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Lightweight <see cref="PropertyDescriptor"/> wrapper that carries active <see cref="FormatProfile"/>
/// context across nested PropertyGrid expansions (sub-objects, polymorphic subtypes, nested
/// <c>.Physical</c> views, and nested collection editors).
/// </summary>
internal sealed class FormatProfilePropertyDescriptor : PropertyDescriptor
{
    private readonly PropertyDescriptor inner;

    internal FormatProfilePropertyDescriptor(
        PropertyDescriptor inner,
        FormatProfile formatProfile,
        FormatProfile[] multiProfiles = null)
        : base(inner)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        FormatProfile = formatProfile ?? throw new ArgumentNullException(nameof(formatProfile));
        MultiProfiles = multiProfiles;
    }

    internal PropertyDescriptor InnerProperty => inner;

    internal FormatProfile FormatProfile { get; }

    internal FormatProfile[] MultiProfiles { get; }

    public override AttributeCollection Attributes => inner.Attributes;

    public override Type ComponentType => inner.ComponentType;

    public override Type PropertyType => inner.PropertyType;

    public override bool IsReadOnly => inner.IsReadOnly;

    public override bool IsBrowsable => inner.IsBrowsable;

    public override string Category => inner.Category;

    public override string Description => inner.Description;

    public override string DisplayName => inner.DisplayName;

    public override TypeConverter Converter => inner.Converter;

    public override bool CanResetValue(object component) => inner.CanResetValue(component);

    public override object GetValue(object component) => inner.GetValue(component);

    public override void ResetValue(object component) => inner.ResetValue(component);

    public override void SetValue(object component, object value)
    {
        if (inner is MetadataOverlayPropertyDescriptor overlay)
            overlay.SetValue(component, value, FormatProfile);
        else
            inner.SetValue(component, value);
    }

    public override bool ShouldSerializeValue(object component) => inner.ShouldSerializeValue(component);

    public override object GetEditor(Type editorBaseType) => inner.GetEditor(editorBaseType);
}
