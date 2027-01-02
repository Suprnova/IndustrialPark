using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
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
using EvilAsset = EvilHop.Assets.Asset;
using EvilPhysical = EvilHop.Assets.Physical;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Assets;

[Collection("Asset reference display")]
public sealed class EvilHopUiAndHudDynamicsTests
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

    private static readonly DynamicKind[] TwelveUiAndHudDynamicKinds =
    [
        // UI (6)
        DynamicKind.UIBox,
        DynamicKind.UIController,
        DynamicKind.UIImage,
        DynamicKind.UIModel,
        DynamicKind.UIText,
        DynamicKind.UITextUserString,

        // HUD (6)
        DynamicKind.HUDCompassSystem,
        DynamicKind.HUDImage,
        DynamicKind.HUDMeterFont,
        DynamicKind.HUDMeterUnit,
        DynamicKind.HUDModel,
        DynamicKind.HUDText
    ];

    private static readonly Type[] TwelveUiAndHudDynamicTypes =
    [
        typeof(UIBoxDynamicAsset),
        typeof(UIControllerDynamicAsset),
        typeof(UIImageDynamicAsset),
        typeof(UIModelDynamicAsset),
        typeof(UITextDynamicAsset),
        typeof(UITextUserStringDynamicAsset),
        typeof(HUDCompassSystemDynamicAsset),
        typeof(HUDImageDynamicAsset),
        typeof(HUDMeterFontDynamicAsset),
        typeof(HUDMeterUnitDynamicAsset),
        typeof(HUDModelDynamicAsset),
        typeof(HUDTextDynamicAsset)
    ];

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

    private sealed class SimpleContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    public EvilHopUiAndHudDynamicsTests()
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
    public void Policy_OptsInAllTwelveUiAndHudDynamicKinds_AndCreatesTypedDefaultsAcrossSupportedGames()
    {
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (DynamicKind kind in TwelveUiAndHudDynamicKinds)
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
                var dyna = Assert.IsAssignableFrom<DynamicAsset>(host.EvilHopAsset);
                Assert.Equal(kind, dyna.Kind);
                Assert.Equal(expectedVersion, dyna.Physical.Version);

                if (dyna is UIBoxDynamicAsset uiBox)
                    Assert.Equal(9, uiBox.Parts.Length);

                AssetRecord reserialized = host.ToAssetRecord(game, Platform.GameCube);
                Assert.Equal(populated.Data, reserialized.Data);
            }
        }
    }

    [Fact]
    public void FormatInfo_MatchesLegacyAssetInfo_ForAllTwelveUiAndHudDynamicKinds()
    {
        const uint refA = 0x11223344u;
        const uint refB = 0x55667788u;
        static string FormatHex(uint id) => HexUIntTypeConverter.StringFromAssetID(id);

        // 1. UIText
        var uiText = new UITextDynamicAsset { Id = new AssetId(0x1001u), TextId = new AssetId(refA) };
        uiText.Physical.Version = 2;
        AssertFormatInfoParity(uiText, GameVersion.Incredibles, FormatHex(refA));

        // 2. UITextUserString
        var uiTextUser = new UITextUserStringDynamicAsset { Id = new AssetId(0x1002u), TextId = new AssetId(refA) };
        uiTextUser.Physical.Version = 1;
        AssertFormatInfoParity(uiTextUser, GameVersion.Incredibles, FormatHex(refA));

        // 3. UIImage
        var uiImage = new UIImageDynamicAsset { Id = new AssetId(0x1003u), TextureId = new AssetId(refA) };
        uiImage.Physical.Version = 1;
        AssertFormatInfoParity(uiImage, GameVersion.Incredibles, FormatHex(refA));

        // 4. UIModel
        var uiModel = new UIModelDynamicAsset { Id = new AssetId(0x1004u) };
        uiModel.Physical.Version = 2;
        uiModel.Physical.ModelId = new AssetId(refA);
        AssertFormatInfoParity(uiModel, GameVersion.TSSM, FormatHex(refA));

        // 5. HUDText
        var hudText = new HUDTextDynamicAsset { Id = new AssetId(0x1005u), TextBoxId = new AssetId(refA), TextId = new AssetId(refB) };
        hudText.Physical.Version = 1;
        AssertFormatInfoParity(hudText, GameVersion.BFBB, $"{FormatHex(refA)} {FormatHex(refB)}");

        // 6. HUDModel
        var hudModel = new HUDModelDynamicAsset { Id = new AssetId(0x1006u), ModelId = new AssetId(refA) };
        hudModel.Physical.Version = 1;
        AssertFormatInfoParity(hudModel, GameVersion.BFBB, FormatHex(refA));

        // 7. HUDImage
        var hudImage = new HUDImageDynamicAsset { Id = new AssetId(0x1007u), TextureId = new AssetId(refA) };
        hudImage.Physical.Version = 1;
        AssertFormatInfoParity(hudImage, GameVersion.Incredibles, FormatHex(refA));

        // 8. HUDCompassSystem
        var compassSystem = new HUDCompassSystemDynamicAsset { Id = new AssetId(0x1008u), TextureId = new AssetId(refA) };
        compassSystem.Physical.Version = 3;
        AssertFormatInfoParity(compassSystem, GameVersion.Ratatouille, FormatHex(refA));

        // 9-12. Empty AssetInfo types: UIBox, UIController, HUDMeterFont, HUDMeterUnit
        var uiBox = new UIBoxDynamicAsset { Id = new AssetId(0x1009u) };
        uiBox.Physical.Version = 2;
        AssertFormatInfoParity(uiBox, GameVersion.Incredibles, string.Empty);

        var uiController = new UIControllerDynamicAsset { Id = new AssetId(0x100Au) };
        uiController.Physical.Version = 0;
        AssertFormatInfoParity(uiController, GameVersion.Incredibles, string.Empty);

        var hudMeterFont = new HUDMeterFontDynamicAsset { Id = new AssetId(0x100Bu) };
        hudMeterFont.Physical.Version = 3;
        AssertFormatInfoParity(hudMeterFont, GameVersion.BFBB, string.Empty);

        var hudMeterUnit = new HUDMeterUnitDynamicAsset { Id = new AssetId(0x100Cu) };
        hudMeterUnit.Physical.Version = 3;
        AssertFormatInfoParity(hudMeterUnit, GameVersion.BFBB, string.Empty);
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
    public void PropertyGridMetadata_ExposesPhysicalAndFiveHudSizeFields_AndProtectsUiBoxParts()
    {
        // All 12 UI and HUD types expose Physical with Dynamic category and EvilHopPhysicalTypeConverter
        foreach (Type type in TwelveUiAndHudDynamicTypes)
        {
            var instance = (EvilAsset)Activator.CreateInstance(type)!;
            PropertyDescriptorCollection props = GetPhysicalSubProperties(instance, out _);
            Assert.True(props.Count > 0, $"Expected {type.Name}.Physical to expose browsable sub-properties.");
        }

        // Five unhidden HUD size fields are browsable and writable
        HUDDynamicAsset[] hudAssets =
        [
            new HUDImageDynamicAsset(),
            new HUDModelDynamicAsset(),
            new HUDTextDynamicAsset(),
            new HUDMeterFontDynamicAsset(),
            new HUDMeterUnitDynamicAsset()
        ];
        foreach (HUDDynamicAsset hud in hudAssets)
        {
            PropertyDescriptorCollection hudProps = GetPhysicalSubProperties(hud, out object hudPhys);
            PropertyDescriptor sizeProp = hudProps[nameof(EvilPhysical.IHUDDynamicAsset.Size)];
            Assert.NotNull(sizeProp);
            Assert.True(sizeProp.IsBrowsable);
            var expectedSize = new NumVector3(1.25f, 2.5f, 3.75f);
            sizeProp.SetValue(hudPhys, expectedSize);
            Assert.Equal(expectedSize, hud.Physical.Size);
        }

        var meterUnit = new HUDMeterUnitDynamicAsset();
        PropertyDescriptorCollection meterUnitProps = GetPhysicalSubProperties(meterUnit, out object meterUnitPhys);
        PropertyDescriptor model0SizeProp = meterUnitProps[nameof(EvilPhysical.IHUDMeterUnitDynamicAsset.Model0Size)];
        PropertyDescriptor model1SizeProp = meterUnitProps[nameof(EvilPhysical.IHUDMeterUnitDynamicAsset.Model1Size)];
        Assert.NotNull(model0SizeProp);
        Assert.NotNull(model1SizeProp);
        model0SizeProp.SetValue(meterUnitPhys, new NumVector3(0.5f, 0.75f, 1.0f));
        model1SizeProp.SetValue(meterUnitPhys, new NumVector3(1.5f, 1.75f, 2.0f));
        Assert.Equal(new NumVector3(0.5f, 0.75f, 1.0f), meterUnit.Physical.Model0Size);
        Assert.Equal(new NumVector3(1.5f, 1.75f, 2.0f), meterUnit.Physical.Model1Size);

        var compass = new HUDCompassSystemDynamicAsset();
        PropertyDescriptorCollection compassProps = GetPhysicalSubProperties(compass, out object compassPhys);
        PropertyDescriptor maxBeadSizeProp = compassProps[nameof(EvilPhysical.IHUDCompassSystemDynamicAsset.MaxBeadSize)];
        PropertyDescriptor minBeadSizeProp = compassProps[nameof(EvilPhysical.IHUDCompassSystemDynamicAsset.MinBeadSize)];
        Assert.NotNull(maxBeadSizeProp);
        Assert.NotNull(minBeadSizeProp);
        maxBeadSizeProp.SetValue(compassPhys, 4.0f);
        minBeadSizeProp.SetValue(compassPhys, 0.25f);
        Assert.Equal(4.0f, compass.Physical.MaxBeadSize);
        Assert.Equal(0.25f, compass.Physical.MinBeadSize);

        // UIBoxDynamicAsset.Parts preserves fixed-length 9-element collection editor protection
        var uiBox = new UIBoxDynamicAsset();
        Assert.Equal(9, uiBox.Parts.Length);
        PropertyDescriptor partsProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(uiBox))[nameof(UIBoxDynamicAsset.Parts)];
        Assert.NotNull(partsProp);
        Assert.IsType<AssetPropertyCollectionEditor>(partsProp.GetEditor(typeof(UITypeEditor)));
        AssetPropertyCollectionOptionsAttribute options = partsProp.Attributes
            .OfType<AssetPropertyCollectionOptionsAttribute>()
            .SingleOrDefault();
        Assert.NotNull(options);
        Assert.False(options.AllowAdd);
        Assert.False(options.AllowRemove);
        Assert.False(options.AllowCopy);
    }

    [Fact]
    public void ReferenceMetadata_EnforcesUiModelOptional_HudRequired_AndUiCustomHexReference()
    {
        const uint existingId = 0x71000001u;
        const uint missingId = 0x7100DEADu;
        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingId));

        // UIModelDynamicAsset.ModelId is optional (allows zero/unset)
        var uiModel = new UIModelDynamicAsset { Id = new AssetId(0x71000010u), Name = "UIMODEL_TEST" };
        PropertyDescriptor uiModelPhysProp = TypeDescriptor.GetProperties(uiModel)[nameof(UIModelDynamicAsset.Physical)];
        PropertyDescriptor uiModelIdProp = AssetReferenceStateCache.ResolveSegmentProperty(uiModel.Physical, nameof(IHasModel.ModelId), uiModelPhysProp);
        Assert.NotNull(uiModelIdProp);
        Assert.False(AssetReferenceMetadataResolver.IsValidReferenceRequired(uiModelIdProp));
        Assert.Equal(
            AssetReferencePropertyGrid.ReferenceState.Normal,
            AssetReferencePropertyGrid.ResolveReferenceState(uiModelIdProp, new AssetId(0u), [nameof(UIModelDynamicAsset.Physical), nameof(IHasModel.ModelId)], [uiModel]));

        var uiModelZeroWarnings = new List<string>();
        service.VerifyAsset(uiModel, uiModelZeroWarnings);
        Assert.Empty(uiModelZeroWarnings);

        // HUD required references: HUDImage.TextureId, HUDModel.ModelId, HUDText.TextBoxId, HUDText.TextId
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(
            TypeDescriptor.GetProperties(typeof(HUDImageDynamicAsset))[nameof(HUDImageDynamicAsset.TextureId)]));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(
            TypeDescriptor.GetProperties(typeof(HUDModelDynamicAsset))[nameof(HUDModelDynamicAsset.ModelId)]));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(
            TypeDescriptor.GetProperties(typeof(HUDTextDynamicAsset))[nameof(HUDTextDynamicAsset.TextBoxId)]));
        Assert.True(AssetReferenceMetadataResolver.IsValidReferenceRequired(
            TypeDescriptor.GetProperties(typeof(HUDTextDynamicAsset))[nameof(HUDTextDynamicAsset.TextId)]));

        var hudTextZero = new HUDTextDynamicAsset { Id = new AssetId(0x71000011u), Name = "HUDTEXT_ZERO" };
        var hudTextWarnings = new List<string>();
        service.VerifyAsset(hudTextZero, hudTextWarnings);
        Assert.Contains(hudTextWarnings, w => w.Contains(nameof(HUDTextDynamicAsset.TextBoxId)));
        Assert.Contains(hudTextWarnings, w => w.Contains(nameof(HUDTextDynamicAsset.TextId)));

        // IUIDynamicAsset.Custom is visible, marked as hex AssetID reference, and IUIDynamicAsset.Color stays native uint
        UIDynamicAsset[] uiAssets =
        [
            new UIBoxDynamicAsset { Id = new AssetId(0x71000020u) },
            new UIControllerDynamicAsset { Id = new AssetId(0x71000021u) },
            new UIImageDynamicAsset { Id = new AssetId(0x71000022u) },
            new UIModelDynamicAsset { Id = new AssetId(0x71000023u) },
            new UITextDynamicAsset { Id = new AssetId(0x71000024u) },
            new UITextUserStringDynamicAsset { Id = new AssetId(0x71000025u) }
        ];

        foreach (UIDynamicAsset ui in uiAssets)
        {
            PropertyDescriptorCollection physProps = GetPhysicalSubProperties(ui, out object physObj);

            PropertyDescriptor customProp = physProps[nameof(EvilPhysical.IUIDynamicAsset.Custom)];
            Assert.NotNull(customProp);
            Assert.True(customProp.IsBrowsable);
            Assert.Equal(typeof(uint), customProp.PropertyType);
            Assert.IsType<UInt32AssetIdHexTypeConverter>(customProp.Converter);
            Assert.IsType<AssetIDEditor>(customProp.GetEditor(typeof(UITypeEditor)));
            Assert.True(AssetReferenceMetadataResolver.IsAssetReference(customProp));

            PropertyDescriptor colorProp = physProps[nameof(EvilPhysical.IUIDynamicAsset.Color)];
            Assert.NotNull(colorProp);
            Assert.True(colorProp.IsBrowsable);
            Assert.Equal(typeof(uint), colorProp.PropertyType);

            customProp.SetValue(physObj, missingId);
            Assert.Equal(missingId, ui.Physical.Custom);
        }

        // Verify that a missing non-zero IUIDynamicAsset.Custom triggers verification warning
        var customWarnUi = new UIControllerDynamicAsset { Id = new AssetId(0x71000030u), Name = "UICTRL_CUSTOM" };
        customWarnUi.Physical.Custom = missingId;
        var customWarnings = new List<string>();
        service.VerifyAsset(customWarnUi, customWarnings);
        Assert.Contains(customWarnings, w => w.Contains(nameof(EvilPhysical.IUIDynamicAsset.Custom)) && w.Contains($"0x{missingId:X8}"));
    }

    [Fact]
    public void Template_HudCompassSystem_GeneratesEvilHopHostAndRoundTrips()
    {
        List<AssetHost> generated = AssetFactory.GenerateTemplateHosts(
            GameVersion.Ratatouille,
            Platform.GameCube,
            _ => false,
            AssetTemplate.Hud_Compass_System,
            "TEST_HUD_COMPASS_SYSTEM",
            Vector3.Zero);

        var host = Assert.Single(generated);
        Assert.True(host.IsEvilHopBacked);
        Assert.Null(host.LegacyAsset);
        Assert.Null(host.LoadDiagnostic);

        var evilCompass = Assert.IsType<HUDCompassSystemDynamicAsset>(host.EvilHopAsset);
        evilCompass.TextureId = new AssetId(0x12345678u);
        evilCompass.Physical.Radius = 42.5f;
        evilCompass.Physical.MinBeadSize = 0.75f;
        evilCompass.Physical.MaxBeadSize = 2.25f;

        var reloaded = AssetHost.FromRecord(host.ToAssetRecord(GameVersion.Ratatouille, Platform.GameCube), preferEvilHop: true);
        Assert.True(reloaded.IsEvilHopBacked);
        Assert.Null(reloaded.LoadDiagnostic);

        var reloadedCompass = Assert.IsType<HUDCompassSystemDynamicAsset>(reloaded.EvilHopAsset);
        Assert.Equal(DynamicKind.HUDCompassSystem, reloadedCompass.Kind);
        Assert.Equal((short)3, reloadedCompass.Physical.Version);
        Assert.Equal(0x12345678u, reloadedCompass.TextureId.Value);
        Assert.Equal(42.5f, reloadedCompass.Physical.Radius);
        Assert.Equal(0.75f, reloadedCompass.Physical.MinBeadSize);
        Assert.Equal(2.25f, reloadedCompass.Physical.MaxBeadSize);
        Assert.Equal(HexUIntTypeConverter.StringFromAssetID(0x12345678u), AssetHostDisplayMetadata.FormatInfo(host, id => HexUIntTypeConverter.StringFromAssetID(id)));
    }

    [Fact]
    public void UiBoxAndUiImage_SerializeAndRoundTripByteExact_ForBothUIHasForceAlphaWriteProfiles()
    {
        FormatProfile defaultProfile = Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile;
        Assert.True(defaultProfile.UIHasForceAlphaWrite);
        FormatProfile profileWithForceAlpha = defaultProfile with { UIHasForceAlphaWrite = true };
        FormatProfile profileWithoutForceAlpha = defaultProfile with { UIHasForceAlphaWrite = false };

        // 1. UIBox
        var boxRecordTemplate = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("TEST_UIBOX_PROFILE"),
            AssetName = "TEST_UIBOX_PROFILE",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.UIBox),
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube
        };

        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            boxRecordTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord boxWithAlphaRecord, profileWithForceAlpha));
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            boxRecordTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord boxWithoutAlphaRecord, profileWithoutForceAlpha));
        Assert.Equal(boxWithoutAlphaRecord.Data.Length + 4, boxWithAlphaRecord.Data.Length);

        var boxWithAlphaHost = AssetHost.FromRecord(boxWithAlphaRecord, preferEvilHop: true, formatProfile: profileWithForceAlpha);
        var boxWithAlpha = Assert.IsType<UIBoxDynamicAsset>(boxWithAlphaHost.EvilHopAsset);
        boxWithAlpha.Physical.BorderWidth = 12.5f;
        boxWithAlpha.Physical.ForceAlphaWrite = 1;
        byte[] boxWithAlphaBytes = AssetCodec.Write(boxWithAlpha, profileWithForceAlpha);
        Assert.Equal(boxWithAlphaRecord.Data.Length, boxWithAlphaBytes.Length);
        var boxWithAlphaRereadHost = AssetHost.FromRecord(
            boxWithAlphaRecord with { Data = boxWithAlphaBytes, FileSize = boxWithAlphaBytes.Length },
            preferEvilHop: true,
            formatProfile: profileWithForceAlpha);
        var boxWithAlphaReread = Assert.IsType<UIBoxDynamicAsset>(boxWithAlphaRereadHost.EvilHopAsset);
        Assert.Equal(12.5f, boxWithAlphaReread.Physical.BorderWidth);
        Assert.Equal((byte)1, boxWithAlphaReread.Physical.ForceAlphaWrite);
        Assert.Equal(boxWithAlphaBytes, AssetCodec.Write(boxWithAlphaReread, profileWithForceAlpha));

        var boxWithoutAlphaHost = AssetHost.FromRecord(boxWithoutAlphaRecord, preferEvilHop: true, formatProfile: profileWithoutForceAlpha);
        var boxWithoutAlpha = Assert.IsType<UIBoxDynamicAsset>(boxWithoutAlphaHost.EvilHopAsset);
        boxWithoutAlpha.Physical.BorderWidth = 12.5f;
        boxWithoutAlpha.Physical.ForceAlphaWrite = 1;
        byte[] boxWithoutAlphaBytes = AssetCodec.Write(boxWithoutAlpha, profileWithoutForceAlpha);
        Assert.Equal(boxWithoutAlphaRecord.Data.Length, boxWithoutAlphaBytes.Length);
        var boxWithoutAlphaRereadHost = AssetHost.FromRecord(
            boxWithoutAlphaRecord with { Data = boxWithoutAlphaBytes, FileSize = boxWithoutAlphaBytes.Length },
            preferEvilHop: true,
            formatProfile: profileWithoutForceAlpha);
        var boxWithoutAlphaReread = Assert.IsType<UIBoxDynamicAsset>(boxWithoutAlphaRereadHost.EvilHopAsset);
        Assert.Equal(12.5f, boxWithoutAlphaReread.Physical.BorderWidth);
        Assert.Equal((byte)0, boxWithoutAlphaReread.Physical.ForceAlphaWrite);
        Assert.Equal(boxWithoutAlphaBytes, AssetCodec.Write(boxWithoutAlphaReread, profileWithoutForceAlpha));

        // 2. UIImage
        var imgRecordTemplate = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("TEST_UIIMAGE_PROFILE"),
            AssetName = "TEST_UIIMAGE_PROFILE",
            AssetType = AssetType.Dynamic,
            AssetKind = AssetKind.FromDynamic(DynamicKind.UIImage),
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube
        };

        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            imgRecordTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord imgWithAlphaRecord, profileWithForceAlpha));
        Assert.True(EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(
            imgRecordTemplate, GameVersion.Incredibles, Platform.GameCube, out AssetRecord imgWithoutAlphaRecord, profileWithoutForceAlpha));
        Assert.Equal(imgWithoutAlphaRecord.Data.Length + 4, imgWithAlphaRecord.Data.Length);

        var imgWithAlphaHost = AssetHost.FromRecord(imgWithAlphaRecord, preferEvilHop: true, formatProfile: profileWithForceAlpha);
        var imgWithAlpha = Assert.IsType<UIImageDynamicAsset>(imgWithAlphaHost.EvilHopAsset);
        imgWithAlpha.TextureId = new AssetId(0xAABBCCDDu);
        imgWithAlpha.Physical.Rotation = 1.5f;
        imgWithAlpha.Physical.ForceAlphaWrite = 1;
        byte[] imgWithAlphaBytes = AssetCodec.Write(imgWithAlpha, profileWithForceAlpha);
        Assert.Equal(imgWithAlphaRecord.Data.Length, imgWithAlphaBytes.Length);
        var imgWithAlphaRereadHost = AssetHost.FromRecord(
            imgWithAlphaRecord with { Data = imgWithAlphaBytes, FileSize = imgWithAlphaBytes.Length },
            preferEvilHop: true,
            formatProfile: profileWithForceAlpha);
        var imgWithAlphaReread = Assert.IsType<UIImageDynamicAsset>(imgWithAlphaRereadHost.EvilHopAsset);
        Assert.Equal(0xAABBCCDDu, imgWithAlphaReread.TextureId.Value);
        Assert.Equal(1.5f, imgWithAlphaReread.Physical.Rotation);
        Assert.Equal((byte)1, imgWithAlphaReread.Physical.ForceAlphaWrite);
        Assert.Equal(imgWithAlphaBytes, AssetCodec.Write(imgWithAlphaReread, profileWithForceAlpha));

        var imgWithoutAlphaHost = AssetHost.FromRecord(imgWithoutAlphaRecord, preferEvilHop: true, formatProfile: profileWithoutForceAlpha);
        var imgWithoutAlpha = Assert.IsType<UIImageDynamicAsset>(imgWithoutAlphaHost.EvilHopAsset);
        imgWithoutAlpha.TextureId = new AssetId(0xAABBCCDDu);
        imgWithoutAlpha.Physical.Rotation = 1.5f;
        imgWithoutAlpha.Physical.ForceAlphaWrite = 1;
        byte[] imgWithoutAlphaBytes = AssetCodec.Write(imgWithoutAlpha, profileWithoutForceAlpha);
        Assert.Equal(imgWithoutAlphaRecord.Data.Length, imgWithoutAlphaBytes.Length);
        var imgWithoutAlphaRereadHost = AssetHost.FromRecord(
            imgWithoutAlphaRecord with { Data = imgWithoutAlphaBytes, FileSize = imgWithoutAlphaBytes.Length },
            preferEvilHop: true,
            formatProfile: profileWithoutForceAlpha);
        var imgWithoutAlphaReread = Assert.IsType<UIImageDynamicAsset>(imgWithoutAlphaRereadHost.EvilHopAsset);
        Assert.Equal(0xAABBCCDDu, imgWithoutAlphaReread.TextureId.Value);
        Assert.Equal(1.5f, imgWithoutAlphaReread.Physical.Rotation);
        Assert.Equal((byte)0, imgWithoutAlphaReread.Physical.ForceAlphaWrite);
        Assert.Equal(imgWithoutAlphaBytes, AssetCodec.Write(imgWithoutAlphaReread, profileWithoutForceAlpha));
    }
}
