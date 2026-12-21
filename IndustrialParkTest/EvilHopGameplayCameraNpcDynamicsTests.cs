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
using EvilAsset = EvilHop.Assets.Asset;
using EvilPhysical = EvilHop.Assets.Physical;
using NumVector2 = System.Numerics.Vector2;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopGameplayCameraNpcDynamicsTests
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

    private static readonly DynamicKind[] All33DynamicKinds =
    [
        // Gameplay (15)
        DynamicKind.BoulderGenerator,
        DynamicKind.BulletMark,
        DynamicKind.BulletTime,
        DynamicKind.BungeeDrop,
        DynamicKind.BungeeHook,
        DynamicKind.Grapple,
        DynamicKind.Hangable,
        DynamicKind.JSPExtraData,
        DynamicKind.LaserBeam,
        DynamicKind.RubbleGenerator,
        DynamicKind.Taxi,
        DynamicKind.TextBox,
        DynamicKind.TrainJunction,
        DynamicKind.Turret,
        DynamicKind.VentType,

        // Camera (6)
        DynamicKind.CameraBinaryPOI,
        DynamicKind.CameraParamAsset,
        DynamicKind.CameraTransitionTime,
        DynamicKind.CameraTweak,
        DynamicKind.DashCameraSpline,
        DynamicKind.RbandCameraAsset,

        // Carryable-property (4)
        DynamicKind.CarryingCarryablePropertyGenericUseProperty,
        DynamicKind.CarryingCarryablePropertyUsePropertyAttract,
        DynamicKind.CarryingCarryablePropertyUsePropertyRepel,
        DynamicKind.CarryingCarryablePropertyUsePropertySwipe,

        // Context-object and interaction (5)
        DynamicKind.ContextObjectPoleSwing,
        DynamicKind.ContextObjectTightrope,
        DynamicKind.InteractionLaunch,
        DynamicKind.InteractionLift,
        DynamicKind.InteractionTurn,

        // NPC (3)
        DynamicKind.NPCGroup,
        DynamicKind.NPCNPCCustomAV,
        DynamicKind.NPCSettings
    ];

    private static readonly Type[] TwentyEightPhysicalTypes =
    [
        typeof(BoulderGeneratorDynamicAsset),
        typeof(BulletMarkDynamicAsset),
        typeof(BulletTimeDynamicAsset),
        typeof(BungeeDropDynamicAsset),
        typeof(BungeeHookDynamicAsset),
        typeof(GrappleDynamicAsset),
        typeof(HangableDynamicAsset),
        typeof(LaserBeamDynamicAsset),
        typeof(RubbleGeneratorDynamicAsset),
        typeof(TextBoxDynamicAsset),
        typeof(TrainJunctionDynamicAsset),
        typeof(TurretDynamicAsset),
        typeof(CameraBinaryPOIDynamicAsset),
        typeof(CameraParamAssetDynamicAsset),
        typeof(CameraTransitionTimeDynamicAsset),
        typeof(CameraTweakDynamicAsset),
        typeof(RbandCameraAssetDynamicAsset),
        typeof(CarryingCarryablePropertyGenericUsePropertyDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertyAttractDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertyRepelDynamicAsset),
        typeof(CarryingCarryablePropertyUsePropertySwipeDynamicAsset),
        typeof(ContextObjectPoleSwingDynamicAsset),
        typeof(ContextObjectTightropeDynamicAsset),
        typeof(InteractionLaunchDynamicAsset),
        typeof(InteractionTurnDynamicAsset),
        typeof(NPCGroupDynamicAsset),
        typeof(NPCNPCCustomAVDynamicAsset),
        typeof(NPCSettingsDynamicAsset)
    ];

    private static readonly Type[] FiveTopLevelOnlyTypes =
    [
        typeof(DashCameraSplineDynamicAsset),
        typeof(InteractionLiftDynamicAsset),
        typeof(JSPExtraDataDynamicAsset),
        typeof(TaxiDynamicAsset),
        typeof(VentTypeDynamicAsset)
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

    public EvilHopGameplayCameraNpcDynamicsTests()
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
    public void Policy_OptsInAll33GameplayCameraNpcDynamicKinds_AndCreatesTypedDefaultsAcrossSupportedGames()
    {
        Assert.Equal(33, All33DynamicKinds.Length);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in All33DynamicKinds)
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
    public void TextBox_DefaultCreationAlignsLayoutVersion_AndRoundTripPreservesMismatchedLayoutVersion()
    {
        (GameVersion Game, short ExpectedVersion)[] expectedByGame =
        [
            (GameVersion.BFBB, 1),
            (GameVersion.Incredibles, 3),
            (GameVersion.TSSM, 3),
            (GameVersion.ROTU, 4),
            (GameVersion.Ratatouille, 4)
        ];

        foreach (var (game, expectedVersion) in expectedByGame)
        {
            var record = new AssetRecord
            {
                AssetID = AssetRecord.BKDRHash($"TEXTBOX_{game}"),
                AssetName = $"TEXTBOX_{game}",
                AssetType = AssetType.Dynamic,
                AssetKind = AssetKind.FromDynamic(DynamicKind.TextBox),
                Game = game,
                Platform = Platform.GameCube
            };

            Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(record, game, Platform.GameCube, out AssetRecord populated));
            var host = AssetHost.FromRecord(populated, preferEvilHop: true);
            var textBox = Assert.IsType<TextBoxDynamicAsset>(host.EvilHopAsset);
            Assert.Equal(expectedVersion, textBox.Physical.Version);
            Assert.Equal(expectedVersion, textBox.Physical.LayoutVersion);
        }

        // Preserve mismatched Physical.LayoutVersion (e.g., header Version=3 with v1 byte layout) on archive round-trip
        var mismatched = new TextBoxDynamicAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "MISMATCHED_TEXTBOX",
            TextId = new AssetId(0x61000002u)
        };
        mismatched.Physical.Version = 3;
        mismatched.Physical.LayoutVersion = 1;
        mismatched.Physical.BoundsSize = new NumVector2(200f, 100f);

        var mismatchedHost = AssetHost.FromEvilHop(mismatched, GameVersion.Incredibles, Platform.GameCube);
        AssetRecord written = mismatchedHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube);

        var reloadedHost = AssetHost.FromRecord(written, preferEvilHop: true);
        Assert.True(reloadedHost.IsEvilHopBacked);
        var reloaded = Assert.IsType<TextBoxDynamicAsset>(reloadedHost.EvilHopAsset);
        Assert.Equal((short)3, reloaded.Physical.Version);
        Assert.Equal((short)1, reloaded.Physical.LayoutVersion);
        Assert.Equal(0x61000002u, reloaded.TextId.Value);
        Assert.Equal(new NumVector2(200f, 100f), reloaded.Physical.BoundsSize);
        Assert.Equal(written.Data, reloadedHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube).Data);
    }

    [Fact]
    public void PropertyGridMetadata_Exposes28PhysicalTypes_Hides5TopLevelTypes_Unhides7Fields_AndHidesInternalFields()
    {
        Assert.Equal(28, TwentyEightPhysicalTypes.Length);
        Assert.Equal(5, FiveTopLevelOnlyTypes.Length);

        foreach (Type type in TwentyEightPhysicalTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(type)!;
            PropertyDescriptorCollection props = GetPhysicalSubProperties(instance, out _);
            Assert.True(props.Count > 0, $"Expected {type.Name}.Physical to expose browsable sub-properties.");
        }

        foreach (Type type in FiveTopLevelOnlyTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(type)!;
            PropertyDescriptor typeLevelPhysical = TypeDescriptor.GetProperties(type)[nameof(EvilAsset.Physical)];
            Assert.NotNull(typeLevelPhysical);
            Assert.False(typeLevelPhysical.IsBrowsable, $"Expected {type.Name}.Physical to remain hidden.");
            Assert.Null(TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(instance))[nameof(EvilAsset.Physical)]);
        }

        // 7 colliding gameplay properties remain browsable and writable
        var bulletMark = new BulletMarkDynamicAsset();
        PropertyDescriptorCollection bulletMarkProps = GetPhysicalSubProperties(bulletMark, out object bulletMarkPhys);
        bulletMarkProps[nameof(EvilPhysical.IBulletMarkDynamicAsset.Size)]!.SetValue(bulletMarkPhys, 4.5f);
        Assert.Equal(4.5f, bulletMark.Physical.Size);

        var poleSwing = new ContextObjectPoleSwingDynamicAsset();
        PropertyDescriptorCollection poleSwingProps = GetPhysicalSubProperties(poleSwing, out object poleSwingPhys);
        poleSwingProps[nameof(EvilPhysical.IContextObjectPoleSwingDynamicAsset.Length)]!.SetValue(poleSwingPhys, 8.25f);
        Assert.Equal(8.25f, poleSwing.Physical.Length);

        var rubble = new RubbleGeneratorDynamicAsset();
        PropertyDescriptorCollection rubbleProps = GetPhysicalSubProperties(rubble, out object rubblePhys);
        rubbleProps[nameof(EvilPhysical.IRubbleGeneratorDynamicAsset.MaxRotationCount)]!.SetValue(rubblePhys, 9u);
        rubbleProps[nameof(EvilPhysical.IRubbleGeneratorDynamicAsset.MinRotationCount)]!.SetValue(rubblePhys, 3u);
        Assert.Equal(9u, rubble.Physical.MaxRotationCount);
        Assert.Equal(3u, rubble.Physical.MinRotationCount);

        var textBox = new TextBoxDynamicAsset();
        PropertyDescriptorCollection textBoxProps = GetPhysicalSubProperties(textBox, out object textBoxPhys);
        textBoxProps[nameof(EvilPhysical.ITextBoxDynamicAsset.BoundsSize)]!.SetValue(textBoxPhys, new NumVector2(300f, 150f));
        textBoxProps[nameof(EvilPhysical.ITextBoxDynamicAsset.Size)]!.SetValue(textBoxPhys, new NumVector2(18f, 22f));
        Assert.Equal(new NumVector2(300f, 150f), textBox.Physical.BoundsSize);
        Assert.Equal(new NumVector2(18f, 22f), textBox.Physical.Size);

        var turret = new TurretDynamicAsset();
        PropertyDescriptorCollection turretProps = GetPhysicalSubProperties(turret, out object turretPhys);
        turretProps[nameof(EvilPhysical.ITurretDynamicAsset.TargetTextureSize)]!.SetValue(turretPhys, new NumVector2(48f, 48f));
        Assert.Equal(new NumVector2(48f, 48f), turret.Physical.TargetTextureSize);

        // ModelOffset, ModelCount, and ColorAnimType remain hidden
        Assert.Null(rubbleProps[nameof(EvilPhysical.IRubbleGeneratorDynamicAsset.ModelOffset)]);
        Assert.Null(rubbleProps[nameof(EvilPhysical.IRubbleGeneratorDynamicAsset.ModelCount)]);

        PropertyDescriptorCollection laserProps = GetPhysicalSubProperties(new LaserBeamDynamicAsset(), out _);
        Assert.Null(laserProps[nameof(EvilPhysical.ILaserBeamDynamicAsset.ColorAnimType)]);
    }

    [Fact]
    public void LaserBeam_ColorAnimationConverter_SwitchesSubtypesAndSyncsDiscriminator()
    {
        var laserBeam = new LaserBeamDynamicAsset { Id = new AssetId(0x62000001u), Name = "LASER_TEST" };
        laserBeam.Physical.Version = 2;

        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(laserBeam);
        PropertyDescriptor colorAnimProp = TypeDescriptor.GetProperties(wrapped)[nameof(LaserBeamDynamicAsset.ColorAnimation)];
        Assert.NotNull(colorAnimProp);
        var converter = Assert.IsType<EvilHopLaserBeamColorAnimationConverter>(colorAnimProp.Converter);
        var refreshAttr = colorAnimProp.Attributes.OfType<RefreshPropertiesAttribute>().SingleOrDefault();
        Assert.NotNull(refreshAttr);
        Assert.Equal(RefreshProperties.All, refreshAttr.RefreshProperties);

        string[] standardValues = converter.GetStandardValues(null)!.Cast<string>().ToArray();
        Assert.Equal(["None", "Pulse", "Flicker"], standardValues);

        object pulse = converter.ConvertFrom("Pulse");
        colorAnimProp.SetValue(wrapped, pulse);
        Assert.IsType<LaserBeamDynamicAsset.ColorAnimationData.Pulse>(laserBeam.ColorAnimation);
        Assert.Equal((byte)1, laserBeam.Physical.ColorAnimType);

        object flicker = converter.ConvertFrom("Flicker");
        colorAnimProp.SetValue(wrapped, flicker);
        Assert.IsType<LaserBeamDynamicAsset.ColorAnimationData.Flicker>(laserBeam.ColorAnimation);
        Assert.Equal((byte)2, laserBeam.Physical.ColorAnimType);

        object none = converter.ConvertFrom("None");
        colorAnimProp.SetValue(wrapped, none);
        Assert.IsType<LaserBeamDynamicAsset.ColorAnimationData.None>(laserBeam.ColorAnimation);
        Assert.Equal((byte)0, laserBeam.Physical.ColorAnimType);
    }

    [Fact]
    public void RubbleGenerator_CollectionEditor_AndAddSelectedAdapter_ManageModels()
    {
        var rubble = new RubbleGeneratorDynamicAsset { Id = new AssetId(0x63000001u), Name = "RUBBLE_TEST" };
        rubble.Physical.Version = 5;
        rubble.Models.Add(new AssetId(0x70000001u));
        rubble.Models.Add(new AssetId(0u));

        // Collection editor registration
        PropertyDescriptor modelsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(rubble))[nameof(RubbleGeneratorDynamicAsset.Models)];
        Assert.NotNull(modelsProp);
        Assert.Equal("Dynamic", modelsProp.Category);
        Assert.IsType<AssetPropertyCollectionEditor>(modelsProp.GetEditor(typeof(UITypeEditor)));

        // AddSelected adapter via AssetEditorActionCoordinator
        var host = AssetHost.FromEvilHop(rubble, GameVersion.Incredibles, Platform.GameCube);
        int hardChangeNotifies = 0;
        host.AssetPropertyChanged += hard => { if (hard) hardChangeNotifies++; };

        Assert.True(AssetEditorActionCoordinator.CanSetupAddSelected(host));
        Assert.Equal("models", AssetEditorActionCoordinator.GetAddSelectedItemsText(host));
        Assert.Equal([0x70000001u], AssetEditorActionCoordinator.GetAddSelectedItems(host));

        Assert.True(AssetEditorActionCoordinator.AddSelectedItemsToHost(
            host,
            [0u, 0x70000001u, 0x70000002u, 0x70000002u, 0x70000003u]));
        Assert.Equal([0x70000001u, 0x70000002u, 0x70000003u], AssetEditorActionCoordinator.GetAddSelectedItems(host));
        Assert.Equal(1, hardChangeNotifies);
    }

    [Fact]
    public void ReferenceMetadata_EnforcesAll10ValidReferenceRequiredKinds_AndNpcCustomAvAnimationId()
    {
        (Type Type, string PropertyName)[] requiredProperties =
        [
            (typeof(BoulderGeneratorDynamicAsset), nameof(BoulderGeneratorDynamicAsset.ObjectId)),
            (typeof(BungeeDropDynamicAsset), nameof(BungeeDropDynamicAsset.MarkerId)),
            (typeof(BungeeHookDynamicAsset), nameof(BungeeHookDynamicAsset.EntityId)),
            (typeof(DashCameraSplineDynamicAsset), nameof(DashCameraSplineDynamicAsset.SplineId)),
            (typeof(GrappleDynamicAsset), nameof(GrappleDynamicAsset.ObjectId)),
            (typeof(HangableDynamicAsset), nameof(HangableDynamicAsset.ObjectId)),
            (typeof(InteractionLaunchDynamicAsset), nameof(InteractionLaunchDynamicAsset.LaunchObjectId)),
            (typeof(InteractionLaunchDynamicAsset), nameof(InteractionLaunchDynamicAsset.TargetId)),
            (typeof(JSPExtraDataDynamicAsset), nameof(JSPExtraDataDynamicAsset.JSPId)),
            (typeof(JSPExtraDataDynamicAsset), nameof(JSPExtraDataDynamicAsset.GroupId)),
            (typeof(RubbleGeneratorDynamicAsset), nameof(RubbleGeneratorDynamicAsset.Models)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.MarkerId)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.CameraId)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.PortalId)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.TalkBoxId)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.TextId)),
            (typeof(TaxiDynamicAsset), nameof(TaxiDynamicAsset.TaxiId))
        ];

        foreach (var (type, propName) in requiredProperties)
        {
            PropertyDescriptor prop = TypeDescriptor.GetProperties(type)[propName];
            Assert.NotNull(prop);
            Assert.True(
                AssetReferenceMetadataResolver.IsValidReferenceRequired(prop),
                $"Expected {type.Name}.{propName} to have ValidReferenceRequired.");
        }

        // Verify zero/missing required fields emit verification warnings
        var service = new DefaultAssetVerificationService(new StubArchiveContext(0x74000001u));
        var taxiZero = new TaxiDynamicAsset { Id = new AssetId(0x74000010u), Name = "TAXI_ZERO" };
        var taxiWarnings = new List<string>();
        service.VerifyAsset(taxiZero, taxiWarnings);
        Assert.Contains(taxiWarnings, w => w.Contains(nameof(TaxiDynamicAsset.MarkerId)));
        Assert.Contains(taxiWarnings, w => w.Contains(nameof(TaxiDynamicAsset.PortalId)));

        // INPCNPCCustomAVDynamicAsset.AnimationId UInt32 hex reference metadata & verification
        const uint missingAnimId = 0x7400DEADu;
        var customAv = new NPCNPCCustomAVDynamicAsset { Id = new AssetId(0x74000020u), Name = "CUSTOM_AV" };
        PropertyDescriptorCollection physProps = GetPhysicalSubProperties(customAv, out object physObj);
        PropertyDescriptor animIdProp = physProps[nameof(EvilPhysical.INPCNPCCustomAVDynamicAsset.AnimationId)];
        Assert.NotNull(animIdProp);
        Assert.True(animIdProp.IsBrowsable);
        Assert.Equal(typeof(uint), animIdProp.PropertyType);
        Assert.IsType<UInt32AssetIdHexTypeConverter>(animIdProp.Converter);
        Assert.IsType<AssetIDEditor>(animIdProp.GetEditor(typeof(UITypeEditor)));
        Assert.True(AssetReferenceMetadataResolver.IsAssetReference(animIdProp));

        animIdProp.SetValue(physObj, missingAnimId);
        Assert.Equal(missingAnimId, customAv.Physical.AnimationId);

        var customAvWarnings = new List<string>();
        service.VerifyAsset(customAv, customAvWarnings);
        Assert.Contains(customAvWarnings, w => w.Contains(nameof(EvilPhysical.INPCNPCCustomAVDynamicAsset.AnimationId)) && w.Contains($"0x{missingAnimId:X8}"));
    }

    [Fact]
    public void ReferenceMetadata_ExposesCarryablePropertyAnimCodeAndUseAnimCodeAsUInt32AssetReferences()
    {
        const uint existingId = 0x74100001u;
        const uint missingId = 0x7410DEADu;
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

        // AnimCode on all four carryable-property subclasses via ICarryingCarryablePropertyDynamicAsset
        EvilAsset[] carryableAssets =
        [
            new CarryingCarryablePropertyGenericUsePropertyDynamicAsset { Id = new AssetId(0x74100010u), Name = "CARRY_GENERIC" },
            new CarryingCarryablePropertyUsePropertyAttractDynamicAsset { Id = new AssetId(0x74100020u), Name = "CARRY_ATTRACT" },
            new CarryingCarryablePropertyUsePropertyRepelDynamicAsset { Id = new AssetId(0x74100030u), Name = "CARRY_REPEL" },
            new CarryingCarryablePropertyUsePropertySwipeDynamicAsset { Id = new AssetId(0x74100040u), Name = "CARRY_SWIPE" }
        ];

        foreach (EvilAsset asset in carryableAssets)
        {
            AssertUInt32ReferenceProperty(
                asset,
                nameof(EvilPhysical.ICarryingCarryablePropertyDynamicAsset.AnimCode),
                missingId,
                service);
        }

        // UseAnimCode on GenericUseProperty and UsePropertySwipe
        AssertUInt32ReferenceProperty(
            carryableAssets[0],
            nameof(EvilPhysical.ICarryingCarryablePropertyGenericUsePropertyDynamicAsset.UseAnimCode),
            missingId + 1u,
            service);
        AssertUInt32ReferenceProperty(
            carryableAssets[3],
            nameof(EvilPhysical.ICarryingCarryablePropertyUsePropertySwipeDynamicAsset.UseAnimCode),
            missingId + 2u,
            service);
    }

    [Fact]
    public void FormatInfo_MatchesLegacyAssetInfo_ForAll33DynamicKinds()
    {
        const uint refA = 0x11223344u;
        const uint refB = 0x55667788u;
        static string FormatHex(uint id) => HexUIntTypeConverter.StringFromAssetID(id);

        // 18 overridden kinds
        var boulderGen = new BoulderGeneratorDynamicAsset { Id = new AssetId(0x2001u), ObjectId = new AssetId(refA) };
        boulderGen.Physical.Version = 1;
        AssertFormatInfoParity(boulderGen, GameVersion.BFBB, FormatHex(refA));

        var bulletMark = new BulletMarkDynamicAsset { Id = new AssetId(0x2002u), TextureId = new AssetId(refA) };
        bulletMark.Physical.Version = 1;
        AssertFormatInfoParity(bulletMark, GameVersion.Incredibles, FormatHex(refA));

        var bungeeDrop = new BungeeDropDynamicAsset { Id = new AssetId(0x2003u), MarkerId = new AssetId(refA) };
        bungeeDrop.Physical.Version = 2;
        AssertFormatInfoParity(bungeeDrop, GameVersion.BFBB, FormatHex(refA));

        var bungeeHook = new BungeeHookDynamicAsset { Id = new AssetId(0x2004u), EntityId = new AssetId(refA) };
        bungeeHook.Physical.Version = 13;
        AssertFormatInfoParity(bungeeHook, GameVersion.BFBB, FormatHex(refA));

        var camBinary = new CameraBinaryPOIDynamicAsset { Id = new AssetId(0x2005u), TargetId = new AssetId(refA) };
        camBinary.Physical.Version = 1;
        AssertFormatInfoParity(camBinary, GameVersion.Incredibles, FormatHex(refA));

        var camTransition = new CameraTransitionTimeDynamicAsset { Id = new AssetId(0x2006u), DestinationCameraId = new AssetId(refA) };
        camTransition.Physical.Version = 1;
        AssertFormatInfoParity(camTransition, GameVersion.Incredibles, FormatHex(refA));

        var poleSwing = new ContextObjectPoleSwingDynamicAsset { Id = new AssetId(0x2007u), PoleId = new AssetId(refA) };
        poleSwing.Physical.Version = 1;
        AssertFormatInfoParity(poleSwing, GameVersion.Ratatouille, FormatHex(refA));

        var tightrope = new ContextObjectTightropeDynamicAsset { Id = new AssetId(0x2008u), CurveId = new AssetId(refA) };
        tightrope.Physical.Version = 3;
        AssertFormatInfoParity(tightrope, GameVersion.Ratatouille, FormatHex(refA));

        var dashCamSpline = new DashCameraSplineDynamicAsset { Id = new AssetId(0x2009u), SplineId = new AssetId(refA) };
        dashCamSpline.Physical.Version = 1;
        AssertFormatInfoParity(dashCamSpline, GameVersion.Incredibles, FormatHex(refA));

        var grapple = new GrappleDynamicAsset { Id = new AssetId(0x200Au), ObjectId = new AssetId(refA) };
        grapple.Physical.Version = 1;
        AssertFormatInfoParity(grapple, GameVersion.Incredibles, FormatHex(refA));

        var hangable = new HangableDynamicAsset { Id = new AssetId(0x200Bu), ObjectId = new AssetId(refA) };
        hangable.Physical.Version = 1;
        AssertFormatInfoParity(hangable, GameVersion.Incredibles, FormatHex(refA));

        var launch = new InteractionLaunchDynamicAsset { Id = new AssetId(0x200Cu), LaunchObjectId = new AssetId(refA) };
        launch.Physical.Version = 1;
        AssertFormatInfoParity(launch, GameVersion.Incredibles, FormatHex(refA));

        var jspExtra = new JSPExtraDataDynamicAsset { Id = new AssetId(0x200Du), JSPId = new AssetId(refA), GroupId = new AssetId(refB) };
        jspExtra.Physical.Version = 1;
        AssertFormatInfoParity(jspExtra, GameVersion.Incredibles, $"{FormatHex(refA)} {FormatHex(refB)}");

        var laserBeam = new LaserBeamDynamicAsset { Id = new AssetId(0x200Eu), TargetId = new AssetId(refA) };
        laserBeam.Physical.Version = 2;
        AssertFormatInfoParity(laserBeam, GameVersion.Incredibles, FormatHex(refA));

        var rubbleGen = new RubbleGeneratorDynamicAsset { Id = new AssetId(0x200Fu) };
        rubbleGen.Physical.Version = 5;
        rubbleGen.Models.Add(new AssetId(refA));
        rubbleGen.Models.Add(new AssetId(refB));
        AssertFormatInfoParity(rubbleGen, GameVersion.Incredibles, "2 models");

        var taxi = new TaxiDynamicAsset { Id = new AssetId(0x2010u), MarkerId = new AssetId(refA), PortalId = new AssetId(refB) };
        taxi.Physical.Version = 1;
        AssertFormatInfoParity(taxi, GameVersion.BFBB, $"{FormatHex(refA)} {FormatHex(refB)}");

        var textBox = new TextBoxDynamicAsset { Id = new AssetId(0x2011u), TextId = new AssetId(refA) };
        textBox.Physical.Version = 1;
        textBox.Physical.LayoutVersion = 1;
        AssertFormatInfoParity(textBox, GameVersion.BFBB, FormatHex(refA));

        var turret = new TurretDynamicAsset { Id = new AssetId(0x2012u), BaseObjectId = new AssetId(refA) };
        turret.Physical.Version = 1;
        AssertFormatInfoParity(turret, GameVersion.Incredibles, FormatHex(refA));

        // 15 empty AssetInfo kinds
        DynamicKind[] emptyKinds =
        [
            DynamicKind.BulletTime,
            DynamicKind.TrainJunction,
            DynamicKind.VentType,
            DynamicKind.CameraParamAsset,
            DynamicKind.CameraTweak,
            DynamicKind.RbandCameraAsset,
            DynamicKind.CarryingCarryablePropertyGenericUseProperty,
            DynamicKind.CarryingCarryablePropertyUsePropertyAttract,
            DynamicKind.CarryingCarryablePropertyUsePropertyRepel,
            DynamicKind.CarryingCarryablePropertyUsePropertySwipe,
            DynamicKind.InteractionLift,
            DynamicKind.InteractionTurn,
            DynamicKind.NPCGroup,
            DynamicKind.NPCNPCCustomAV,
            DynamicKind.NPCSettings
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
    public void AssetFactory_AllTemplatesInBatch_PromoteCleanlyToEvilHopHosts()
    {
        (AssetTemplate Template, GameVersion Game, DynamicKind ExpectedKind, Type ExpectedEvilType, short? ExpectedVersion)[] cases =
        [
            (AssetTemplate.Boulder_Generator, GameVersion.BFBB, DynamicKind.BoulderGenerator, typeof(BoulderGeneratorDynamicAsset), 1),
            (AssetTemplate.Cam_Tweak, GameVersion.BFBB, DynamicKind.CameraTweak, typeof(CameraTweakDynamicAsset), 1),
            (AssetTemplate.Cam_Tweak, GameVersion.Ratatouille, DynamicKind.CameraTweak, typeof(CameraTweakDynamicAsset), 2),
            (AssetTemplate.Duplicatotron_Settings, GameVersion.BFBB, DynamicKind.NPCSettings, typeof(NPCSettingsDynamicAsset), 2),
            (AssetTemplate.NPC_Settings_Object, GameVersion.BFBB, DynamicKind.NPCSettings, typeof(NPCSettingsDynamicAsset), 2),
            (AssetTemplate.Bungee_Hook, GameVersion.BFBB, DynamicKind.BungeeHook, typeof(BungeeHookDynamicAsset), 13),
            (AssetTemplate.Rubble_Generator, GameVersion.Incredibles, DynamicKind.RubbleGenerator, typeof(RubbleGeneratorDynamicAsset), 5),
            (AssetTemplate.Rubble_Generator, GameVersion.ROTU, DynamicKind.RubbleGenerator, typeof(RubbleGeneratorDynamicAsset), 8),
            (AssetTemplate.Carryable_Property_Generic, GameVersion.Ratatouille, DynamicKind.CarryingCarryablePropertyGenericUseProperty, typeof(CarryingCarryablePropertyGenericUsePropertyDynamicAsset), 1),
            (AssetTemplate.Carryable_Property_Attract, GameVersion.Ratatouille, DynamicKind.CarryingCarryablePropertyUsePropertyAttract, typeof(CarryingCarryablePropertyUsePropertyAttractDynamicAsset), 1),
            (AssetTemplate.Carryable_Property_Repel, GameVersion.Ratatouille, DynamicKind.CarryingCarryablePropertyUsePropertyRepel, typeof(CarryingCarryablePropertyUsePropertyRepelDynamicAsset), 1),
            (AssetTemplate.Carryable_Property_Swipe, GameVersion.Ratatouille, DynamicKind.CarryingCarryablePropertyUsePropertySwipe, typeof(CarryingCarryablePropertyUsePropertySwipeDynamicAsset), 1),
            (AssetTemplate.Pole_Swing, GameVersion.Ratatouille, DynamicKind.ContextObjectPoleSwing, typeof(ContextObjectPoleSwingDynamicAsset), 1),
            (AssetTemplate.Tightrope, GameVersion.Ratatouille, DynamicKind.ContextObjectTightrope, typeof(ContextObjectTightropeDynamicAsset), 3)
        ];

        foreach (var (template, game, expectedKind, expectedEvilType, expectedVersion) in cases)
        {
            List<IndustrialPark.Assets.Asset> generated = AssetFactory.GenerateTemplate(
                game,
                Platform.GameCube,
                _ => false,
                template,
                $"TEST_{template}_{game}",
                Vector3.Zero);

            Assert.NotEmpty(generated);

            // Promote every generated asset (including companion assets like Bungee_Hook_SIMP / BUNGEE_MARKER)
            AssetHost primaryHost = null;
            foreach (IndustrialPark.Assets.Asset legacy in generated)
            {
                AssetHost host = Archive.CreateDefaultAssetHost(legacy, game, Platform.GameCube);
                Assert.True(host.IsEvilHopBacked, $"Expected {template} ({legacy.assetType}) to promote to EvilHop host.");
                Assert.Null(host.LegacyAsset);
                Assert.Null(host.LoadDiagnostic);

                if (host.AssetKind == AssetKind.FromDynamic(expectedKind))
                    primaryHost = host;
            }

            Assert.NotNull(primaryHost);
            Assert.IsType(expectedEvilType, primaryHost.EvilHopAsset);
            var dyna = Assert.IsAssignableFrom<DynamicAsset>(primaryHost.EvilHopAsset);
            Assert.Equal(expectedKind, dyna.Kind);
            if (expectedVersion.HasValue)
                Assert.Equal(expectedVersion.Value, dyna.Physical.Version);
        }

        // Bungee_Drop: legacy DynaGObjectBungeeDrop uses constVersion=1 (Untyped in EvilHop v0.10.0),
        // so the unmodified template stays safely on legacy while its companion Marker promotes to EvilHop;
        // a v2 BungeeDrop (the EvilHop-typed BFBB/TSSM version) promotes cleanly to BungeeDropDynamicAsset.
        List<IndustrialPark.Assets.Asset> bungeeDropGenerated = AssetFactory.GenerateTemplate(
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false,
            AssetTemplate.Bungee_Drop,
            "TEST_BUNGEE_DROP_BFBB",
            Vector3.Zero);

        var legacyBungeeDrop = Assert.Single(bungeeDropGenerated.OfType<DynaGObjectBungeeDrop>());
        var legacyBungeeMarker = Assert.Single(bungeeDropGenerated.OfType<AssetMRKR>());
        AssetHost markerHost = Archive.CreateDefaultAssetHost(legacyBungeeMarker, GameVersion.BFBB, Platform.GameCube);
        Assert.True(markerHost.IsEvilHopBacked);
        Assert.IsType<MarkerAsset>(markerHost.EvilHopAsset);

        AssetHost bungeeDropV1Host = Archive.CreateDefaultAssetHost(legacyBungeeDrop, GameVersion.BFBB, Platform.GameCube);
        Assert.False(bungeeDropV1Host.IsEvilHopBacked);
        Assert.Same(legacyBungeeDrop, bungeeDropV1Host.LegacyAsset);
        Assert.Null(bungeeDropV1Host.LoadDiagnostic);

        legacyBungeeDrop.Version = 2;
        AssetHost bungeeDropV2Host = Archive.CreateDefaultAssetHost(legacyBungeeDrop, GameVersion.BFBB, Platform.GameCube);
        Assert.True(bungeeDropV2Host.IsEvilHopBacked);
        Assert.Null(bungeeDropV2Host.LegacyAsset);
        Assert.Null(bungeeDropV2Host.LoadDiagnostic);
        var evilBungeeDrop = Assert.IsType<BungeeDropDynamicAsset>(bungeeDropV2Host.EvilHopAsset);
        Assert.Equal(DynamicKind.BungeeDrop, evilBungeeDrop.Kind);
        Assert.Equal((short)2, evilBungeeDrop.Physical.Version);
        Assert.Equal(legacyBungeeMarker.assetID, evilBungeeDrop.MarkerId.Value);
        Assert.Equal(1u, evilBungeeDrop.Physical.SetViewAngle);
    }
}
