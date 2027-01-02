using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Xunit;
using EvilArchive = EvilHop.Archive;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class NativeAssetHostRepositoryTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_native_host_{Guid.NewGuid():N}");

    public NativeAssetHostRepositoryTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void AssetRepository_NativeHostCrud_SynchronizesLegacyViewAndEventsCleanly()
    {
        var repository = new AssetRepository(Platform.GameCube);
        var addedLegacyIds = new List<uint>();
        var removedLegacyIds = new List<uint>();

        repository.AssetAdded += asset => addedLegacyIds.Add(asset.assetID);
        repository.AssetRemoved += (asset, _) => removedLegacyIds.Add(asset.assetID);

        // 1. Add a transitional legacy-backed host: both views stay synchronized.
        var legacyCounter = new AssetSIMP("SYNC_SIMP_1", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);
        legacyCounter.SetGame(GameVersion.BFBB);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.GameCube);

        repository.AddHost(legacyHost);

        Assert.True(repository.Contains(legacyCounter.assetID));
        Assert.True(repository.Contains(legacyCounter));
        Assert.True(repository.ContainsType(AssetType.SimpleObject));
        Assert.True(repository.ContainsKind(new AssetKind(AssetType.SimpleObject)));
        Assert.Same(legacyHost, repository.GetHost(legacyCounter.assetID));
        Assert.True(repository.TryGetHost(legacyCounter.assetID, out var fetchedLegacyHost));
        Assert.Same(legacyHost, fetchedLegacyHost);
        Assert.Same(legacyCounter, repository.Get(legacyCounter.assetID));
        Assert.Single(repository.Hosts);
        Assert.Single(repository.Assets);
        Assert.Equal([legacyCounter.assetID], addedLegacyIds);
        Assert.Empty(removedLegacyIds);

        // 2. Replace with an EvilHop-backed host for the same ID: removes stale legacy entry and fires AssetRemoved.
        var evilTimer = new TimerAsset
        {
            Id = new AssetId(legacyCounter.assetID),
            Name = legacyCounter.assetName,
            Seconds = 9.0f
        };
        var evilHost = AssetHost.FromEvilHop(evilTimer, GameVersion.BFBB, Platform.GameCube);

        repository.AddHost(evilHost);

        Assert.True(repository.Contains(legacyCounter.assetID));
        Assert.True(repository.ContainsType(AssetType.Timer));
        Assert.Same(evilHost, repository.GetHost(legacyCounter.assetID));
        Assert.Empty(repository.Assets);
        Assert.Throws<KeyNotFoundException>(() => repository.Get(legacyCounter.assetID));
        Assert.Equal([legacyCounter.assetID], removedLegacyIds);

        // 3. Re-committing the exact same EvilHop-backed host reference in place is a no-op with no event churn.
        evilTimer.Seconds = 15.0f;
        repository.AddHost(evilHost);
        Assert.Same(evilHost, repository.GetHost(legacyCounter.assetID));
        Assert.Single(repository.Hosts);
        Assert.Equal([legacyCounter.assetID], addedLegacyIds);
        Assert.Equal([legacyCounter.assetID], removedLegacyIds);

        // 4. Add a second legacy asset via Add(Asset) and verify both Hosts and Assets reflect it.
        var legacyFog = new AssetSIMP("SYNC_SIMP_2", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);
        legacyFog.SetGame(GameVersion.BFBB);
        repository.Add(legacyFog);

        Assert.Equal(2, repository.Hosts.Count());
        Assert.Single(repository.Assets);
        Assert.True(repository.TryGetHost(legacyFog.assetID, out var fogHost));
        Assert.True(fogHost.IsTransitionalLegacyBacked);
        Assert.Same(legacyFog, fogHost.LegacyAsset);

        // 5. Remove removes cleanly from both views.
        repository.Remove(legacyCounter.assetID, legacyFog.assetID);
        Assert.Empty(repository.Hosts);
        Assert.Empty(repository.Assets);
        Assert.False(repository.Contains(legacyCounter.assetID));
        Assert.False(repository.Contains(legacyFog.assetID));
        Assert.Equal([legacyCounter.assetID, legacyFog.assetID], removedLegacyIds);
    }

    [Fact]
    public void EvilHopStoragePolicy_OptsInUnimplementedAndNonRenderedTypes_AndExcludesDivergencesAndRenderedTypes()
    {
        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        AssetType[] requiredOptInTypes =
        [
            AssetType.MorphTarget,
            AssetType.SceneSettings,
            AssetType.SlideProperty,
            AssetType.Subtitles,
            AssetType.CollisionTable,
            AssetType.JawDataTable,
            AssetType.LODTable,
            AssetType.PipeInfoTable,
            AssetType.SimpleShadowTable,
            AssetType.SoundInfo,
            AssetType.Counter,
            AssetType.Conditional,
            AssetType.Timer,
            AssetType.Dispatcher,
            AssetType.Portal,
            AssetType.Surface,
            AssetType.SurfaceMapper,
            AssetType.CutsceneManager,
            AssetType.DiscoFloor,
            AssetType.Gust,
            AssetType.LobMaster,
            AssetType.Projectile,
            AssetType.ParticleEmitter,
            AssetType.ParticleEmitterProperty,
            AssetType.ParticleSystem,
            AssetType.Shrapnel,
            AssetType.AnimationTable,
            AssetType.DestructibleAsset,
            AssetType.SplinePath,
            AssetType.UIMotion,
            AssetType.PickupTypes,
            AssetType.Environment,
            AssetType.LightKit,
            AssetType.PickupTable,
            AssetType.SimpleObject,
            AssetType.Platform,
            AssetType.Player,
            AssetType.Pickup,
            AssetType.Camera,
            AssetType.SoundFX,
            AssetType.SoundEffect,
            AssetType.Group,
            AssetType.Fog,
            AssetType.Text,
            AssetType.Fly
        ];

        foreach (var optIn in requiredOptInTypes)
            Assert.Contains(optIn, EvilHopStoragePolicy.OptInAssetTypes);

        DynamicKind[] requiredOptInDynamics =
        [
            DynamicKind.BusStop,
            DynamicKind.Flythrough,
            DynamicKind.RaceTimer,
            DynamicKind.TalkBox,
            DynamicKind.TaskBox,
            DynamicKind.RingControl,
            DynamicKind.Pointer,
            DynamicKind.Teleport,
            DynamicKind.Ring
        ];

        foreach (var optInDynamic in requiredOptInDynamics)
        {
            Assert.Contains(optInDynamic, EvilHopStoragePolicy.OptInDynamicKinds);
            Assert.True(EvilHopStoragePolicy.IsOptInDynamicKind(optInDynamic));
        }

        // Never opt in any KnownLayoutDivergence or KnownEvilHopSerializationLimitation asset type.
        foreach (var entry in EvilHopCodecParityAllowlist.AssetTypeDivergences)
        {
            if (entry.Category is ParityDivergenceCategory.KnownLayoutDivergence or ParityDivergenceCategory.KnownEvilHopSerializationLimitation)
                Assert.DoesNotContain(entry.AssetType, EvilHopStoragePolicy.OptInAssetTypes);
        }

        // Never opt in Cutscene or non-Typed / RenderWare / raw-bytes legacy types.
        AssetType[] excludedLegacyTypes =
        [
            AssetType.Cutscene,
            AssetType.Model,
            AssetType.Texture,
            AssetType.BSP,
            AssetType.JSP,
            AssetType.RawImage,
            AssetType.Sound
        ];

        foreach (var excluded in excludedLegacyTypes)
            Assert.DoesNotContain(excluded, EvilHopStoragePolicy.OptInAssetTypes);

        // Non-opted-in dynamic kinds remain excluded.
        DynamicKind[] excludedDynamicKinds =
        [
            DynamicKind.EffectRumbleBoxEmitter,
            DynamicKind.Unknown1
        ];

        foreach (var excludedDynamic in excludedDynamicKinds)
            Assert.DoesNotContain(excludedDynamic, EvilHopStoragePolicy.OptInDynamicKinds);
    }

    public static IEnumerable<object[]> OptInUnimplementedTypesMatrix()
    {
        AssetType[] targetTypes =
        [
            AssetType.MorphTarget,
            AssetType.SceneSettings,
            AssetType.SlideProperty
        ];
        GameVersion[] allGames =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];
        Platform[] platforms =
        [
            Platform.PlayStation2,
            Platform.GameCube
        ];

        foreach (var assetType in targetTypes)
        {
            var supportedGame = allGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);
            foreach (var platform in platforms)
                yield return [assetType, supportedGame, platform];
        }
    }

    [Theory]
    [MemberData(nameof(OptInUnimplementedTypesMatrix))]
    public void Archive_LoadEditImportAndSave_MorphTargetSceneSettingsSlideProperty_PreservesExactByteParity(
        AssetType assetType,
        GameVersion game,
        Platform platform)
    {
        var fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
        var profile = Serializer.Create(game, platform).Profile;
        byte[] expectedBytes = AssetCodec.Write(fixture, profile);

        var sourcePath = Path.Combine(tempRoot, $"src_{assetType}_{game}_{platform}.hip");
        var savedPath = Path.Combine(tempRoot, $"out_{assetType}_{game}_{platform}.hip");

        var record = new AssetRecord
        {
            AssetID = fixture.Id.Value,
            AssetKind = new AssetKind(assetType),
            Flags = AssetFlags.SourceVirtual,
            AssetName = fixture.Name,
            AssetFileName = "",
            Checksum = 0,
            Data = expectedBytes,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = expectedBytes.Length
        };

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }
        };
        var container = new ArchiveContainer(game, platform, package, [record], layers, new ArchiveHipbMetadata());
        new EvilHopContainerAdapter().Save(container, sourcePath, includeHipb: true);

        // 1. Open archive: hosted natively as EvilHop-backed with zero errors (no NotImplemented fallback).
        var openResult = Archive.Open(sourcePath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            KnownGame = game,
            KnownPlatform = platform
        });

        Assert.Empty(openResult.Errors);
        var archive = openResult.Archive;
        Assert.Equal(1, archive.AssetCount);
        Assert.True(archive.ContainsAsset(record.AssetID));
        Assert.True(archive.ContainsAssetWithType(assetType));

        Assert.True(archive.TryGetHost(record.AssetID, out var hosted));
        Assert.True(hosted.IsEvilHopBacked);
        Assert.False(hosted.IsTransitionalLegacyBacked);
        Assert.Equal(SupportState.Typed, hosted.SupportState);
        Assert.Equal(0, hosted.Alignment);
        Assert.Empty(archive.Assets);

        // 2. Save archive and verify exact byte-for-byte parity on disk.
        archive.Save(savedPath);
        var savedContainer = new EvilHopContainerAdapter().Load(savedPath, knownGame: game);
        var savedRecord = Assert.Single(savedContainer.Assets, a => a.AssetID == record.AssetID);
        Assert.Equal(expectedBytes, savedRecord.Data);
        Assert.Equal(0, savedRecord.Alignment);

        // 3. Verify AddNewAssetHost, ImportAssetHosts, SetAssetData, and autoLayers Save also preserve IsEvilHopBacked and byte parity.
        var autoArchive = new Archive(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01", autoLayers: true, addDefaultAssets: false, subscriptions: false);
        var importedHosts = autoArchive.ImportAssetHosts([record], -1, overwrite: true);
        var importedHost = Assert.Single(importedHosts);
        Assert.True(importedHost.IsEvilHopBacked);
        Assert.Equal(expectedBytes, importedHost.ToAssetRecord(game, platform).Data);

        autoArchive.SetAssetData(record.AssetID, expectedBytes, game, platform);
        Assert.True(autoArchive.GetHost(record.AssetID).IsEvilHopBacked);

        var autoSavedPath = Path.Combine(tempRoot, $"auto_{assetType}_{game}_{platform}.hip");
        autoArchive.Save(autoSavedPath);
        var autoSavedContainer = new EvilHopContainerAdapter().Load(autoSavedPath, knownGame: game);
        var autoSavedRecord = Assert.Single(autoSavedContainer.Assets, a => a.AssetID == record.AssetID);
        Assert.Equal(expectedBytes, autoSavedRecord.Data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void DuplicateAssetHosts_AndRawExport_UseAssetRecordWithoutBuildAHDR(Platform platform)
    {
        // 1. DuplicateAssetHosts preserves data and remaps references via AssetRecord.
        var counter = new AssetSIMP("DUP_SIMP_1", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { PositionX = 12f };
        counter.SetGame(GameVersion.BFBB);
        var fog = new AssetSIMP("DUP_SIMP_2", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object) { PositionY = 42f };
        fog.SetGame(GameVersion.BFBB);
        fog.Links =
        [
            new IndustrialPark.Assets.Link(GameVersion.BFBB)
            {
                TargetAsset = counter.assetID,
                EventReceiveID = (ushort)BFBBEvent.Run,
                EventSendID = (ushort)BFBBEvent.Reset
            }
        ];

        var counterHost = AssetHost.FromLegacy(counter, platform);
        var fogHost = AssetHost.FromLegacy(fog, platform);
        var existingIds = new HashSet<uint> { counter.assetID, fog.assetID };
        var duplicated = AssetService.DuplicateAssetHosts(
            [counterHost, fogHost],
            _ => 0,
            existingIds.Contains,
            updateReferences: true).ToList();

        Assert.Equal(2, duplicated.Count);
        var dupCounter = Assert.IsType<AssetSIMP>(duplicated[0].host.LegacyAsset);
        var dupFog = Assert.IsType<AssetSIMP>(duplicated[1].host.LegacyAsset);
        Assert.NotEqual(counter.assetID, dupCounter.assetID);
        Assert.Equal(12f, (float)dupCounter.PositionX);
        Assert.Equal(dupCounter.assetID, (uint)dupFog.Links[0].TargetAsset);

        // 2. DuplicateAssetHosts duplicates EvilHop-backed MorphTarget / SceneSettings / SlideProperty and exports raw bytes via ToAssetRecord().
        var slide = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, platform);
        var expectedBytes = AssetCodec.Write(slide, Serializer.Create(GameVersion.Incredibles, platform).Profile);
        var slideHost = AssetHost.FromEvilHop(slide, GameVersion.Incredibles, platform);

        var rawExportBytes = slideHost.ToAssetRecord(GameVersion.Incredibles, platform).Data;
        Assert.Equal(expectedBytes, rawExportBytes);

        var dupHosts = AssetService.DuplicateAssetHosts(
            [slideHost],
            _ => 0,
            id => id == slideHost.AssetID,
            updateReferences: false).ToList();

        var (dupSlideHost, layerIdx) = Assert.Single(dupHosts);
        Assert.Equal(0, layerIdx);
        Assert.True(dupSlideHost.IsEvilHopBacked);
        Assert.NotEqual(slideHost.AssetID, dupSlideHost.AssetID);
        Assert.NotEqual(slideHost.AssetName, dupSlideHost.AssetName);
        Assert.Equal(expectedBytes.Length, dupSlideHost.ToAssetRecord().Data.Length);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void RandomizableArchive_EvilHopPasses_CommitHostsInPlaceWithoutLegacyRoundTrip(Platform platform)
    {
        var sourcePath = Path.Combine(tempRoot, $"rand_zero_rt_{platform}.hip");
        var outputPath = Path.Combine(tempRoot, $"rand_zero_rt_out_{platform}.hip");

        var timer = new TimerAsset
        {
            Id = new AssetId(new AssetID("ZERO_RT_TIMER")),
            Name = "ZERO_RT_TIMER",
            Seconds = 10.0f
        };
        var surf = new SurfaceAsset
        {
            Id = new AssetId(new AssetID("ZERO_RT_SURF")),
            Name = "ZERO_RT_SURF"
        };
        surf.Uvfxs[0].TranslationSpeed = new Vector3(2.0f, 3.0f, 0f);
        var surfHost = AssetHost.FromEvilHop(surf, GameVersion.TSSM, platform);
        var pickup1 = new PickupAsset
        {
            Id = new AssetId(new AssetID("ZERO_RT_PKUP_1")),
            Name = "ZERO_RT_PKUP_1",
            Position = new Vector3(10f, 20f, 30f),
            PickupHash = 0x9A9F64A0u
        };
        var pickup2 = new PickupAsset
        {
            Id = new AssetId(new AssetID("ZERO_RT_PKUP_2")),
            Name = "ZERO_RT_PKUP_2",
            Position = new Vector3(40f, 50f, 60f),
            PickupHash = 0x9A9F64A1u
        };
        var ringAsset = new RingDynamicAsset
        {
            Id = new AssetId(new AssetID("ZERO_RT_RING")),
            Name = "ZERO_RT_RING",
        };
        ringAsset.Physical.Location = new Vector3(1f, 2f, 3f);
        ringAsset.Physical.Scale = new Vector3(2f, 2f, 2f);
        ringAsset.Physical.Radius = 5f;
        var ringHost = AssetHost.FromEvilHop(ringAsset, GameVersion.TSSM, platform);

        WriteSyntheticHip(sourcePath, GameVersion.TSSM, platform, [
            AssetHost.FromEvilHop(timer, GameVersion.TSSM, platform),
            surfHost,
            AssetHost.FromEvilHop(pickup1, GameVersion.TSSM, platform),
            AssetHost.FromEvilHop(pickup2, GameVersion.TSSM, platform),
            ringHost
        ]);

        var archive = RandomizableArchive.Open(
            sourcePath,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = GameVersion.TSSM,
                KnownPlatform = platform
            },
            new Random(42),
            tempRoot);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Timers = true;
        settings.timerMin = 2.0f;
        settings.timerMax = 2.0f;
        settings.Texture_Animations = true;
        settings.surfMin = 2.0f;
        settings.surfMax = 2.0f;
        settings.Pickups = true;
        settings.RingSizes = true;
        settings.ringScaleMin = 2.0f;
        settings.ringScaleMax = 2.0f;

        Assert.True(archive.Randomize(settings));

        // All four EvilHop-backed passes must commit EvilHop hosts natively into AssetRepository
        // without converting back to legacy Asset models via AssetService.ConvertRecordToAsset.
        foreach (var id in new[] { timer.Id.Value, surfHost.AssetID, pickup1.Id.Value, pickup2.Id.Value, ringHost.AssetID })
        {
            var repoHost = archive.GetHost(id);
            Assert.True(repoHost.IsEvilHopBacked, $"Expected {repoHost.AssetName} to be EvilHop-backed after commit.");
            Assert.False(repoHost.IsTransitionalLegacyBacked, $"Expected {repoHost.AssetName} not to convert back to legacy Asset.");
            Assert.Same(repoHost, archive.GetAssetHost(id));
        }

        // Capture references and run a second pass: the exact same repository-owned AssetHost instances are mutated in place.
        var timerHostBefore = archive.GetHost(timer.Id.Value);
        var surfHostBefore = archive.GetHost(surfHost.AssetID);
        var ringHostBefore = archive.GetHost(ringHost.AssetID);

        Assert.True(archive.Randomize(settings));

        Assert.Same(timerHostBefore, archive.GetHost(timer.Id.Value));
        Assert.Same(surfHostBefore, archive.GetHost(surfHost.AssetID));
        Assert.Same(ringHostBefore, archive.GetHost(ringHost.AssetID));

        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.TSSM, platform));
        var savedAssets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        var savedTimer = Assert.Single(savedAssets.OfType<TimerAsset>());
        Assert.Equal(40.0f, savedTimer.Seconds, 3);

        var savedSurf = Assert.Single(savedAssets.OfType<SurfaceAsset>());
        Assert.Equal(8.0f, savedSurf.Uvfxs[0].TranslationSpeed.X, 3);
        Assert.Equal(12.0f, savedSurf.Uvfxs[0].TranslationSpeed.Y, 3);

        var savedRing = Assert.Single(savedAssets.OfType<RingDynamicAsset>());
        Assert.Equal(new Vector3(8f, 8f, 8f), savedRing.Physical.Scale);
        Assert.Equal(80f, savedRing.Physical.Radius, 3);
    }

    [Fact]
    public void CoreArchiveHostTypes_HaveZeroSharpDxOrWinFormsDependencies()
    {
        Type[] guardedTypes =
        [
            typeof(AssetHost),
            typeof(AssetRepository),
            typeof(EvilHopStoragePolicy),
            typeof(Archive)
        ];

        foreach (var type in guardedTypes)
        {
            var referenced = new HashSet<Type>();
            void Collect(Type t)
            {
                if (t == null || !referenced.Add(t))
                    return;
                if (t.IsGenericType)
                    foreach (var arg in t.GetGenericArguments())
                        Collect(arg);
                if (t.HasElementType)
                    Collect(t.GetElementType());
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var f in type.GetFields(flags)) Collect(f.FieldType);
            foreach (var p in type.GetProperties(flags)) Collect(p.PropertyType);
            foreach (var e in type.GetEvents(flags)) Collect(e.EventHandlerType);
            foreach (var c in type.GetConstructors(flags))
                foreach (var p in c.GetParameters()) Collect(p.ParameterType);
            foreach (var m in type.GetMethods(flags))
            {
                Collect(m.ReturnType);
                foreach (var p in m.GetParameters()) Collect(p.ParameterType);
            }

            var forbidden = referenced
                .Where(t => (t.Namespace?.StartsWith("SharpDX", StringComparison.Ordinal) ?? false) ||
                            (t.Namespace?.StartsWith("System.Windows.Forms", StringComparison.Ordinal) ?? false))
                .ToList();

            Assert.True(forbidden.Count == 0, $"{type.Name} references forbidden UI/render types: {string.Join(", ", forbidden.Select(t => t.FullName))}");
        }
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IReadOnlyList<AssetHost> hosts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(hosts.Count);
        foreach (var host in hosts)
            records.Add(host.ToAssetRecord(game, platform));

        var layers = LayerService.BuildLayers(hosts, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }
}
