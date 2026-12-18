using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Threading;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark;

public sealed class EvilHopPhysicalTypeConverter : ExpandableObjectConverter
{
    private sealed class ConverterCache(long version)
    {
        public long Version { get; } = version;
        public ConcurrentDictionary<(Type InterfaceType, Type OwnerComponentType, AttributeFilterKey Filter), PropertyDescriptorCollection> Properties { get; } = new();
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

        Type interfaceType = context?.PropertyDescriptor?.PropertyType;
        if (interfaceType == null || !interfaceType.IsInterface)
        {
            interfaceType = TypeDescriptor.GetProperties(value.GetType())[nameof(EvilAsset.Physical)]?.PropertyType;
        }

        if (interfaceType == null || !interfaceType.IsInterface)
            return base.GetProperties(context, value, attributes);

        Type ownerComponentType = ResolveOwnerComponentType(context, value);
        AttributeFilterKey filterKey = AttributeFilterKey.Create(attributes);
        ConverterCache currentCache = GetCache();
        return currentCache.Properties.GetOrAdd(
            (interfaceType, ownerComponentType, filterKey),
            static (key, attrs) => BuildInterfaceProperties(key.InterfaceType, key.OwnerComponentType, attrs),
            attributes);
    }

    private static Type ResolveOwnerComponentType(ITypeDescriptorContext context, object value)
    {
        if (value is EvilAsset)
            return value.GetType();

        if (context?.Instance is EvilAsset assetInstance)
            return assetInstance.GetType();

        if (context?.Instance is ICustomTypeDescriptor customDescriptor)
        {
            object owner = customDescriptor.GetPropertyOwner(context.PropertyDescriptor);
            if (owner is EvilAsset unwrappedAsset)
                return unwrappedAsset.GetType();
            if (owner != null && !ReferenceEquals(owner, context.Instance))
                return owner.GetType();
        }

        if (context?.Instance is object[] multiInstances && multiInstances.Length > 0)
        {
            object first = multiInstances[0];
            if (first is EvilAsset firstAsset)
                return firstAsset.GetType();
            if (first is ICustomTypeDescriptor firstDescriptor)
            {
                object owner = firstDescriptor.GetPropertyOwner(context.PropertyDescriptor);
                if (owner is EvilAsset unwrappedFirst)
                    return unwrappedFirst.GetType();
            }
        }

        Type propComponentType = context?.PropertyDescriptor?.ComponentType;
        if (propComponentType != null && !propComponentType.IsInterface)
            return propComponentType;

        return value?.GetType();
    }

    private static PropertyDescriptorCollection BuildInterfaceProperties(
        Type interfaceType,
        Type ownerComponentType,
        Attribute[] attributes)
    {
        HashSet<string> ownerPropertyNames = EvilHopPhysicalPropertyPolicy.GetOwnerPropertyNames(ownerComponentType);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var collected = new List<PropertyDescriptor>();

        var interfacesToScan = new List<Type> { interfaceType };
        interfacesToScan.AddRange(interfaceType.GetInterfaces());

        foreach (Type iface in interfacesToScan)
        {
            if (iface == typeof(EvilHop.Assets.Physical.IAsset) || iface == typeof(EvilHop.Assets.Physical.IBaseAsset))
                continue;

            AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(iface);
            foreach (PropertyDescriptor prop in TypeDescriptor.GetProperties(iface, attributes))
            {
                if (!seenNames.Add(prop.Name))
                    continue;

                if (ownerPropertyNames != null && ownerPropertyNames.Contains(prop.Name))
                    continue;

                if (EvilHopPhysicalPropertyPolicy.ShouldSuppressProperty(interfaceType, iface, prop.Name, AssetMetadataRegistry.Default))
                    continue;

                PropertyDescriptor effectiveProp = prop;
                if (ownerComponentType != null &&
                    ownerComponentType != iface &&
                    AssetMetadataRegistry.Default.TryGetPropertyOverrideWithOwner(
                        ownerComponentType,
                        prop.Name,
                        out var ownerOverride,
                        out var ownerDeclaringType) &&
                    ownerDeclaringType != iface)
                {
                    effectiveProp = AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(
                        prop,
                        ownerOverride,
                        ownerComponentType,
                        AssetMetadataRegistry.Default);
                }

                collected.Add(effectiveProp);
            }
        }

        return new PropertyDescriptorCollection(collected.ToArray(), readOnly: true);
    }

    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
    {
        if (destinationType == typeof(string) && value != null)
            return "(Physical)";

        return base.ConvertTo(context, culture, value, destinationType);
    }
}

public static class AssetMetadataRegistration
{
    private static readonly AssetMetadataBootstrapCoordinator bootstrapCoordinator = new();
    private static readonly ConcurrentDictionary<Type, byte> registeredProviderTypes = new();

    public static void EnsureRegistered()
    {
        bootstrapCoordinator.EnsureInitialized(RegisterStartupDefaults);
    }

    private static void RegisterStartupDefaults()
    {
        using (AssetMetadataRegistry.Default.BeginRegistrationBatch())
        {
            RegisterDefaultMetadata(AssetMetadataRegistry.Default);
            RegisterProviderForType(typeof(AssetID));
            RegisterProviderForType(typeof(AssetId));
            RegisterProviderForType(typeof(AssetColor));
            RegisterProviderForType(typeof(Vector2));
            RegisterProviderForType(typeof(Vector3));
            RegisterProviderForType(typeof(Vector4));
            RegisterProviderForType(typeof(Rgba));
            RegisterProviderForType(typeof(Rgb));
            RegisterProviderForType(typeof(GenericAssetDataContainer));
            RegisterProviderForType(typeof(CutsceneDataData));
            RegisterProviderForType(typeof(EvilAsset));
            RegisterProviderForType(typeof(EvilBaseAsset));
            RegisterProviderForType(typeof(EvilEntityAsset));
            RegisterProviderForType(typeof(EvilHop.Assets.Physical.IParticleSystemAsset));
            RegisterEvilHopCollectionAndPhysicalProviders();
            foreach (Type registeredType in AssetMetadataRegistry.Default.GetRegisteredTypes())
                EnsureProviderRegisteredForEvilHopType(registeredType);
        }
    }

    private static void RegisterEvilHopCollectionAndPhysicalProviders()
    {
        foreach (Type iface in typeof(EvilHop.Assets.Physical).GetNestedTypes(BindingFlags.Public))
        {
            if (iface.IsInterface)
                EnsureProviderRegisteredForEvilHopType(iface);
        }

        foreach (Type type in typeof(EvilAsset).Assembly.GetExportedTypes())
        {
            if (type.IsInterface || type.IsEnum || typeof(EvilAsset).IsAssignableFrom(type))
                continue;

            if (!AssetTypeDescriptionProvider.IsEvilHopType(type))
                continue;

            foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (AssetTypeDescriptionProvider.IsConventionEvilHopCollectionType(prop.PropertyType))
                {
                    EnsureProviderRegisteredForEvilHopType(type);
                    break;
                }
            }
        }
    }

    internal static bool IsProviderRegisteredForType(Type type) =>
        type != null && registeredProviderTypes.ContainsKey(Nullable.GetUnderlyingType(type) ?? type);

    private static bool HasRegisteredProviderInHierarchy(Type type)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            if (registeredProviderTypes.ContainsKey(current))
                return true;
        }

        return false;
    }

    internal static void EnsureProviderRegisteredForEvilHopType(Type type)
    {
        if (type == null)
            return;

        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        string ns = unwrapped.Namespace;
        if (ns == null || (!ns.Equals("EvilHop", StringComparison.Ordinal) && !ns.StartsWith("EvilHop.", StringComparison.Ordinal)))
            return;

        if (HasRegisteredProviderInHierarchy(unwrapped))
            return;

        if (registeredProviderTypes.TryAdd(unwrapped, 0))
        {
            var existing = TypeDescriptor.GetProvider(unwrapped);
            if (existing is not AssetTypeDescriptionProvider)
            {
                TypeDescriptor.AddProvider(new AssetTypeDescriptionProvider(existing, AssetMetadataRegistry.Default), unwrapped);
                AssetMetadataRegistry.Default.NotifyMetadataChanged(unwrapped);
            }
        }
    }

    public static void RegisterProviderForType(Type type, AssetMetadataRegistry registry = null)
    {
        if (type == null)
            throw new ArgumentNullException(nameof(type));

        if (registeredProviderTypes.TryAdd(type, 0))
        {
            AssetMetadataRegistry targetRegistry = registry ?? AssetMetadataRegistry.Default;
            var existing = TypeDescriptor.GetProvider(type);
            TypeDescriptor.AddProvider(new AssetTypeDescriptionProvider(existing, targetRegistry), type);
            targetRegistry.NotifyMetadataChanged(type);
        }
    }

    internal static void RegisterDefaultMetadata(AssetMetadataRegistry registry)
    {
        // Core ID, Vector & Color types mapped to converters & editors in the UI descriptor layer
        registry.RegisterType(typeof(AssetID), typeof(HexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetId), typeof(AssetIdHexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(AssetColor), typeof(AssetColorTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(Vector2), typeof(Vector2TypeConverter));
        registry.RegisterType(typeof(Vector3), typeof(Vector3TypeConverter));
        registry.RegisterType(typeof(Vector4), typeof(Vector4TypeConverter));
        registry.RegisterType(typeof(Rgba), typeof(EvilHopRgbaTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));
        registry.RegisterType(typeof(Rgb), typeof(EvilHopRgbTypeConverter), typeof(AssetColorEditor), typeof(UITypeEditor));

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
        registry.RegisterProperty(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Physical), new PropertyMetadataOverride
        {
            Category = entityReferences,
            IsBrowsable = true,
            TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
        });

        // EvilHop ScriptAsset & ProgressScriptAsset
        registry.RegisterProperty(typeof(EvilHop.Assets.ScriptAsset), nameof(EvilHop.Assets.ScriptAsset.Events), new PropertyMetadataOverride
        {
            Category = "Timed Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });
        registry.RegisterProperty(typeof(EvilHop.Assets.ProgressScriptAsset), nameof(EvilHop.Assets.ProgressScriptAsset.Events), new PropertyMetadataOverride
        {
            Category = "Progress Script",
            EditorType = typeof(LinkListEditor),
            EditorBaseType = typeof(UITypeEditor)
        });

        // Concrete EvilHop DynamicAsset subclasses with typed Physical fields
        var dynamicPhysicalOverride = new PropertyMetadataOverride
        {
            Category = "Dynamic",
            IsBrowsable = true,
            TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
        };
        registry.RegisterProperty(typeof(EvilHop.Assets.BusStopDynamicAsset), nameof(EvilHop.Assets.BusStopDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RaceTimerDynamicAsset), nameof(EvilHop.Assets.RaceTimerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RingControlDynamicAsset), nameof(EvilHop.Assets.RingControlDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.RingDynamicAsset), nameof(EvilHop.Assets.RingDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TalkBoxDynamicAsset), nameof(EvilHop.Assets.TalkBoxDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.TeleportDynamicAsset), nameof(EvilHop.Assets.TeleportDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemySBDynamicAsset), nameof(EvilHop.Assets.EnemySBDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyIN2DynamicAsset), nameof(EvilHop.Assets.EnemyIN2DynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyRATSDynamicAsset), nameof(EvilHop.Assets.EnemyRATSDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyNPCGateDynamicAsset), nameof(EvilHop.Assets.EnemyNPCGateDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EnemyNPCWallsDynamicAsset), nameof(EvilHop.Assets.EnemyNPCWallsDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.CameraPresetDynamicAsset), nameof(EvilHop.Assets.CameraPresetDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset), nameof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.FreezableObjectDynamicAsset), nameof(EvilHop.Assets.FreezableObjectDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.INPickupDynamicAsset), nameof(EvilHop.Assets.INPickupDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset), nameof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.InterestPointerDynamicAsset), nameof(EvilHop.Assets.InterestPointerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.VentDynamicAsset), nameof(EvilHop.Assets.VentDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectFlamethrowerDynamicAsset), nameof(EvilHop.Assets.EffectFlamethrowerDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightDynamicAsset), nameof(EvilHop.Assets.EffectLightDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectLightningDynamicAsset), nameof(EvilHop.Assets.EffectLightningDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset), nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset), nameof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectScreenWarpDynamicAsset), nameof(EvilHop.Assets.EffectScreenWarpDynamicAsset.Physical), dynamicPhysicalOverride);
        registry.RegisterProperty(typeof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset), nameof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset.Physical), dynamicPhysicalOverride);

        // Polymorphic subtype converters for EffectParticleGeneratorDynamicAsset with RefreshProperties.All
        // and automatic Physical.*Type discriminator byte synchronization
        static void SyncParticleGeneratorDiscriminators(object component, object _)
        {
            if (component is EvilAsset evilAsset)
                EvilHopEffectDynamicSync.SyncParticleGeneratorDiscriminators(evilAsset);
        }

        var refreshAllAttributes = new Attribute[] { new RefreshPropertiesAttribute(RefreshProperties.All) };
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.AttachData), typeof(EvilHopParticleAttachDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.MotionData), typeof(EvilHopParticleMotionDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.VolumeData), typeof(EvilHopParticleVolumeDataConverter));
        registry.RegisterType(typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.SystemSettings), typeof(EvilHopParticleSystemSettingsConverter));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Attach),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleAttachDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncParticleGeneratorDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Motion),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleMotionDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncParticleGeneratorDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Volume),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleVolumeDataConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncParticleGeneratorDiscriminators
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.Settings),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(EvilHopParticleSystemSettingsConverter),
                AdditionalAttributes = refreshAllAttributes,
                AfterSetValue = SyncParticleGeneratorDiscriminators
            });

        // EvilHop custom CollectionEditor registrations for shrapnel, UI motion, particle commands, tables, and Wave 2 collections
        static PropertyMetadataOverride CreateCollectionOverride(string category, AssetPropertyCollectionOptionsAttribute options = null, string displayName = null) =>
            new()
            {
                Category = category,
                DisplayName = displayName,
                EditorType = typeof(AssetPropertyCollectionEditor),
                EditorBaseType = typeof(UITypeEditor),
                AdditionalAttributes = options != null ? [options] : null
            };

        registry.RegisterProperty(
            typeof(EvilHop.Assets.ShrapnelAsset),
            nameof(EvilHop.Assets.ShrapnelAsset.Frags),
            CreateCollectionOverride("Shrapnel", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.UIMotionAsset),
            nameof(EvilHop.Assets.UIMotionAsset.Commands),
            CreateCollectionOverride("User Interface Motion", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.Physical),
            new PropertyMetadataOverride
            {
                Category = "Particle System",
                IsBrowsable = true,
                TypeConverterType = typeof(EvilHopPhysicalTypeConverter)
            });
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IParticleSystemAsset),
            nameof(EvilHop.Assets.Physical.IParticleSystemAsset.CommandData),
            CreateCollectionOverride("Particle System", new AssetPropertyCollectionOptionsAttribute(allowCopy: false), displayName: "Commands"));

        // EvilHop table collections
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CollisionTableAsset),
            nameof(EvilHop.Assets.CollisionTableAsset.Entries),
            CreateCollectionOverride("Collision Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.LODTableAsset),
            nameof(EvilHop.Assets.LODTableAsset.Entries),
            CreateCollectionOverride("Level Of Detail Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PipeInfoTableAsset),
            nameof(EvilHop.Assets.PipeInfoTableAsset.Entries),
            CreateCollectionOverride("Pipe Info Table", new AssetPropertyCollectionOptionsAttribute(allowSearch: true)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SimpleShadowTableAsset),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entries),
            CreateCollectionOverride("Shadow Map"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.JawDataTableAsset),
            nameof(EvilHop.Assets.JawDataTableAsset.Entries),
            CreateCollectionOverride("Jaw Data", new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowCopy: false)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PickupTableAsset),
            nameof(EvilHop.Assets.PickupTableAsset.Entries),
            CreateCollectionOverride("Pickup Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PickupTypesAsset),
            nameof(EvilHop.Assets.PickupTypesAsset.Entries),
            CreateCollectionOverride("Pickup Types"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ThrowableTableAsset),
            nameof(EvilHop.Assets.ThrowableTableAsset.Rows),
            CreateCollectionOverride("Throwable Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CutsceneTableAsset),
            nameof(EvilHop.Assets.CutsceneTableAsset.Cutscenes),
            CreateCollectionOverride("Cutscene Table Of Contents", new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowRemove: false, allowCopy: false, allowReorder: false)));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Sections),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Entries),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.Transitions),
            CreateCollectionOverride("Attack Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset),
            nameof(EvilHop.Assets.AttackTableAsset.States),
            CreateCollectionOverride("Attack Table"));

        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Raw),
            CreateCollectionOverride("Animation Table"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Files),
            CreateCollectionOverride("Animation Table", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.States),
            CreateCollectionOverride("Animation Table", new AssetPropertyCollectionOptionsAttribute(allowCopy: false)));

        // Fixed-length EvilHop ImmutableArray<T> properties: disallow add/remove/copy so setters never reject resized arrays
        var fixedLengthArrayOptions = new AssetPropertyCollectionOptionsAttribute(allowAdd: false, allowRemove: false, allowCopy: false);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.HitBones),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.EffectBonesOutside),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AttackTableAsset.State),
            nameof(EvilHop.Assets.AttackTableAsset.State.EffectBonesInside),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.TaskBoxDynamicAsset),
            nameof(EvilHop.Assets.TaskBoxDynamicAsset.Stages),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationListAsset),
            nameof(EvilHop.Assets.AnimationListAsset.Ids),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.AnimationListAsset),
            nameof(EvilHop.Assets.AnimationListAsset.HasPhysics),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.CutsceneManagerAsset),
            nameof(EvilHop.Assets.CutsceneManagerAsset.EmitterCues),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.PlatformMotion.Springboard),
            nameof(EvilHop.Assets.PlatformMotion.Springboard.JumpHeights),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SurfaceAsset),
            nameof(EvilHop.Assets.SurfaceAsset.TextureAnims),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SurfaceAsset),
            nameof(EvilHop.Assets.SurfaceAsset.Uvfxs),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IAnimationListAsset),
            nameof(EvilHop.Assets.Physical.IAnimationListAsset.StateHashes),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.Sounds),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISurfaceAsset),
            nameof(EvilHop.Assets.Physical.ISurfaceAsset.HitDecals),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.Params),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ScriptAsset.ScriptEvent),
            nameof(EvilHop.Assets.ScriptAsset.ScriptEvent.Param),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.ProgressScriptAsset.ProgressEvent),
            nameof(EvilHop.Assets.ProgressScriptAsset.ProgressEvent.Param),
            CreateCollectionOverride(null, fixedLengthArrayOptions));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.RawParameter),
            nameof(EvilHop.Assets.RawParameter.Bytes),
            CreateCollectionOverride(null, fixedLengthArrayOptions));

        // Explicit per-interface Physical overrides for structural field classification edge cases
        var explicitPhysicalVisible = new PropertyMetadataOverride { IsBrowsable = true };
        var explicitPhysicalHidden = new PropertyMetadataOverride { IsBrowsable = false };

        // Gameplay/configuration properties whose names match structural count/num heuristics
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISoundFXAsset),
            nameof(EvilHop.Assets.Physical.ISoundFXAsset.LoopCount),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.NumNextRingsToShow),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IContextObjectSpringboardDynamicAsset),
            nameof(EvilHop.Assets.Physical.IContextObjectSpringboardDynamicAsset.Size),
            explicitPhysicalVisible);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.MemberCount),
            explicitPhysicalVisible);

        // Embedded self-ID header fields managed automatically by EvilHopSelfIdSync
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IShrapnelAsset),
            nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISoundInfoAsset),
            nameof(EvilHop.Assets.Physical.ISoundInfoAsset.SoundInfoId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ISurfaceMapperAsset),
            nameof(EvilHop.Assets.Physical.ISurfaceMapperAsset.SelfId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ICreditsAsset),
            nameof(EvilHop.Assets.Physical.ICreditsAsset.CreditsId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IDuplicatorAsset),
            nameof(EvilHop.Assets.Physical.IDuplicatorAsset.TemplateBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemySBDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemySBDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyIN2DynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyIN2DynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.EntityBaseId),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.ICutsceneHeader),
            nameof(EvilHop.Assets.Physical.ICutsceneHeader.AssetId),
            explicitPhysicalHidden);

        // Polymorphic subtype discriminator bytes managed automatically by EvilHopEffectDynamicSync
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.AttachType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.MotionType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.VolumeType),
            explicitPhysicalHidden);
        registry.RegisterProperty(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.SystemType),
            explicitPhysicalHidden);

        // EvilHop Group and Wave 2 collections
        registry.RegisterProperty(
            typeof(EvilHop.Assets.GroupAsset),
            nameof(EvilHop.Assets.GroupAsset.Items),
            CreateCollectionOverride("Group"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.SoundGroupAsset),
            nameof(EvilHop.Assets.SoundGroupAsset.Entries),
            CreateCollectionOverride("Sound Group"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.MovePointAsset),
            nameof(EvilHop.Assets.MovePointAsset.SiblingIds),
            CreateCollectionOverride("Move Point"));
        registry.RegisterProperty(
            typeof(EvilHop.Assets.RingControlDynamicAsset),
            nameof(EvilHop.Assets.RingControlDynamicAsset.Rings),
            CreateCollectionOverride("Dynamic"));

        RegisterEvilHopReferenceRules(registry);
    }

    private static void RegisterEvilHopReferenceRules(AssetMetadataRegistry registry)
    {
        // Shared interfaces, links, and entity motion
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.IHasModel),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TriggerAsset),
            nameof(EvilHop.Assets.Physical.IEntity.ModelId),
            isValidReferenceRequired: false,
            ignoreReferenceDisplay: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.FreezableObjectDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.InteractionSwitchLeverDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ContextObjectSpringboardDynamicAsset),
            nameof(EvilHop.Assets.IHasModel.ModelId),
            isValidReferenceRequired: false);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.DestinationAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Link),
            nameof(EvilHop.Assets.Link.Params),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EntityMotion.MovePoint),
            nameof(EvilHop.Assets.EntityMotion.MovePoint.MovePointId),
            isValidReferenceRequired: true);

        // Top-level EvilHop assets & nested entries (ValidReferenceRequired)
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.AnimationTableAsset),
            nameof(EvilHop.Assets.AnimationTableAsset.Raw),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.CollisionTableAsset.Entry),
            nameof(EvilHop.Assets.CollisionTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.DestructibleAsset),
            nameof(EvilHop.Assets.DestructibleAsset.ModelInfoId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.JawDataTableAsset.Entry),
            nameof(EvilHop.Assets.JawDataTableAsset.Entry.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.LODTableAsset.Entry),
            nameof(EvilHop.Assets.LODTableAsset.Entry.BaseModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SurfaceMapperAsset.Entry),
            nameof(EvilHop.Assets.SurfaceMapperAsset.Entry.SurfaceId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTableAsset.Entry),
            nameof(EvilHop.Assets.PickupTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PipeInfoTableAsset.Entry),
            nameof(EvilHop.Assets.PipeInfoTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SimpleShadowTableAsset.Entry),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SimpleShadowTableAsset.Entry),
            nameof(EvilHop.Assets.SimpleShadowTableAsset.Entry.ShadowModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundInfoAsset.SoundHeader),
            nameof(EvilHop.Assets.SoundInfoAsset.SoundHeader.SoundAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundInfoAsset.Sound),
            nameof(EvilHop.Assets.SoundInfoAsset.Sound.SoundAssetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ModelInfoAsset.Instance),
            nameof(EvilHop.Assets.ModelInfoAsset.Instance.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ModelInfoAsset),
            nameof(EvilHop.Assets.ModelInfoAsset.AnimTableId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.CutsceneManagerAsset),
            nameof(EvilHop.Assets.CutsceneManagerAsset.CutsceneId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EnvironmentAsset),
            nameof(EvilHop.Assets.EnvironmentAsset.StartCameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.GroupAsset),
            nameof(EvilHop.Assets.GroupAsset.Items),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.GustAsset),
            nameof(EvilHop.Assets.GustAsset.VolumeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.LobMasterAsset),
            nameof(EvilHop.Assets.LobMasterAsset.ProjectileId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterShape.Volume),
            nameof(EvilHop.Assets.ParticleEmitterShape.Volume.VolumeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterPropertyAsset),
            nameof(EvilHop.Assets.ParticleEmitterPropertyAsset.ParSysId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.ParentId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleSystemAsset),
            nameof(EvilHop.Assets.ParticleSystemAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PortalAsset),
            nameof(EvilHop.Assets.PortalAsset.CameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PortalAsset),
            nameof(EvilHop.Assets.PortalAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ProjectileAsset),
            nameof(EvilHop.Assets.ProjectileAsset.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundGroupAsset.Entry),
            nameof(EvilHop.Assets.SoundGroupAsset.Entry.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTypesAsset.Entry),
            nameof(EvilHop.Assets.PickupTypesAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ThrowableTableAsset.Entry),
            nameof(EvilHop.Assets.ThrowableTableAsset.Entry.ModelId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.MovePointAsset),
            nameof(EvilHop.Assets.MovePointAsset.SiblingIds),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundEffectAsset),
            nameof(EvilHop.Assets.SoundEffectAsset.SoundGroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.SoundFXAsset),
            nameof(EvilHop.Assets.SoundFXAsset.SoundId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ZipLineAsset),
            nameof(EvilHop.Assets.ZipLineAsset.SplineId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ZipLineAsset),
            nameof(EvilHop.Assets.ZipLineAsset.BoundEntityId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.UIFontAsset),
            nameof(EvilHop.Assets.UIFontAsset.TextId),
            isValidReferenceRequired: true);

        // Opted-in EvilHop DynamicKind assets (ValidReferenceRequired)
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EnemySBBucketOTronDynamicAsset),
            nameof(EvilHop.Assets.EnemySBBucketOTronDynamicAsset.SpawnGroupId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.CameraId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.BusStopDynamicAsset),
            nameof(EvilHop.Assets.BusStopDynamicAsset.BusId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.FlythroughDynamicAsset),
            nameof(EvilHop.Assets.FlythroughDynamicAsset.FlyId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset),
            nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.ModelForRings),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.RingControlDynamicAsset),
            nameof(EvilHop.Assets.RingControlDynamicAsset.Rings),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TaskBoxDynamicAsset),
            nameof(EvilHop.Assets.TaskBoxDynamicAsset.TalkBoxId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TeleportDynamicAsset),
            nameof(EvilHop.Assets.TeleportDynamicAsset.MarkerId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.TeleportDynamicAsset),
            nameof(EvilHop.Assets.TeleportDynamicAsset.TargetId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.VentDynamicAsset),
            nameof(EvilHop.Assets.VentDynamicAsset.VentTypeId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.EffectParticleGeneratorDynamicAsset.TextureId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset),
            nameof(EvilHop.Assets.EffectRumbleSphericalEmitterDynamicAsset.EffectId),
            isValidReferenceRequired: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset),
            nameof(EvilHop.Assets.EffectSmokeEmitterDynamicAsset.TextureId),
            isValidReferenceRequired: true);

        // IgnoreVerification rules
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterAsset),
            nameof(EvilHop.Assets.ParticleEmitterAsset.PropId),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ParticleEmitterAsset.Properties),
            nameof(EvilHop.Assets.ParticleEmitterAsset.Properties.ParSysId),
            ignoreVerification: true);
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.ConditionalAsset),
            nameof(EvilHop.Assets.ConditionalAsset.Variable),
            ignoreVerification: true,
            ignoreReferenceDisplay: true);

        // IgnoreReferenceDisplay rules
        registry.RegisterPropertyReferenceRules(
            typeof(EvilHop.Assets.PickupTypesAsset.Entry),
            nameof(EvilHop.Assets.PickupTypesAsset.Entry.TypeHash),
            ignoreReferenceDisplay: true);
    }
}
