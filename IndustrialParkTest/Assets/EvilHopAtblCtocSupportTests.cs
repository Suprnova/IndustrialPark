using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.Linq;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopAtblCtocSupportTests
{
    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly HashSet<uint> existingIds = [];

        public StubArchiveContext(params uint[] ids)
        {
            foreach (uint id in ids)
                existingIds.Add(id);
        }

        public bool AssetExists(uint assetID) => existingIds.Contains(assetID);
        public string GetAssetName(uint assetID) => $"0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existingIds.Contains(assetID);
    }

    [Fact]
    public void AnimationTableEffectDataConverter_SupportsStandardValuesAndConversions()
    {
        var converter = new EvilHopAnimationTableEffectDataConverter();

        Assert.True(converter.GetStandardValuesSupported());
        Assert.True(converter.GetStandardValuesExclusive());
        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.True(converter.CanConvertTo(typeof(string)));

        var values = converter.GetStandardValues();
        Assert.NotNull(values);
        Assert.Equal(["Sound", "SoundGroup", "Raw"], values.Cast<string>().ToArray());

        var sound = Assert.IsType<AnimationTableAsset.EffectData.Sound>(converter.ConvertFromInvariantString("Sound"));
        var soundGroup = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(converter.ConvertFromInvariantString("SoundGroup"));
        var raw = Assert.IsType<AnimationTableAsset.EffectData.Raw>(converter.ConvertFromInvariantString("Raw"));

        Assert.Equal("Sound", converter.ConvertToInvariantString(sound));
        Assert.Equal("SoundGroup", converter.ConvertToInvariantString(soundGroup));
        Assert.Equal("Raw", converter.ConvertToInvariantString(raw));
        Assert.Equal(EvilHopPolymorphicSubtypeConverter<AnimationTableAsset.EffectData>.NullDisplayLabel, converter.ConvertToInvariantString(null));
        Assert.Empty(converter.GetProperties(null));

        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromInvariantString("UnknownEffectData")));
    }

    [Fact]
    public void AnimationTableEffect_DynamicTypeDescriptor_HasRefreshAllAndBidirectionalSync()
    {
        AssetMetadataRegistration.EnsureRegistered();
        AssetMetadataRegistration.EnsureProviderRegisteredForEvilHopType(typeof(AnimationTableAsset.Effect));

        var effect = new AnimationTableAsset.Effect();
        var wrapped = DynamicTypeDescriptor.Create(effect);
        var props = TypeDescriptor.GetProperties(wrapped);

        var dataProp = props[nameof(AnimationTableAsset.Effect.Data)];
        var kindProp = props[nameof(AnimationTableAsset.Effect.Kind)];
        Assert.NotNull(dataProp);
        Assert.NotNull(kindProp);

        Assert.IsType<EvilHopAnimationTableEffectDataConverter>(dataProp.Converter);
        foreach (var prop in new[] { dataProp, kindProp })
        {
            var refreshAttr = Assert.IsType<RefreshPropertiesAttribute>(prop.Attributes[typeof(RefreshPropertiesAttribute)]);
            Assert.Equal(RefreshProperties.All, refreshAttr.RefreshProperties);
        }

        // Setting Data to Sound syncs Kind to Sound
        dataProp.SetValue(wrapped, dataProp.Converter.ConvertFromInvariantString("Sound"));
        Assert.IsType<AnimationTableAsset.EffectData.Sound>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

        // Setting Kind to Sound while Data is Sound preserves existing Sound instance
        var existingSound = (AnimationTableAsset.EffectData.Sound)effect.Data;
        existingSound.SoundId = new AssetId(0x11223344u);
        kindProp.SetValue(wrapped, AnimationTableAsset.EffectKind.Sound);
        Assert.Same(existingSound, effect.Data);
        Assert.Equal(0x11223344u, existingSound.SoundId.Value);

        // Switching Data to SoundGroup while Kind is Sound keeps Kind as Sound (TSSM+ compatibility)
        var existingSoundGroup = new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = new AssetId(0x55667788u) };
        dataProp.SetValue(wrapped, existingSoundGroup);
        Assert.Same(existingSoundGroup, effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

        // Setting Kind to Sound while Data is SoundGroup preserves existing SoundGroup instance
        kindProp.SetValue(wrapped, AnimationTableAsset.EffectKind.Sound);
        Assert.Same(existingSoundGroup, effect.Data);
        Assert.Equal(0x55667788u, existingSoundGroup.SoundGroupId.Value);

        // Setting Data to Raw updates Kind to None
        dataProp.SetValue(wrapped, dataProp.Converter.ConvertFromInvariantString("Raw"));
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.None, effect.Kind);

        // Setting Data to SoundGroup from None updates Kind to SoundGroup
        dataProp.SetValue(wrapped, dataProp.Converter.ConvertFromInvariantString("SoundGroup"));
        Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);

        // Setting Kind to None from SoundGroup replaces Data with Raw
        kindProp.SetValue(wrapped, AnimationTableAsset.EffectKind.None);
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.None, effect.Kind);

        // Setting Kind to Sound from None creates Sound
        kindProp.SetValue(wrapped, AnimationTableAsset.EffectKind.Sound);
        Assert.IsType<AnimationTableAsset.EffectData.Sound>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

        // Setting Kind to SoundGroup from Sound replaces Data with SoundGroup
        kindProp.SetValue(wrapped, AnimationTableAsset.EffectKind.SoundGroup);
        Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(effect.Data);
        Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);
    }

    [Fact]
    public void SyncPolymorphicDiscriminators_SynchronizesAnimationTableEffectsAcrossStates()
    {
        var atbl = new AnimationTableAsset
        {
            Id = new AssetId(0x62000001u),
            Name = "ATBL_SYNC_TEST"
        };

        var state1 = new AnimationTableAsset.State { StateId = 1u };
        state1.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.None,
            Data = new AnimationTableAsset.EffectData.Sound { SoundId = new AssetId(0x11111111u) }
        });
        state1.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = new AssetId(0x22222222u) }
        });
        atbl.States.Add(state1);

        var state2 = new AnimationTableAsset.State { StateId = 2u };
        state2.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.Raw { Bytes = [1, 2, 3, 4] }
        });
        state2.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = (AnimationTableAsset.EffectKind)7,
            Data = new AnimationTableAsset.EffectData.Raw { Bytes = [9, 8] }
        });
        state2.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = null
        });
        atbl.States.Add(state2);

        EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(atbl);

        Assert.Equal(AnimationTableAsset.EffectKind.Sound, state1.Effects[0].Kind);
        // Compatible TSSM+ Sound + SoundGroup is preserved
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, state1.Effects[1].Kind);
        Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(state1.Effects[1].Data);
        // Mismatched Sound + Raw resets to None
        Assert.Equal(AnimationTableAsset.EffectKind.None, state2.Effects[0].Kind);
        // Unknown raw kind + Raw is preserved
        Assert.Equal((AnimationTableAsset.EffectKind)7, state2.Effects[1].Kind);
        // Null data leaves Kind unchanged
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, state2.Effects[2].Kind);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, typeof(AnimationTableAsset.EffectData.Sound))]
    [InlineData(GameVersion.N100F, typeof(AnimationTableAsset.EffectData.Sound))]
    [InlineData(GameVersion.TSSM, typeof(AnimationTableAsset.EffectData.SoundGroup))]
    [InlineData(GameVersion.ROTU, typeof(AnimationTableAsset.EffectData.SoundGroup))]
    [InlineData(GameVersion.Ratatouille, typeof(AnimationTableAsset.EffectData.SoundGroup))]
    public void CreateItemFactory_AnimationTableEffect_SoundKindSelectsGameAppropriateEffectData(
        GameVersion game,
        Type expectedDataType)
    {
        Type requestedEnumType = null;
        var factory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            game,
            enumChooser: (enumType, _) =>
            {
                requestedEnumType = enumType;
                return (AnimationTableAsset.EffectKind.Sound, true);
            });

        var created = Assert.IsType<AnimationTableAsset.Effect>(factory());
        Assert.Equal(typeof(AnimationTableAsset.EffectKind), requestedEnumType);
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, created.Kind);
        Assert.IsType(expectedDataType, created.Data);
    }

    [Fact]
    public void CreateItemFactory_AnimationTableEffect_HandlesOtherKindsCancellationAndNullChooser()
    {
        var noneFactory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            GameVersion.BFBB,
            enumChooser: (_, _) => (AnimationTableAsset.EffectKind.None, true));
        var noneEffect = Assert.IsType<AnimationTableAsset.Effect>(noneFactory());
        Assert.Equal(AnimationTableAsset.EffectKind.None, noneEffect.Kind);
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(noneEffect.Data);

        var bfbbSoundGroupFactory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            GameVersion.BFBB,
            enumChooser: (_, _) => (AnimationTableAsset.EffectKind.SoundGroup, true));
        var bfbbSoundGroupEffect = Assert.IsType<AnimationTableAsset.Effect>(bfbbSoundGroupFactory());
        Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, bfbbSoundGroupEffect.Kind);
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(bfbbSoundGroupEffect.Data);

        var tssmSoundGroupFactory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            GameVersion.TSSM,
            enumChooser: (_, _) => (AnimationTableAsset.EffectKind.SoundGroup, true));
        var tssmSoundGroupEffect = Assert.IsType<AnimationTableAsset.Effect>(tssmSoundGroupFactory());
        Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, tssmSoundGroupEffect.Kind);
        Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(tssmSoundGroupEffect.Data);

        var cancelledFactory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            GameVersion.BFBB,
            enumChooser: (_, _) => (null, false));
        Assert.Null(cancelledFactory());

        var noChooserFactory = CollectionEditorItemFactory.CreateItemFactory(
            typeof(AnimationTableAsset.Effect),
            GameVersion.BFBB,
            enumChooser: null);
        Assert.Null(noChooserFactory());
    }

    [Fact]
    public void ClipboardCodec_RoundTripsAnimationTableEffectsAndRejectsUntrustedTypes()
    {
        AnimationTableAsset.Effect[] effects =
        [
            new AnimationTableAsset.Effect
            {
                StartTime = 0.25f,
                EndTime = 0.75f,
                Flags = AnimationTableAsset.Effect.Behavior.StartsAtStartTime,
                Kind = AnimationTableAsset.EffectKind.Sound,
                Probability = 80,
                Data = new AnimationTableAsset.EffectData.Sound
                {
                    SoundId = new AssetId(0x11223344u),
                    Volume = 0.85f,
                    Pitch = 1.1f,
                    Priority = 2,
                    SoundFlags = 3,
                    Radius = 12.5f
                }
            },
            new AnimationTableAsset.Effect
            {
                StartTime = 0.5f,
                EndTime = 1.25f,
                Flags = AnimationTableAsset.Effect.Behavior.StopsAtEndTime,
                Kind = AnimationTableAsset.EffectKind.Sound,
                Probability = 100,
                Data = new AnimationTableAsset.EffectData.SoundGroup
                {
                    SoundGroupId = new AssetId(0x55667788u),
                    Count = 4
                }
            },
            new AnimationTableAsset.Effect
            {
                StartTime = 1.0f,
                EndTime = 2.0f,
                Kind = AnimationTableAsset.EffectKind.None,
                Probability = 50,
                Data = new AnimationTableAsset.EffectData.Raw
                {
                    Bytes = [0xDE, 0xAD, 0xBE, 0xEF]
                }
            }
        ];

        string json = CollectionEditorClipboardCodec.SerializeItemsForClipboard(typeof(AnimationTableAsset.Effect), effects);
        List<object> pasted = CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(typeof(AnimationTableAsset.Effect), GameVersion.BFBB, json);

        Assert.Equal(3, pasted.Count);

        var pastedSoundEffect = Assert.IsType<AnimationTableAsset.Effect>(pasted[0]);
        Assert.Equal(0.25f, pastedSoundEffect.StartTime);
        Assert.Equal(0.75f, pastedSoundEffect.EndTime);
        Assert.Equal((byte)80, pastedSoundEffect.Probability);
        var pastedSound = Assert.IsType<AnimationTableAsset.EffectData.Sound>(pastedSoundEffect.Data);
        Assert.Equal(0x11223344u, pastedSound.SoundId.Value);
        Assert.Equal(0.85f, pastedSound.Volume);
        Assert.Equal(1.1f, pastedSound.Pitch);
        Assert.Equal(2u, pastedSound.Priority);
        Assert.Equal(3u, pastedSound.SoundFlags);
        Assert.Equal(12.5f, pastedSound.Radius);

        var pastedSgEffect = Assert.IsType<AnimationTableAsset.Effect>(pasted[1]);
        var pastedSg = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(pastedSgEffect.Data);
        Assert.Equal(0x55667788u, pastedSg.SoundGroupId.Value);
        Assert.Equal((byte)4, pastedSg.Count);

        var pastedRawEffect = Assert.IsType<AnimationTableAsset.Effect>(pasted[2]);
        var pastedRaw = Assert.IsType<AnimationTableAsset.EffectData.Raw>(pastedRawEffect.Data);
        Assert.Equal([0xDE, 0xAD, 0xBE, 0xEF], pastedRaw.Bytes);

        // Untrusted polymorphic payloads remain strictly rejected
        const string untrustedPayload =
            "[{\"Kind\":1,\"Data\":{\"$type\":\"System.Diagnostics.Process, System.Diagnostics.Process\"}}]";
        Assert.Throws<JsonSerializationException>((Action)(() =>
            CollectionEditorClipboardCodec.DeserializeItemsFromClipboard(typeof(AnimationTableAsset.Effect), GameVersion.BFBB, untrustedPayload)));
    }

    [Fact]
    public void ArchiveVerification_ReportsMissingAndZeroEffectDataSoundReferences()
    {
        AssetMetadataRegistration.EnsureRegistered();

        const uint existingSoundId = 0x71000010u;
        const uint existingSoundGroupId = 0x71000011u;
        const uint missingSoundId = 0x71000020u;
        const uint missingSoundGroupId = 0x71000021u;

        var service = new DefaultAssetVerificationService(new StubArchiveContext(existingSoundId, existingSoundGroupId));

        // 1. Invalid (missing and zero) references are flagged
        var invalidAtbl = new AnimationTableAsset
        {
            Id = new AssetId(0x71000001u),
            Name = "ATBL_INVALID_REFS"
        };
        var invalidState = new AnimationTableAsset.State { StateId = 1u };
        invalidState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.Sound { SoundId = new AssetId(missingSoundId) }
        });
        invalidState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.Sound { SoundId = AssetId.None }
        });
        invalidState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = new AssetId(missingSoundGroupId) }
        });
        invalidState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = AssetId.None }
        });
        invalidAtbl.States.Add(invalidState);

        var invalidResults = new List<string>();
        service.VerifyAsset(invalidAtbl, invalidResults);

        Assert.Single(invalidResults, r => r.Contains($"0x{missingSoundId:X8}") && r.Contains(nameof(AnimationTableAsset.EffectData.Sound.SoundId)));
        Assert.Single(invalidResults, r => r == $"{nameof(AnimationTableAsset.EffectData.Sound.SoundId)} is 0");
        Assert.Single(invalidResults, r => r.Contains($"0x{missingSoundGroupId:X8}") && r.Contains(nameof(AnimationTableAsset.EffectData.SoundGroup.SoundGroupId)));
        Assert.Single(invalidResults, r => r == $"{nameof(AnimationTableAsset.EffectData.SoundGroup.SoundGroupId)} is 0");

        // 2. Valid references produce no warnings
        var validAtbl = new AnimationTableAsset
        {
            Id = new AssetId(0x71000002u),
            Name = "ATBL_VALID_REFS"
        };
        var validState = new AnimationTableAsset.State { StateId = 1u };
        validState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.Sound { SoundId = new AssetId(existingSoundId) }
        });
        validState.Effects.Add(new AnimationTableAsset.Effect
        {
            Kind = AnimationTableAsset.EffectKind.Sound,
            Data = new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = new AssetId(existingSoundGroupId) }
        });
        validAtbl.States.Add(validState);

        var validResults = new List<string>();
        service.VerifyAsset(validAtbl, validResults);
        Assert.Empty(validResults);
    }

    [Fact]
    public void CollectionMetadataRules_UnlockCutsceneTableCutscenesAndPreserveAtblCopyRestrictions()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var ctocProps = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new CutsceneTableAsset()));
        var cutscenesProp = ctocProps[nameof(CutsceneTableAsset.Cutscenes)];
        Assert.NotNull(cutscenesProp);
        Assert.IsType<AssetPropertyCollectionEditor>(cutscenesProp.GetEditor(typeof(UITypeEditor)));
        var cutscenesOpts = cutscenesProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)] as AssetPropertyCollectionOptionsAttribute;
        Assert.Null(cutscenesOpts);

        var atblProps = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(new AnimationTableAsset()));
        var filesProp = atblProps[nameof(AnimationTableAsset.Files)];
        var statesProp = atblProps[nameof(AnimationTableAsset.States)];
        Assert.NotNull(filesProp);
        Assert.NotNull(statesProp);

        var filesOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(filesProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(filesOpts.AllowCopy);
        var statesOpts = Assert.IsType<AssetPropertyCollectionOptionsAttribute>(statesProp.Attributes[typeof(AssetPropertyCollectionOptionsAttribute)]);
        Assert.False(statesOpts.AllowCopy);
    }

    private sealed class StubLinkContextProvider(GameVersion game) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) =>
            new(game, LinkType.Normal, 0u);
    }

    private sealed class StubTypeDescriptorContext(
        object instance,
        PropertyDescriptor propertyDescriptor = null,
        ILinkContextProvider linkContextProvider = null) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public bool OnComponentChanging() => true;
        public void OnComponentChanged() { }
        public object GetService(Type serviceType) =>
            serviceType == typeof(ILinkContextProvider) ? linkContextProvider : null;
    }

    private static FormatProfile CreateProfile(GameVersion game, Platform platform = Platform.GameCube) =>
        Serializer.Create(game, platform).Profile;

    private static AnimationTableAsset DecodeAnimationTable(AssetRecord record, FormatProfile profile)
    {
        var serializer = Serializer.Create(profile);
        var header = serializer.CreateBlock<EvilHop.Blocks.AssetHeader>();
        header.Id = record.AssetID;
        header.Type = record.AssetType;
        header.Size = (uint)(record.Data?.Length ?? 0);
        header.Flags = record.Flags;
        var debug = serializer.CreateBlock<EvilHop.Blocks.AssetDebug>();
        debug.Alignment = record.Alignment;
        debug.Name = record.AssetName ?? "";
        debug.FileName = record.AssetFileName ?? "";
        debug.Checksum = unchecked((uint)record.Checksum);
        header.Debug = debug;

        EvilHop.Assets.Asset decoded = AssetCodec.Read(record.Data ?? [], header, profile, out AssetDiagnostic? diagnostic);
        Assert.Null(diagnostic);
        return Assert.IsType<AnimationTableAsset>(decoded);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void WrapItemIfNeeded_AnimationTableEffect_WrapsWithFormatProfileAndFallsBackWhenNull(GameVersion game)
    {
        var effect = new AnimationTableAsset.Effect();
        FormatProfile profile = CreateProfile(game);

        object wrapped = CollectionEditorCoordinator.WrapItemIfNeeded(effect, isGenericAssetData: false, profile);
        var descriptor = Assert.IsType<DynamicTypeDescriptor>(wrapped);
        Assert.Same(effect, descriptor.Component);
        Assert.Same(profile, descriptor.FormatProfile);

        object unwrapped = CollectionEditorCoordinator.WrapItemIfNeeded(effect, isGenericAssetData: false, formatProfile: null);
        Assert.Same(effect, unwrapped);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, true)]
    [InlineData(GameVersion.N100F, true)]
    [InlineData(GameVersion.TSSM, false)]
    [InlineData(GameVersion.Incredibles, false)]
    [InlineData(GameVersion.ROTU, false)]
    [InlineData(GameVersion.Ratatouille, false)]
    public void AnimationTableEffectDataConverter_FiltersAndValidatesSubtypesPerGame(GameVersion game, bool usesLegacySound)
    {
        var effect = new AnimationTableAsset.Effect();
        FormatProfile profile = CreateProfile(game);
        var descriptor = Assert.IsType<DynamicTypeDescriptor>(
            CollectionEditorCoordinator.WrapItemIfNeeded(effect, isGenericAssetData: false, profile));
        PropertyDescriptor dataProp = TypeDescriptor.GetProperties(descriptor)[nameof(AnimationTableAsset.Effect.Data)];
        Assert.NotNull(dataProp);
        var converter = Assert.IsType<EvilHopAnimationTableEffectDataConverter>(dataProp.Converter);
        var context = new StubTypeDescriptorContext(descriptor, dataProp);

        string[] expectedValues = usesLegacySound ? ["Sound", "Raw"] : ["SoundGroup", "Raw"];
        TypeConverter.StandardValuesCollection values = converter.GetStandardValues(context);
        Assert.NotNull(values);
        Assert.Equal(expectedValues, values.Cast<string>().ToArray());

        Assert.IsType<AnimationTableAsset.EffectData.Raw>(converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Raw"));

        if (usesLegacySound)
        {
            Assert.IsType<AnimationTableAsset.EffectData.Sound>(converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Sound"));
            var ex = Assert.Throws<FormatException>((Action)(() =>
                converter.ConvertFrom(context, CultureInfo.InvariantCulture, "SoundGroup")));
            Assert.Contains(game.ToString(), ex.Message);
        }
        else
        {
            Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(converter.ConvertFrom(context, CultureInfo.InvariantCulture, "SoundGroup"));
            var ex = Assert.Throws<FormatException>((Action)(() =>
                converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Sound")));
            Assert.Contains(game.ToString(), ex.Message);
        }
    }

    [Fact]
    public void AnimationTableEffectDataConverter_SupportsNullProfileFallbackServiceFallbackAndMultiSelect()
    {
        var converter = new EvilHopAnimationTableEffectDataConverter();
        var effect = new AnimationTableAsset.Effect();
        DynamicTypeDescriptor unscopedDescriptor = DynamicTypeDescriptor.Create(effect, profile: null);

        // Null-profile descriptor without service provider falls back to all three subtypes
        var unscopedContext = new StubTypeDescriptorContext(unscopedDescriptor);
        Assert.Equal(["Sound", "SoundGroup", "Raw"], converter.GetStandardValues(unscopedContext).Cast<string>().ToArray());
        Assert.IsType<AnimationTableAsset.EffectData.Sound>(converter.ConvertFrom(unscopedContext, CultureInfo.InvariantCulture, "Sound"));
        Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(converter.ConvertFrom(unscopedContext, CultureInfo.InvariantCulture, "SoundGroup"));
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(converter.ConvertFrom(unscopedContext, CultureInfo.InvariantCulture, "Raw"));

        // Service provider fallback for BFBB
        var bfbbServiceContext = new StubTypeDescriptorContext(
            unscopedDescriptor,
            linkContextProvider: new StubLinkContextProvider(GameVersion.BFBB));
        Assert.Equal(["Sound", "Raw"], converter.GetStandardValues(bfbbServiceContext).Cast<string>().ToArray());
        Assert.Throws<FormatException>((Action)(() =>
            converter.ConvertFrom(bfbbServiceContext, CultureInfo.InvariantCulture, "SoundGroup")));

        // Service provider fallback for TSSM
        var tssmServiceContext = new StubTypeDescriptorContext(
            unscopedDescriptor,
            linkContextProvider: new StubLinkContextProvider(GameVersion.TSSM));
        Assert.Equal(["SoundGroup", "Raw"], converter.GetStandardValues(tssmServiceContext).Cast<string>().ToArray());
        Assert.Throws<FormatException>((Action)(() =>
            converter.ConvertFrom(tssmServiceContext, CultureInfo.InvariantCulture, "Sound")));

        // Mixed-game multi-select (BFBB + TSSM) allows only Raw
        DynamicTypeDescriptor bfbbDescriptor = DynamicTypeDescriptor.Create(new AnimationTableAsset.Effect(), CreateProfile(GameVersion.BFBB));
        DynamicTypeDescriptor tssmDescriptor = DynamicTypeDescriptor.Create(new AnimationTableAsset.Effect(), CreateProfile(GameVersion.TSSM));
        var mixedContext = new StubTypeDescriptorContext(new object[] { bfbbDescriptor, tssmDescriptor });
        Assert.Equal(["Raw"], converter.GetStandardValues(mixedContext).Cast<string>().ToArray());
        Assert.IsType<AnimationTableAsset.EffectData.Raw>(converter.ConvertFrom(mixedContext, CultureInfo.InvariantCulture, "Raw"));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFrom(mixedContext, CultureInfo.InvariantCulture, "Sound")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFrom(mixedContext, CultureInfo.InvariantCulture, "SoundGroup")));
    }

    [Theory]
    [InlineData(GameVersion.BFBB, true)]
    [InlineData(GameVersion.N100F, true)]
    [InlineData(GameVersion.TSSM, false)]
    [InlineData(GameVersion.Incredibles, false)]
    [InlineData(GameVersion.ROTU, false)]
    [InlineData(GameVersion.Ratatouille, false)]
    public void AnimationTableEffect_PropertyGridSync_UsesGameAppropriateEffectDataAcrossAllGames(GameVersion game, bool usesLegacySound)
    {
        FormatProfile profile = CreateProfile(game);
        var effect = new AnimationTableAsset.Effect();
        var descriptor = Assert.IsType<DynamicTypeDescriptor>(
            CollectionEditorCoordinator.WrapItemIfNeeded(effect, isGenericAssetData: false, profile));
        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(descriptor);
        PropertyDescriptor kindProp = props[nameof(AnimationTableAsset.Effect.Kind)];
        PropertyDescriptor dataProp = props[nameof(AnimationTableAsset.Effect.Data)];
        Assert.NotNull(kindProp);
        Assert.NotNull(dataProp);
        var context = new StubTypeDescriptorContext(descriptor, dataProp);

        // Switching Kind from None to Sound creates game-appropriate EffectData
        kindProp.SetValue(descriptor, AnimationTableAsset.EffectKind.Sound);
        if (usesLegacySound)
        {
            Assert.IsType<AnimationTableAsset.EffectData.Sound>(effect.Data);

            // Switching Kind to SoundGroup on BFBB/N100F creates Raw and preserves Kind=SoundGroup
            // Also exercise unwrapped target (as WinForms PropertyGrid passes GetPropertyOwner)
            kindProp.SetValue(effect, AnimationTableAsset.EffectKind.SoundGroup);
            var rawData = Assert.IsType<AnimationTableAsset.EffectData.Raw>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);

            // Re-setting Data=Raw while Kind=SoundGroup preserves Kind=SoundGroup
            dataProp.SetValue(effect, dataProp.Converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Raw"));
            Assert.Same(rawData, effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);

            // Setting Data=Sound updates Kind=Sound
            dataProp.SetValue(descriptor, dataProp.Converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Sound"));
            Assert.IsType<AnimationTableAsset.EffectData.Sound>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

            // Setting Data=Raw while Kind=Sound resets Kind=None
            dataProp.SetValue(descriptor, dataProp.Converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Raw"));
            Assert.IsType<AnimationTableAsset.EffectData.Raw>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.None, effect.Kind);
        }
        else
        {
            var soundGroup = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(effect.Data);
            soundGroup.SoundGroupId = new AssetId(0x12345678u);

            // Switching Kind to SoundGroup preserves existing SoundGroup instance (also testing unwrapped target)
            kindProp.SetValue(effect, AnimationTableAsset.EffectKind.SoundGroup);
            Assert.Same(soundGroup, effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);

            // Switching Kind back to Sound preserves existing SoundGroup instance
            kindProp.SetValue(descriptor, AnimationTableAsset.EffectKind.Sound);
            Assert.Same(soundGroup, effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

            // Mismatched legacy EffectData.Sound is replaced with SoundGroup when Kind=Sound is set
            effect.Data = new AnimationTableAsset.EffectData.Sound { SoundId = new AssetId(0xAABBCCDDu) };
            kindProp.SetValue(descriptor, AnimationTableAsset.EffectKind.Sound);
            Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.Sound, effect.Kind);

            // Setting Data=Raw resets Kind=None, then Data=SoundGroup sets Kind=SoundGroup
            dataProp.SetValue(descriptor, dataProp.Converter.ConvertFrom(context, CultureInfo.InvariantCulture, "Raw"));
            Assert.IsType<AnimationTableAsset.EffectData.Raw>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.None, effect.Kind);

            dataProp.SetValue(descriptor, dataProp.Converter.ConvertFrom(context, CultureInfo.InvariantCulture, "SoundGroup"));
            Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(effect.Data);
            Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, effect.Kind);
        }
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube, true)]
    [InlineData(GameVersion.N100F, Platform.PlayStation2, true)]
    [InlineData(GameVersion.TSSM, Platform.GameCube, false)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, false)]
    [InlineData(GameVersion.ROTU, Platform.GameCube, false)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2, false)]
    public void AnimationTableEffect_PropertyGridEditAndAssetCodecRoundTrip_PreservesKindsAndPayloadsAcrossAllGames(
        GameVersion game,
        Platform platform,
        bool usesLegacySound)
    {
        FormatProfile profile = CreateProfile(game, platform);

        var soundEffect = new AnimationTableAsset.Effect { StartTime = 0.25f, EndTime = 0.75f, Probability = 80 };
        var soundWrapped = Assert.IsType<DynamicTypeDescriptor>(
            CollectionEditorCoordinator.WrapItemIfNeeded(soundEffect, isGenericAssetData: false, profile));
        TypeDescriptor.GetProperties(soundWrapped)[nameof(AnimationTableAsset.Effect.Kind)]!
            .SetValue(soundWrapped, AnimationTableAsset.EffectKind.Sound);

        var soundGroupEffect = new AnimationTableAsset.Effect { StartTime = 0.5f, EndTime = 1.0f, Probability = 90 };
        var soundGroupWrapped = Assert.IsType<DynamicTypeDescriptor>(
            CollectionEditorCoordinator.WrapItemIfNeeded(soundGroupEffect, isGenericAssetData: false, profile));
        TypeDescriptor.GetProperties(soundGroupWrapped)[nameof(AnimationTableAsset.Effect.Kind)]!
            .SetValue(soundGroupWrapped, AnimationTableAsset.EffectKind.SoundGroup);

        if (usesLegacySound)
        {
            var soundData = Assert.IsType<AnimationTableAsset.EffectData.Sound>(soundEffect.Data);
            soundData.SoundId = new AssetId(0x11223344u);
            soundData.Volume = 0.75f;
            soundData.Pitch = 1.25f;
            soundData.Priority = 2;
            soundData.SoundFlags = 3;
            soundData.Radius = 15.0f;

            var rawData = Assert.IsType<AnimationTableAsset.EffectData.Raw>(soundGroupEffect.Data);
            rawData.Bytes = [0x01, 0x02, 0x03, 0x04];
        }
        else
        {
            var sg1 = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(soundEffect.Data);
            sg1.SoundGroupId = new AssetId(0x22334455u);
            sg1.Count = 3;

            var sg2 = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(soundGroupEffect.Data);
            sg2.SoundGroupId = new AssetId(0x66778899u);
            sg2.Count = 5;
        }

        var atbl = new AnimationTableAsset
        {
            Id = new AssetId(0x62000100u),
            Name = $"ATBL_ROUNDTRIP_{game}"
        };
        var state = new AnimationTableAsset.State { StateId = 1u };
        state.Effects.Add(soundEffect);
        state.Effects.Add(soundGroupEffect);
        atbl.States.Add(state);

        AssetHost host = AssetHost.FromEvilHop(atbl, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        AnimationTableAsset reloaded = DecodeAnimationTable(record, profile);

        Assert.Single(reloaded.States);
        Assert.Equal(2, reloaded.States[0].Effects.Count);

        AnimationTableAsset.Effect reloadedSound = reloaded.States[0].Effects[0];
        AnimationTableAsset.Effect reloadedSoundGroup = reloaded.States[0].Effects[1];
        Assert.Equal(AnimationTableAsset.EffectKind.Sound, reloadedSound.Kind);
        Assert.Equal(AnimationTableAsset.EffectKind.SoundGroup, reloadedSoundGroup.Kind);

        if (usesLegacySound)
        {
            var soundData = Assert.IsType<AnimationTableAsset.EffectData.Sound>(reloadedSound.Data);
            Assert.Equal(0x11223344u, soundData.SoundId.Value);
            Assert.Equal(0.75f, soundData.Volume);
            Assert.Equal(1.25f, soundData.Pitch);
            Assert.Equal(2u, soundData.Priority);
            Assert.Equal(3u, soundData.SoundFlags);
            Assert.Equal(15.0f, soundData.Radius);

            var rawData = Assert.IsType<AnimationTableAsset.EffectData.Raw>(reloadedSoundGroup.Data);
            Assert.Equal([0x01, 0x02, 0x03, 0x04], rawData.Bytes);
        }
        else
        {
            var sg1 = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(reloadedSound.Data);
            Assert.Equal(0x22334455u, sg1.SoundGroupId.Value);
            Assert.Equal((byte)3, sg1.Count);

            var sg2 = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(reloadedSoundGroup.Data);
            Assert.Equal(0x66778899u, sg2.SoundGroupId.Value);
            Assert.Equal((byte)5, sg2.Count);
        }
    }
}
