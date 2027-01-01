using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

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
}
