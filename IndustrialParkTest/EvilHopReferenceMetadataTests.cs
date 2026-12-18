using EvilHop.Assets;
using EvilHop.Common;
using HipHopFile;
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
}
