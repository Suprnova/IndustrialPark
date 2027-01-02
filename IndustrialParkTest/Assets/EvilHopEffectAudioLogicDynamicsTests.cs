using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using EvilAsset = EvilHop.Assets.Asset;
using EvilPhysical = EvilHop.Assets.Physical;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopEffectAudioLogicDynamicsTests
{
    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly DynamicKind[] All21DynamicKinds =
    [
        // Effect (11)
        DynamicKind.EffectGrass,
        DynamicKind.EffectLensFlareElement,
        DynamicKind.EffectLensFlareSource,
        DynamicKind.EffectLightEffectFlicker,
        DynamicKind.EffectLightEffectStrobe,
        DynamicKind.EffectRumble,
        DynamicKind.EffectScreenFade,
        DynamicKind.EffectSplash,
        DynamicKind.EffectSpotlight,
        DynamicKind.EffectUberLaser,
        DynamicKind.EffectWaterBody,

        // Audio, logic, mission, and control (10)
        DynamicKind.AnalogDeflection,
        DynamicKind.AnalogDirection,
        DynamicKind.AudioConversation,
        DynamicKind.Checkpoint,
        DynamicKind.LogicFunctionGenerator,
        DynamicKind.LogicMission,
        DynamicKind.LogicReference,
        DynamicKind.LogicTask,
        DynamicKind.PourWidget,
        DynamicKind.Twiddler
    ];

    private static readonly Type[] NineteenPhysicalTypes =
    [
        typeof(EffectGrassDynamicAsset),
        typeof(EffectLensFlareElementDynamicAsset),
        typeof(EffectLensFlareSourceDynamicAsset),
        typeof(EffectLightEffectFlickerDynamicAsset),
        typeof(EffectLightEffectStrobeDynamicAsset),
        typeof(EffectRumbleDynamicAsset),
        typeof(EffectScreenFadeDynamicAsset),
        typeof(EffectSplashDynamicAsset),
        typeof(EffectSpotlightDynamicAsset),
        typeof(EffectUberLaserDynamicAsset),
        typeof(EffectWaterBodyDynamicAsset),
        typeof(AnalogDeflectionDynamicAsset),
        typeof(AnalogDirectionDynamicAsset),
        typeof(CheckpointDynamicAsset),
        typeof(LogicFunctionGeneratorDynamicAsset),
        typeof(LogicMissionDynamicAsset),
        typeof(LogicTaskDynamicAsset),
        typeof(PourWidgetDynamicAsset),
        typeof(TwiddlerDynamicAsset)
    ];

    private static readonly Type[] TwoTopLevelOnlyTypes =
    [
        typeof(AudioConversationDynamicAsset),
        typeof(LogicReferenceDynamicAsset)
    ];

    private sealed class StubArchiveContext(params uint[] existingIds) : IArchiveContext
    {
        private readonly HashSet<uint> existingIds = new(existingIds);

        public bool AssetExists(uint assetID) => existingIds.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existingIds.Contains(assetID);
    }

    private sealed class SimpleContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    public EvilHopEffectAudioLogicDynamicsTests()
    {
        AssetMetadataRegistration.EnsureRegistered();
    }

    private static List<(GameVersion Game, short Version)> FindAllSupportedGames(DynamicKind kind)
    {
        var results = new List<(GameVersion, short)>();
        foreach (GameVersion game in AllGames)
        {
            for (short v = 0; v <= 32; v++)
            {
                if (AssetSupport.Of(kind, game, v) == SupportState.Typed)
                {
                    results.Add((game, v));
                    break;
                }
            }
        }

        Assert.NotEmpty(results);
        return results;
    }

    private static PropertyDescriptorCollection GetPhysicalSubProperties(EvilAsset asset, out object physicalValue)
    {
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(asset);
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
        Assert.NotNull(physicalProp);
        Assert.True(physicalProp.IsBrowsable);
        Assert.Equal("Dynamic", physicalProp.Category);
        Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);
        physicalValue = physicalProp.GetValue(asset);
        Assert.NotNull(physicalValue);
        return physicalProp.Converter.GetProperties(new SimpleContext(wrapped, physicalProp), physicalValue, [BrowsableAttribute.Yes]);
    }

    [Fact]
    public void Policy_OptsInAll21EffectAudioLogicDynamicKinds_AndRoundTripsDefaultsAcrossSupportedGames()
    {
        Assert.Equal(21, All21DynamicKinds.Length);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in All21DynamicKinds)
        {
            Assert.True(EvilHopStoragePolicy.IsOptInDynamicKind(kind), $"Expected DynamicKind.{kind} to be opted in.");
            Assert.True(EvilHopStoragePolicy.IsOptInKind(AssetKind.FromDynamic(kind)));

            foreach (var (game, expectedVersion) in FindAllSupportedGames(kind))
            {
                var record = new AssetRecord
                {
                    AssetID = AssetRecord.BKDRHash($"DEFAULT_{kind}_{game}"),
                    AssetName = $"DEFAULT_{kind}_{game}",
                    AssetType = AssetType.Dynamic,
                    AssetKind = AssetKind.FromDynamic(kind),
                    Game = game,
                    Platform = Platform.GameCube
                };

                Assert.True(
                    EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(record, game, Platform.GameCube, out AssetRecord populated),
                    $"Expected TryCreateDefaultEvilHopRecord to succeed for DynamicKind.{kind} in {game}.");
                Assert.NotNull(populated.Data);
                Assert.NotEmpty(populated.Data);
                Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(populated, game, Platform.GameCube));

                var host = AssetHost.FromRecord(populated, preferEvilHop: true);
                Assert.True(host.IsEvilHopBacked);
                Assert.Null(host.LegacyAsset);
                Assert.Null(host.LoadDiagnostic);
                var dyna = Assert.IsAssignableFrom<DynamicAsset>(host.EvilHopAsset);
                Assert.Equal(kind, dyna.Kind);
                Assert.Equal(expectedVersion, dyna.Physical.Version);

                AssetRecord reserialized = host.ToAssetRecord(game, Platform.GameCube);
                Assert.Equal(populated.Data, reserialized.Data);
            }
        }
    }

    [Fact]
    public void PropertyGridMetadata_Exposes19PhysicalTypes_HidesAudioConversationAndLogicReference_AndUnhidesLensFlareFields()
    {
        Assert.Equal(19, NineteenPhysicalTypes.Length);
        Assert.Equal(2, TwoTopLevelOnlyTypes.Length);

        foreach (Type type in NineteenPhysicalTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(type)!;
            PropertyDescriptorCollection props = GetPhysicalSubProperties(instance, out _);
            Assert.True(props.Count > 0, $"Expected {type.Name}.Physical to expose browsable sub-properties.");
        }

        foreach (Type type in TwoTopLevelOnlyTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(type)!;
            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(type)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            Assert.False(typeLevelPhysical.IsBrowsable, $"Expected {type.Name}.Physical to remain hidden.");
            Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(instance))[nameof(EvilAsset.Physical)]);
        }

        // EffectLensFlareSource: ElementCount and Size remain browsable and writable despite structural naming heuristics
        var lensFlareSource = new EffectLensFlareSourceDynamicAsset();
        PropertyDescriptorCollection lensFlareProps = GetPhysicalSubProperties(lensFlareSource, out object lensFlarePhys);

        PropertyDescriptor elementCountProp = lensFlareProps[nameof(EvilPhysical.IEffectLensFlareSourceDynamicAsset.ElementCount)];
        Assert.NotNull(elementCountProp);
        Assert.True(elementCountProp.IsBrowsable);
        Assert.False(elementCountProp.IsReadOnly);
        elementCountProp.SetValue(lensFlarePhys, 12u);
        Assert.Equal(12u, lensFlareSource.Physical.ElementCount);

        PropertyDescriptor sizeProp = lensFlareProps[nameof(EvilPhysical.IEffectLensFlareSourceDynamicAsset.Size)];
        Assert.NotNull(sizeProp);
        Assert.True(sizeProp.IsBrowsable);
        Assert.False(sizeProp.IsReadOnly);
        sizeProp.SetValue(lensFlarePhys, 2.75f);
        Assert.Equal(2.75f, lensFlareSource.Physical.Size);
    }

    [Fact]
    public void ReferenceMetadata_EnforcesValidReferenceRequired_OnEffectGrassLensFlareElementAndLogicReference()
    {
        (Type Type, string PropertyName)[] requiredProperties =
        [
            (typeof(EffectGrassDynamicAsset), nameof(EffectGrassDynamicAsset.MeshId)),
            (typeof(EffectGrassDynamicAsset), nameof(EffectGrassDynamicAsset.ModelId)),
            (typeof(EffectLensFlareElementDynamicAsset), nameof(EffectLensFlareElementDynamicAsset.TextureId)),
            (typeof(LogicReferenceDynamicAsset), nameof(LogicReferenceDynamicAsset.InitialId))
        ];

        foreach (var (type, propName) in requiredProperties)
        {
            PropertyDescriptor prop = TypeDescriptor.GetProperties(type)[propName];
            Assert.NotNull(prop);
            Assert.True(
                AssetReferenceMetadataResolver.IsValidReferenceRequired(prop),
                $"Expected {type.Name}.{propName} to have ValidReferenceRequired.");
        }

        var service = new DefaultAssetVerificationService(new StubArchiveContext(0x75000001u));

        var grassZero = new EffectGrassDynamicAsset { Id = new AssetId(0x75000010u), Name = "GRASS_ZERO" };
        var grassWarnings = new List<string>();
        service.VerifyAsset(grassZero, grassWarnings);
        Assert.Contains(grassWarnings, w => w.Contains(nameof(EffectGrassDynamicAsset.MeshId)));
        Assert.Contains(grassWarnings, w => w.Contains(nameof(EffectGrassDynamicAsset.ModelId)));

        var flareElemZero = new EffectLensFlareElementDynamicAsset { Id = new AssetId(0x75000020u), Name = "FLARE_ZERO" };
        var flareWarnings = new List<string>();
        service.VerifyAsset(flareElemZero, flareWarnings);
        Assert.Contains(flareWarnings, w => w.Contains(nameof(EffectLensFlareElementDynamicAsset.TextureId)));

        var logicRefZero = new LogicReferenceDynamicAsset { Id = new AssetId(0x75000030u), Name = "LOGIC_REF_ZERO" };
        var logicRefWarnings = new List<string>();
        service.VerifyAsset(logicRefZero, logicRefWarnings);
        Assert.Contains(logicRefWarnings, w => w.Contains(nameof(LogicReferenceDynamicAsset.InitialId)));
    }

    [Fact]
    public void ReferenceMetadata_ExposesAnalogStickAndWaterBodyUInt32References_AndKeepsSiblingNonReferenceUInt32Plain()
    {
        const uint existingId = 0x75100001u;
        const uint missingId = 0x7510DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        static void AssertUInt32ReferenceProperty(
            EvilAsset asset,
            string propertyName,
            uint testId,
            DefaultAssetVerificationService verificationService)
        {
            PropertyDescriptorCollection physProps = GetPhysicalSubProperties(asset, out object physObj);
            PropertyDescriptor prop = physProps[propertyName];
            Assert.NotNull(prop);
            Assert.True(prop.IsBrowsable);
            Assert.Equal(typeof(uint), prop.PropertyType);
            Assert.IsType<UInt32AssetIdHexTypeConverter>(prop.Converter);
            Assert.IsType<AssetIDEditor>(prop.GetEditor(typeof(UITypeEditor)));
            Assert.True(AssetReferenceMetadataResolver.IsAssetReference(prop));
            Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(prop));
            Assert.True(AssetReferencePropertyGrid.IsAssetReferenceProperty(prop));

            prop.SetValue(physObj, 0u);
            var zeroWarnings = new List<string>();
            verificationService.VerifyAsset(asset, zeroWarnings);
            Assert.Empty(zeroWarnings);

            prop.SetValue(physObj, testId);
            Assert.Equal(testId, prop.GetValue(physObj));
            var missingWarnings = new List<string>();
            verificationService.VerifyAsset(asset, missingWarnings);
            Assert.Single(missingWarnings, w => w.Contains(propertyName) && w.Contains($"0x{testId:X8}"));

            prop.SetValue(physObj, 0u);
        }

        static void AssertPlainUInt32Property(
            EvilAsset asset,
            string propertyName,
            uint testValue,
            GameVersion game,
            DefaultAssetVerificationService verificationService)
        {
            PropertyDescriptorCollection physProps = GetPhysicalSubProperties(asset, out object physObj);
            PropertyDescriptor prop = physProps[propertyName];
            Assert.NotNull(prop);
            Assert.True(prop.IsBrowsable);
            Assert.Equal(typeof(uint), prop.PropertyType);
            Assert.IsNotType<UInt32AssetIdHexTypeConverter>(prop.Converter);
            Assert.IsNotType<AssetIDEditor>(prop.GetEditor(typeof(UITypeEditor)));
            Assert.False(AssetReferenceMetadataResolver.IsAssetReference(prop));
            Assert.False(AssetReferencePropertyGrid.IsAssetReferenceProperty(prop));

            prop.SetValue(physObj, testValue);
            Assert.Equal(testValue, prop.GetValue(physObj));
            var warnings = new List<string>();
            verificationService.VerifyAsset(asset, warnings);
            Assert.Empty(warnings);

            AssetHost host = AssetHost.FromEvilHop(asset, game, Platform.GameCube);
            Assert.False(host.HasReference(testValue));
        }

        // Positive Wave 4d UInt32 asset reference properties
        var analogDeflection = new AnalogDeflectionDynamicAsset { Id = new AssetId(0x75100010u), Name = "ANALOG_DEFLECTION" };
        AssertUInt32ReferenceProperty(
            analogDeflection,
            nameof(EvilPhysical.IAnalogDeflectionDynamicAsset.Stick),
            missingId,
            service);

        var analogDirection = new AnalogDirectionDynamicAsset { Id = new AssetId(0x75100020u), Name = "ANALOG_DIRECTION" };
        AssertUInt32ReferenceProperty(
            analogDirection,
            nameof(EvilPhysical.IAnalogDirectionDynamicAsset.Stick),
            missingId + 1u,
            service);

        var waterBody = new EffectWaterBodyDynamicAsset { Id = new AssetId(0x75100030u), Name = "WATER_BODY" };
        AssertUInt32ReferenceProperty(
            waterBody,
            nameof(EvilPhysical.IEffectWaterBodyDynamicAsset.MotionType),
            missingId + 2u,
            service);
        AssertUInt32ReferenceProperty(
            waterBody,
            nameof(EvilPhysical.IEffectWaterBodyDynamicAsset.LightDirection),
            missingId + 3u,
            service);

        // Negative assertions: sibling non-reference uint properties remain plain uint
        AssertPlainUInt32Property(
            analogDeflection,
            nameof(EvilPhysical.IAnalogDeflectionDynamicAsset.Axis),
            missingId + 4u,
            GameVersion.Ratatouille,
            service);

        var effectSplash = new EffectSplashDynamicAsset { Id = new AssetId(0x75100040u), Name = "EFFECT_SPLASH" };
        AssertPlainUInt32Property(
            effectSplash,
            nameof(EvilPhysical.IEffectSplashDynamicAsset.MotionType),
            missingId + 5u,
            GameVersion.Incredibles,
            service);
    }

    [Fact]
    public void CollectionMetadata_ProtectsAllFiveFixedLengthImmutableArrayProperties()
    {
        static void AssertFixedLengthCollection(PropertyDescriptor prop, string label)
        {
            Assert.NotNull(prop);
            Assert.IsType<AssetPropertyCollectionEditor>(prop.GetEditor(typeof(UITypeEditor)));
            var options = prop.Attributes.OfType<AssetPropertyCollectionOptionsAttribute>().SingleOrDefault();
            Assert.NotNull(options);
            Assert.False(options.AllowAdd, $"Expected {label} to disable Add.");
            Assert.False(options.AllowRemove, $"Expected {label} to disable Remove.");
            Assert.False(options.AllowCopy, $"Expected {label} to disable Copy.");
        }

        // Top-level ImmutableArray properties
        var analogDeflection = new AnalogDeflectionDynamicAsset();
        AssertFixedLengthCollection(
            TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(analogDeflection))[nameof(AnalogDeflectionDynamicAsset.OutputIds)],
            nameof(AnalogDeflectionDynamicAsset.OutputIds));

        var analogDirection = new AnalogDirectionDynamicAsset();
        AssertFixedLengthCollection(
            TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(analogDirection))[nameof(AnalogDirectionDynamicAsset.OutputIds)],
            nameof(AnalogDirectionDynamicAsset.OutputIds));

        var logicMission = new LogicMissionDynamicAsset();
        AssertFixedLengthCollection(
            TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(logicMission))[nameof(LogicMissionDynamicAsset.TaskIds)],
            nameof(LogicMissionDynamicAsset.TaskIds));

        // Physical ImmutableArray properties
        PropertyDescriptorCollection missionPhysProps = GetPhysicalSubProperties(logicMission, out _);
        AssertFixedLengthCollection(
            missionPhysProps[nameof(EvilPhysical.ILogicMissionDynamicAsset.RequiredMissionIds)],
            nameof(EvilPhysical.ILogicMissionDynamicAsset.RequiredMissionIds));

        var logicTask = new LogicTaskDynamicAsset();
        PropertyDescriptorCollection taskPhysProps = GetPhysicalSubProperties(logicTask, out _);
        AssertFixedLengthCollection(
            taskPhysProps[nameof(EvilPhysical.ILogicTaskDynamicAsset.RequiredTaskIds)],
            nameof(EvilPhysical.ILogicTaskDynamicAsset.RequiredTaskIds));
    }

    [Fact]
    public void FormatInfo_MatchesLegacyAssetInfo_ForAll21DynamicKinds()
    {
        const uint refA = 0x11223344u;
        static string FormatHex(uint id) => HexUIntTypeConverter.StringFromAssetID(id);

        // 11 overridden kinds
        var audioConv = new AudioConversationDynamicAsset { Id = new AssetId(0x3001u), SoundGroupId = new AssetId(refA) };
        audioConv.Physical.Version = 1;
        AssertFormatInfoParity(audioConv, GameVersion.ROTU, FormatHex(refA));

        var checkpoint = new CheckpointDynamicAsset { Id = new AssetId(0x3002u), TriggerId = new AssetId(refA) };
        checkpoint.Physical.Version = 1;
        AssertFormatInfoParity(checkpoint, GameVersion.ROTU, FormatHex(refA));

        var logicRef = new LogicReferenceDynamicAsset { Id = new AssetId(0x3003u), InitialId = new AssetId(refA) };
        logicRef.Physical.Version = 1;
        AssertFormatInfoParity(logicRef, GameVersion.Incredibles, FormatHex(refA));

        var analogDeflection = new AnalogDeflectionDynamicAsset { Id = new AssetId(0x3004u) };
        analogDeflection.Physical.Version = 1;
        analogDeflection.Physical.Stick = refA;
        AssertFormatInfoParity(analogDeflection, GameVersion.Ratatouille, FormatHex(refA));

        var analogDirection = new AnalogDirectionDynamicAsset { Id = new AssetId(0x3005u) };
        analogDirection.Physical.Version = 1;
        analogDirection.Physical.Stick = refA;
        AssertFormatInfoParity(analogDirection, GameVersion.Ratatouille, FormatHex(refA));

        var twiddler = new TwiddlerDynamicAsset { Id = new AssetId(0x3006u), TwiddleeId = new AssetId(refA) };
        twiddler.Physical.Version = 2;
        AssertFormatInfoParity(twiddler, GameVersion.Ratatouille, FormatHex(refA));

        var grass = new EffectGrassDynamicAsset { Id = new AssetId(0x3007u), MeshId = new AssetId(refA) };
        grass.Physical.Version = 2;
        AssertFormatInfoParity(grass, GameVersion.Incredibles, FormatHex(refA));

        var lensFlareElement = new EffectLensFlareElementDynamicAsset { Id = new AssetId(0x3008u), TextureId = new AssetId(refA) };
        lensFlareElement.Physical.Version = 3;
        AssertFormatInfoParity(lensFlareElement, GameVersion.Incredibles, FormatHex(refA));

        var spotlight = new EffectSpotlightDynamicAsset { Id = new AssetId(0x3009u), AttachToId = new AssetId(refA) };
        spotlight.Physical.Version = 2;
        AssertFormatInfoParity(spotlight, GameVersion.Incredibles, FormatHex(refA));

        var uberLaser = new EffectUberLaserDynamicAsset { Id = new AssetId(0x300Au), StartMarkerId = new AssetId(refA) };
        uberLaser.Physical.Version = 1;
        AssertFormatInfoParity(uberLaser, GameVersion.Incredibles, FormatHex(refA));

        var waterBody = new EffectWaterBodyDynamicAsset { Id = new AssetId(0x300Bu), BodyId = new AssetId(refA) };
        waterBody.Physical.Version = 1;
        AssertFormatInfoParity(waterBody, GameVersion.Incredibles, FormatHex(refA));

        // 10 empty AssetInfo kinds
        DynamicKind[] emptyKinds =
        [
            DynamicKind.EffectLensFlareSource,
            DynamicKind.EffectLightEffectFlicker,
            DynamicKind.EffectLightEffectStrobe,
            DynamicKind.EffectRumble,
            DynamicKind.EffectScreenFade,
            DynamicKind.EffectSplash,
            DynamicKind.LogicFunctionGenerator,
            DynamicKind.LogicMission,
            DynamicKind.LogicTask,
            DynamicKind.PourWidget
        ];

        foreach (DynamicKind emptyKind in emptyKinds)
        {
            var (game, _) = FindAllSupportedGames(emptyKind)[0];
            var record = new AssetRecord
            {
                AssetID = AssetRecord.BKDRHash($"EMPTY_INFO_{emptyKind}"),
                AssetName = $"EMPTY_INFO_{emptyKind}",
                AssetType = AssetType.Dynamic,
                AssetKind = AssetKind.FromDynamic(emptyKind),
                Game = game,
                Platform = Platform.GameCube
            };

            Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(record, game, Platform.GameCube, out AssetRecord populated));
            var host = AssetHost.FromRecord(populated, preferEvilHop: true);
            var dyna = Assert.IsAssignableFrom<DynamicAsset>(host.EvilHopAsset);
            AssertFormatInfoParity(dyna, game, string.Empty);
        }
    }

    private static void AssertFormatInfoParity(DynamicAsset evilAsset, GameVersion game, string expectedInfo)
    {
        var evilHost = AssetHost.FromEvilHop(evilAsset, game, Platform.GameCube);
        string evilInfo = AssetHostDisplayMetadata.FormatInfo(evilHost, id => HexUIntTypeConverter.StringFromAssetID(id));
        Assert.Equal(expectedInfo, evilInfo);

        AssetRecord record = evilHost.ToAssetRecord(game, Platform.GameCube);
        IndustrialPark.Assets.Asset legacyAsset = AssetService.ConvertRecordToAsset(record, testBuild: false, out AssetError error, game);
        if (legacyAsset is DynaGeneric)
            return;

        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.NotNull(legacyAsset);
        Assert.Equal(legacyAsset.AssetInfo ?? string.Empty, evilInfo);
    }

    [Fact]
    public void TemplatePlacement_PromotesCheckpointLightFlickerAndLightStrobe_PreservingLinksAndDefaultFlags()
    {
        var coordinator = new AssetClipboardAndTemplateCoordinator(() => string.Empty, _ => { });

        // 1. Checkpoint in ROTU and Ratatouille
        foreach (GameVersion game in new[] { GameVersion.ROTU, GameVersion.Ratatouille })
        {
            TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHosts(
                AssetTemplate.Checkpoint,
                new Vector3(1f, 2f, 3f),
                autoLayers: true,
                selectedLayerIndex: 0,
                game: game,
                platform: Platform.GameCube,
                containsAsset: _ => false);

            Assert.True(result.Succeeded, result.ErrorMessage);
            AssetHost host = Assert.Single(result.Hosts);
            Assert.True(host.IsEvilHopBacked);
            Assert.Null(host.LegacyAsset);
            Assert.Null(host.LoadDiagnostic);
            var checkpoint = Assert.IsType<CheckpointDynamicAsset>(host.EvilHopAsset);
            Assert.Equal(DynamicKind.Checkpoint, checkpoint.Kind);
            Assert.Equal((short)1, checkpoint.Physical.Version);
        }

        // 2. Light_Effect_Flicker in ROTU and Ratatouille: promotes both EffectLight and EffectLightEffectFlicker with FlickerFlags == 1 and intact LightEffectId link
        foreach (GameVersion game in new[] { GameVersion.ROTU, GameVersion.Ratatouille })
        {
            TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHosts(
                AssetTemplate.Light_Effect_Flicker,
                new Vector3(4f, 5f, 6f),
                autoLayers: true,
                selectedLayerIndex: 0,
                game: game,
                platform: Platform.GameCube,
                containsAsset: _ => false);

            Assert.True(result.Succeeded, result.ErrorMessage);
            Assert.Equal(2, result.Hosts.Count);
            Assert.All(result.Hosts, h =>
            {
                Assert.True(h.IsEvilHopBacked);
                Assert.Null(h.LegacyAsset);
                Assert.Null(h.LoadDiagnostic);
            });

            var lightHost = Assert.Single(result.Hosts, h => h.EvilHopAsset is EffectLightDynamicAsset);
            var flickerHost = Assert.Single(result.Hosts, h => h.EvilHopAsset is EffectLightEffectFlickerDynamicAsset);

            var light = Assert.IsType<EffectLightDynamicAsset>(lightHost.EvilHopAsset);
            var flicker = Assert.IsType<EffectLightEffectFlickerDynamicAsset>(flickerHost.EvilHopAsset);
            Assert.Equal(DynamicKind.EffectLightEffectFlicker, flicker.Kind);
            Assert.Equal((short)1, flicker.Physical.Version);
            Assert.Equal(1u, flicker.Physical.FlickerFlags);
            Assert.Equal(flicker.Id, light.LightEffectId);
        }

        // 3. Light_Effect_Strobe in ROTU: promotes both EffectLight and EffectLightEffectStrobe with intact LightEffectId link
        TemplateHostPlacementResult strobeResult = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Light_Effect_Strobe,
            new Vector3(7f, 8f, 9f),
            autoLayers: true,
            selectedLayerIndex: 0,
            game: GameVersion.ROTU,
            platform: Platform.GameCube,
            containsAsset: _ => false);

        Assert.True(strobeResult.Succeeded, strobeResult.ErrorMessage);
        Assert.Equal(2, strobeResult.Hosts.Count);
        Assert.All(strobeResult.Hosts, h =>
        {
            Assert.True(h.IsEvilHopBacked);
            Assert.Null(h.LegacyAsset);
            Assert.Null(h.LoadDiagnostic);
        });

        var strobeLightHost = Assert.Single(strobeResult.Hosts, h => h.EvilHopAsset is EffectLightDynamicAsset);
        var strobeHost = Assert.Single(strobeResult.Hosts, h => h.EvilHopAsset is EffectLightEffectStrobeDynamicAsset);

        var strobeLight = Assert.IsType<EffectLightDynamicAsset>(strobeLightHost.EvilHopAsset);
        var strobe = Assert.IsType<EffectLightEffectStrobeDynamicAsset>(strobeHost.EvilHopAsset);
        Assert.Equal(DynamicKind.EffectLightEffectStrobe, strobe.Kind);
        Assert.Equal((short)1, strobe.Physical.Version);
        Assert.Equal(strobe.Id, strobeLight.LightEffectId);
    }
}
