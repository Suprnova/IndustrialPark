using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using Xunit;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopReferenceMetadataTests
{
    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly HashSet<uint> existingIds;

        public StubArchiveContext(params uint[] existingIds)
        {
            this.existingIds = new HashSet<uint>(existingIds);
        }

        public bool AssetExists(uint assetID) => existingIds.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existingIds.Contains(assetID);
    }

    private sealed class DynamicMetadataSample
    {
        public AssetId RefId { get; set; }
    }

    private sealed class UnregisteredPlainSample
    {
        public AssetId RefId { get; set; }
    }

    private abstract class SiblingModelBaseOrderA : IHasModel
    {
        public AssetId ModelId { get; set; }
    }

    private sealed class RequiredModelSiblingOrderA : SiblingModelBaseOrderA
    {
    }

    private sealed class OptionalIgnoredModelSiblingOrderA : SiblingModelBaseOrderA
    {
    }

    private abstract class SiblingModelBaseOrderB : IHasModel
    {
        public AssetId ModelId { get; set; }
    }

    private sealed class RequiredModelSiblingOrderB : SiblingModelBaseOrderB
    {
    }

    private sealed class OptionalIgnoredModelSiblingOrderB : SiblingModelBaseOrderB
    {
    }

    [Fact]
    public void MergeProperty_PreservesExistingCategoriesEditorsAndCollectionOptions()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistry registry = AssetMetadataRegistry.Default;

        // GroupAsset.Items
        Assert.True(registry.TryGetPropertyOverride(typeof(GroupAsset), nameof(GroupAsset.Items), out var groupItems));
        Assert.Equal("Group", groupItems.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), groupItems.EditorType);
        Assert.True(groupItems.IsValidReferenceRequired);

        // MovePointAsset.SiblingIds
        Assert.True(registry.TryGetPropertyOverride(typeof(MovePointAsset), nameof(MovePointAsset.SiblingIds), out var mvptSiblings));
        Assert.Equal("Move Point", mvptSiblings.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), mvptSiblings.EditorType);
        Assert.True(mvptSiblings.IsValidReferenceRequired);

        // AnimationTableAsset.Raw
        Assert.True(registry.TryGetPropertyOverride(typeof(AnimationTableAsset), nameof(AnimationTableAsset.Raw), out var atblRaw));
        Assert.Equal("Animation Table", atblRaw.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), atblRaw.EditorType);
        Assert.True(atblRaw.IsValidReferenceRequired);

        // RingControlDynamicAsset.Rings
        Assert.True(registry.TryGetPropertyOverride(typeof(RingControlDynamicAsset), nameof(RingControlDynamicAsset.Rings), out var ringControlRings));
        Assert.Equal("Dynamic", ringControlRings.Category);
        Assert.Equal(typeof(AssetPropertyCollectionEditor), ringControlRings.EditorType);
        Assert.True(ringControlRings.IsValidReferenceRequired);

        // EvilHop.Assets.Link.Params
        Assert.True(registry.TryGetPropertyOverride(typeof(EvilLink), nameof(EvilLink.Params), out var linkParams));
        Assert.Equal(typeof(AssetPropertyCollectionEditor), linkParams.EditorType);
        Assert.True(linkParams.IgnoreVerification);
        AssetPropertyCollectionOptionsAttribute options = linkParams.AdditionalAttributes?
            .OfType<AssetPropertyCollectionOptionsAttribute>()
            .SingleOrDefault();
        Assert.NotNull(options);
        Assert.False(options.AllowAdd);
        Assert.False(options.AllowRemove);
        Assert.False(options.AllowCopy);
    }

    [Fact]
    public void InterfaceAwareLookup_ConcreteTriggerAssetOverridesIHasModelDefault()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistry registry = AssetMetadataRegistry.Default;

        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(SimpleObjectAsset),
            nameof(IHasModel.ModelId),
            out var simpOverride,
            out Type simpOwner));
        Assert.Equal(typeof(IHasModel), simpOwner);
        Assert.True(simpOverride.IsValidReferenceRequired);

        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(EnemySBDynamicAsset),
            nameof(IHasModel.ModelId),
            out var enemyOverride,
            out Type enemyOwner));
        Assert.Equal(typeof(IHasModel), enemyOwner);
        Assert.True(enemyOverride.IsValidReferenceRequired);

        Assert.True(registry.TryGetPropertyOverrideWithOwner(
            typeof(TriggerAsset),
            nameof(EvilHop.Assets.Physical.IEntity.ModelId),
            out var triggerOverride,
            out Type triggerOwner));
        Assert.Equal(typeof(TriggerAsset), triggerOwner);
        Assert.False(triggerOverride.IsValidReferenceRequired);
        Assert.True(triggerOverride.IgnoreReferenceDisplay);
    }

    [Fact]
    public void StartupDefaults_ProjectReferenceAttributesAndRegisterNestedProviders()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // Top-level EvilHop asset
        PropertyDescriptor talkBoxProp = TypeDescriptor.GetProperties(typeof(TaskBoxDynamicAsset))[nameof(TaskBoxDynamicAsset.TalkBoxId)];
        Assert.NotNull(talkBoxProp);
        Assert.NotNull(talkBoxProp.Attributes[typeof(ValidReferenceRequiredAttribute)]);

        // Nested entry types & Link
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(EvilLink)));
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(PickupTypesAsset.Entry)));
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(CollisionTableAsset.Entry)));
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(SoundInfoAsset.SoundHeader)));
        Assert.True(AssetMetadataRegistration.IsProviderRegisteredForType(typeof(ParticleEmitterAsset.Properties)));

        PropertyDescriptor linkDestProp = TypeDescriptor.GetProperties(typeof(EvilLink))[nameof(EvilLink.DestinationAssetId)];
        Assert.NotNull(linkDestProp?.Attributes[typeof(ValidReferenceRequiredAttribute)]);

        PropertyDescriptor linkParamsProp = TypeDescriptor.GetProperties(typeof(EvilLink))[nameof(EvilLink.Params)];
        Assert.NotNull(linkParamsProp?.Attributes[typeof(IgnoreVerificationAttribute)]);

        PropertyDescriptor tpikTypeHashProp = TypeDescriptor.GetProperties(typeof(PickupTypesAsset.Entry))[nameof(PickupTypesAsset.Entry.TypeHash)];
        Assert.NotNull(tpikTypeHashProp?.Attributes[typeof(IgnoreReferenceDisplayAttribute)]);

        PropertyDescriptor tpikModelProp = TypeDescriptor.GetProperties(typeof(PickupTypesAsset.Entry))[nameof(PickupTypesAsset.Entry.ModelId)];
        Assert.NotNull(tpikModelProp?.Attributes[typeof(ValidReferenceRequiredAttribute)]);

        // Derived SoundHeader inherits SoundHeader's SoundAssetId rule
        PropertyDescriptor dspSoundIdProp = TypeDescriptor.GetProperties(typeof(SoundInfoAsset.DspHeader))[nameof(SoundInfoAsset.SoundHeader.SoundAssetId)];
        Assert.NotNull(dspSoundIdProp?.Attributes[typeof(ValidReferenceRequiredAttribute)]);
    }

    [Fact]
    public void DefaultAssetVerificationService_ReportsRequiredZeroWarnings_ForEvilHopAssets()
    {
        const uint existingId = 0x55000001u;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        // SimpleObjectAsset.ModelId == 0 -> required warning
        var simp = new SimpleObjectAsset { Id = new AssetId(0x55000010u), Name = "ZERO_MODEL_SIMP" };
        var simpWarnings = new List<string>();
        service.VerifyAsset(simp, simpWarnings);
        Assert.Single(simpWarnings, w => w.Contains(nameof(IHasModel.ModelId)) && w.Contains("0"));

        // EnvironmentAsset.StartCameraId == 0 -> required warning
        var env = new EnvironmentAsset { Id = new AssetId(0x55000011u), Name = "ZERO_CAM_ENV" };
        var envWarnings = new List<string>();
        service.VerifyAsset(env, envWarnings);
        Assert.Single(envWarnings, w => w.Contains(nameof(EnvironmentAsset.StartCameraId)) && w.Contains("0"));

        // PortalAsset.CameraId and MarkerId == 0 -> required warnings
        var port = new PortalAsset { Id = new AssetId(0x55000012u), Name = "ZERO_PORT" };
        var portWarnings = new List<string>();
        service.VerifyAsset(port, portWarnings);
        Assert.Single(portWarnings, w => w.Contains(nameof(PortalAsset.CameraId)) && w.Contains("0"));
        Assert.Single(portWarnings, w => w.Contains(nameof(PortalAsset.MarkerId)) && w.Contains("0"));

        // GroupAsset.Items containing 0 -> required warning
        var group = new GroupAsset { Id = new AssetId(0x55000013u), Name = "ZERO_GRUP" };
        group.Items.Add(new AssetId(0u));
        var groupWarnings = new List<string>();
        service.VerifyAsset(group, groupWarnings);
        Assert.Single(groupWarnings, w => w.Contains(nameof(GroupAsset.Items)) && w.Contains("0"));

        // MovePointAsset.SiblingIds containing 0 -> required warning
        var mvpt = new MovePointAsset { Id = new AssetId(0x55000014u), Name = "ZERO_MVPT" };
        mvpt.SiblingIds.Add(new AssetId(0u));
        var mvptWarnings = new List<string>();
        service.VerifyAsset(mvpt, mvptWarnings);
        Assert.Single(mvptWarnings, w => w.Contains(nameof(MovePointAsset.SiblingIds)) && w.Contains("0"));

        // SoundFXAsset.SoundId == 0 -> required warning
        var sfx = new SoundFXAsset { Id = new AssetId(0x55000015u), Name = "ZERO_SFX" };
        var sfxWarnings = new List<string>();
        service.VerifyAsset(sfx, sfxWarnings);
        Assert.Single(sfxWarnings, w => w.Contains(nameof(SoundFXAsset.SoundId)) && w.Contains("0"));

        // TaskBoxDynamicAsset.TalkBoxId == 0 -> required warning
        var taskBox = new TaskBoxDynamicAsset { Id = new AssetId(0x55000016u), Name = "ZERO_TASKBOX" };
        var taskBoxWarnings = new List<string>();
        service.VerifyAsset(taskBox, taskBoxWarnings);
        Assert.Single(taskBoxWarnings, w => w.Contains(nameof(TaskBoxDynamicAsset.TalkBoxId)) && w.Contains("0"));

        // EvilHop.Assets.Link.DestinationAssetId == 0 -> required warning
        var link = new EvilLink { DestinationAssetId = new AssetId(0u) };
        var linkWarnings = new List<string>();
        service.VerifyAsset(link, linkWarnings);
        Assert.Single(linkWarnings, w => w.Contains(nameof(EvilLink.DestinationAssetId)) && w.Contains("0"));

        // Nested table entries (CollisionTableAsset.Entry, SimpleShadowTableAsset.Entry, PickupTypesAsset.Entry)
        var coll = new CollisionTableAsset { Id = new AssetId(0x55000017u), Name = "ZERO_COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(0u) });
        var collWarnings = new List<string>();
        service.VerifyAsset(coll, collWarnings);
        Assert.Single(collWarnings, w => w.Contains(nameof(CollisionTableAsset.Entry.ModelId)) && w.Contains("0"));
    }

    [Fact]
    public void DefaultAssetVerificationService_RespectsTriggerExceptionAndIgnoreVerificationRules()
    {
        const uint existingId = 0x56000001u;
        const uint missingId = 0x5600DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        // TriggerAsset.ModelId == 0 emits zero warnings
        var trigger = new TriggerAsset { Id = new AssetId(0x56000010u), Name = "ZERO_MODEL_TRIG" };
        trigger.Physical.ModelId = new AssetId(0u);
        var triggerWarnings = new List<string>();
        service.VerifyAsset(trigger, triggerWarnings);
        Assert.Empty(triggerWarnings);

        // EvilHop.Assets.Link.Params containing missing/non-zero IDs is ignored
        var link = new EvilLink
        {
            DestinationAssetId = new AssetId(existingId),
            Params = ImmutableArray.Create<Parameter>(
                new AssetIdParameter(new AssetId(missingId)),
                new AssetIdParameter(new AssetId(0x5600BEEFu)),
                new AssetIdParameter(new AssetId(0u)),
                new AssetIdParameter(new AssetId(0u)))
        };
        var linkWarnings = new List<string>();
        service.VerifyAsset(link, linkWarnings);
        Assert.Empty(linkWarnings);

        // ParticleEmitterAsset.PropId and InlineProperties.ParSysId with missing IDs are ignored
        var pare = new ParticleEmitterAsset
        {
            Id = new AssetId(0x56000011u),
            Name = "IGNORED_PARE",
            PropId = new AssetId(missingId),
            InlineProperties = new ParticleEmitterAsset.Properties
            {
                ParSysId = new AssetId(missingId)
            }
        };
        var pareWarnings = new List<string>();
        service.VerifyAsset(pare, pareWarnings);
        Assert.Empty(pareWarnings);
    }

    [Fact]
    public void DefaultAssetVerificationService_RingControlSounds_RequiresOnlyIndex0()
    {
        const uint existingModelId = 0x57000001u;
        const uint existingSoundId = 0x57000002u;
        const uint missingSoundId = 0x5700DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingModelId, existingSoundId));

        // All 4 sound slots 0 -> exactly 1 warning for Sounds (index 0 only), plus 0 for ModelForRings since populated
        var rcAllZero = new RingControlDynamicAsset { Id = new AssetId(0x57000010u), Name = "RC_ZERO" };
        rcAllZero.Physical.ModelForRings = new AssetId(existingModelId);
        rcAllZero.Physical.Sounds = ImmutableArray.Create(new AssetId(0u), new AssetId(0u), new AssetId(0u), new AssetId(0u));
        var allZeroWarnings = new List<string>();
        service.VerifyAsset(rcAllZero, allZeroWarnings);
        Assert.Single(allZeroWarnings);
        Assert.Contains(nameof(EvilHop.Assets.Physical.IRingControlDynamicAsset.Sounds), allZeroWarnings[0]);
        Assert.Contains("0", allZeroWarnings[0]);

        // Index 0 populated, indices 1-3 zero -> 0 warnings
        var rcIndex0Set = new RingControlDynamicAsset { Id = new AssetId(0x57000011u), Name = "RC_VALID" };
        rcIndex0Set.Physical.ModelForRings = new AssetId(existingModelId);
        rcIndex0Set.Physical.Sounds = ImmutableArray.Create(new AssetId(existingSoundId), new AssetId(0u), new AssetId(0u), new AssetId(0u));
        var index0SetWarnings = new List<string>();
        service.VerifyAsset(rcIndex0Set, index0SetWarnings);
        Assert.Empty(index0SetWarnings);

        // Index 0 populated, index 1 non-zero missing -> 1 missing warning for index 1
        var rcIndex1Missing = new RingControlDynamicAsset { Id = new AssetId(0x57000012u), Name = "RC_MISSING_IDX1" };
        rcIndex1Missing.Physical.ModelForRings = new AssetId(existingModelId);
        rcIndex1Missing.Physical.Sounds = ImmutableArray.Create(new AssetId(existingSoundId), new AssetId(missingSoundId), new AssetId(0u), new AssetId(0u));
        var index1MissingWarnings = new List<string>();
        service.VerifyAsset(rcIndex1Missing, index1MissingWarnings);
        Assert.Single(index1MissingWarnings);
        Assert.Contains($"0x{missingSoundId:X8}", index1MissingWarnings[0]);
    }

    [Fact]
    public void ArchiveTransformer_VerifyArchive_ReportsRequiredZeroEvilHopReferencesAndSkipsTriggerModel()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        int layer = archive.GetOrCreateLayerOfType(LayerType.Default);

        var simp = new SimpleObjectAsset { Id = new AssetId(0x58000001u), Name = "ZERO_SIMP" };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), layer);

        var trigger = new TriggerAsset { Id = new AssetId(0x58000002u), Name = "ZERO_TRIG" };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(trigger, GameVersion.BFBB, Platform.GameCube), layer);

        var portal = new PortalAsset { Id = new AssetId(0x58000003u), Name = "ZERO_PORT" };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(portal, GameVersion.BFBB, Platform.GameCube), layer);

        string report = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
        string[] lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Single(lines, l => l.Contains("ZERO_SIMP") && l.Contains(nameof(IHasModel.ModelId)));
        Assert.DoesNotContain("ZERO_TRIG", report);
        Assert.Single(lines, l => l.Contains("ZERO_PORT") && l.Contains(nameof(PortalAsset.CameraId)));
        Assert.Single(lines, l => l.Contains("ZERO_PORT") && l.Contains(nameof(PortalAsset.MarkerId)));
    }

    [Fact]
    public void PropertyGridAndStateCache_ResolveEvilHopRequiredZeroAndIgnoredReferences_AndPreserveLegacyAssetTRIG()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // SimpleObjectAsset.Physical.ModelId == 0 -> RequiredZero
        var simp = new SimpleObjectAsset { Id = new AssetId(0x59000001u), Name = "PG_SIMP" };
        PropertyDescriptor simpPhysicalProp = TypeDescriptor.GetProperties(simp)[nameof(SimpleObjectAsset.Physical)];
        PropertyDescriptor simpModelProp = AssetReferenceStateCache.ResolveSegmentProperty(simp.Physical, nameof(IHasModel.ModelId), simpPhysicalProp);
        Assert.NotNull(simpModelProp);
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(simpModelProp, new AssetId(0u), [nameof(SimpleObjectAsset.Physical), nameof(IHasModel.ModelId)], [simp]));

        // TriggerAsset.Physical.ModelId == 0 (or missing) -> Normal (IgnoreReferenceDisplay + not required)
        var trigger = new TriggerAsset { Id = new AssetId(0x59000002u), Name = "PG_TRIG" };
        PropertyDescriptor trigPhysicalProp = TypeDescriptor.GetProperties(trigger)[nameof(TriggerAsset.Physical)];
        PropertyDescriptor trigModelProp = AssetReferenceStateCache.ResolveSegmentProperty(trigger.Physical, nameof(EvilHop.Assets.Physical.IEntity.ModelId), trigPhysicalProp);
        Assert.NotNull(trigModelProp);
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(trigModelProp, new AssetId(0u), [nameof(TriggerAsset.Physical), nameof(EvilHop.Assets.Physical.IEntity.ModelId)], [trigger]));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(trigModelProp, new AssetId(0x5900DEADu), [nameof(TriggerAsset.Physical), nameof(EvilHop.Assets.Physical.IEntity.ModelId)], [trigger]));

        // TaskBoxDynamicAsset.TalkBoxId == 0 -> RequiredZero
        var taskBox = new TaskBoxDynamicAsset { Id = new AssetId(0x59000003u), Name = "PG_TASKBOX" };
        PropertyDescriptor talkBoxProp = TypeDescriptor.GetProperties(taskBox)[nameof(TaskBoxDynamicAsset.TalkBoxId)];
        Assert.NotNull(talkBoxProp);
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(talkBoxProp, new AssetId(0u), [nameof(TaskBoxDynamicAsset.TalkBoxId)], [taskBox]));

        // PickupTypesAsset.Entry.TypeHash -> Normal (IgnoreReferenceDisplay), ModelId == 0 -> RequiredZero
        var tpikEntry = new PickupTypesAsset.Entry { TypeHash = new AssetId(0x5900DEADu), ModelId = new AssetId(0u) };
        PropertyDescriptor tpikTypeHashProp = TypeDescriptor.GetProperties(tpikEntry)[nameof(PickupTypesAsset.Entry.TypeHash)];
        PropertyDescriptor tpikModelProp = TypeDescriptor.GetProperties(tpikEntry)[nameof(PickupTypesAsset.Entry.ModelId)];
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(tpikTypeHashProp, tpikEntry.TypeHash, [nameof(PickupTypesAsset.Entry.TypeHash)], [tpikEntry]));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(tpikModelProp, tpikEntry.ModelId, [nameof(PickupTypesAsset.Entry.ModelId)], [tpikEntry]));

        // Legacy AssetTRIG.Model == 0 -> Normal (must never inherit EntityAsset.Model's [ValidReferenceRequired])
        PropertyDescriptor legacyTrigModelProp = TypeDescriptor.GetProperties(typeof(AssetTRIG))[nameof(AssetTRIG.Model)];
        Assert.NotNull(legacyTrigModelProp);
        Assert.False(AssetReferencePropertyGrid.IsValidReferenceRequired(legacyTrigModelProp, legacyTrigModelProp.Attributes));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(legacyTrigModelProp, new AssetID(0u), [nameof(AssetTRIG.Model)], []));

        // AssetReferenceStateCache matches ResolveReferenceState
        var cache = new AssetReferenceStateCache((id, required) =>
            required && id == 0 ? AssetReferencePropertyGrid.ReferenceState.RequiredZero :
            id == 0x5900DEADu ? AssetReferencePropertyGrid.ReferenceState.NotLoaded :
            AssetReferencePropertyGrid.ReferenceState.Normal);

        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            cache.GetOrResolveSingleValue(simpModelProp, [nameof(SimpleObjectAsset.Physical), nameof(IHasModel.ModelId)], new AssetId(0u)));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolveSingleValue(trigModelProp, [nameof(TriggerAsset.Physical), nameof(EvilHop.Assets.Physical.IEntity.ModelId)], new AssetId(0u)));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            cache.GetOrResolveSingleValue(talkBoxProp, [nameof(TaskBoxDynamicAsset.TalkBoxId)], new AssetId(0u)));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolveSingleValue(tpikTypeHashProp, [nameof(PickupTypesAsset.Entry.TypeHash)], new AssetId(0x5900DEADu)));
    }

    [Fact]
    public void GetOverlayTargetType_UnwrapsSingleAndNestedDynamicProperty_AndHandlesNullAndNonOverlay()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Assert.Null(AssetTypeDescriptionProvider.GetOverlayTargetType(null));

        // Non-overlay descriptor wrapped in single and nested DynamicProperty -> null
        var plain = new UnregisteredPlainSample { RefId = new AssetId(0u) };
        DynamicTypeDescriptor wrappedPlain = DynamicTypeDescriptor.Create(plain);
        PropertyDescriptor singlePlainProp = TypeDescriptor.GetProperties(wrappedPlain)[nameof(UnregisteredPlainSample.RefId)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(singlePlainProp);
        Assert.Null(AssetTypeDescriptionProvider.GetOverlayTargetType(singlePlainProp));

        var nestedPlainProp = new DynamicTypeDescriptor.DynamicProperty(wrappedPlain, singlePlainProp);
        Assert.Null(AssetTypeDescriptionProvider.GetOverlayTargetType(nestedPlainProp));

        // Single and multi-layer DynamicProperty wrapping MetadataOverlayPropertyDescriptor -> overlay.TargetType
        var taskBox = new TaskBoxDynamicAsset { Id = new AssetId(0x59000101u), Name = "WRAP_TASKBOX" };
        DynamicTypeDescriptor wrappedTaskBox = DynamicTypeDescriptor.Create(taskBox);
        PropertyDescriptor singleWrappedTalkBox = TypeDescriptor.GetProperties(wrappedTaskBox)[nameof(TaskBoxDynamicAsset.TalkBoxId)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(singleWrappedTalkBox);
        Assert.Equal(typeof(TaskBoxDynamicAsset), AssetTypeDescriptionProvider.GetOverlayTargetType(singleWrappedTalkBox));

        var doubleWrappedTalkBox = new DynamicTypeDescriptor.DynamicProperty(wrappedTaskBox, singleWrappedTalkBox);
        var tripleWrappedTalkBox = new DynamicTypeDescriptor.DynamicProperty(wrappedTaskBox, doubleWrappedTalkBox);
        Assert.Equal(typeof(TaskBoxDynamicAsset), AssetTypeDescriptionProvider.GetOverlayTargetType(doubleWrappedTalkBox));
        Assert.Equal(typeof(TaskBoxDynamicAsset), AssetTypeDescriptionProvider.GetOverlayTargetType(tripleWrappedTalkBox));

        // Real EvilHop TriggerAsset vs SimpleObjectAsset wrapped with DynamicTypeDescriptor.Create
        var trigger = new TriggerAsset { Id = new AssetId(0x59000102u), Name = "WRAP_TRIG" };
        DynamicTypeDescriptor wrappedTrigger = DynamicTypeDescriptor.Create(trigger);
        PropertyDescriptor wrappedTrigPhysical = TypeDescriptor.GetProperties(wrappedTrigger)[nameof(TriggerAsset.Physical)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedTrigPhysical);
        Assert.Equal(typeof(TriggerAsset), AssetTypeDescriptionProvider.GetOverlayTargetType(wrappedTrigPhysical));

        var simp = new SimpleObjectAsset { Id = new AssetId(0x59000103u), Name = "WRAP_SIMP" };
        DynamicTypeDescriptor wrappedSimp = DynamicTypeDescriptor.Create(simp);
        PropertyDescriptor wrappedSimpPhysical = TypeDescriptor.GetProperties(wrappedSimp)[nameof(SimpleObjectAsset.Physical)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedSimpPhysical);
        Assert.Equal(typeof(SimpleObjectAsset), AssetTypeDescriptionProvider.GetOverlayTargetType(wrappedSimpPhysical));
    }

    [Fact]
    public void DynamicTypeDescriptorWrappedAssets_IsolateRequiredReferenceCacheAcrossSiblingsInBothOrders_AndPreserveLegacyAssetTRIG()
    {
        AssetMetadataRegistration.EnsureRegistered();

        AssetMetadataRegistration.RegisterProviderForType(typeof(RequiredModelSiblingOrderA));
        AssetMetadataRegistration.RegisterProviderForType(typeof(OptionalIgnoredModelSiblingOrderA));
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(OptionalIgnoredModelSiblingOrderA),
            nameof(IHasModel.ModelId),
            isValidReferenceRequired: false,
            ignoreReferenceDisplay: true);

        AssetMetadataRegistration.RegisterProviderForType(typeof(RequiredModelSiblingOrderB));
        AssetMetadataRegistration.RegisterProviderForType(typeof(OptionalIgnoredModelSiblingOrderB));
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(OptionalIgnoredModelSiblingOrderB),
            nameof(IHasModel.ModelId),
            isValidReferenceRequired: false,
            ignoreReferenceDisplay: true);

        // Order A: evaluate required sibling first, then optional/ignored sibling (shared ComponentType = SiblingModelBaseOrderA)
        var reqA = new RequiredModelSiblingOrderA { ModelId = new AssetId(0u) };
        var optA = new OptionalIgnoredModelSiblingOrderA { ModelId = new AssetId(0u) };
        PropertyDescriptor reqAProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(reqA))[nameof(IHasModel.ModelId)];
        PropertyDescriptor optAProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(optA))[nameof(IHasModel.ModelId)];

        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(reqAProp);
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(optAProp);
        Assert.Equal(typeof(SiblingModelBaseOrderA), reqAProp.ComponentType);
        Assert.Equal(typeof(SiblingModelBaseOrderA), optAProp.ComponentType);
        Assert.Equal(typeof(RequiredModelSiblingOrderA), AssetTypeDescriptionProvider.GetOverlayTargetType(reqAProp));
        Assert.Equal(typeof(OptionalIgnoredModelSiblingOrderA), AssetTypeDescriptionProvider.GetOverlayTargetType(optAProp));

        Assert.True(AssetReferencePropertyGrid.IsValidReferenceRequired(reqAProp, reqAProp.Attributes));
        Assert.False(AssetReferencePropertyGrid.IsValidReferenceRequired(optAProp, optAProp.Attributes));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(reqAProp));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(optAProp));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(reqAProp));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(optAProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(reqAProp, new AssetId(0u), [nameof(IHasModel.ModelId)], [reqA]));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(optAProp, new AssetId(0u), [nameof(IHasModel.ModelId)], [optA]));

        // Order B: evaluate optional/ignored sibling first, then required sibling (shared ComponentType = SiblingModelBaseOrderB)
        var optB = new OptionalIgnoredModelSiblingOrderB { ModelId = new AssetId(0u) };
        var reqB = new RequiredModelSiblingOrderB { ModelId = new AssetId(0u) };
        PropertyDescriptor optBProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(optB))[nameof(IHasModel.ModelId)];
        PropertyDescriptor reqBProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(reqB))[nameof(IHasModel.ModelId)];

        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(optBProp);
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(reqBProp);
        Assert.Equal(typeof(SiblingModelBaseOrderB), optBProp.ComponentType);
        Assert.Equal(typeof(SiblingModelBaseOrderB), reqBProp.ComponentType);
        Assert.Equal(typeof(OptionalIgnoredModelSiblingOrderB), AssetTypeDescriptionProvider.GetOverlayTargetType(optBProp));
        Assert.Equal(typeof(RequiredModelSiblingOrderB), AssetTypeDescriptionProvider.GetOverlayTargetType(reqBProp));

        Assert.False(AssetReferencePropertyGrid.IsValidReferenceRequired(optBProp, optBProp.Attributes));
        Assert.True(AssetReferencePropertyGrid.IsValidReferenceRequired(reqBProp, reqBProp.Attributes));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(optBProp));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(reqBProp));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(optBProp));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(reqBProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(optBProp, new AssetId(0u), [nameof(IHasModel.ModelId)], [optB]));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(reqBProp, new AssetId(0u), [nameof(IHasModel.ModelId)], [reqB]));

        // Wrapped top-level EvilHop assets: required and ignored rules via AssetReferenceMetadataResolver and PropertyGrid
        var taskBox = new TaskBoxDynamicAsset { Id = new AssetId(0x59000201u), Name = "WRAP_PG_TASKBOX" };
        PropertyDescriptor wrappedTalkBoxProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(taskBox))[nameof(TaskBoxDynamicAsset.TalkBoxId)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedTalkBoxProp);
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(wrappedTalkBoxProp));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(wrappedTalkBoxProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(wrappedTalkBoxProp, new AssetId(0u), [nameof(TaskBoxDynamicAsset.TalkBoxId)], [taskBox]));

        var tpikEntry = new PickupTypesAsset.Entry { TypeHash = new AssetId(0x5900DEADu), ModelId = new AssetId(0u) };
        DynamicTypeDescriptor wrappedTpikEntry = DynamicTypeDescriptor.Create(tpikEntry);
        PropertyDescriptor wrappedTypeHashProp = TypeDescriptor.GetProperties(wrappedTpikEntry)[nameof(PickupTypesAsset.Entry.TypeHash)];
        PropertyDescriptor wrappedModelProp = TypeDescriptor.GetProperties(wrappedTpikEntry)[nameof(PickupTypesAsset.Entry.ModelId)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedTypeHashProp);
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedModelProp);
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(wrappedTypeHashProp));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(wrappedTypeHashProp));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(wrappedModelProp));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(wrappedModelProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(wrappedTypeHashProp, tpikEntry.TypeHash, [nameof(PickupTypesAsset.Entry.TypeHash)], [tpikEntry]));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            AssetReferencePropertyGrid.ResolveReferenceState(wrappedModelProp, tpikEntry.ModelId, [nameof(PickupTypesAsset.Entry.ModelId)], [tpikEntry]));

        // Preserved legacy AssetTRIG.Model behavior when wrapped with DynamicTypeDescriptor.Create
        var legacyTrig = new AssetTRIG("WRAP_LEGACY_TRIG", new SharpDX.Vector3(), AssetTemplate.Box_Trigger);
        PropertyDescriptor wrappedLegacyTrigModelProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(legacyTrig))[nameof(AssetTRIG.Model)];
        Assert.IsType<DynamicTypeDescriptor.DynamicProperty>(wrappedLegacyTrigModelProp);
        Assert.Equal(typeof(AssetTRIG), AssetTypeDescriptionProvider.GetOverlayTargetType(wrappedLegacyTrigModelProp));
        Assert.False(AssetReferencePropertyGrid.IsValidReferenceRequired(wrappedLegacyTrigModelProp, wrappedLegacyTrigModelProp.Attributes));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(wrappedLegacyTrigModelProp));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(wrappedLegacyTrigModelProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(wrappedLegacyTrigModelProp, new AssetID(0u), [nameof(AssetTRIG.Model)], [legacyTrig]));
    }

    [Fact]
    public void RequiredReferenceCacheAndStateCache_InvalidateWhenRegistryVersionChanges()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.RegisterProviderForType(typeof(DynamicMetadataSample));

        var cache = new AssetReferenceStateCache((id, required) =>
            required && id == 0
                ? AssetReferencePropertyGrid.ReferenceState.RequiredZero
                : AssetReferencePropertyGrid.ReferenceState.Normal);

        // Initially optional
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(DynamicMetadataSample),
            nameof(DynamicMetadataSample.RefId),
            isValidReferenceRequired: false);

        PropertyDescriptor propBefore = TypeDescriptor.GetProperties(typeof(DynamicMetadataSample))[nameof(DynamicMetadataSample.RefId)];
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            cache.GetOrResolveSingleValue(propBefore, [nameof(DynamicMetadataSample.RefId)], new AssetId(0u), out bool hit1));
        Assert.False(hit1);

        // Flip to required -> bumps AssetMetadataRegistry.Default.Version and invalidates both caches
        AssetMetadataRegistry.Default.RegisterPropertyReferenceRules(
            typeof(DynamicMetadataSample),
            nameof(DynamicMetadataSample.RefId),
            isValidReferenceRequired: true);

        PropertyDescriptor propAfter = TypeDescriptor.GetProperties(typeof(DynamicMetadataSample))[nameof(DynamicMetadataSample.RefId)];
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.RequiredZero,
            cache.GetOrResolveSingleValue(propAfter, [nameof(DynamicMetadataSample.RefId)], new AssetId(0u), out bool hit2));
        Assert.False(hit2);
    }

    [Fact]
    public void OptionalModelWave3Dynamics_AllowEmptyModelId_WithoutWeakeningRequiredModelAssets()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingId = 0x5A000001u;
        const uint missingId = 0x5A00DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        EvilHop.Assets.Asset[] optionalModelAssets =
        [
            new FreezableObjectDynamicAsset { Id = new AssetId(0x5A000010u), Name = "FREEZABLE_NO_MODEL" },
            new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x5A000011u), Name = "LEVER_NO_MODEL" },
            new ContextObjectSpringboardDynamicAsset { Id = new AssetId(0x5A000012u), Name = "SPRINGBOARD_NO_MODEL" }
        ];

        Assert.IsAssignableFrom<IHasModel>(optionalModelAssets[0]);
        Assert.IsAssignableFrom<IHasModel>(optionalModelAssets[1]);

        foreach (EvilHop.Assets.Asset asset in optionalModelAssets)
        {
            // Empty ModelId (0) produces no verification warning
            var zeroWarnings = new List<string>();
            service.VerifyAsset(asset, zeroWarnings);
            Assert.Empty(zeroWarnings);

            // PropertyGrid reference state for Physical.ModelId == 0 is Normal (not RequiredZero)
            PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(asset)["Physical"];
            Assert.NotNull(physicalProp);
            object physicalObj = physicalProp.GetValue(asset);
            PropertyDescriptor modelProp = AssetReferenceStateCache.ResolveSegmentProperty(physicalObj, nameof(IHasModel.ModelId), physicalProp);
            Assert.NotNull(modelProp);
            Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(modelProp));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(modelProp, new AssetId(0u), ["Physical", nameof(IHasModel.ModelId)], [asset]));

            // Non-zero missing ModelId still produces a verification warning
            switch (asset)
            {
                case FreezableObjectDynamicAsset f: f.Physical.ModelId = new AssetId(missingId); break;
                case InteractionSwitchLeverDynamicAsset l: l.Physical.ModelId = new AssetId(missingId); break;
                case ContextObjectSpringboardDynamicAsset s: s.Physical.ModelId = new AssetId(missingId); break;
            }

            var missingWarnings = new List<string>();
            service.VerifyAsset(asset, missingWarnings);
            Assert.Single(missingWarnings, w => w.Contains(nameof(IHasModel.ModelId)) && w.Contains($"0x{missingId:X8}"));
        }

        // Required-model IHasModel types must still require non-zero ModelId
        EvilHop.Assets.Asset[] requiredModelAssets =
        [
            new SimpleObjectAsset { Id = new AssetId(0x5A000020u), Name = "REQ_SIMP" },
            new EnemySBStandardDynamicAsset { Id = new AssetId(0x5A000021u), Name = "REQ_ENEMY_SB" },
            new EnemyIN2BomberDynamicAsset { Id = new AssetId(0x5A000022u), Name = "REQ_ENEMY_IN2" },
            new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x5A000023u), Name = "REQ_ENEMY_RATS" }
        ];

        foreach (EvilHop.Assets.Asset asset in requiredModelAssets)
        {
            var warnings = new List<string>();
            service.VerifyAsset(asset, warnings);
            Assert.Single(warnings, w => w.Contains(nameof(IHasModel.ModelId)) && w.Contains("0"));

            PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(asset)["Physical"];
            Assert.NotNull(physicalProp);
            PropertyDescriptor modelProp = AssetReferenceStateCache.ResolveSegmentProperty(physicalProp.GetValue(asset), nameof(IHasModel.ModelId), physicalProp);
            Assert.NotNull(modelProp);
            Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(modelProp));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                AssetReferencePropertyGrid.ResolveReferenceState(modelProp, new AssetId(0u), ["Physical", nameof(IHasModel.ModelId)], [asset]));
        }
    }

    private sealed class StubAssetEditorService : IAssetEditorService
    {
        public List<uint> OpenedIds { get; } = new();
        public void OpenAssetEditor(uint assetID) => OpenedIds.Add(assetID);
    }

    private sealed class NamedStubArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, string> names;

        public NamedStubArchiveContext(Dictionary<uint, string> names)
        {
            this.names = names;
        }

        public bool AssetExists(uint assetID) => names.ContainsKey(assetID);
        public string GetAssetName(uint assetID) => names.TryGetValue(assetID, out string name) ? name : $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => names.ContainsKey(assetID);
    }

    private sealed class StubServiceProvider : IServiceProvider
    {
        private readonly IAssetEditorService editorService;

        public StubServiceProvider(IAssetEditorService editorService)
        {
            this.editorService = editorService;
        }

        public object GetService(Type serviceType) =>
            serviceType == typeof(IAssetEditorService) ? editorService : null;
    }

    [Fact]
    public void PropertyMetadataOverride_MergePreservesIsAssetReference_AndPayloadDescriptorIsNotAssetReference()
    {
        var mergedKeep = PropertyMetadataOverride.MergePropertyOverrides(
            new PropertyMetadataOverride { IsAssetReference = true, TypeConverterType = typeof(UInt32AssetIdHexTypeConverter) },
            new PropertyMetadataOverride { Description = "Updated" });
        Assert.True(mergedKeep.IsAssetReference);
        Assert.Equal(typeof(UInt32AssetIdHexTypeConverter), mergedKeep.TypeConverterType);
        Assert.Equal("Updated", mergedKeep.Description);

        var mergedOverride = PropertyMetadataOverride.MergePropertyOverrides(
            new PropertyMetadataOverride { IsAssetReference = true },
            new PropertyMetadataOverride { IsAssetReference = false });
        Assert.False(mergedOverride.IsAssetReference);

        var payloadProp = new PayloadDataPropertyDescriptor();
        Assert.False(AssetReferenceMetadataResolver.IsAssetReference(payloadProp));
        Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(payloadProp));
    }

    [Fact]
    public void UInt32AssetIdHexTypeConverter_FormatsAndParsesHexClipboardAndAssetName()
    {
        const uint namedId = 0x5B001234u;
        const uint unknownId = 0x5B009999u;
        var converter = new UInt32AssetIdHexTypeConverter();

        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.True(converter.CanConvertTo(typeof(uint)));

        IArchiveContext previousContext = AssetServices.ArchiveContext;
        bool previousLegacy = HexUIntTypeConverter.Legacy;
        try
        {
            HexUIntTypeConverter.Legacy = false;
            AssetServices.ArchiveContext = new NamedStubArchiveContext(new Dictionary<uint, string>
            {
                [namedId] = "LEVER_ANIM_01"
            });

            Assert.Equal("LEVER_ANIM_01", converter.ConvertToString(namedId));
            Assert.Equal($"0x{unknownId:X8}", converter.ConvertToString(unknownId));

            // Hex input -> boxed uint
            object fromHex = converter.ConvertFromString($"0x{unknownId:X8}");
            Assert.IsType<uint>(fromHex);
            Assert.Equal(unknownId, (uint)fromHex);

            // Clipboard JSON input -> boxed uint
            string clipboardJson = $"[{{\"AHDR\":{{\"assetID\":{namedId}}}}}]";
            object fromClipboard = converter.ConvertFromString(clipboardJson);
            Assert.IsType<uint>(fromClipboard);
            Assert.Equal(namedId, (uint)fromClipboard);

            // Asset name input -> BKDR hash uint
            const string assetName = "SWITCH_ON_ANIM";
            object fromName = converter.ConvertFromString(assetName);
            Assert.IsType<uint>(fromName);
            Assert.Equal((uint)new AssetID(assetName), (uint)fromName);

            // ConvertTo uint from AssetID and AssetId
            Assert.Equal(namedId, converter.ConvertTo(new AssetID(namedId), typeof(uint)));
            Assert.Equal(namedId, converter.ConvertTo(new AssetId(namedId), typeof(uint)));

            // Legacy mode formatting and parsing
            HexUIntTypeConverter.Legacy = true;
            Assert.Equal($"{unknownId:X8}", converter.ConvertToString(unknownId));
            object fromLegacyHex = converter.ConvertFromString($"{unknownId:X8}");
            Assert.IsType<uint>(fromLegacyHex);
            Assert.Equal(unknownId, (uint)fromLegacyHex);
        }
        finally
        {
            HexUIntTypeConverter.Legacy = previousLegacy;
            AssetServices.ArchiveContext = previousContext;
        }
    }

    [Fact]
    public void AssetIDEditor_EditValue_UnwrapsUInt32AndOpensEditorOnlyWhenNonZero()
    {
        var editorService = new StubAssetEditorService();
        var provider = new StubServiceProvider(editorService);
        var editor = new AssetIDEditor();

        const uint targetId = 0x5C001234u;
        object nonZeroResult = editor.EditValue(null, provider, targetId);
        Assert.Equal(targetId, nonZeroResult);
        Assert.Equal([targetId], editorService.OpenedIds);

        object zeroResult = editor.EditValue(null, provider, 0u);
        Assert.Equal(0u, zeroResult);
        Assert.Single(editorService.OpenedIds);
    }

    [Fact]
    public void Wave3UInt32Fields_ExposeExpectedConvertersEditorsAndMetadata_AndLeaveOrdinaryUInt32Untouched()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // InteractionSwitchLeverDynamicAsset: 4 animation reference fields + ordinary InitiallyOn control
        var lever = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x5D000001u), Name = "META_LEVER" };
        PropertyDescriptor leverPhysical = TypeDescriptor.GetProperties(lever)[nameof(InteractionSwitchLeverDynamicAsset.Physical)];
        Assert.NotNull(leverPhysical);

        string[] leverAnimFields =
        [
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OffIdleAnimation),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OnIdleAnimation),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOffAnimation),
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOnAnimation)
        ];

        foreach (string fieldName in leverAnimFields)
        {
            PropertyDescriptor prop = AssetReferenceStateCache.ResolveSegmentProperty(lever.Physical, fieldName, leverPhysical);
            Assert.NotNull(prop);
            Assert.IsType<UInt32AssetIdHexTypeConverter>(prop.Converter);
            Assert.IsType<AssetIDEditor>(prop.GetEditor(typeof(UITypeEditor)));
            Assert.True(AssetReferenceMetadataResolver.IsAssetReference(prop));
            Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(prop));
            Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(prop));
            Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(prop));
        }

        PropertyDescriptor initiallyOnProp = AssetReferenceStateCache.ResolveSegmentProperty(
            lever.Physical,
            nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.InitiallyOn),
            leverPhysical);
        Assert.NotNull(initiallyOnProp);
        Assert.IsNotType<UInt32AssetIdHexTypeConverter>(initiallyOnProp.Converter);
        Assert.Null(initiallyOnProp.GetEditor(typeof(UITypeEditor)));
        Assert.False(AssetReferenceMetadataResolver.IsAssetReference(initiallyOnProp));
        Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(initiallyOnProp));

        // EnemyRATSDynamicAsset & EnemyRATSSwarmDynamicAsset (inherited interface): NPCPerception + ordinary flags control
        var rats = new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x5D000002u), Name = "META_RATS" };
        PropertyDescriptor ratsPhysical = TypeDescriptor.GetProperties(rats)[nameof(EnemyRATSDynamicAsset.Physical)];
        PropertyDescriptor ratsPerception = AssetReferenceStateCache.ResolveSegmentProperty(
            rats.Physical,
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception),
            ratsPhysical);
        Assert.NotNull(ratsPerception);
        Assert.IsType<UInt32AssetIdHexTypeConverter>(ratsPerception.Converter);
        Assert.IsType<AssetIDEditor>(ratsPerception.GetEditor(typeof(UITypeEditor)));
        Assert.True(AssetReferenceMetadataResolver.IsAssetReference(ratsPerception));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(ratsPerception));
        Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(ratsPerception));

        PropertyDescriptor ratsFlags = AssetReferenceStateCache.ResolveSegmentProperty(
            rats.Physical,
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCFlags),
            ratsPhysical);
        Assert.NotNull(ratsFlags);
        Assert.IsNotType<UInt32AssetIdHexTypeConverter>(ratsFlags.Converter);
        Assert.Null(ratsFlags.GetEditor(typeof(UITypeEditor)));
        Assert.False(AssetReferenceMetadataResolver.IsAssetReference(ratsFlags));
        Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(ratsFlags));

        var swarm = new EnemyRATSSwarmBugDynamicAsset { Id = new AssetId(0x5D000003u), Name = "META_SWARM" };
        PropertyDescriptor swarmPhysical = TypeDescriptor.GetProperties(swarm)[nameof(EnemyRATSSwarmDynamicAsset.Physical)];
        PropertyDescriptor swarmPerception = AssetReferenceStateCache.ResolveSegmentProperty(
            swarm.Physical,
            nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception),
            swarmPhysical);
        Assert.NotNull(swarmPerception);
        Assert.IsType<UInt32AssetIdHexTypeConverter>(swarmPerception.Converter);
        Assert.IsType<AssetIDEditor>(swarmPerception.GetEditor(typeof(UITypeEditor)));
        Assert.True(AssetReferenceMetadataResolver.IsAssetReference(swarmPerception));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(swarmPerception));
        Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(swarmPerception));

        PropertyDescriptor swarmFlags = AssetReferenceStateCache.ResolveSegmentProperty(
            swarm.Physical,
            nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.SwarmFlags),
            swarmPhysical);
        Assert.NotNull(swarmFlags);
        Assert.IsNotType<UInt32AssetIdHexTypeConverter>(swarmFlags.Converter);
        Assert.Null(swarmFlags.GetEditor(typeof(UITypeEditor)));
        Assert.False(AssetReferenceMetadataResolver.IsAssetReference(swarmFlags));
        Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(swarmFlags));

        // INPickupDynamicAsset.Physical.TypeHash: hex converter + IgnoreReferenceDisplay, no AssetIDEditor, not an asset reference
        var pickup = new INPickupDynamicAsset { Id = new AssetId(0x5D000004u), Name = "META_PICKUP" };
        PropertyDescriptor pickupPhysical = TypeDescriptor.GetProperties(pickup)[nameof(INPickupDynamicAsset.Physical)];
        PropertyDescriptor typeHashProp = AssetReferenceStateCache.ResolveSegmentProperty(
            pickup.Physical,
            nameof(EvilHop.Assets.Physical.IINPickupDynamicAsset.TypeHash),
            pickupPhysical);
        Assert.NotNull(typeHashProp);
        Assert.IsType<UInt32AssetIdHexTypeConverter>(typeHashProp.Converter);
        Assert.Null(typeHashProp.GetEditor(typeof(UITypeEditor)));
        Assert.False(AssetReferenceMetadataResolver.IsAssetReference(typeHashProp));
        Assert.True(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(typeHashProp));
        Assert.NotNull(typeHashProp.Attributes[typeof(IgnoreReferenceDisplayAttribute)]);
        Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(typeHashProp));
    }

    [Fact]
    public void AssetHost_TraversalHierarchyAndReplacement_CoverWave3UInt32ReferencesAndIgnoreTypeHashAndOrdinaryUInt32()
    {
        const uint offIdle = 0x5E000010u;
        const uint onIdle = 0x5E000011u;
        const uint switchOff = 0x5E000012u;
        const uint switchOn = 0x5E000013u;
        const uint ratsPerceptionId = 0x5E000020u;
        const uint ratsOrdinaryFlag = 0x5E000021u;
        const uint swarmPerceptionId = 0x5E000030u;
        const uint swarmOrdinaryFlag = 0x5E000031u;
        const uint pickupTypeHash = 0x5E000040u;

        // InteractionSwitchLeverDynamicAsset
        var lever = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x5E000001u), Name = "TRAV_LEVER" };
        lever.Physical.OffIdleAnimation = offIdle;
        lever.Physical.OnIdleAnimation = onIdle;
        lever.Physical.SwitchOffAnimation = switchOff;
        lever.Physical.SwitchOnAnimation = switchOn;
        AssetHost leverHost = AssetHost.FromEvilHop(lever, GameVersion.Incredibles, Platform.GameCube);

        Assert.True(leverHost.HasReference(offIdle));
        Assert.True(leverHost.HasReference(onIdle));
        Assert.True(leverHost.HasReference(switchOff));
        Assert.True(leverHost.HasReference(switchOn));

        List<uint> leverHierarchy = leverHost.GetHierarchy();
        Assert.Contains(offIdle, leverHierarchy);
        Assert.Contains(onIdle, leverHierarchy);
        Assert.Contains(switchOff, leverHierarchy);
        Assert.Contains(switchOn, leverHierarchy);

        Assert.True(leverHost.ReplaceReferences(offIdle, 0x5E100010u));
        Assert.True(leverHost.ReplaceReferences(onIdle, 0x5E100011u));
        Assert.True(leverHost.ReplaceReferences(switchOff, 0x5E100012u));
        Assert.True(leverHost.ReplaceReferences(switchOn, 0x5E100013u));

        Assert.Equal(0x5E100010u, lever.Physical.OffIdleAnimation);
        Assert.Equal(0x5E100011u, lever.Physical.OnIdleAnimation);
        Assert.Equal(0x5E100012u, lever.Physical.SwitchOffAnimation);
        Assert.Equal(0x5E100013u, lever.Physical.SwitchOnAnimation);

        // EnemyRATSDynamicAsset
        var rats = new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x5E000002u), Name = "TRAV_RATS" };
        rats.Physical.NPCPerception = ratsPerceptionId;
        rats.Physical.NPCFlags = ratsOrdinaryFlag;
        AssetHost ratsHost = AssetHost.FromEvilHop(rats, GameVersion.Ratatouille, Platform.GameCube);

        Assert.True(ratsHost.HasReference(ratsPerceptionId));
        Assert.False(ratsHost.HasReference(ratsOrdinaryFlag));
        List<uint> ratsHierarchy = ratsHost.GetHierarchy();
        Assert.Contains(ratsPerceptionId, ratsHierarchy);
        Assert.DoesNotContain(ratsOrdinaryFlag, ratsHierarchy);
        Assert.True(ratsHost.ReplaceReferences(ratsPerceptionId, 0x5E100020u));
        Assert.False(ratsHost.ReplaceReferences(ratsOrdinaryFlag, 0x5E100021u));
        Assert.Equal(0x5E100020u, rats.Physical.NPCPerception);
        Assert.Equal(ratsOrdinaryFlag, rats.Physical.NPCFlags);

        // EnemyRATSSwarmDynamicAsset (inherits IEnemyRATSDynamicAsset.NPCPerception)
        var swarm = new EnemyRATSSwarmBugDynamicAsset { Id = new AssetId(0x5E000003u), Name = "TRAV_SWARM" };
        swarm.Physical.NPCPerception = swarmPerceptionId;
        swarm.Physical.SwarmFlags = swarmOrdinaryFlag;
        AssetHost swarmHost = AssetHost.FromEvilHop(swarm, GameVersion.Ratatouille, Platform.GameCube);

        Assert.True(swarmHost.HasReference(swarmPerceptionId));
        Assert.False(swarmHost.HasReference(swarmOrdinaryFlag));
        List<uint> swarmHierarchy = swarmHost.GetHierarchy();
        Assert.Contains(swarmPerceptionId, swarmHierarchy);
        Assert.DoesNotContain(swarmOrdinaryFlag, swarmHierarchy);
        Assert.True(swarmHost.ReplaceReferences(swarmPerceptionId, 0x5E100030u));
        Assert.False(swarmHost.ReplaceReferences(swarmOrdinaryFlag, 0x5E100031u));
        Assert.Equal(0x5E100030u, swarm.Physical.NPCPerception);
        Assert.Equal(swarmOrdinaryFlag, swarm.Physical.SwarmFlags);

        // INPickupDynamicAsset.Physical.TypeHash (negative control: hex display only, not an archive reference)
        var pickup = new INPickupDynamicAsset { Id = new AssetId(0x5E000004u), Name = "TRAV_PICKUP" };
        pickup.Physical.TypeHash = pickupTypeHash;
        AssetHost pickupHost = AssetHost.FromEvilHop(pickup, GameVersion.Incredibles, Platform.GameCube);

        Assert.False(pickupHost.HasReference(pickupTypeHash));
        Assert.DoesNotContain(pickupTypeHash, pickupHost.GetHierarchy());
        Assert.False(pickupHost.ReplaceReferences(pickupTypeHash, 0x5E100040u));
        Assert.Equal(pickupTypeHash, pickup.Physical.TypeHash);
    }

    [Fact]
    public void DefaultAssetVerificationService_VerifiesWave3UInt32ReferencesAndIgnoresZeroTypeHashAndOrdinaryUInt32()
    {
        const uint existingModelId = 0x5F000001u;
        const uint missingOffIdle = 0x5F00DEADu;
        const uint missingOnIdle = 0x5F00DEAEu;
        const uint missingSwitchOff = 0x5F00DEAFu;
        const uint missingSwitchOn = 0x5F00DEB0u;
        const uint missingRatsPerception = 0x5F00DEB1u;
        const uint missingSwarmPerception = 0x5F00DEB2u;

        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingModelId));

        // InteractionSwitchLeverDynamicAsset: all zero -> 0 warnings
        var leverZero = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x5F000010u), Name = "VER_LEVER_ZERO" };
        var leverZeroWarnings = new List<string>();
        service.VerifyAsset(leverZero, leverZeroWarnings);
        Assert.Empty(leverZeroWarnings);

        // InteractionSwitchLeverDynamicAsset: 4 missing animation IDs -> 4 warnings
        var leverMissing = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x5F000011u), Name = "VER_LEVER_MISSING" };
        leverMissing.Physical.OffIdleAnimation = missingOffIdle;
        leverMissing.Physical.OnIdleAnimation = missingOnIdle;
        leverMissing.Physical.SwitchOffAnimation = missingSwitchOff;
        leverMissing.Physical.SwitchOnAnimation = missingSwitchOn;
        var leverMissingWarnings = new List<string>();
        service.VerifyAsset(leverMissing, leverMissingWarnings);
        Assert.Equal(4, leverMissingWarnings.Count);
        Assert.Single(leverMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OffIdleAnimation)) && w.Contains($"0x{missingOffIdle:X8}"));
        Assert.Single(leverMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OnIdleAnimation)) && w.Contains($"0x{missingOnIdle:X8}"));
        Assert.Single(leverMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOffAnimation)) && w.Contains($"0x{missingSwitchOff:X8}"));
        Assert.Single(leverMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOnAnimation)) && w.Contains($"0x{missingSwitchOn:X8}"));

        // EnemyRATSDynamicAsset: NPCPerception == 0 -> 0 warnings (with valid ModelId), missing -> 1 warning, NPCFlags ignored
        var rats = new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x5F000012u), Name = "VER_RATS" };
        rats.Physical.ModelId = new AssetId(existingModelId);
        rats.Physical.NPCFlags = 0x5F00BEEFu;
        var ratsZeroWarnings = new List<string>();
        service.VerifyAsset(rats, ratsZeroWarnings);
        Assert.Empty(ratsZeroWarnings);

        rats.Physical.NPCPerception = missingRatsPerception;
        var ratsMissingWarnings = new List<string>();
        service.VerifyAsset(rats, ratsMissingWarnings);
        Assert.Single(ratsMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception)) && w.Contains($"0x{missingRatsPerception:X8}"));

        // EnemyRATSSwarmDynamicAsset: inherited NPCPerception == 0 -> 0 warnings, missing -> 1 warning, SwarmFlags ignored
        var swarm = new EnemyRATSSwarmBugDynamicAsset { Id = new AssetId(0x5F000013u), Name = "VER_SWARM" };
        swarm.Physical.ModelId = new AssetId(existingModelId);
        swarm.Physical.SwarmFlags = 0x5F00BEEFu;
        var swarmZeroWarnings = new List<string>();
        service.VerifyAsset(swarm, swarmZeroWarnings);
        Assert.Empty(swarmZeroWarnings);

        swarm.Physical.NPCPerception = missingSwarmPerception;
        var swarmMissingWarnings = new List<string>();
        service.VerifyAsset(swarm, swarmMissingWarnings);
        Assert.Single(swarmMissingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception)) && w.Contains($"0x{missingSwarmPerception:X8}"));

        // INPickupDynamicAsset.Physical.TypeHash: non-zero non-existent hash -> 0 warnings
        var pickup = new INPickupDynamicAsset { Id = new AssetId(0x5F000014u), Name = "VER_PICKUP" };
        pickup.Physical.TypeHash = 0x5F00DEADu;
        var pickupWarnings = new List<string>();
        service.VerifyAsset(pickup, pickupWarnings);
        Assert.Empty(pickupWarnings);
    }

    [Fact]
    public void PropertyGridAndStateCache_ResolveWave3UInt32ReferenceStates_ForSingleMultiSelectAndWrappedObjects()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint missingId = 0x6000DEADu;
        const uint existingId = 0x60000001u;

        IArchiveContext previousContext = AssetServices.ArchiveContext;
        try
        {
            AssetServices.ArchiveContext = new StubArchiveContext(existingId);

            var cache = new AssetReferenceStateCache((id, required) =>
                required && id == 0 ? AssetReferencePropertyGrid.ReferenceState.RequiredZero :
                id != 0 && id != existingId ? AssetReferencePropertyGrid.ReferenceState.NotLoaded :
                AssetReferencePropertyGrid.ReferenceState.Normal);

            // InteractionSwitchLeverDynamicAsset (all 4 animation fields)
            var lever = new InteractionSwitchLeverDynamicAsset { Id = new AssetId(0x60000010u), Name = "PG_LEVER" };
            lever.Physical.OffIdleAnimation = missingId;
            lever.Physical.OnIdleAnimation = missingId;
            lever.Physical.SwitchOffAnimation = missingId;
            lever.Physical.SwitchOnAnimation = missingId;

            PropertyDescriptor leverPhysical = TypeDescriptor.GetProperties(lever)[nameof(InteractionSwitchLeverDynamicAsset.Physical)];
            foreach (string fieldName in new[]
            {
                nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OffIdleAnimation),
                nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.OnIdleAnimation),
                nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOffAnimation),
                nameof(EvilHop.Assets.Physical.IInteractionSwitchLeverDynamicAsset.SwitchOnAnimation)
            })
            {
                PropertyDescriptor prop = AssetReferenceStateCache.ResolveSegmentProperty(lever.Physical, fieldName, leverPhysical);
                string[] path = [nameof(InteractionSwitchLeverDynamicAsset.Physical), fieldName];
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                    AssetReferencePropertyGrid.ResolveReferenceState(prop, missingId, path, [lever]));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.Normal,
                    AssetReferencePropertyGrid.ResolveReferenceState(prop, 0u, path, [lever]));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                    cache.GetOrResolveSingleValue(prop, path, missingId));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.Normal,
                    cache.GetOrResolveSingleValue(prop, path, 0u));
            }

            // EnemyRATSDynamicAsset & EnemyRATSSwarmDynamicAsset (raw + DynamicTypeDescriptor-wrapped + multi-select)
            var rats = new EnemyRATSWaiterDynamicAsset { Id = new AssetId(0x60000011u), Name = "PG_RATS" };
            rats.Physical.NPCPerception = existingId;
            rats.Physical.NPCFlags = missingId;

            var swarm = new EnemyRATSSwarmBugDynamicAsset { Id = new AssetId(0x60000012u), Name = "PG_SWARM" };
            swarm.Physical.NPCPerception = missingId;
            swarm.Physical.SwarmFlags = missingId;

            DynamicTypeDescriptor wrappedRats = DynamicTypeDescriptor.Create(rats);
            DynamicTypeDescriptor wrappedSwarm = DynamicTypeDescriptor.Create(swarm);

            PropertyDescriptor swarmPhysical = TypeDescriptor.GetProperties(wrappedSwarm)[nameof(EnemyRATSSwarmDynamicAsset.Physical)];
            PropertyDescriptor swarmPerception = AssetReferenceStateCache.ResolveSegmentProperty(
                swarm.Physical,
                nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception),
                swarmPhysical);
            string[] perceptionPath = [nameof(EnemyRATSSwarmDynamicAsset.Physical), nameof(EvilHop.Assets.Physical.IEnemyRATSDynamicAsset.NPCPerception)];

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(swarmPerception, missingId, perceptionPath, [wrappedSwarm]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                cache.GetOrResolveSingleValue(swarmPerception, perceptionPath, missingId));
            // Multi-select across wrapped EnemyRATSDynamicAsset (valid) + EnemyRATSSwarmDynamicAsset (missing) -> NotLoaded
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                cache.GetOrResolve(swarmPerception, perceptionPath, [wrappedRats, wrappedSwarm]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(swarmPerception, null, perceptionPath, [wrappedRats, wrappedSwarm]));

            // Ordinary uint flags remain Normal
            PropertyDescriptor swarmFlagsProp = AssetReferenceStateCache.ResolveSegmentProperty(
                swarm.Physical,
                nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.SwarmFlags),
                swarmPhysical);
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(
                    swarmFlagsProp,
                    missingId,
                    [nameof(EnemyRATSSwarmDynamicAsset.Physical), nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.SwarmFlags)],
                    [wrappedSwarm]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                cache.GetOrResolveSingleValue(
                    swarmFlagsProp,
                    [nameof(EnemyRATSSwarmDynamicAsset.Physical), nameof(EvilHop.Assets.Physical.IEnemyRATSSwarmDynamicAsset.SwarmFlags)],
                    missingId));

            // INPickupDynamicAsset.Physical.TypeHash -> Normal even when non-zero & missing
            var pickup = new INPickupDynamicAsset { Id = new AssetId(0x60000013u), Name = "PG_PICKUP" };
            pickup.Physical.TypeHash = missingId;
            DynamicTypeDescriptor wrappedPickup = DynamicTypeDescriptor.Create(pickup);
            PropertyDescriptor pickupPhysical = TypeDescriptor.GetProperties(wrappedPickup)[nameof(INPickupDynamicAsset.Physical)];
            PropertyDescriptor typeHashProp = AssetReferenceStateCache.ResolveSegmentProperty(
                pickup.Physical,
                nameof(EvilHop.Assets.Physical.IINPickupDynamicAsset.TypeHash),
                pickupPhysical);
            string[] typeHashPath = [nameof(INPickupDynamicAsset.Physical), nameof(EvilHop.Assets.Physical.IINPickupDynamicAsset.TypeHash)];

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(typeHashProp, missingId, typeHashPath, [wrappedPickup]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                cache.GetOrResolveSingleValue(typeHashProp, typeHashPath, missingId));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                cache.GetOrResolve(typeHashProp, typeHashPath, [wrappedPickup]));
        }
        finally
        {
            AssetServices.ArchiveContext = previousContext;
        }
    }

    [Fact]
    public void V010DynamicKinds_16Types25Properties_ReportRequiredZeroWarningsAndPropertyGridStates()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingId = 0x61000001u;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        (EvilHop.Assets.Asset Asset, string[] RequiredProperties)[] cases =
        [
            (new BoulderGeneratorDynamicAsset { Id = new AssetId(0x61000010u), Name = "V010_BOULDER" }, [nameof(BoulderGeneratorDynamicAsset.ObjectId)]),
            (new BungeeDropDynamicAsset { Id = new AssetId(0x61000011u), Name = "V010_BDROP" }, [nameof(BungeeDropDynamicAsset.MarkerId)]),
            (new BungeeHookDynamicAsset { Id = new AssetId(0x61000012u), Name = "V010_BHOOK" }, [nameof(BungeeHookDynamicAsset.EntityId)]),
            (new DashCameraSplineDynamicAsset { Id = new AssetId(0x61000013u), Name = "V010_DASHCAM" }, [nameof(DashCameraSplineDynamicAsset.SplineId)]),
            (new EffectGrassDynamicAsset { Id = new AssetId(0x61000014u), Name = "V010_GRASS" }, [nameof(EffectGrassDynamicAsset.MeshId), nameof(EffectGrassDynamicAsset.ModelId)]),
            (new EffectLensFlareElementDynamicAsset { Id = new AssetId(0x61000015u), Name = "V010_LENS" }, [nameof(EffectLensFlareElementDynamicAsset.TextureId)]),
            (new GrappleDynamicAsset { Id = new AssetId(0x61000016u), Name = "V010_GRAPPLE" }, [nameof(GrappleDynamicAsset.ObjectId)]),
            (new HangableDynamicAsset { Id = new AssetId(0x61000017u), Name = "V010_HANGABLE" }, [nameof(HangableDynamicAsset.ObjectId)]),
            (new HUDImageDynamicAsset { Id = new AssetId(0x61000018u), Name = "V010_HUDIMG" }, [nameof(HUDImageDynamicAsset.TextureId)]),
            (new HUDModelDynamicAsset { Id = new AssetId(0x61000019u), Name = "V010_HUDMDL" }, [nameof(HUDModelDynamicAsset.ModelId)]),
            (new HUDTextDynamicAsset { Id = new AssetId(0x6100001Au), Name = "V010_HUDTXT" }, [nameof(HUDTextDynamicAsset.TextBoxId), nameof(HUDTextDynamicAsset.TextId)]),
            (new InteractionLaunchDynamicAsset { Id = new AssetId(0x6100001Bu), Name = "V010_LAUNCH" }, [nameof(InteractionLaunchDynamicAsset.LaunchObjectId), nameof(InteractionLaunchDynamicAsset.TargetId)]),
            (new JSPExtraDataDynamicAsset { Id = new AssetId(0x6100001Cu), Name = "V010_JSPEXTRA" }, [nameof(JSPExtraDataDynamicAsset.JSPId), nameof(JSPExtraDataDynamicAsset.GroupId)]),
            (new LogicReferenceDynamicAsset { Id = new AssetId(0x6100001Du), Name = "V010_LOGICREF" }, [nameof(LogicReferenceDynamicAsset.InitialId)]),
            (CreateRubbleWithZeroModel(0x6100001Eu, "V010_RUBBLE"), [nameof(RubbleGeneratorDynamicAsset.Models)]),
            (new TaxiDynamicAsset { Id = new AssetId(0x6100001Fu), Name = "V010_TAXI" }, [
                nameof(TaxiDynamicAsset.MarkerId),
                nameof(TaxiDynamicAsset.CameraId),
                nameof(TaxiDynamicAsset.PortalId),
                nameof(TaxiDynamicAsset.TalkBoxId),
                nameof(TaxiDynamicAsset.TextId),
                nameof(TaxiDynamicAsset.TaxiId)
            ]),
        ];

        Assert.Equal(16, cases.Length);
        Assert.Equal(25, cases.Sum(c => c.RequiredProperties.Length));

        foreach (var (asset, requiredProperties) in cases)
        {
            var warnings = new List<string>();
            service.VerifyAsset(asset, warnings);

            foreach (string propName in requiredProperties)
            {
                Assert.Single(warnings, w => w.Contains(propName) && w.Contains("0"));

                PropertyDescriptor prop = TypeDescriptor.GetProperties(asset)[propName];
                Assert.NotNull(prop);
                Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(prop), $"{asset.GetType().Name}.{propName} should be ValidReferenceRequired.");
                if (prop.PropertyType == typeof(AssetId))
                {
                    Assert.Equal(
                        AssetReferencePropertyGrid.ReferenceState.RequiredZero,
                        AssetReferencePropertyGrid.ResolveReferenceState(prop, new AssetId(0u), [propName], [asset]));
                }
            }
        }
    }

    private static RubbleGeneratorDynamicAsset CreateRubbleWithZeroModel(uint id, string name)
    {
        var rubble = new RubbleGeneratorDynamicAsset { Id = new AssetId(id), Name = name };
        rubble.Models.Add(new AssetId(0u));
        return rubble;
    }

    [Fact]
    public void UIModelDynamicAsset_ModelId_IsOptionalWhenZero_AndWarnsWhenNonZeroMissing()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingId = 0x62000001u;
        const uint missingId = 0x6200DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        var uiModel = new UIModelDynamicAsset { Id = new AssetId(0x62000010u), Name = "UIMODEL_OPTIONAL" };
        Assert.IsAssignableFrom<IHasModel>(uiModel);

        // Zero ModelId emits no warnings and resolves to Normal in PropertyGrid
        var zeroWarnings = new List<string>();
        service.VerifyAsset(uiModel, zeroWarnings);
        Assert.Empty(zeroWarnings);

        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(uiModel)[nameof(UIModelDynamicAsset.Physical)];
        Assert.NotNull(physicalProp);
        PropertyDescriptor modelProp = AssetReferenceStateCache.ResolveSegmentProperty(uiModel.Physical, nameof(IHasModel.ModelId), physicalProp);
        Assert.NotNull(modelProp);
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(modelProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(modelProp, new AssetId(0u), [nameof(UIModelDynamicAsset.Physical), nameof(IHasModel.ModelId)], [uiModel]));

        // Non-zero missing ModelId still produces a verification warning
        uiModel.Physical.ModelId = new AssetId(missingId);
        var missingWarnings = new List<string>();
        service.VerifyAsset(uiModel, missingWarnings);
        Assert.Single(missingWarnings, w => w.Contains(nameof(IHasModel.ModelId)) && w.Contains($"0x{missingId:X8}"));
    }

    [Fact]
    public void NPCNPCCustomAVDynamicAsset_AnimationId_ExposesUInt32ReferenceMetadataTraversalAndVerification()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingId = 0x63000001u;
        const uint missingAnimId = 0x6300DEADu;
        const uint replacementAnimId = 0x63100001u;

        var customAv = new NPCNPCCustomAVDynamicAsset { Id = new AssetId(0x63000010u), Name = "CUSTOM_AV_TEST" };

        // Converter, editor, and metadata flags
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(customAv)[nameof(NPCNPCCustomAVDynamicAsset.Physical)];
        Assert.NotNull(physicalProp);
        PropertyDescriptor animIdProp = AssetReferenceStateCache.ResolveSegmentProperty(
            customAv.Physical,
            nameof(EvilHop.Assets.Physical.INPCNPCCustomAVDynamicAsset.AnimationId),
            physicalProp);
        Assert.NotNull(animIdProp);
        Assert.IsType<UInt32AssetIdHexTypeConverter>(animIdProp.Converter);
        Assert.IsType<AssetIDEditor>(animIdProp.GetEditor(typeof(UITypeEditor)));
        Assert.True(AssetReferenceMetadataResolver.IsAssetReference(animIdProp));
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(animIdProp));
        Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(animIdProp));
        Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(animIdProp));

        // AssetHost HasReference, GetHierarchy, and ReplaceReferences
        customAv.Physical.AnimationId = missingAnimId;
        AssetHost host = AssetHost.FromEvilHop(customAv, GameVersion.Incredibles, Platform.GameCube);

        Assert.True(host.HasReference(missingAnimId));
        Assert.Contains(missingAnimId, host.GetHierarchy());
        Assert.True(host.ReplaceReferences(missingAnimId, replacementAnimId));
        Assert.Equal(replacementAnimId, customAv.Physical.AnimationId);
        Assert.True(host.HasReference(replacementAnimId));
        Assert.False(host.HasReference(missingAnimId));

        // DefaultAssetVerificationService: zero -> 0 warnings, non-zero missing -> 1 warning
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        customAv.Physical.AnimationId = 0u;
        var zeroWarnings = new List<string>();
        service.VerifyAsset(customAv, zeroWarnings);
        Assert.Empty(zeroWarnings);

        customAv.Physical.AnimationId = missingAnimId;
        var missingWarnings = new List<string>();
        service.VerifyAsset(customAv, missingWarnings);
        Assert.Single(missingWarnings, w => w.Contains(nameof(EvilHop.Assets.Physical.INPCNPCCustomAVDynamicAsset.AnimationId)) && w.Contains($"0x{missingAnimId:X8}"));

        // PropertyGrid & AssetReferenceStateCache resolution
        IArchiveContext previousContext = AssetServices.ArchiveContext;
        try
        {
            AssetServices.ArchiveContext = new StubArchiveContext(existingId);
            var cache = new AssetReferenceStateCache((id, required) =>
                required && id == 0 ? AssetReferencePropertyGrid.ReferenceState.RequiredZero :
                id != 0 && id != existingId ? AssetReferencePropertyGrid.ReferenceState.NotLoaded :
                AssetReferencePropertyGrid.ReferenceState.Normal);

            string[] path = [nameof(NPCNPCCustomAVDynamicAsset.Physical), nameof(EvilHop.Assets.Physical.INPCNPCCustomAVDynamicAsset.AnimationId)];
            DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(customAv);

            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                AssetReferencePropertyGrid.ResolveReferenceState(animIdProp, missingAnimId, path, [wrapped]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                AssetReferencePropertyGrid.ResolveReferenceState(animIdProp, 0u, path, [wrapped]));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                cache.GetOrResolveSingleValue(animIdProp, path, missingAnimId));
            Assert.Equal(
                AssetReferencePropertyGrid.ReferenceState.Normal,
                cache.GetOrResolveSingleValue(animIdProp, path, existingId));
        }
        finally
        {
            AssetServices.ArchiveContext = previousContext;
        }
    }

    [Fact]
    public void Wave4DynamicAssets_SevenUInt32Fields_ExposeReferenceMetadataTraversalAndVerification()
    {
        AssetMetadataRegistration.EnsureRegistered();

        static void AssertUInt32PhysicalReference<TAsset>(
            TAsset asset,
            object physical,
            string propertyName,
            Func<TAsset, uint> getter,
            Action<TAsset, uint> setter,
            GameVersion game,
            uint seedOffset)
            where TAsset : EvilHop.Assets.Asset
        {
            uint existingId = 0x64000001u + seedOffset;
            uint missingId = 0x6400DE00u + seedOffset;
            uint replacementId = 0x64100001u + seedOffset;

            // Converter, editor, and metadata flags
            PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(asset)[nameof(EvilHop.Assets.Asset.Physical)];
            Assert.NotNull(physicalProp);
            PropertyDescriptor prop = AssetReferenceStateCache.ResolveSegmentProperty(
                physical,
                propertyName,
                physicalProp);
            Assert.NotNull(prop);
            Assert.IsType<UInt32AssetIdHexTypeConverter>(prop.Converter);
            Assert.IsType<AssetIDEditor>(prop.GetEditor(typeof(UITypeEditor)));
            Assert.True(AssetReferenceMetadataResolver.IsAssetReference(prop));
            Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(prop));
            Assert.False(AssetReferenceMetadataResolver.IgnoreReferenceDisplay(prop));
            Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(prop));

            // AssetHost HasReference, GetHierarchy, and ReplaceReferences
            setter(asset, missingId);
            AssetHost host = AssetHost.FromEvilHop(asset, game, Platform.GameCube);

            Assert.True(host.HasReference(missingId));
            Assert.Contains(missingId, host.GetHierarchy());
            Assert.True(host.ReplaceReferences(missingId, replacementId));
            Assert.Equal(replacementId, getter(asset));
            Assert.True(host.HasReference(replacementId));
            Assert.False(host.HasReference(missingId));

            // DefaultAssetVerificationService: zero -> 0 warnings, non-zero missing -> 1 warning
            var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

            setter(asset, 0u);
            var zeroWarnings = new List<string>();
            service.VerifyAsset(asset, zeroWarnings);
            Assert.Empty(zeroWarnings);

            setter(asset, missingId);
            var missingWarnings = new List<string>();
            service.VerifyAsset(asset, missingWarnings);
            Assert.Single(missingWarnings, w => w.Contains(propertyName) && w.Contains($"0x{missingId:X8}"));

            // PropertyGrid & AssetReferenceStateCache resolution
            IArchiveContext previousContext = AssetServices.ArchiveContext;
            try
            {
                AssetServices.ArchiveContext = new StubArchiveContext(existingId);
                var cache = new AssetReferenceStateCache((id, required) =>
                    required && id == 0 ? AssetReferencePropertyGrid.ReferenceState.RequiredZero :
                    id != 0 && id != existingId ? AssetReferencePropertyGrid.ReferenceState.NotLoaded :
                    AssetReferencePropertyGrid.ReferenceState.Normal);

                string[] path = [nameof(EvilHop.Assets.Asset.Physical), propertyName];
                DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(asset);

                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                    AssetReferencePropertyGrid.ResolveReferenceState(prop, missingId, path, [wrapped]));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.Normal,
                    AssetReferencePropertyGrid.ResolveReferenceState(prop, 0u, path, [wrapped]));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.NotLoaded,
                    cache.GetOrResolveSingleValue(prop, path, missingId));
                Assert.Equal(
                    AssetReferencePropertyGrid.ReferenceState.Normal,
                    cache.GetOrResolveSingleValue(prop, path, existingId));
            }
            finally
            {
                AssetServices.ArchiveContext = previousContext;
            }
        }

        // 1. IAnalogDeflectionDynamicAsset.Stick
        var analogDeflection = new AnalogDeflectionDynamicAsset { Id = new AssetId(0x64000010u), Name = "ANALOG_DEFLECTION_TEST" };
        AssertUInt32PhysicalReference(
            analogDeflection,
            analogDeflection.Physical,
            nameof(EvilHop.Assets.Physical.IAnalogDeflectionDynamicAsset.Stick),
            a => a.Physical.Stick,
            (a, v) => a.Physical.Stick = v,
            GameVersion.Ratatouille,
            0x10u);

        // 2. IAnalogDirectionDynamicAsset.Stick
        var analogDirection = new AnalogDirectionDynamicAsset { Id = new AssetId(0x64000020u), Name = "ANALOG_DIRECTION_TEST" };
        AssertUInt32PhysicalReference(
            analogDirection,
            analogDirection.Physical,
            nameof(EvilHop.Assets.Physical.IAnalogDirectionDynamicAsset.Stick),
            a => a.Physical.Stick,
            (a, v) => a.Physical.Stick = v,
            GameVersion.Ratatouille,
            0x20u);

        // 3. ICarryingCarryablePropertyDynamicAsset.AnimCode across all four carryable-property subclasses
        var carryGeneric = new CarryingCarryablePropertyGenericUsePropertyDynamicAsset { Id = new AssetId(0x64000030u), Name = "CARRY_GENERIC_TEST" };
        AssertUInt32PhysicalReference(
            carryGeneric,
            carryGeneric.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
            a => a.Physical.AnimCode,
            (a, v) => a.Physical.AnimCode = v,
            GameVersion.Ratatouille,
            0x30u);

        var carryAttract = new CarryingCarryablePropertyUsePropertyAttractDynamicAsset { Id = new AssetId(0x64000040u), Name = "CARRY_ATTRACT_TEST" };
        AssertUInt32PhysicalReference(
            carryAttract,
            carryAttract.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
            a => a.Physical.AnimCode,
            (a, v) => a.Physical.AnimCode = v,
            GameVersion.Ratatouille,
            0x40u);

        var carryRepel = new CarryingCarryablePropertyUsePropertyRepelDynamicAsset { Id = new AssetId(0x64000050u), Name = "CARRY_REPEL_TEST" };
        AssertUInt32PhysicalReference(
            carryRepel,
            carryRepel.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
            a => a.Physical.AnimCode,
            (a, v) => a.Physical.AnimCode = v,
            GameVersion.Ratatouille,
            0x50u);

        var carrySwipe = new CarryingCarryablePropertyUsePropertySwipeDynamicAsset { Id = new AssetId(0x64000060u), Name = "CARRY_SWIPE_TEST" };
        AssertUInt32PhysicalReference(
            carrySwipe,
            carrySwipe.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
            a => a.Physical.AnimCode,
            (a, v) => a.Physical.AnimCode = v,
            GameVersion.Ratatouille,
            0x60u);

        // 4. ICarryingCarryablePropertyGenericUsePropertyDynamicAsset.UseAnimCode
        var carryGenericUse = new CarryingCarryablePropertyGenericUsePropertyDynamicAsset { Id = new AssetId(0x64000070u), Name = "CARRY_GENERIC_USE_TEST" };
        AssertUInt32PhysicalReference(
            carryGenericUse,
            carryGenericUse.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyGenericUsePropertyDynamicAsset.UseAnimCode),
            a => a.Physical.UseAnimCode,
            (a, v) => a.Physical.UseAnimCode = v,
            GameVersion.Ratatouille,
            0x70u);

        // 5. ICarryingCarryablePropertyUsePropertySwipeDynamicAsset.UseAnimCode
        var carrySwipeUse = new CarryingCarryablePropertyUsePropertySwipeDynamicAsset { Id = new AssetId(0x64000080u), Name = "CARRY_SWIPE_USE_TEST" };
        AssertUInt32PhysicalReference(
            carrySwipeUse,
            carrySwipeUse.Physical,
            nameof(EvilHop.Assets.Physical.ICarryingCarryablePropertyUsePropertySwipeDynamicAsset.UseAnimCode),
            a => a.Physical.UseAnimCode,
            (a, v) => a.Physical.UseAnimCode = v,
            GameVersion.Ratatouille,
            0x80u);

        // 6. IEffectWaterBodyDynamicAsset.MotionType
        var waterBodyMotion = new EffectWaterBodyDynamicAsset { Id = new AssetId(0x64000090u), Name = "WATER_BODY_MOTION_TEST" };
        AssertUInt32PhysicalReference(
            waterBodyMotion,
            waterBodyMotion.Physical,
            nameof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset.MotionType),
            a => a.Physical.MotionType,
            (a, v) => a.Physical.MotionType = v,
            GameVersion.Incredibles,
            0x90u);

        // 7. IEffectWaterBodyDynamicAsset.LightDirection
        var waterBodyLight = new EffectWaterBodyDynamicAsset { Id = new AssetId(0x640000A0u), Name = "WATER_BODY_LIGHT_TEST" };
        AssertUInt32PhysicalReference(
            waterBodyLight,
            waterBodyLight.Physical,
            nameof(EvilHop.Assets.Physical.IEffectWaterBodyDynamicAsset.LightDirection),
            a => a.Physical.LightDirection,
            (a, v) => a.Physical.LightDirection = v,
            GameVersion.Incredibles,
            0xA0u);
    }
}
