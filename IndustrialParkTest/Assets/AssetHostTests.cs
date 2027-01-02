using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Assets;

public sealed class AssetHostTests
{
    [Fact]
    public void FromEvilHop_HostsSealedEvilHopAssetByComposition_AndSyncsMetadataAndNotifications()
    {
        var timer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("PHASE3A_TIMER")),
            Name = "PHASE3A_TIMER",
            FileName = "timer.dat",
            Seconds = 12.5f
        };
        timer.Physical.Flags = AssetFlags.SourceFile;
        timer.Physical.Checksum = 0x11223344u;

        var host = AssetHost.FromEvilHop(timer, GameVersion.BFBB, Platform.GameCube);

        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Typed, host.SupportState);
        Assert.Equal(AssetType.Timer, host.AssetType);
        Assert.Equal(new AssetKind(AssetType.Timer), host.AssetKind);
        Assert.True(host.TryGetEvilHopAsset<TimerAsset>(out var hostedTimer));
        Assert.Same(timer, hostedTimer);
        Assert.False(host.TryGetLegacyAsset<DynaEnemyIN2Rat>(out _));

        var changedProperties = new List<string>();
        host.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        var hardNotifications = new List<bool>();
        host.AssetPropertyChanged += hard => hardNotifications.Add(hard);

        host.AssetName = "RENAMED_TIMER";
        host.AssetFileName = "renamed.dat";
        host.Flags = AssetFlags.SourceVirtual;
        host.Checksum = 0x55667788;
        host.IsSelected = true;
        host.IsInvisible = true;
        host.NotifyAssetChanged(hard: true);

        Assert.Equal("RENAMED_TIMER", timer.Name);
        Assert.Equal("renamed.dat", timer.FileName);
        Assert.Equal(AssetFlags.SourceVirtual, timer.Physical.Flags);
        Assert.Equal(0x55667788u, timer.Physical.Checksum);
        Assert.True(host.IsSelected);
        Assert.True(host.IsInvisible);

        Assert.Contains(nameof(AssetHost.AssetName), changedProperties);
        Assert.Contains(nameof(AssetHost.AssetFileName), changedProperties);
        Assert.Contains(nameof(AssetHost.Flags), changedProperties);
        Assert.Contains(nameof(AssetHost.Checksum), changedProperties);
        Assert.Contains(nameof(AssetHost.IsSelected), changedProperties);
        Assert.Contains(nameof(AssetHost.IsInvisible), changedProperties);
        Assert.Equal([true], hardNotifications);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void FromRecord_RoundTripsTypedEvilHopAssetAcrossBothEndiannesses(Platform platform)
    {
        var sourceTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("ROUNDTRIP_TIMER")),
            Name = "ROUNDTRIP_TIMER",
            Seconds = 7.5f
        };
        var record = AssetHost.FromEvilHop(sourceTimer, GameVersion.BFBB, platform).ToAssetRecord();

        var host = AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: r => AssetService.ConvertRecordToAsset(r, false, out _));

        Assert.True(host.IsEvilHopBacked);
        Assert.False(host.IsTransitionalLegacyBacked);
        Assert.True(host.TryGetEvilHopAsset<TimerAsset>(out var evilTimer));
        Assert.Equal(7.5f, evilTimer.Seconds);

        evilTimer.Seconds = 22.25f;
        var updatedRecord = host.ToAssetRecord();

        var reloadedHost = AssetHost.FromRecord(updatedRecord, preferEvilHop: true);
        Assert.True(reloadedHost.IsEvilHopBacked);
        Assert.True(reloadedHost.TryGetEvilHopAsset<TimerAsset>(out var reloadedTimer));
        Assert.Equal(22.25f, reloadedTimer.Seconds);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void FromRecord_HostsTssmEnemySBDynamicsWithEvilHop070_AndFallsBackToLegacyOnIncredibles(Platform platform)
    {
        var templateHost = AssetFactory.GenerateTemplateHosts(
            GameVersion.TSSM,
            platform,
            _ => false,
            AssetTemplate.Fogger_GoofyGoober,
            "TEST_FOGGER").Single(h => h.AssetType == AssetType.Dynamic);
        var tssmRecord = templateHost.ToAssetRecord(GameVersion.TSSM, platform);

        var tssmHost = AssetHost.FromRecord(
            tssmRecord,
            preferEvilHop: true,
            legacyFallback: r => AssetService.ConvertRecordToAsset(r, false, out _));

        Assert.True(tssmHost.IsEvilHopBacked);
        Assert.False(tssmHost.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Typed, tssmHost.SupportState);
        Assert.True(tssmHost.TryGetEvilHopAsset<EnemySBStandardDynamicAsset>(out var evilEnemy));
        Assert.Equal((uint)EnemyStandardType.fogger_gg_bind, evilEnemy.Physical.ModelId.Value);

        // Mutate via EvilHop 0.9.0 typed model and verify round-trip.
        evilEnemy.Physical.ModelId = new AssetId((uint)EnemyStandardType.spinner_v1_bind);
        evilEnemy.Physical.EnemyFlags = 12;
        var savedTssmRecord = tssmHost.ToAssetRecord();
        var reloadedTssmHost = AssetHost.FromRecord(savedTssmRecord, preferEvilHop: true);
        Assert.True(reloadedTssmHost.TryGetEvilHopAsset<EnemySBStandardDynamicAsset>(out var reloadedEnemy));
        Assert.Equal((uint)EnemyStandardType.spinner_v1_bind, reloadedEnemy.Physical.ModelId.Value);
        Assert.Equal(12u, reloadedEnemy.Physical.EnemyFlags);

        // On GameVersion.Incredibles, EvilHop 0.9.0 marks EnemySBStandard as Untyped:
        // AssetHost must fall back cleanly to the transitional legacy model.
        var incrediblesRecord = tssmRecord with { Game = GameVersion.Incredibles };
        var incrediblesHost = AssetHost.FromRecord(
            incrediblesRecord,
            preferEvilHop: true,
            legacyFallback: r => AssetService.ConvertRecordToAsset(r, false, out _));

        Assert.False(incrediblesHost.IsEvilHopBacked);
        Assert.True(incrediblesHost.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Untyped, incrediblesHost.SupportState);
        Assert.True(incrediblesHost.TryGetLegacyAsset<DynaGeneric>(out var bridgedLegacyDyna));
        Assert.Equal(DynamicKind.EnemySBStandard, bridgedLegacyDyna.Type);
    }

    [Fact]
    public void FromLegacy_SyncsSelectionVisibilityAndMetadata()
    {
        var legacy = new DynaEnemyIN2Rat("LEGACY_SIMP", SharpDX.Vector3.Zero);
        legacy.SetGame(GameVersion.BFBB);

        var host = AssetHost.FromLegacy(legacy, Platform.GameCube);

        Assert.False(host.IsEvilHopBacked);
        Assert.True(host.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Untyped, host.SupportState);
        Assert.True(host.TryGetLegacyAsset<DynaEnemyIN2Rat>(out var hostedLegacy));
        Assert.Same(legacy, hostedLegacy);

        var notified = new List<string>();
        host.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        host.IsSelected = true;
        host.IsInvisible = true;
        host.AssetName = "LEGACY_SCRIPT_RENAMED";
        host.AssetFileName = "legacy.dat";

        Assert.True(legacy.isSelected);
        Assert.True(legacy.isInvisible);
        Assert.Equal("LEGACY_SCRIPT_RENAMED", legacy.assetName);
        Assert.Equal("legacy.dat", legacy.assetFileName);
        Assert.Contains(nameof(AssetHost.IsSelected), notified);
        Assert.Contains(nameof(AssetHost.IsInvisible), notified);
        Assert.Contains(nameof(AssetHost.AssetName), notified);
        Assert.Contains(nameof(AssetHost.AssetFileName), notified);
    }

    [Fact]
    public void AssetHost_HasZeroSharpDxOrWinFormsDependencies()
    {
        var hostType = typeof(AssetHost);
        var referencedTypes = new HashSet<Type>();

        void Collect(Type t)
        {
            if (t == null || !referencedTypes.Add(t))
                return;
            if (t.IsGenericType)
                foreach (var arg in t.GetGenericArguments())
                    Collect(arg);
            if (t.HasElementType)
                Collect(t.GetElementType());
        }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var f in hostType.GetFields(flags)) Collect(f.FieldType);
        foreach (var p in hostType.GetProperties(flags)) Collect(p.PropertyType);
        foreach (var e in hostType.GetEvents(flags)) Collect(e.EventHandlerType);
        foreach (var c in hostType.GetConstructors(flags))
            foreach (var p in c.GetParameters()) Collect(p.ParameterType);
        foreach (var m in hostType.GetMethods(flags))
        {
            Collect(m.ReturnType);
            foreach (var p in m.GetParameters()) Collect(p.ParameterType);
        }

        var forbidden = referencedTypes
            .Where(t => (t.Namespace?.StartsWith("SharpDX", StringComparison.Ordinal) ?? false) ||
                        (t.Namespace?.StartsWith("System.Windows.Forms", StringComparison.Ordinal) ?? false))
            .ToList();

        Assert.Empty(forbidden);
    }

    [Fact]
    public void FromRecord_DegradedSupportedAssetWithoutLegacyFallback_ReusesInitialDecodedAssetAndDiagnostic()
    {
        var truncatedTimerRecord = new AssetRecord
        {
            AssetID = BKDRHash.Calculate("BROKEN_TIMER"),
            AssetKind = new AssetKind(AssetType.Timer),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "BROKEN_TIMER",
            AssetFileName = "",
            Checksum = 0,
            Data = [0x01, 0x02],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            Alignment = 16,
            FileSize = 2
        };

        Assert.True(AssetHost.IsEvilHopSupported(truncatedTimerRecord, GameVersion.BFBB, Platform.GameCube));

        var hostWithNullFallback = AssetHost.FromRecord(truncatedTimerRecord, preferEvilHop: true, legacyFallback: null);
        Assert.NotNull(hostWithNullFallback.EvilHopAsset);
        Assert.False(hostWithNullFallback.IsEvilHopBacked);
        Assert.False(hostWithNullFallback.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Untyped, hostWithNullFallback.SupportState);
        Assert.NotNull(hostWithNullFallback.LoadDiagnostic);
        Assert.Equal(16, hostWithNullFallback.Alignment);

        var hostWithNullReturningFallback = AssetHost.FromRecord(truncatedTimerRecord, preferEvilHop: true, legacyFallback: _ => null);
        Assert.NotNull(hostWithNullReturningFallback.EvilHopAsset);
        Assert.NotNull(hostWithNullReturningFallback.LoadDiagnostic);

        // When preferEvilHop is false and legacyFallback is null, decoded is null so the fallback decode path executes once.
        var hostPreferFalse = AssetHost.FromRecord(truncatedTimerRecord, preferEvilHop: false, legacyFallback: null);
        Assert.NotNull(hostPreferFalse.EvilHopAsset);
        Assert.NotNull(hostPreferFalse.LoadDiagnostic);
    }

    [Fact]
    public void Alignment_PreservedAcrossAssetServiceAndAssetHostRoundTrip()
    {
        var legacyFog = new DynaEnemyIN2Rat("ALIGN_SIMP", SharpDX.Vector3.Zero)
        {
            alignment = 128
        };
        legacyFog.SetGame(GameVersion.BFBB);

        var record = AssetService.BuildAssetRecord(legacyFog, Platform.GameCube);
        Assert.Equal(128, record.Alignment);

        var converted = AssetService.ConvertRecordToAsset(record, testBuild: false, out _);
        Assert.Equal(128, converted.alignment);

        var host = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.Equal(128, host.Alignment);

        var roundTrippedRecord = host.ToAssetRecord();
        Assert.Equal(128, roundTrippedRecord.Alignment);
    }

    [Fact]
    public void FromEvilHop_DefaultsFlagsFromAssetDefaultsWhenOmittedAndPhysicalFlagsAreNone()
    {
        var timer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("DEFAULT_FLAGS_TIMER")),
            Name = "DEFAULT_FLAGS_TIMER"
        };
        Assert.Equal(AssetFlags.None, timer.Physical.Flags);

        var timerHost = AssetHost.FromEvilHop(timer, GameVersion.BFBB, Platform.GameCube);
        AssetFlags expectedTimerFlags = AssetDefaults.FlagsOf(AssetType.Timer, GameVersion.BFBB, Platform.GameCube);
        Assert.Equal(expectedTimerFlags, timerHost.Flags);
        Assert.Equal(expectedTimerFlags, timer.Physical.Flags);

        // Game/platform-specific SoundInfo flags on TSSM GameCube.
        var tssmSndi = new SoundInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate("TSSM_SNDI")),
            Name = "TSSM_SNDI"
        };
        Assert.Equal(AssetFlags.None, tssmSndi.Physical.Flags);

        var tssmSndiHost = AssetHost.FromEvilHop(tssmSndi, GameVersion.TSSM, Platform.GameCube);
        AssetFlags expectedTssmSndiFlags = AssetDefaults.FlagsOf(AssetType.SoundInfo, GameVersion.TSSM, Platform.GameCube);
        Assert.Equal(expectedTssmSndiFlags, tssmSndiHost.Flags);
        Assert.Equal(expectedTssmSndiFlags, tssmSndi.Physical.Flags);

        // Game/platform-specific BSP flags on N100F GameCube (includes 0x80000000 bit).
        const AssetFlags n100fGameCubeBit = (AssetFlags)0x80000000u;
        var n100fBsp = new SimpleObjectAsset
        {
            Id = new AssetId(BKDRHash.Calculate("N100F_BSP")),
            Name = "N100F_BSP"
        };
        Assert.Equal(AssetFlags.None, n100fBsp.Physical.Flags);

        var n100fBspHost = AssetHost.FromEvilHop(
            n100fBsp,
            GameVersion.N100F,
            Platform.GameCube,
            assetKindOverride: new AssetKind(AssetType.BSP));
        AssetFlags expectedN100fBspFlags = AssetDefaults.FlagsOf(AssetType.BSP, GameVersion.N100F, Platform.GameCube);
        Assert.Equal(expectedN100fBspFlags, n100fBspHost.Flags);
        Assert.Equal(expectedN100fBspFlags, n100fBsp.Physical.Flags);
        Assert.NotEqual(AssetFlags.None, n100fBspHost.Flags & n100fGameCubeBit);
    }

    [Fact]
    public void FromEvilHop_HonorsExplicitFlagsIncludingNone_AndPreservesExistingNonNonePhysicalFlags()
    {
        // Explicit AssetFlags.None must NOT be overwritten with defaults.
        var explicitNoneTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EXPLICIT_NONE_TIMER")),
            Name = "EXPLICIT_NONE_TIMER"
        };
        var explicitNoneHost = AssetHost.FromEvilHop(
            explicitNoneTimer,
            GameVersion.BFBB,
            Platform.GameCube,
            flags: AssetFlags.None);
        Assert.Equal(AssetFlags.None, explicitNoneHost.Flags);
        Assert.Equal(AssetFlags.None, explicitNoneTimer.Physical.Flags);

        // Explicit non-None override replaces both default and existing physical flags.
        var explicitOverrideTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EXPLICIT_OVERRIDE_TIMER")),
            Name = "EXPLICIT_OVERRIDE_TIMER"
        };
        explicitOverrideTimer.Physical.Flags = AssetFlags.SourceFile;
        var overrideFlags = AssetFlags.SourceFile | AssetFlags.WriteTransform;
        var explicitOverrideHost = AssetHost.FromEvilHop(
            explicitOverrideTimer,
            GameVersion.BFBB,
            Platform.GameCube,
            flags: overrideFlags);
        Assert.Equal(overrideFlags, explicitOverrideHost.Flags);
        Assert.Equal(overrideFlags, explicitOverrideTimer.Physical.Flags);

        // Existing non-None Physical.Flags are preserved when flags argument is omitted.
        var existingFlagsTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EXISTING_FLAGS_TIMER")),
            Name = "EXISTING_FLAGS_TIMER"
        };
        existingFlagsTimer.Physical.Flags = AssetFlags.SourceFile | AssetFlags.ReadTransform;
        var existingFlagsHost = AssetHost.FromEvilHop(
            existingFlagsTimer,
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform, existingFlagsHost.Flags);
        Assert.Equal(AssetFlags.SourceFile | AssetFlags.ReadTransform, existingFlagsTimer.Physical.Flags);
    }

    [Fact]
    public void EvilHopSerializerCache_ResolveProfile_PreservesIdentityOnMatch_ClonesOnlyOnPlatformMismatch_AndCachesFallback()
    {
        var defaultGc = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);
        var defaultGcAgain = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);
        Assert.Same(defaultGc, defaultGcAgain);

        // Exact (Game, Platform) match returns the exact same reference without cloning.
        Assert.Same(defaultGc, EvilHopSerializerCache.ResolveProfile(defaultGc, GameVersion.BFBB, Platform.GameCube));

        var customProfile = defaultGc with { EntityHasPadding = false };
        Assert.Same(customProfile, EvilHopSerializerCache.ResolveProfile(customProfile, GameVersion.BFBB, Platform.GameCube));

        // Same Game but different Platform clones with updated Platform while preserving custom flags.
        var clonedPs2 = EvilHopSerializerCache.ResolveProfile(customProfile, GameVersion.BFBB, Platform.PlayStation2);
        Assert.NotSame(customProfile, clonedPs2);
        Assert.Equal(GameVersion.BFBB, clonedPs2.Game);
        Assert.Equal(Platform.PlayStation2, clonedPs2.Platform);
        Assert.False(clonedPs2.EntityHasPadding);

        // Null profile or Game mismatch falls back to the cached default retail profile.
        Assert.Same(defaultGc, EvilHopSerializerCache.ResolveProfile(null, GameVersion.BFBB, Platform.GameCube));

        var defaultTssmGc = EvilHopSerializerCache.GetDefaultProfile(GameVersion.TSSM, Platform.GameCube);
        Assert.Same(defaultTssmGc, EvilHopSerializerCache.ResolveProfile(defaultGc, GameVersion.TSSM, Platform.GameCube));
        Assert.Same(defaultTssmGc, ArchiveSession.ResolveFormatProfile(null, GameVersion.TSSM, Platform.GameCube));
    }

    [Fact]
    public void EvilHopSerializerCache_GetSerializer_CachesEqualProfiles_AndSeparatesPrototypeVariants()
    {
        var defaultProfile = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);
        var equalProfileCopy = defaultProfile with { };
        Assert.NotSame(defaultProfile, equalProfileCopy);
        Assert.Equal(defaultProfile, equalProfileCopy);

        var serializerFromDefault = EvilHopSerializerCache.GetSerializer(defaultProfile);
        var serializerFromCopy = EvilHopSerializerCache.GetSerializer(equalProfileCopy);
        Assert.Same(serializerFromDefault, serializerFromCopy);

        var prototypeProfile = defaultProfile with { EntityHasPadding = !defaultProfile.EntityHasPadding };
        var prototypeSerializer1 = EvilHopSerializerCache.GetSerializer(prototypeProfile);
        var prototypeSerializer2 = EvilHopSerializerCache.GetSerializer(prototypeProfile with { });

        Assert.NotSame(serializerFromDefault, prototypeSerializer1);
        Assert.Same(prototypeSerializer1, prototypeSerializer2);
        Assert.Equal(prototypeProfile, prototypeSerializer1.Profile);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopSerializerCache_And_FromRecord_MeetSteadyStateAllocationInvariants()
    {
        var sourceTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("ALLOC_INVARIANT_TIMER")),
            Name = "ALLOC_INVARIANT_TIMER",
            Seconds = 9.25f
        };
        var record = AssetHost.FromEvilHop(sourceTimer, GameVersion.BFBB, Platform.GameCube).ToAssetRecord();
        var profile = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);

        // Repeated cache lookups and matching profile resolution must allocate 0 B in steady state.
        AllocationAssert.ZeroBytes(() =>
        {
            _ = EvilHopSerializerCache.GetSerializer(profile);
        });
        AllocationAssert.ZeroBytes(() =>
        {
            _ = EvilHopSerializerCache.ResolveProfile(profile, GameVersion.BFBB, Platform.GameCube);
        });
        AllocationAssert.ZeroBytes(() =>
        {
            _ = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);
        });
        AllocationAssert.ZeroBytes(() =>
        {
            _ = EvilHopSerializerCache.ResolveProfile(null, GameVersion.BFBB, Platform.GameCube);
        });

        // Warm up AssetHost.FromRecord paths so JIT and caches settle.
        for (int i = 0; i < 64; i++)
        {
            _ = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: profile);
            _ = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: null);
        }

        const int batchSize = 200;
        const int serializerAllocationCostBytes = 10_696;
        const long maxAllowedPerRecordBytes = serializerAllocationCostBytes / 4;

        long minPerRecordWithProfile = long.MaxValue;
        long minPerRecordWithNullProfile = long.MaxValue;
        for (int trial = 0; trial < 3; trial++)
        {
            long beforeWithProfile = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < batchSize; i++)
            {
                var host = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: profile);
                Assert.True(host.IsEvilHopBacked);
            }
            long perRecordWithProfile = (GC.GetAllocatedBytesForCurrentThread() - beforeWithProfile) / batchSize;
            if (perRecordWithProfile < minPerRecordWithProfile)
                minPerRecordWithProfile = perRecordWithProfile;

            long beforeWithNull = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < batchSize; i++)
            {
                var host = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: null);
                Assert.True(host.IsEvilHopBacked);
            }
            long perRecordWithNull = (GC.GetAllocatedBytesForCurrentThread() - beforeWithNull) / batchSize;
            if (perRecordWithNull < minPerRecordWithNullProfile)
                minPerRecordWithNullProfile = perRecordWithNull;
        }

        Assert.True(
            minPerRecordWithProfile < maxAllowedPerRecordBytes,
            $"Expected per-record FromRecord(profile) allocation < {maxAllowedPerRecordBytes} B (well below {serializerAllocationCostBytes} B Serializer cost), got {minPerRecordWithProfile} B.");
        Assert.True(
            minPerRecordWithNullProfile < maxAllowedPerRecordBytes,
            $"Expected per-record FromRecord(null) allocation < {maxAllowedPerRecordBytes} B (well below {serializerAllocationCostBytes} B Serializer cost), got {minPerRecordWithNullProfile} B.");
    }

    [Fact]
    public void FromRecord_ConcurrentCallsAcrossThreads_SucceedWithIdenticalDecodedTimerValues()
    {
        var sourceTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("CONCURRENT_TIMER")),
            Name = "CONCURRENT_TIMER",
            Seconds = 42.75f
        };
        var record = AssetHost.FromEvilHop(sourceTimer, GameVersion.BFBB, Platform.GameCube).ToAssetRecord();
        var profile = EvilHopSerializerCache.GetDefaultProfile(GameVersion.BFBB, Platform.GameCube);

        const int iterations = 512;
        var decodedHosts = new AssetHost[iterations];

        Parallel.For(0, iterations, i =>
        {
            var passedProfile = (i & 1) == 0 ? profile : null;
            decodedHosts[i] = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: passedProfile);
        });

        for (int i = 0; i < iterations; i++)
        {
            var host = decodedHosts[i];
            Assert.NotNull(host);
            Assert.True(host.IsEvilHopBacked);
            Assert.Null(host.LoadDiagnostic);
            Assert.True(host.TryGetEvilHopAsset<TimerAsset>(out var timer));
            Assert.Equal(42.75f, timer.Seconds);
            Assert.Equal("CONCURRENT_TIMER", timer.Name);
            Assert.Equal(record.AssetID, timer.Id.Value);
            Assert.Same(profile, host.FormatProfile);
        }
    }
}
