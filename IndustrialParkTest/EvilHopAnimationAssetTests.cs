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
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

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
