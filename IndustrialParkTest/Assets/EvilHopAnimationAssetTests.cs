using EvilHop;
using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopAnimationAssetTests
{
    public static IEnumerable<object[]> RevisedAnimationGamePlatformMatrix()
    {
        foreach (var game in new[] { GameVersion.ROTU, GameVersion.Ratatouille })
        {
            foreach (var platform in new[] { Platform.GameCube, Platform.PlayStation2 })
                yield return [game, platform];
        }
    }

    private static AnimationAsset CreateRevisedAnimation(GameVersion game, Platform platform)
    {
        var anim = new AnimationAsset
        {
            Id = new AssetId(0x1A2B3C4Du),
            Name = $"ANIM_{game}_{platform}",
            Scale = new Vector3(0.015625f, 0.03125f, 0.0625f)
        };

        anim.Physical.BoneCount = 2;

        // Include whole-frame times (0s -> frame 0, 1.0s -> frame 30) and a fractional time
        // (2.51f * 30 = 75.3 -> snaps to nearest whole frame 75 = 2.5f seconds).
        anim.Times.Add(0f);
        anim.Times.Add(1.0f);
        anim.Times.Add(2.51f);

        anim.Translations.Add(new AnimationAsset.FixedVector3(12, -34, 56));
        anim.Translations.Add(new AnimationAsset.FixedVector3(-120, 240, -360));
        anim.Translations.Add(new AnimationAsset.FixedVector3(7, 8, 9));

        anim.Keys.Add(new AnimationAsset.Key
        {
            TimeIndex = 0,
            TranslationIndex = 0,
            NegateW = false,
            Quat = new AnimationAsset.FixedQuaternion(100, -200, 300, 16384)
        });
        anim.Keys.Add(new AnimationAsset.Key
        {
            TimeIndex = 1,
            TranslationIndex = 1,
            NegateW = true,
            Quat = new AnimationAsset.FixedQuaternion(-400, 500, -600, -16384)
        });
        anim.Keys.Add(new AnimationAsset.Key
        {
            TimeIndex = 2,
            TranslationIndex = 2,
            NegateW = false,
            Quat = new AnimationAsset.FixedQuaternion(700, -800, 900, 0)
        });

        // Row-major offsets: (TimeCount - 1) * BoneCount = 2 * 2 = 4 entries.
        anim.Offsets.Add(0);
        anim.Offsets.Add(1);
        anim.Offsets.Add(2);
        anim.Offsets.Add(2);

        return anim;
    }

    private static AnimationAsset CreateMinimalValidRevisedAnimation()
    {
        var anim = new AnimationAsset
        {
            Id = new AssetId(0x22334455u),
            Name = "ANIM_VALIDATION",
            Scale = Vector3.One
        };
        anim.Physical.BoneCount = 1;
        anim.Times.Add(0f);
        anim.Times.Add(1.0f);
        anim.Translations.Add(new AnimationAsset.FixedVector3(0, 0, 0));
        anim.Keys.Add(new AnimationAsset.Key
        {
            TimeIndex = 0,
            TranslationIndex = 0,
            NegateW = false,
            Quat = new AnimationAsset.FixedQuaternion(0, 0, 0, 0)
        });
        anim.Offsets.Add(0);
        return anim;
    }

    private static AssetHeader CreateAnimationHeader(Serializer serializer, AnimationAsset anim, int byteLength)
    {
        var header = serializer.CreateBlock<AssetHeader>();
        header.Id = anim.Id.Value;
        header.Type = AssetType.Animation;
        header.Size = (uint)byteLength;
        header.Flags = AssetFlags.SourceVirtual;

        var debug = serializer.CreateBlock<AssetDebug>();
        debug.Name = anim.Name;
        debug.FileName = string.Empty;
        header.Debug = debug;
        return header;
    }

    [Theory]
    [MemberData(nameof(RevisedAnimationGamePlatformMatrix))]
    public void RevisedAnimationAsset_RoundTripsTranslationsNegateWAndSeconds_ThroughCodecAndAssetHost(
        GameVersion game,
        Platform platform)
    {
        Assert.Equal(SupportState.Typed, AssetSupport.Of(AssetType.Animation, game));
        Assert.True(EvilHopStoragePolicy.IsOptInKind(new AssetKind(AssetType.Animation)));
        Assert.Equal(30f, AnimationAsset.FramesPerSecond);

        AnimationAsset original = CreateRevisedAnimation(game, platform);
        var serializer = Serializer.Create(game, platform);
        byte[] bytes = AssetCodec.Write(original, serializer.Profile);

        var header = CreateAnimationHeader(serializer, original, bytes.Length);
        EvilAsset decoded = AssetCodec.Read(bytes, header, serializer.Profile, out AssetDiagnostic? diagnostic);

        Assert.Null(diagnostic);
        var roundTripped = Assert.IsType<AnimationAsset>(decoded);

        Assert.Equal(original.Scale, roundTripped.Scale);
        Assert.Equal(original.Physical.BoneCount, roundTripped.Physical.BoneCount);
        Assert.Equal(original.Offsets, roundTripped.Offsets);
        Assert.Equal(original.Translations, roundTripped.Translations);

        // Times are stored as whole 30-FPS frames and read back as seconds.
        Assert.Equal(3, roundTripped.Times.Count);
        Assert.Equal(0f, roundTripped.Times[0]);
        Assert.Equal(30f / AnimationAsset.FramesPerSecond, roundTripped.Times[1]);
        Assert.Equal(75f / AnimationAsset.FramesPerSecond, roundTripped.Times[2]);

        Assert.Equal(original.Keys.Count, roundTripped.Keys.Count);
        for (int i = 0; i < original.Keys.Count; i++)
        {
            Assert.Equal(original.Keys[i].TimeIndex, roundTripped.Keys[i].TimeIndex);
            Assert.Equal(original.Keys[i].TranslationIndex, roundTripped.Keys[i].TranslationIndex);
            Assert.Equal(original.Keys[i].NegateW, roundTripped.Keys[i].NegateW);
            Assert.Equal(original.Keys[i].Quat.X, roundTripped.Keys[i].Quat.X);
            Assert.Equal(original.Keys[i].Quat.Y, roundTripped.Keys[i].Quat.Y);
            Assert.Equal(original.Keys[i].Quat.Z, roundTripped.Keys[i].Quat.Z);
            // Revised layout omits W on disk and reads W back as 0.
            Assert.Equal((short)0, roundTripped.Keys[i].Quat.W);
        }

        // Verify AssetHost round-trip produces identical bytes and preserves typed EvilHop backing.
        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, game, platform));
        Assert.Equal(bytes, record.Data);

        var reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(reloadedHost.IsEvilHopBacked);
        Assert.Null(reloadedHost.LoadDiagnostic);
        var reloadedAnim = Assert.IsType<AnimationAsset>(reloadedHost.EvilHopAsset);
        Assert.Equal(roundTripped.Times, reloadedAnim.Times);
        Assert.Equal(roundTripped.Translations, reloadedAnim.Translations);
        Assert.Equal(roundTripped.Keys.Select(k => (k.TimeIndex, k.TranslationIndex, k.NegateW)),
            reloadedAnim.Keys.Select(k => (k.TimeIndex, k.TranslationIndex, k.NegateW)));
    }

    [Theory]
    [InlineData(GameVersion.N100F, 2.5f)]
    [InlineData(GameVersion.BFBB, 2.5f)]
    [InlineData(GameVersion.Incredibles, 2.5f)]
    [InlineData(GameVersion.TSSM, 2.5f)]
    [InlineData(GameVersion.ROTU, 2.5f)]
    [InlineData(GameVersion.Ratatouille, 2.5f)]
    public void DisplayMetadata_FormatInfo_ReturnsExactDurationInSeconds_Without30xShrinkage(
        GameVersion game,
        float durationSeconds)
    {
        var anim = new AnimationAsset
        {
            Id = new AssetId(0x33445566u),
            Name = $"DISPLAY_{game}"
        };
        anim.Times.Add(0f);
        anim.Times.Add(durationSeconds);

        var host = AssetHost.FromEvilHop(anim, game, Platform.GameCube);
        string actual = AssetHostDisplayMetadata.FormatInfo(host);

        Assert.Equal($"{durationSeconds:F3} seconds", actual);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void DisplayMetadata_FormatInfo_ReturnsEmptyString_WhenAnimationTimesIsEmpty(GameVersion game)
    {
        var anim = new AnimationAsset
        {
            Id = new AssetId(0x44556677u),
            Name = $"EMPTY_{game}"
        };

        var host = AssetHost.FromEvilHop(anim, game, Platform.GameCube);

        Assert.Equal(string.Empty, AssetHostDisplayMetadata.FormatInfo(host));
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void WriteValidation_ThrowsForInvalidTimesKeyIndicesAndKeyCount_ViaCodecAndAssetHost(GameVersion game)
    {
        const Platform platform = Platform.GameCube;
        var profile = Serializer.Create(game, platform).Profile;

        static void AssertThrowsBoth<TException>(
            GameVersion g,
            Platform p,
            FormatProfile prof,
            Action<AnimationAsset> mutate)
            where TException : Exception
        {
            var anim = CreateMinimalValidRevisedAnimation();
            mutate(anim);

            Assert.Throws<TException>(() => AssetCodec.Write(anim, prof));

            var host = AssetHost.FromEvilHop(anim, g, p);
            Assert.Throws<TException>(() => host.ToAssetRecord(g, p));
        }

        // Negative time
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a => a.Times[1] = -0.5f);

        // NaN time
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a => a.Times[1] = float.NaN);

        // Out-of-range times (Infinity and > ushort.MaxValue frames)
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a => a.Times[1] = float.PositiveInfinity);
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a =>
            a.Times[1] = (ushort.MaxValue + 1) / AnimationAsset.FramesPerSecond);

        // Key.TimeIndex >= Times.Count
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a =>
            a.Keys[0] = new AnimationAsset.Key { TimeIndex = (ushort)a.Times.Count, TranslationIndex = 0 });

        // Key frame >= 32768 (collides with NegateW bit 0x8000)
        AssertThrowsBoth<InvalidOperationException>(game, platform, profile, a =>
        {
            a.Times[1] = 32768f / AnimationAsset.FramesPerSecond;
            a.Keys[0] = new AnimationAsset.Key { TimeIndex = 1, TranslationIndex = 0 };
        });

        // Physical.KeyCount > ushort.MaxValue
        AssertThrowsBoth<OverflowException>(game, platform, profile, a =>
            a.Physical.KeyCount = ushort.MaxValue + 1u);
    }

    [Fact]
    public void PhysicalExposurePolicy_SuppressesTranslationCountAndExposesOnlyAnimationFlags()
    {
        AssetMetadataRegistration.EnsureRegistered();

        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("TranslationCount"));
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("BoneCount"));
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("KeyCount"));
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("TimeCount"));
        Assert.True(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("Magic"));
        Assert.False(EvilHopPhysicalPropertyPolicy.IsStructuralPropertyName("AnimationFlags"));

        var anim = new AnimationAsset();
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(anim);
        PropertyDescriptor physicalProp = TypeDescriptor.GetProperties(wrapped)[nameof(EvilAsset.Physical)];
        Assert.NotNull(physicalProp);
        Assert.IsType<EvilHopPhysicalTypeConverter>(physicalProp.Converter);

        var context = new SimpleTypeDescriptorContext(wrapped, physicalProp);
        PropertyDescriptorCollection subProps = physicalProp.Converter.GetProperties(
            context,
            physicalProp.GetValue(anim),
            [BrowsableAttribute.Yes]);

        string[] exposedNames = subProps.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray();
        Assert.Equal(["AnimationFlags"], exposedNames);
    }

    [Theory]
    [MemberData(nameof(RevisedAnimationGamePlatformMatrix))]
    public void LegacyAssetService_FallsBackToAssetGeneric_ForRotuAndRatatouilleAnimations(
        GameVersion game,
        Platform platform)
    {
        AnimationAsset anim = CreateRevisedAnimation(game, platform);
        byte[] bytes = AssetCodec.Write(anim, Serializer.Create(game, platform).Profile);

        var record = new AssetRecord
        {
            AssetID = anim.Id.Value,
            AssetKind = new AssetKind(AssetType.Animation),
            Flags = AssetFlags.SourceVirtual,
            AssetName = anim.Name,
            AssetFileName = string.Empty,
            Data = bytes,
            Game = game,
            Platform = platform
        };

        IndustrialPark.Assets.Asset legacy = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);

        Assert.Equal(ErrorReason.NotImplemented, error.reason);
        Assert.IsType<AssetGeneric>(legacy);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void AnimationAssetWriteValidator_EnforcesAllRevisedBounds_AndAcceptsValidLimits(GameVersion game)
    {
        // Valid boundary animation: key at frame 32767, unreferenced time at frame 65535, Physical.KeyCount == ushort.MaxValue
        var valid = CreateMinimalValidRevisedAnimation();
        valid.Times.Clear();
        valid.Times.Add(0f);
        valid.Times.Add(32767f / AnimationAsset.FramesPerSecond);
        valid.Times.Add(ushort.MaxValue / AnimationAsset.FramesPerSecond);
        valid.Keys[0] = new AnimationAsset.Key { TimeIndex = 1, TranslationIndex = 0 };
        valid.Physical.KeyCount = ushort.MaxValue;

        var validErrors = new List<string>();
        AnimationAssetWriteValidator.Validate(valid, game, validErrors);
        Assert.Empty(validErrors);

        static List<string> ValidateMutation(GameVersion g, Action<AnimationAsset> mutate)
        {
            var anim = CreateMinimalValidRevisedAnimation();
            mutate(anim);
            var errors = new List<string>();
            AnimationAssetWriteValidator.Validate(anim, g, errors);
            return errors;
        }

        Assert.Contains(ValidateMutation(game, a => a.Times[1] = -0.5f), e => e.Contains("non-negative"));
        Assert.Contains(ValidateMutation(game, a => a.Times[1] = float.NaN), e => e.Contains("finite"));
        Assert.Contains(ValidateMutation(game, a => a.Times[1] = float.PositiveInfinity), e => e.Contains("finite"));
        Assert.Contains(ValidateMutation(game, a => a.Times[1] = float.NegativeInfinity), e => e.Contains("finite"));
        Assert.Contains(
            ValidateMutation(game, a => a.Times[1] = (ushort.MaxValue + 1) / AnimationAsset.FramesPerSecond),
            e => e.Contains("65535"));
        Assert.Contains(
            ValidateMutation(game, a => a.Keys[0] = new AnimationAsset.Key { TimeIndex = (ushort)a.Times.Count }),
            e => e.Contains("TimeIndex") && e.Contains("out of range"));
        Assert.Contains(
            ValidateMutation(game, a =>
            {
                a.Times[1] = 32768f / AnimationAsset.FramesPerSecond;
                a.Keys[0] = new AnimationAsset.Key { TimeIndex = 1 };
            }),
            e => e.Contains("32767") || e.Contains("NegateW"));
        Assert.Contains(
            ValidateMutation(game, a => a.Physical.KeyCount = ushort.MaxValue + 1u),
            e => e.Contains("KeyCount") && e.Contains("65535"));
        Assert.Contains(
            ValidateMutation(game, a =>
            {
                for (int i = a.Times.Count; i < ushort.MaxValue + 1; i++)
                    a.Times.Add(0f);
            }),
            e => e.Contains("Times count") && e.Contains("65535"));
        Assert.Contains(
            ValidateMutation(game, a =>
            {
                for (int i = a.Translations.Count; i < ushort.MaxValue + 1; i++)
                    a.Translations.Add(default);
            }),
            e => e.Contains("Translations count") && e.Contains("65535"));
        Assert.Contains(
            ValidateMutation(game, a => a.Keys[0] = new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = (ushort)a.Translations.Count }),
            e => e.Contains("TranslationIndex") && e.Contains("out of range"));

        // Invalid TimeIndex and invalid TranslationIndex on the same key must both be reported.
        List<string> bothInvalidErrors = ValidateMutation(game, a =>
            a.Keys[0] = new AnimationAsset.Key
            {
                TimeIndex = (ushort)a.Times.Count,
                TranslationIndex = (ushort)a.Translations.Count
            });
        Assert.Contains(bothInvalidErrors, e => e.Contains("TimeIndex") && e.Contains("out of range"));
        Assert.Contains(bothInvalidErrors, e => e.Contains("TranslationIndex") && e.Contains("out of range"));
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void AnimationAssetWriteValidator_AcceptsEmptyTranslationsWithNoKeys_AndExact65535Boundary(GameVersion game)
    {
        // Empty Translations is valid when Keys is also empty.
        var emptyAnim = CreateMinimalValidRevisedAnimation();
        emptyAnim.Keys.Clear();
        emptyAnim.Translations.Clear();

        var emptyErrors = new List<string>();
        AnimationAssetWriteValidator.Validate(emptyAnim, game, emptyErrors);
        Assert.Empty(emptyErrors);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTranslations(
            emptyAnim,
            game,
            Array.Empty<AnimationAsset.FixedVector3>(),
            out string emptyErr));
        Assert.Null(emptyErr);

        // Exact boundary: 65535 Times, 65535 Translations, and Key.TranslationIndex == 65534.
        var boundaryAnim = CreateMinimalValidRevisedAnimation();
        boundaryAnim.Times.Clear();
        boundaryAnim.Translations.Clear();
        boundaryAnim.Keys.Clear();

        var maxTimes = new float[ushort.MaxValue];
        var maxTranslations = new AnimationAsset.FixedVector3[ushort.MaxValue];
        for (int i = 0; i < ushort.MaxValue; i++)
        {
            boundaryAnim.Times.Add(0f);
            boundaryAnim.Translations.Add(default);
        }
        var boundaryKey = new AnimationAsset.Key
        {
            TimeIndex = 0,
            TranslationIndex = ushort.MaxValue - 1
        };
        boundaryAnim.Keys.Add(boundaryKey);

        var boundaryErrors = new List<string>();
        AnimationAssetWriteValidator.Validate(boundaryAnim, game, boundaryErrors);
        Assert.Empty(boundaryErrors);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTimes(boundaryAnim, game, maxTimes, out string timesOkErr));
        Assert.Null(timesOkErr);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTranslations(boundaryAnim, game, maxTranslations, out string translationsOkErr));
        Assert.Null(translationsOkErr);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateKeys(boundaryAnim, game, [boundaryKey], out string keysOkErr));
        Assert.Null(keysOkErr);

        // Exceeding 65535 by 1 is rejected by candidate helpers.
        var overflowTimes = new float[ushort.MaxValue + 1];
        Assert.False(AnimationAssetWriteValidator.TryValidateCandidateTimes(boundaryAnim, game, overflowTimes, out string timesOverflowErr));
        Assert.Contains("65535", timesOverflowErr);

        var overflowTranslations = new AnimationAsset.FixedVector3[ushort.MaxValue + 1];
        Assert.False(AnimationAssetWriteValidator.TryValidateCandidateTranslations(boundaryAnim, game, overflowTranslations, out string translationsOverflowErr));
        Assert.Contains("65535", translationsOverflowErr);

        // TranslationIndex == Translations.Count (65535) is rejected by TryValidateCandidateKeys.
        Assert.False(AnimationAssetWriteValidator.TryValidateCandidateKeys(
            boundaryAnim,
            game,
            [new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = ushort.MaxValue }],
            out string keyTransErr));
        Assert.Contains("TranslationIndex", keyTransErr);
        Assert.Contains("out of range", keyTransErr);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    [InlineData(GameVersion.N100F)]
    public void AnimationAssetWriteValidator_IgnoresNonRevisedGames(GameVersion game)
    {
        var anim = CreateMinimalValidRevisedAnimation();
        anim.Times[1] = -1.0f;
        for (int i = anim.Times.Count; i < ushort.MaxValue + 1; i++)
            anim.Times.Add(0f);
        for (int i = anim.Translations.Count; i < ushort.MaxValue + 1; i++)
            anim.Translations.Add(default);
        anim.Keys[0] = new AnimationAsset.Key { TimeIndex = 99, TranslationIndex = 99 };
        anim.Physical.KeyCount = ushort.MaxValue + 1u;

        var errors = new List<string>();
        AnimationAssetWriteValidator.Validate(anim, game, errors);
        Assert.Empty(errors);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTimes(anim, game, new float[ushort.MaxValue + 1], out string timesErr));
        Assert.Null(timesErr);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateKeys(anim, game, [new AnimationAsset.Key { TimeIndex = 99, TranslationIndex = 99 }], out string keysErr));
        Assert.Null(keysErr);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTranslations(anim, game, Array.Empty<AnimationAsset.FixedVector3>(), out string translationsErr));
        Assert.Null(translationsErr);

        Assert.True(AnimationAssetWriteValidator.TryValidateCandidateTranslations(anim, game, new AnimationAsset.FixedVector3[ushort.MaxValue + 1], out string translationsOverflowErr));
        Assert.Null(translationsOverflowErr);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void CollectionEditor_SingleTarget_RejectsInvalidTimesAndKeys_AndAcceptsValidEdits(GameVersion game)
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        var anim = CreateMinimalValidRevisedAnimation();
        anim.Keys[0] = new AnimationAsset.Key { TimeIndex = 1, TranslationIndex = 0 };
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(anim);
        PropertyDescriptor timesProp = wrapped.Properties[nameof(AnimationAsset.Times)];
        PropertyDescriptor keysProp = wrapped.Properties[nameof(AnimationAsset.Keys)];

        var timesContext = new SimpleTypeDescriptorContext(wrapped, timesProp);
        var keysContext = new SimpleTypeDescriptorContext(wrapped, keysProp);

        // 1. Negative time rejected: target unchanged, error reported, notifier skipped
        var reporter = new RecordingErrorReporter();
        var notifier = new CountingNotifier();
        var provider = CreateEditorProvider(game, reporter, notifier, new[] { new PrimitiveValueWrapper<float>(0f), new PrimitiveValueWrapper<float>(-0.25f) });
        editor.EditValue(timesContext, provider, anim.Times);

        Assert.Equal([0f, 1.0f], anim.Times);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("non-negative", Assert.Single(reporter.Messages));

        // 2. Shrinking Times so existing Key.TimeIndex (1) becomes out of range is rejected
        reporter.Messages.Clear();
        provider = CreateEditorProvider(game, reporter, notifier, new[] { new PrimitiveValueWrapper<float>(0f) });
        editor.EditValue(timesContext, provider, anim.Times);

        Assert.Equal([0f, 1.0f], anim.Times);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("out of range", Assert.Single(reporter.Messages));

        // 3. Updating referenced time to >= 32768 frames is rejected
        reporter.Messages.Clear();
        provider = CreateEditorProvider(game, reporter, notifier, new[] { new PrimitiveValueWrapper<float>(0f), new PrimitiveValueWrapper<float>(32768f / AnimationAsset.FramesPerSecond) });
        editor.EditValue(timesContext, provider, anim.Times);

        Assert.Equal([0f, 1.0f], anim.Times);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("32767", Assert.Single(reporter.Messages));

        // 4. Invalid Keys (TimeIndex >= Times.Count) is rejected
        reporter.Messages.Clear();
        provider = CreateEditorProvider(game, reporter, notifier, new[] { new AnimationAsset.Key { TimeIndex = 2, TranslationIndex = 0 } });
        editor.EditValue(keysContext, provider, anim.Keys);

        Assert.Equal((ushort)1, Assert.Single(anim.Keys).TimeIndex);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("out of range", Assert.Single(reporter.Messages));

        // 4b. Invalid Keys (TranslationIndex >= Translations.Count) is rejected
        reporter.Messages.Clear();
        provider = CreateEditorProvider(game, reporter, notifier, new[] { new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 1 } });
        editor.EditValue(keysContext, provider, anim.Keys);

        Assert.Equal((ushort)1, Assert.Single(anim.Keys).TimeIndex);
        Assert.Equal((ushort)0, Assert.Single(anim.Keys).TranslationIndex);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("TranslationIndex", Assert.Single(reporter.Messages));

        // 5. Valid Times edit commits, reports no errors, and notifies once
        reporter.Messages.Clear();
        provider = CreateEditorProvider(game, reporter, notifier, new[]
        {
            new PrimitiveValueWrapper<float>(0f),
            new PrimitiveValueWrapper<float>(2.0f),
            new PrimitiveValueWrapper<float>(3.5f)
        });
        editor.EditValue(timesContext, provider, anim.Times);

        Assert.Equal([0f, 2.0f, 3.5f], anim.Times);
        Assert.Empty(reporter.Messages);
        Assert.Equal(1, notifier.Count);

        // 6. Valid Keys edit commits, reports no errors, and notifies once
        provider = CreateEditorProvider(game, reporter, notifier, new[]
        {
            new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 0 },
            new AnimationAsset.Key { TimeIndex = 2, TranslationIndex = 0 }
        });
        editor.EditValue(keysContext, provider, anim.Keys);

        Assert.Equal(2, anim.Keys.Count);
        Assert.Equal((ushort)2, anim.Keys[1].TimeIndex);
        Assert.Empty(reporter.Messages);
        Assert.Equal(2, notifier.Count);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void CollectionEditor_MultiTarget_ValidatesAllTargetsBeforeMutatingAnyList(GameVersion game)
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        var anim1 = CreateMinimalValidRevisedAnimation();
        anim1.Keys[0] = new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 0 };

        var anim2 = CreateMinimalValidRevisedAnimation();
        anim2.Keys[0] = new AnimationAsset.Key { TimeIndex = 1, TranslationIndex = 0 };

        DynamicTypeDescriptor wrapped1 = DynamicTypeDescriptor.Create(anim1);
        DynamicTypeDescriptor wrapped2 = DynamicTypeDescriptor.Create(anim2);
        PropertyDescriptor timesProp = wrapped1.Properties[nameof(AnimationAsset.Times)];
        var multiContext = new SimpleTypeDescriptorContext(new object[] { wrapped1, wrapped2 }, timesProp);

        // Shrinking Times to length 1 is valid for anim1 (TimeIndex 0) but invalid for anim2 (TimeIndex 1).
        // Neither target may be mutated and notifier must not fire.
        var reporter = new RecordingErrorReporter();
        var notifier = new CountingNotifier();
        var invalidProvider = CreateEditorProvider(game, reporter, notifier, new[] { new PrimitiveValueWrapper<float>(0f) });

        editor.EditValue(multiContext, invalidProvider, null);

        Assert.Equal([0f, 1.0f], anim1.Times);
        Assert.Equal([0f, 1.0f], anim2.Times);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("out of range", Assert.Single(reporter.Messages));

        // Valid multi-target edit updates both targets and notifies once.
        reporter.Messages.Clear();
        var validProvider = CreateEditorProvider(game, reporter, notifier, new[]
        {
            new PrimitiveValueWrapper<float>(0f),
            new PrimitiveValueWrapper<float>(1.5f)
        });
        editor.EditValue(multiContext, validProvider, null);

        Assert.Equal([0f, 1.5f], anim1.Times);
        Assert.Equal([0f, 1.5f], anim2.Times);
        Assert.Empty(reporter.Messages);
        Assert.Equal(1, notifier.Count);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void CollectionEditor_Translations_SingleAndMultiTarget_EnforcesBoundsAtomically(GameVersion game)
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        // Single target with 2 translations and a key referencing TranslationIndex 1.
        var anim = CreateMinimalValidRevisedAnimation();
        anim.Translations.Add(new AnimationAsset.FixedVector3(10, 20, 30));
        anim.Keys[0] = new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 1 };

        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(anim);
        PropertyDescriptor translationsProp = wrapped.Properties[nameof(AnimationAsset.Translations)];
        var singleContext = new SimpleTypeDescriptorContext(wrapped, translationsProp);

        // 1. Shrinking Translations to length 1 is rejected because Keys[0].TranslationIndex == 1.
        var reporter = new RecordingErrorReporter();
        var notifier = new CountingNotifier();
        var shrinkProvider = CreateEditorProvider(game, reporter, notifier, new[] { new AnimationAsset.FixedVector3(1, 2, 3) });
        editor.EditValue(singleContext, shrinkProvider, anim.Translations);

        Assert.Equal(2, anim.Translations.Count);
        Assert.Equal(new AnimationAsset.FixedVector3(10, 20, 30), anim.Translations[1]);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("TranslationIndex", Assert.Single(reporter.Messages));

        // 2. Exceeding 65535 translations is rejected.
        reporter.Messages.Clear();
        var overflowProvider = CreateEditorProvider(game, reporter, notifier, new AnimationAsset.FixedVector3[ushort.MaxValue + 1]);
        editor.EditValue(singleContext, overflowProvider, anim.Translations);

        Assert.Equal(2, anim.Translations.Count);
        Assert.Equal(0, notifier.Count);
        Assert.Contains("65535", Assert.Single(reporter.Messages));

        // 3. Valid single-target Translations edit commits and notifies once.
        reporter.Messages.Clear();
        var validSingle = new[]
        {
            new AnimationAsset.FixedVector3(5, 6, 7),
            new AnimationAsset.FixedVector3(8, 9, 10)
        };
        var validSingleProvider = CreateEditorProvider(game, reporter, notifier, validSingle);
        editor.EditValue(singleContext, validSingleProvider, anim.Translations);

        Assert.Equal(validSingle, anim.Translations);
        Assert.Empty(reporter.Messages);
        Assert.Equal(1, notifier.Count);

        // 4. Clearing Translations is allowed when Keys is empty.
        anim.Keys.Clear();
        var clearProvider = CreateEditorProvider(game, reporter, notifier, Array.Empty<AnimationAsset.FixedVector3>());
        editor.EditValue(singleContext, clearProvider, anim.Translations);

        Assert.Empty(anim.Translations);
        Assert.Empty(reporter.Messages);
        Assert.Equal(2, notifier.Count);

        // 5. Multi-target: anim1 uses TranslationIndex 0, anim2 uses TranslationIndex 1.
        // Shrinking to length 1 is valid for anim1 but invalid for anim2 -> neither may mutate and notifier must not fire.
        var anim1 = CreateMinimalValidRevisedAnimation();
        anim1.Translations.Add(new AnimationAsset.FixedVector3(1, 1, 1));
        anim1.Keys[0] = new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 0 };

        var anim2 = CreateMinimalValidRevisedAnimation();
        anim2.Translations.Add(new AnimationAsset.FixedVector3(2, 2, 2));
        anim2.Keys[0] = new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 1 };

        DynamicTypeDescriptor wrapped1 = DynamicTypeDescriptor.Create(anim1);
        DynamicTypeDescriptor wrapped2 = DynamicTypeDescriptor.Create(anim2);
        PropertyDescriptor multiTranslationsProp = wrapped1.Properties[nameof(AnimationAsset.Translations)];
        var multiContext = new SimpleTypeDescriptorContext(new object[] { wrapped1, wrapped2 }, multiTranslationsProp);

        reporter.Messages.Clear();
        var multiNotifier = new CountingNotifier();
        var multiShrinkProvider = CreateEditorProvider(game, reporter, multiNotifier, new[] { new AnimationAsset.FixedVector3(9, 9, 9) });
        editor.EditValue(multiContext, multiShrinkProvider, null);

        Assert.Equal(2, anim1.Translations.Count);
        Assert.Equal(new AnimationAsset.FixedVector3(1, 1, 1), anim1.Translations[1]);
        Assert.Equal(2, anim2.Translations.Count);
        Assert.Equal(new AnimationAsset.FixedVector3(2, 2, 2), anim2.Translations[1]);
        Assert.Equal(0, multiNotifier.Count);
        Assert.Contains("TranslationIndex", Assert.Single(reporter.Messages));

        // 6. Valid multi-target Translations edit updates both targets and notifies once.
        reporter.Messages.Clear();
        var validMulti = new[]
        {
            new AnimationAsset.FixedVector3(3, 4, 5),
            new AnimationAsset.FixedVector3(6, 7, 8)
        };
        var multiValidProvider = CreateEditorProvider(game, reporter, multiNotifier, validMulti);
        editor.EditValue(multiContext, multiValidProvider, null);

        Assert.Equal(validMulti, anim1.Translations);
        Assert.Equal(validMulti, anim2.Translations);
        Assert.Empty(reporter.Messages);
        Assert.Equal(1, multiNotifier.Count);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    [InlineData(GameVersion.N100F)]
    public void CollectionEditor_NonRevisedGames_DoNotApplyRevisedAnimationBounds(GameVersion game)
    {
        AssetMetadataRegistration.EnsureRegistered();
        var editor = new AssetPropertyCollectionEditor();

        var anim = CreateMinimalValidRevisedAnimation();
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(anim);
        PropertyDescriptor timesProp = wrapped.Properties[nameof(AnimationAsset.Times)];
        var context = new SimpleTypeDescriptorContext(wrapped, timesProp);

        var reporter = new RecordingErrorReporter();
        var notifier = new CountingNotifier();
        var provider = CreateEditorProvider(game, reporter, notifier, new[] { new PrimitiveValueWrapper<float>(-1.0f) });

        editor.EditValue(context, provider, anim.Times);

        Assert.Equal([-1.0f], anim.Times);
        Assert.Empty(reporter.Messages);
        Assert.Equal(1, notifier.Count);

        // Shrinking Translations below existing Key.TranslationIndex is also allowed on non-revised games.
        PropertyDescriptor translationsProp = wrapped.Properties[nameof(AnimationAsset.Translations)];
        var translationsContext = new SimpleTypeDescriptorContext(wrapped, translationsProp);
        var clearTranslationsProvider = CreateEditorProvider(game, reporter, notifier, Array.Empty<AnimationAsset.FixedVector3>());

        editor.EditValue(translationsContext, clearTranslationsProvider, anim.Translations);

        Assert.Empty(anim.Translations);
        Assert.Empty(reporter.Messages);
        Assert.Equal(2, notifier.Count);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void DefaultAssetVerificationService_VerifyAsset_ReportsRevisedAnimationBoundErrors(GameVersion game)
    {
        var invalid = CreateMinimalValidRevisedAnimation();
        invalid.Times[1] = -2.0f;
        invalid.Keys[0] = new AnimationAsset.Key { TimeIndex = 5, TranslationIndex = 4 };
        invalid.Physical.KeyCount = ushort.MaxValue + 1u;

        var verifier = new DefaultAssetVerificationService(HeadlessArchiveContext.Instance, game: game);
        var errors = new List<string>();
        verifier.VerifyAsset(invalid, errors);

        Assert.Contains(errors, e => e.Contains("KeyCount"));
        Assert.Contains(errors, e => e.Contains("Times[1]") && e.Contains("non-negative"));
        Assert.Contains(errors, e => e.Contains("Keys[0].TimeIndex") && e.Contains("out of range"));
        Assert.Contains(errors, e => e.Contains("Keys[0].TranslationIndex") && e.Contains("out of range"));

        // Non-revised game and null game skip revised animation checks.
        var bfbbVerifier = new DefaultAssetVerificationService(HeadlessArchiveContext.Instance, game: GameVersion.BFBB);
        var bfbbErrors = new List<string>();
        bfbbVerifier.VerifyAsset(invalid, bfbbErrors);
        Assert.Empty(bfbbErrors);

        var nullGameVerifier = new DefaultAssetVerificationService(HeadlessArchiveContext.Instance, game: null);
        var nullGameErrors = new List<string>();
        nullGameVerifier.VerifyAsset(invalid, nullGameErrors);
        Assert.Empty(nullGameErrors);
    }

    [Theory]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void ArchiveTransformer_VerifyArchive_ReportsInvalidRevisedAnimationWithoutAbortingSnapshot(GameVersion game)
    {
        var archive = new IndustrialPark.Archives.Archive(
            Platform.GameCube,
            game,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        try
        {
            int layer = archive.GetOrCreateLayerOfType(LayerType.Default);

            var invalidAnim = CreateMinimalValidRevisedAnimation();
            invalidAnim.Id = new AssetId(0x55000001u);
            invalidAnim.Name = "BAD_ANIM";
            invalidAnim.Times[1] = -0.5f;
            invalidAnim.Keys[0] = new AnimationAsset.Key { TimeIndex = 3, TranslationIndex = 7 };
            invalidAnim.Physical.KeyCount = ushort.MaxValue + 1u;
            archive.AddNewAssetHost(AssetHost.FromEvilHop(invalidAnim, game, Platform.GameCube), layer);

            var validAnim = CreateMinimalValidRevisedAnimation();
            validAnim.Id = new AssetId(0x55000002u);
            validAnim.Name = "GOOD_ANIM";
            archive.AddNewAssetHost(AssetHost.FromEvilHop(validAnim, game, Platform.GameCube), layer);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);

            foreach (string report in new[] { liveReport, snapshotReport })
            {
                Assert.DoesNotContain("Failed verification", report);
                Assert.DoesNotContain("GOOD_ANIM", report);
                Assert.Contains("BAD_ANIM", report);
                Assert.Contains("KeyCount", report);
                Assert.Contains("non-negative", report);
                Assert.Contains("TimeIndex", report);
                Assert.Contains("TranslationIndex", report);
                Assert.Contains("out of range", report);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.Incredibles)]
    [InlineData(GameVersion.N100F)]
    public void ArchiveTransformer_VerifyArchive_NonRevisedGames_DoNotReportRevisedAnimationErrors(GameVersion game)
    {
        var archive = new IndustrialPark.Archives.Archive(
            Platform.GameCube,
            game,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        try
        {
            int layer = archive.GetOrCreateLayerOfType(LayerType.Default);

            var anim = CreateMinimalValidRevisedAnimation();
            anim.Id = new AssetId(0x56000001u);
            anim.Name = $"ANIM_{game}";
            anim.Times[1] = -0.5f;
            anim.Keys[0] = new AnimationAsset.Key { TimeIndex = 3, TranslationIndex = 7 };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(anim, game, Platform.GameCube), layer);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(string.Empty, liveReport);
            Assert.Equal(string.Empty, snapshotReport);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private static DictionaryServiceProvider CreateEditorProvider(
        GameVersion game,
        ICollectionEditorErrorReporter reporter,
        IAssetPropertyChangeNotifier notifier,
        Array editedResult) =>
        new DictionaryServiceProvider()
            .Register<ILinkContextProvider>(new StaticLinkContextProvider(new LinkEditContext(game, LinkType.Normal, 0u, Platform: Platform.GameCube)))
            .Register<ICollectionEditorService>(new FakeCollectionEditorService((_, _, _, _) => editedResult))
            .Register<ICollectionEditorErrorReporter>(reporter)
            .Register<IAssetPropertyChangeNotifier>(notifier);

    private sealed class DictionaryServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> services = new();

        public DictionaryServiceProvider Register<T>(T service)
        {
            services[typeof(T)] = service;
            return this;
        }

        public object GetService(Type serviceType) =>
            services.TryGetValue(serviceType, out object service) ? service : null;
    }

    private sealed class StaticLinkContextProvider(LinkEditContext context) : ILinkContextProvider
    {
        public LinkEditContext GetLinkEditContext(string propertyName) => context;
    }

    private sealed class FakeCollectionEditorService(
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> callback) : ICollectionEditorService
    {
        public Array EditCollection(GameVersion game, Type elementType, Array items, AssetPropertyCollectionOptionsAttribute options) =>
            callback(game, elementType, items, options);
    }

    private sealed class RecordingErrorReporter : ICollectionEditorErrorReporter
    {
        public List<string> Messages { get; } = new();
        public void ReportError(string message) => Messages.Add(message);
    }

    private sealed class CountingNotifier : IAssetPropertyChangeNotifier
    {
        public int Count { get; private set; }
        public void NotifyPropertyChanged() => Count++;
    }

    private sealed class SimpleTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor)
        : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }
}
