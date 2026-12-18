using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Mappers;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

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
        Assert.False(host.TryGetLegacyAsset<AssetTIMR>(out _));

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
        var legacyTimer = new AssetTIMR("ROUNDTRIP_TIMER") { Time = 7.5f };
        legacyTimer.SetGame(GameVersion.BFBB);
        var record = AssetService.BuildAssetRecord(legacyTimer, platform);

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
        var legacyEnemy = new DynaEnemyStandard("TEST_FOGGER", AssetTemplate.Fogger_GoofyGoober, default, 0u);
        legacyEnemy.SetGame(GameVersion.TSSM);
        var tssmRecord = AssetService.BuildAssetRecord(legacyEnemy, platform);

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
        Assert.True(incrediblesHost.TryGetLegacyAsset<DynaEnemyStandard>(out var bridgedLegacyEnemy));
        Assert.Equal(EnemyStandardType.fogger_gg_bind, bridgedLegacyEnemy.EnemyType);
    }

    [Fact]
    public void FromLegacy_SyncsSelectionVisibilityAndMetadata()
    {
        var legacy = new AssetTIMR("LEGACY_TIMER") { Time = 3.0f };
        legacy.SetGame(GameVersion.BFBB);

        var host = AssetHost.FromLegacy(legacy, Platform.GameCube);

        Assert.False(host.IsEvilHopBacked);
        Assert.True(host.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Untyped, host.SupportState);
        Assert.True(host.TryGetLegacyAsset<AssetTIMR>(out var hostedLegacy));
        Assert.Same(legacy, hostedLegacy);

        var notified = new List<string>();
        host.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        host.IsSelected = true;
        host.IsInvisible = true;
        host.AssetName = "LEGACY_TIMER_RENAMED";
        host.AssetFileName = "legacy.dat";

        Assert.True(legacy.isSelected);
        Assert.True(legacy.isInvisible);
        Assert.Equal("LEGACY_TIMER_RENAMED", legacy.assetName);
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
    public void Alignment_PreservedAcrossAssetBuildAHDR_AssetServiceAndAssetHostRoundTrip()
    {
        var legacyTimer = new AssetTIMR("ALIGN_TIMER")
        {
            Time = 5.5f,
            alignment = 128
        };
        legacyTimer.SetGame(GameVersion.BFBB);

        var ahdr = legacyTimer.BuildAHDR(Platform.GameCube);
        Assert.Equal(128, ahdr.ADBG.alignment);

        var record = AssetService.BuildAssetRecord(legacyTimer, Platform.GameCube);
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
}
