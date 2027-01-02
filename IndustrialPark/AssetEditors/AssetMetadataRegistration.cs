using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Numerics;
using System.Reflection;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialPark.AssetEditors;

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
            RegisterProviderForType(typeof(EvilHop.Assets.PayloadAsset));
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
                if (AssetTypeDescriptionProvider.IsConventionEvilHopCollectionType(prop.PropertyType) ||
                    (string.Equals(prop.Name, nameof(EvilAsset.Physical), StringComparison.Ordinal) &&
                     prop.PropertyType.IsInterface))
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
        LegacyAssetMetadataRules.Register(registry);
        EvilHopAssetMetadataRules.Register(registry);
        EvilHopCollectionMetadataRules.Register(registry);
        EvilHopReferenceMetadataRules.Register(registry);
    }
}
