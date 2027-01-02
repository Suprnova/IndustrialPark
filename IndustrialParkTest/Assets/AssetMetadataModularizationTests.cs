using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class AssetMetadataModularizationTests
{
    [Fact]
    public void RegisterDefaultMetadata_MatchesOrderedDomainRegistrarsAndPreservesMergePrecedence()
    {
        var defaultRegistry = new AssetMetadataRegistry(_ => { });
        AssetMetadataRegistration.RegisterDefaultMetadata(defaultRegistry);

        var manualRegistry = new AssetMetadataRegistry(_ => { });
        LegacyAssetMetadataRules.Register(manualRegistry);
        EvilHopAssetMetadataRules.Register(manualRegistry);
        EvilHopCollectionMetadataRules.Register(manualRegistry);
        EvilHopReferenceMetadataRules.Register(manualRegistry);

        Type[] defaultTypes = defaultRegistry.GetRegisteredTypes().OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();
        Type[] manualTypes = manualRegistry.GetRegisteredTypes().OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();
        Assert.Equal(manualTypes, defaultTypes);

        // Verify representative rules from each domain registrar
        Assert.True(defaultRegistry.TryGetTypeOverride(typeof(AssetID), out TypeMetadataOverride assetIdOverride));
        Assert.Equal(typeof(HexUIntTypeConverter), assetIdOverride.TypeConverterType);
        Assert.Equal(typeof(AssetIDEditor), assetIdOverride.EditorType);

        Assert.True(defaultRegistry.TryGetPropertyOverride(typeof(EvilEntityAsset), nameof(EvilEntityAsset.Physical), out PropertyMetadataOverride entityPhysical));
        Assert.True(entityPhysical.IsBrowsable);
        Assert.Equal(typeof(EvilHopPhysicalTypeConverter), entityPhysical.TypeConverterType);

        Assert.True(defaultRegistry.TryGetPropertyOverride(
            typeof(EvilHop.Assets.Physical.ISoundFXAsset),
            nameof(EvilHop.Assets.Physical.ISoundFXAsset.LoopCount),
            out PropertyMetadataOverride loopCount));
        Assert.True(loopCount.IsBrowsable);

        Assert.True(defaultRegistry.TryGetPropertyOverride(
            typeof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset),
            nameof(EvilHop.Assets.Physical.IEffectParticleGeneratorDynamicAsset.AttachType),
            out PropertyMetadataOverride attachType));
        Assert.False(attachType.IsBrowsable);

        // Verify MergeProperty layering: collection rules registered before reference rules must keep both
        Assert.True(defaultRegistry.TryGetPropertyOverride(typeof(GroupAsset), nameof(GroupAsset.Items), out PropertyMetadataOverride groupItems));
        Assert.Equal("Group", groupItems.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), groupItems.EditorType);
        Assert.True(groupItems.IsValidReferenceRequired);

        Assert.True(defaultRegistry.TryGetPropertyOverride(typeof(EvilHop.Assets.Link), nameof(EvilHop.Assets.Link.Params), out PropertyMetadataOverride linkParams));
        Assert.Equal(typeof(AssetPropertyCollectionEditor), linkParams.EditorType);
        Assert.Contains(linkParams.AdditionalAttributes, attr => attr is AssetPropertyCollectionOptionsAttribute);
        Assert.True(linkParams.IgnoreVerification);

        Assert.True(defaultRegistry.TryGetPropertyOverride(typeof(AnimationTableAsset), nameof(AnimationTableAsset.Raw), out PropertyMetadataOverride animRaw));
        Assert.Equal("Animation Table", animRaw.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), animRaw.EditorType);
        Assert.True(animRaw.IsValidReferenceRequired);

        // Verify exact parity between default and manual registrar invocation for merged flags
        foreach ((Type type, string propName) in new[]
        {
            (typeof(GroupAsset), nameof(GroupAsset.Items)),
            (typeof(EvilHop.Assets.Link), nameof(EvilHop.Assets.Link.Params)),
            (typeof(AnimationTableAsset), nameof(AnimationTableAsset.Raw)),
            (typeof(TriggerAsset), nameof(EvilHop.Assets.Physical.IEntity.ModelId)),
            (typeof(ConditionalAsset), nameof(ConditionalAsset.Variable)),
        })
        {
            Assert.Equal(
                manualRegistry.ResolvePropertyReferenceFlags(type, propName),
                defaultRegistry.ResolvePropertyReferenceFlags(type, propName));
        }
    }

    [Fact]
    public void MetadataOverlayPropertyDescriptor_WrapsOverridesTracksTargetTypeAndInvalidatesConverterCache()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        registry.RegisterType(typeof(OverlayValueType), typeof(ConverterV1), typeof(EditorV1), typeof(UITypeEditor));

        object callbackTarget = null;
        object callbackValue = null;
        var propOverride = new PropertyMetadataOverride
        {
            Category = "CustomCat",
            DisplayName = "Custom Display",
            Description = "Custom Desc",
            IsBrowsable = true,
            IsReadOnly = false,
            IsValidReferenceRequired = true,
            AfterSetValue = (target, val) =>
            {
                callbackTarget = target;
                callbackValue = val;
            }
        };

        PropertyDescriptor innerProp = TypeDescriptor.GetProperties(typeof(OverlayHost))[nameof(OverlayHost.Value)];
        Assert.NotNull(innerProp);

        PropertyDescriptor overlay = AssetTypeDescriptionProvider.CreateOverlayPropertyDescriptor(
            innerProp,
            propOverride,
            typeof(DerivedOverlayTarget),
            registry);

        Assert.IsType<MetadataOverlayPropertyDescriptor>(overlay);
        Assert.Equal(typeof(DerivedOverlayTarget), AssetTypeDescriptionProvider.GetOverlayTargetType(overlay));
        Assert.Equal("CustomCat", overlay.Category);
        Assert.Equal("Custom Display", overlay.DisplayName);
        Assert.Equal("Custom Desc", overlay.Description);
        Assert.True(overlay.IsBrowsable);
        Assert.False(overlay.IsReadOnly);
        Assert.NotNull(overlay.Attributes[typeof(ValidReferenceRequiredAttribute)]);
        Assert.IsType<ConverterV1>(overlay.Converter);
        Assert.IsType<EditorV1>(overlay.GetEditor(typeof(UITypeEditor)));

        // SetValue forwards to inner property and invokes AfterSetValue
        var host = new OverlayHost();
        var newVal = new OverlayValueType();
        overlay.SetValue(host, newVal);
        Assert.Same(newVal, host.Value);
        Assert.Same(host, callbackTarget);
        Assert.Same(newVal, callbackValue);

        // Mutating the registry bumps version and invalidates provider converter cache
        var provider = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(OverlayHost)), registry);
        AssetMetadataRegistry.ProviderCache cacheBefore = provider.GetCache();
        PropertyDescriptor fromProviderBefore = provider.GetTypeDescriptor(typeof(OverlayHost)).GetProperties()[nameof(OverlayHost.Value)];
        Assert.IsType<ConverterV1>(fromProviderBefore.Converter);

        registry.RegisterType(typeof(OverlayValueType), typeof(ConverterV2), typeof(EditorV2), typeof(UITypeEditor));

        AssetMetadataRegistry.ProviderCache cacheAfter = provider.GetCache();
        Assert.NotSame(cacheBefore, cacheAfter);

        PropertyDescriptor fromProviderAfter = provider.GetTypeDescriptor(typeof(OverlayHost)).GetProperties()[nameof(OverlayHost.Value)];
        Assert.NotSame(fromProviderBefore, fromProviderAfter);
        Assert.IsType<ConverterV2>(fromProviderAfter.Converter);
        Assert.IsType<EditorV2>(fromProviderAfter.GetEditor(typeof(UITypeEditor)));
    }

    [Fact]
    public void MetadataOverlayPropertyDescriptor_PreservesDeclaredPropertyConverterOverTypeOverride()
    {
        var registry = new AssetMetadataRegistry(_ => { });
        registry.RegisterType(typeof(OverlayValueType), typeof(ConverterV1));
        registry.RegisterProperty(typeof(OverlayHost), nameof(OverlayHost.DeclaredConverterValue), new PropertyMetadataOverride
        {
            Category = "Declared"
        });

        var provider = new AssetTypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(OverlayHost)), registry);
        PropertyDescriptor prop = provider.GetTypeDescriptor(typeof(OverlayHost)).GetProperties()[nameof(OverlayHost.DeclaredConverterValue)];
        Assert.IsType<MetadataOverlayPropertyDescriptor>(prop);
        Assert.IsType<DeclaredPropertyConverter>(prop.Converter);
    }

    [Fact]
    public void HierarchyResolver_PrefersDerivedClassOverBaseClassOverMostSpecificInterface()
    {
        var registry = new AssetMetadataRegistry(_ => { });

        // Register base interface and derived interface (base registered AFTER derived to prove order independence)
        registry.RegisterProperty(typeof(IDerivedRule), nameof(IBaseRule.Target), new PropertyMetadataOverride
        {
            Category = "DerivedInterface",
            IsValidReferenceRequired = true,
            IgnoreVerification = true
        });
        registry.RegisterProperty(typeof(IBaseRule), nameof(IBaseRule.Target), new PropertyMetadataOverride
        {
            Category = "BaseInterface",
            IsValidReferenceRequired = false,
            IgnoreVerification = false,
            IgnoreReferenceDisplay = true
        });

        // Type implementing both interfaces with no class override: most-specific interface wins
        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(InterfaceOnlyImpl),
            nameof(IBaseRule.Target),
            out PropertyMetadataOverride ifaceOnlyOverride,
            out Type ifaceOnlyOwner));
        Assert.Equal(typeof(IDerivedRule), ifaceOnlyOwner);
        Assert.Equal("DerivedInterface", ifaceOnlyOverride.Category);
        Assert.True(registry.ResolvePropertyFlag(typeof(InterfaceOnlyImpl), nameof(IBaseRule.Target), o => o.IsValidReferenceRequired));
        Assert.True(registry.ResolvePropertyFlag(typeof(InterfaceOnlyImpl), nameof(IBaseRule.Target), o => o.IgnoreVerification));
        // IgnoreReferenceDisplay is only set on IBaseRule, so fallback to base interface succeeds
        Assert.True(registry.ResolvePropertyFlag(typeof(InterfaceOnlyImpl), nameof(IBaseRule.Target), o => o.IgnoreReferenceDisplay));

        AssetMetadataRegistry.ResolvedPropertyReferenceFlags ifaceOnlyFlags =
            registry.ResolvePropertyReferenceFlags(typeof(InterfaceOnlyImpl), nameof(IBaseRule.Target));
        Assert.Equal(new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(true, true, true), ifaceOnlyFlags);

        // Base class override beats even the most-specific interface
        registry.RegisterProperty(typeof(BaseRuleHost), nameof(IBaseRule.Target), new PropertyMetadataOverride
        {
            Category = "BaseClass",
            IsValidReferenceRequired = false
        });

        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(DerivedRuleHost),
            nameof(IBaseRule.Target),
            out PropertyMetadataOverride baseClassOverride,
            out Type baseClassOwner));
        Assert.Equal(typeof(BaseRuleHost), baseClassOwner);
        Assert.Equal("BaseClass", baseClassOverride.Category);

        // Reference flags merge across class chain (IsValidReferenceRequired=false) -> derived interface (IgnoreVerification=true) -> base interface (IgnoreReferenceDisplay=true)
        AssetMetadataRegistry.ResolvedPropertyReferenceFlags mixedFlags =
            registry.ResolvePropertyReferenceFlags(typeof(DerivedRuleHost), nameof(IBaseRule.Target));
        Assert.Equal(new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(false, true, true), mixedFlags);

        // Derived class override beats base class
        registry.RegisterProperty(typeof(DerivedRuleHost), nameof(IBaseRule.Target), new PropertyMetadataOverride
        {
            Category = "DerivedClass",
            IgnoreVerification = false
        });

        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(DerivedRuleHost),
            nameof(IBaseRule.Target),
            out PropertyMetadataOverride derivedOverride,
            out Type derivedOwner));
        Assert.Equal(typeof(DerivedRuleHost), derivedOwner);
        Assert.Equal("DerivedClass", derivedOverride.Category);

        AssetMetadataRegistry.ResolvedPropertyReferenceFlags derivedFlags =
            registry.ResolvePropertyReferenceFlags(typeof(DerivedRuleHost), nameof(IBaseRule.Target));
        Assert.Equal(new AssetMetadataRegistry.ResolvedPropertyReferenceFlags(false, false, true), derivedFlags);

        // HasAnyOverrideForTypeHierarchy detects both class and interface registrations
        Assert.True(registry.HasAnyOverrideForTypeHierarchy(typeof(InterfaceOnlyImpl)));
        Assert.True(registry.HasAnyOverrideForTypeHierarchy(typeof(DerivedRuleHost)));
        Assert.False(registry.HasAnyOverrideForTypeHierarchy(typeof(UnregisteredType)));
    }

    private sealed class OverlayValueType { }
    private sealed class DerivedOverlayTarget { }
    private sealed class ConverterV1 : TypeConverter { }
    private sealed class ConverterV2 : TypeConverter { }
    private sealed class DeclaredPropertyConverter : TypeConverter { }
    private sealed class EditorV1 : UITypeEditor { }
    private sealed class EditorV2 : UITypeEditor { }

    private sealed class OverlayHost
    {
        public OverlayValueType Value { get; set; }

        [TypeConverter(typeof(DeclaredPropertyConverter))]
        public OverlayValueType DeclaredConverterValue { get; set; }
    }

    private interface IBaseRule
    {
        int Target { get; set; }
    }

    private interface IDerivedRule : IBaseRule { }

    private sealed class InterfaceOnlyImpl : IDerivedRule
    {
        public int Target { get; set; }
    }

    private class BaseRuleHost : IDerivedRule
    {
        public int Target { get; set; }
    }

    private sealed class DerivedRuleHost : BaseRuleHost { }

    private sealed class UnregisteredType { }
}
