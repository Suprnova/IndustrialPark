using EvilHop.Serialization;
using System;
using System.Collections.Concurrent;
using System.Drawing.Design;

namespace IndustrialPark.AssetEditors;

public sealed class PropertyMetadataOverride
{
    public string Category { get; init; }
    public string DisplayName { get; init; }
    public string Description { get; init; }
    public bool? IsBrowsable { get; init; }
    public bool? IsReadOnly { get; init; }
    public bool? IsValidReferenceRequired { get; init; }
    public bool? IgnoreVerification { get; init; }
    public bool? IgnoreReferenceDisplay { get; init; }
    public bool? IsAssetReference { get; init; }
    public Type TypeConverterType { get; init; }
    public Type EditorType { get; init; }
    public Type EditorBaseType { get; init; } = typeof(UITypeEditor);
    public Attribute[] AdditionalAttributes { get; init; }
    public Action<object, object> AfterSetValue { get; init; }
    public Action<object, object, FormatProfile> AfterSetValueWithProfile { get; init; }

    internal static PropertyMetadataOverride MergePropertyOverrides(
        PropertyMetadataOverride existing,
        PropertyMetadataOverride incoming)
    {
        if (existing == null)
            return incoming;

        Attribute[] mergedAdditionalAttributes;
        if (existing.AdditionalAttributes == null || existing.AdditionalAttributes.Length == 0)
        {
            mergedAdditionalAttributes = incoming.AdditionalAttributes;
        }
        else if (incoming.AdditionalAttributes == null || incoming.AdditionalAttributes.Length == 0)
        {
            mergedAdditionalAttributes = existing.AdditionalAttributes;
        }
        else
        {
            mergedAdditionalAttributes = new Attribute[existing.AdditionalAttributes.Length + incoming.AdditionalAttributes.Length];
            Array.Copy(existing.AdditionalAttributes, 0, mergedAdditionalAttributes, 0, existing.AdditionalAttributes.Length);
            Array.Copy(incoming.AdditionalAttributes, 0, mergedAdditionalAttributes, existing.AdditionalAttributes.Length, incoming.AdditionalAttributes.Length);
        }

        return new PropertyMetadataOverride
        {
            Category = incoming.Category ?? existing.Category,
            DisplayName = incoming.DisplayName ?? existing.DisplayName,
            Description = incoming.Description ?? existing.Description,
            IsBrowsable = incoming.IsBrowsable ?? existing.IsBrowsable,
            IsReadOnly = incoming.IsReadOnly ?? existing.IsReadOnly,
            IsValidReferenceRequired = incoming.IsValidReferenceRequired ?? existing.IsValidReferenceRequired,
            IgnoreVerification = incoming.IgnoreVerification ?? existing.IgnoreVerification,
            IgnoreReferenceDisplay = incoming.IgnoreReferenceDisplay ?? existing.IgnoreReferenceDisplay,
            IsAssetReference = incoming.IsAssetReference ?? existing.IsAssetReference,
            TypeConverterType = incoming.TypeConverterType ?? existing.TypeConverterType,
            EditorType = incoming.EditorType ?? existing.EditorType,
            EditorBaseType = incoming.EditorType != null
                ? (incoming.EditorBaseType ?? typeof(UITypeEditor))
                : (existing.EditorBaseType ?? typeof(UITypeEditor)),
            AdditionalAttributes = mergedAdditionalAttributes,
            AfterSetValue = incoming.AfterSetValue ?? existing.AfterSetValue,
            AfterSetValueWithProfile = incoming.AfterSetValueWithProfile ?? existing.AfterSetValueWithProfile
        };
    }
}

public sealed class TypeMetadataOverride
{
    public TypeMetadataOverride()
    {
        Properties = new ConcurrentDictionary<string, PropertyMetadataOverride>(StringComparer.Ordinal);
    }

    internal TypeMetadataOverride(
        Type typeConverterType,
        Type editorType,
        Type editorBaseType,
        ConcurrentDictionary<string, PropertyMetadataOverride> properties)
    {
        TypeConverterType = typeConverterType;
        EditorType = editorType;
        EditorBaseType = editorBaseType ?? typeof(UITypeEditor);
        Properties = properties ?? new ConcurrentDictionary<string, PropertyMetadataOverride>(StringComparer.Ordinal);
    }

    public Type TypeConverterType { get; set; }
    public Type EditorType { get; set; }
    public Type EditorBaseType { get; set; } = typeof(UITypeEditor);
    public ConcurrentDictionary<string, PropertyMetadataOverride> Properties { get; }
}
