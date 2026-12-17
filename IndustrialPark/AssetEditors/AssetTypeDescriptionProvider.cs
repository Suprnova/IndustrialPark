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

public static class AssetMetadataRegistration
{
    private static int initialized;
    private static readonly ConcurrentDictionary<Type, byte> registeredProviderTypes = new();

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref initialized, 1) != 0)
            return;

        RegisterDefaultMetadata(AssetMetadataRegistry.Default);
        RegisterProviderForType(typeof(AssetID));
        RegisterProviderForType(typeof(AssetId));
        RegisterProviderForType(typeof(AssetColor));
        RegisterProviderForType(typeof(GenericAssetDataContainer));
        RegisterProviderForType(typeof(CutsceneDataData));
        RegisterProviderForType(typeof(EvilAsset));
        RegisterProviderForType(typeof(EvilBaseAsset));
        RegisterProviderForType(typeof(EvilEntityAsset));
    }

    public static void RegisterProviderForType(Type type, AssetMetadataRegistry registry = null)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));

        if (registeredProviderTypes.TryAdd(type, 0))
        {
            var existing = TypeDescriptor.GetProvider(type);
            TypeDescriptor.AddProvider(new AssetTypeDescriptionProvider(existing, registry ?? AssetMetadataRegistry.Default), type);
            DynamicTypeDescriptor.ClearTypeMetadataCache();
        }
    }

    private static void RegisterDefaultMetadata(AssetMetadataRegistry registry)
    {
        // Core ID & Color types mapped to converters & editors in the UI descriptor layer
        registry.RegisterType(typeof(AssetID), typeof(HexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetId), typeof(AssetIdHexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetColor), typeof(AssetColorTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));

        // CutsceneDataData relocated ByteArrayEditor bindings
        registry.RegisterProperty(typeof(CutsceneDataData), nameof(CutsceneDataData.ExportData), new PropertyMetadataOverride
        {
            EditorType = typeof(ByteArrayEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(CutsceneDataData), nameof(CutsceneDataData.ImportData), new PropertyMetadataOverride
        {
            EditorType = typeof(ByteArrayEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // GenericAssetDataContainer
        registry.RegisterType(typeof(GenericAssetDataContainer), typeof(ExpandableObjectConverter));
        registry.RegisterProperty(typeof(GenericAssetDataContainer), nameof(GenericAssetDataContainer.game), new PropertyMetadataOverride { IsBrowsable = false });

        // Asset
        registry.RegisterProperty(typeof(Asset), nameof(Asset.isSelected), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.SkipBuildTesting), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.assetID), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetKind), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.IsJspInfo), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetInfo), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.AssetInfoLinks), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(Asset), nameof(Asset.TypeString), new PropertyMetadataOverride { IsBrowsable = false });

        // BaseAsset
        const string baseCategory = "\t\t\t\t\tBase";
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.BaseAssetType), new PropertyMetadataOverride { Category = baseCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.BaseFlags), new PropertyMetadataOverride { Category = baseCategory, IsBrowsable = false });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.EnabledOnStart), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Enabled On Start",
            Description = "If true, asset is enabled on start. If false, it starts disabled. Enabled assets can send and receive events. Disabled assets cannot. Use the Enable and Disable events to control this at runtime."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.StateIsPersistent), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Persistent",
            Description = "Asset state, such as Enabled/Disabled and certain other fields for specific types, is saved to the save file and persists after deaths and reloads. All non persistent assets are reset on loads and player respawns."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.UnknownAlwaysTrue), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Unknown",
            Description = "Always true"
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.VisibleDuringCutscenes), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Visible During Cutscenes",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.ReceiveShadows), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Receive Shadows",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(BaseAsset), nameof(BaseAsset.Links), new PropertyMetadataOverride
        {
            Category = baseCategory,
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // EntityAsset
        const string entityReferences = "\t\t\t\tEntity References";
        const string entityFlags = "\t\t\tEntity Flags";
        const string entityPlacement = "\t\tEntity Placement";
        const string entityColor = "\tEntity Color";
        const string scaleDescription = "(X, Y, Z) scale must be uniform on all 3 axes for solid objects, otherwise risking collision glitches. To circumvent this, use the 'Bake Scale' function to create a copy of the model with a non-uniform scale applied.";

        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Model), new PropertyMetadataOverride
        {
            Category = entityReferences,
            Description = "Model or Model Info asset"
        });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Animation), new PropertyMetadataOverride { Category = entityReferences });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Surface), new PropertyMetadataOverride { Category = entityReferences });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.VisibilityFlags), new PropertyMetadataOverride { Category = entityFlags });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.TypeFlag), new PropertyMetadataOverride { Category = entityFlags });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Flag0A), new PropertyMetadataOverride { Category = entityFlags });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.SolidityFlags), new PropertyMetadataOverride { Category = entityFlags });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.PositionX), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.PositionY), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.PositionZ), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Yaw), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Pitch), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.Roll), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ScaleX), new PropertyMetadataOverride { Category = entityPlacement, Description = scaleDescription });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ScaleY), new PropertyMetadataOverride { Category = entityPlacement, Description = scaleDescription });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ScaleZ), new PropertyMetadataOverride { Category = entityPlacement, Description = scaleDescription });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorRed), new PropertyMetadataOverride { Category = entityColor, DisplayName = "Red (0 - 1)" });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorGreen), new PropertyMetadataOverride { Category = entityColor, DisplayName = "Green (0 - 1)" });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorBlue), new PropertyMetadataOverride { Category = entityColor, DisplayName = "Blue (0 - 1)" });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorAlpha), new PropertyMetadataOverride
        {
            Category = entityColor,
            DisplayName = "Alpha (0 - 1)",
            Description = "Alpha is turned off after the first player death on all games except Scooby. Use the SetOpacity event, with the opacity value as the first paramenter, to fix this."
        });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorRGBA), new PropertyMetadataOverride { Category = entityColor });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.ColorAlphaSpeed), new PropertyMetadataOverride { Category = entityColor });
        registry.RegisterProperty(typeof(EntityAsset), nameof(EntityAsset.DontRender), new PropertyMetadataOverride { IsBrowsable = false });

        // AssetWithMotion
        registry.RegisterProperty(typeof(AssetWithMotion), nameof(AssetWithMotion.MotionDescriptor), new PropertyMetadataOverride { Category = "\tMotion", DisplayName = "Motion" });
        registry.RegisterProperty(typeof(AssetWithMotion), nameof(AssetWithMotion.Motion), new PropertyMetadataOverride { IsBrowsable = false });

        // AssetSCRP & AssetPGRS
        registry.RegisterProperty(typeof(AssetSCRP), nameof(AssetSCRP.TimedLinks), new PropertyMetadataOverride
        {
            Category = "Timed Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(AssetPGRS), nameof(AssetPGRS.ProgressLinks), new PropertyMetadataOverride
        {
            Category = "Progress Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // EvilHop.Assets.Asset
        const string evilAssetCategory = "\t\t\t\t\t\tAsset";
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Id), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Type), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Name), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.FileName), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Support), new PropertyMetadataOverride { Category = evilAssetCategory, IsReadOnly = true });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Layer), new PropertyMetadataOverride { IsBrowsable = false });
        registry.RegisterProperty(typeof(EvilAsset), nameof(EvilAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        // EvilHop.Assets.BaseAsset
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.IsEnabled), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Enabled On Start",
            Description = "If true, asset is enabled on start. If false, it starts disabled. Enabled assets can send and receive events. Disabled assets cannot. Use the Enable and Disable events to control this at runtime."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.IsPersistent), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Persistent",
            Description = "Asset state, such as Enabled/Disabled and certain other fields for specific types, is saved to the save file and persists after deaths and reloads. All non persistent assets are reset on loads and player respawns."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.VisibleDuringCutscenes), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Visible During Cutscenes",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.ReceivesShadows), new PropertyMetadataOverride
        {
            Category = baseCategory,
            DisplayName = "Receive Shadows",
            Description = "Applies to visible assets."
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.Links), new PropertyMetadataOverride
        {
            Category = baseCategory,
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(EvilBaseAsset), nameof(EvilBaseAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });

        // EvilHop.Assets.EntityAsset
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.EntityFlags), new PropertyMetadataOverride { Category = entityFlags });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Position), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Angle), new PropertyMetadataOverride { Category = entityPlacement });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Scale), new PropertyMetadataOverride { Category = entityPlacement, Description = scaleDescription });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.ColorMultiplier), new PropertyMetadataOverride { Category = entityColor });
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Physical), new PropertyMetadataOverride { IsBrowsable = false });
    }
}
