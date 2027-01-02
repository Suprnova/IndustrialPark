using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using Archive = IndustrialPark.Archives.Archive;
using Asset = IndustrialPark.Assets.Asset;
using EvilArchive = EvilHop.Archive;
using NumericVector3 = System.Numerics.Vector3;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class ScoobyPowerupConstraintSolverTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_scooby_solver_{Guid.NewGuid():N}");

    public ScoobyPowerupConstraintSolverTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void ScoobyPowerups_MultiArchiveWithConstrainedLateRooms_SucceedsAcrossRepeatedSeeds()
    {
        var backupDir = Path.Combine(tempRoot, "constrained_backup");
        var editorFilesDir = CreateScoobyPowerupEditorFiles("constrained_editor_files");

        // Pool: Skip_Slippers_Lampshade=false (13 core power-ups) + Include_GumSoap_Upgrades=true (13 packs) = 26 items.
        // Place 26 total slots across early unconstrained rooms and late constrained rooms so every pool item is used:
        // - h001: 8 slots (unconstrained)
        // - w028: 6 slots (unconstrained)
        // - s002: 5 slots at Y=35f (Y > 30.5f rejects all 13 core power-ups; only packs allowed) + 2 slots at Y=5f
        // - w022: 2 slots (rejects Springs, Super_Smash, Umbrella, Gum_Machine, Soap_Bubble)
        // - w025: 3 slots at Y=10f (Y > -6f rejects 6 core power-ups)
        // - s005: 1 slot (must be skipped and remain untouched)
        WriteSyntheticHip(Path.Combine(backupDir, "h0", "h001.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("H001_PWR", 8, i => new Vector3(i * 2f, 1f, 0f))
                .Append<Asset>(CreateConditionalRawAsset("CHECK SHOVEL CONDITIONAL", GameVersion.N100F, Platform.GameCube)));
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w028.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("W028_PWR", 6, i => new Vector3(i * 2f, 2f, 0f)));
        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s002.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("S002_HI", 5, i => new Vector3(i * 2f, 35f, 0f))
                .Concat(CreatePowerupPickups("S002_LO", 2, i => new Vector3(i * 2f, 5f, 0f))));
        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s005.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("S005_SKIP", 1, _ => new Vector3(0f, 10f, 0f), PickupReference.Shovel));
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w022.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("W022_PWR", 2, i => new Vector3(i * 2f, 0f, 0f)));
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w025.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("W025_HI", 3, i => new Vector3(i * 2f, 10f, 0f)));

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);

        for (int seed = 1; seed <= 25; seed++)
        {
            host.ClearDiagnostics();
            var destDir = Path.Combine(tempRoot, $"constrained_dest_{seed}");
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = false;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.settings.Include_GumSoap_Upgrades = true;
            randomizer.SetSeed($"constrained-seed-{seed}");

            var result = randomizer.PerformWithResult(
                backupDir,
                destDir,
                NullProgressBar.Instance,
                host,
                TestContext.Current.CancellationToken);

            Assert.True(
                result.Status == RandomizerRunStatus.Succeeded,
                $"Seed {seed} failed: {result.Status} | {result.Message} | {result.Error}");
            Assert.Empty(host.Diagnostics);

            // Verify every placed power-up in every non-s005 archive satisfies ReplacementAllowed.
            string[] checkedLevels = ["h0/h001.hip", "w0/w028.hip", "s0/s002.hip", "w0/w022.hip", "w0/w025.hip"];
            var placedAll = new List<uint>();
            foreach (string relPath in checkedLevels)
            {
                string levelName = Path.GetFileNameWithoutExtension(relPath);
                var pickups = ReadPickups(Path.Combine(destDir, relPath));
                foreach (var pkup in pickups)
                {
                    placedAll.Add(pkup.PickupHash);
                    Assert.True(
                        RandomizerHelper.ReplacementAllowed(levelName, (PickupReference)pkup.PickupHash, pkup.Position),
                        $"Seed {seed}: disallowed pickup {(PickupReference)pkup.PickupHash} placed in {levelName} at {pkup.Position}");
                }
            }

            Assert.Equal(26, placedAll.Count);

            // s005 must remain untouched.
            var s005Pickups = ReadPickups(Path.Combine(destDir, "s0", "s005.hip"));
            var s005Pickup = Assert.Single(s005Pickups);
            Assert.Equal((uint)PickupReference.Shovel, s005Pickup.PickupHash);
        }
    }

    [Fact]
    public void ScoobyPowerups_WithPickupPositionShuffle_ValidatesReplacementAllowedAtFinalShuffledPositions()
    {
        var backupDir = Path.Combine(tempRoot, "shuffle_backup");
        var editorFilesDir = CreateScoobyPowerupEditorFiles("shuffle_editor_files");

        // s002 mixes high (Y > 30.5f) and low (Y <= 30.5f) pickup coordinates, plus non-power-up food pickups
        // so RandomizePickupPositions moves power-ups between high and low coordinates.
        var s002Assets = new List<Asset>
        {
            CreatePickupRaw("S002_P1", new Vector3(0f, 35f, 0f), PickupReference.Shovel),
            CreatePickupRaw("S002_P2", new Vector3(2f, 36f, 0f), PickupReference.Springs),
            CreatePickupRaw("S002_P3", new Vector3(4f, 5f, 0f), PickupReference.Helmet),
            CreatePickupRaw("S002_P4", new Vector3(6f, 4f, 0f), PickupReference.Boots),
            CreatePickupRaw("S002_FOOD1", new Vector3(8f, 40f, 0f), PickupReference.Sandwich),
            CreatePickupRaw("S002_FOOD2", new Vector3(10f, 1f, 0f), PickupReference.Cake)
        };

        var w025Assets = new List<Asset>
        {
            CreatePickupRaw("W025_P1", new Vector3(0f, 10f, 0f), PickupReference.Umbrella),
            CreatePickupRaw("W025_P2", new Vector3(2f, -12f, 0f), PickupReference.Gum_Machine),
            CreatePickupRaw("W025_FOOD1", new Vector3(4f, 15f, 0f), PickupReference.Hamburger),
            CreatePickupRaw("W025_FOOD2", new Vector3(6f, -20f, 0f), PickupReference.Turkey)
        };

        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s002.hip"), GameVersion.N100F, Platform.GameCube, s002Assets);
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w025.hip"), GameVersion.N100F, Platform.GameCube, w025Assets);

        var powerupIds = new HashSet<uint>(
            RandomizerHelper.ScoobyPowerupsFrom(true, false, true).Select(r => (uint)r));

        var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
        bool sawPositionChange = false;

        for (int seed = 1; seed <= 15; seed++)
        {
            host.ClearDiagnostics();
            var destDir = Path.Combine(tempRoot, $"shuffle_dest_{seed}");
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Pickups = true;
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = false;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.settings.Include_GumSoap_Upgrades = true;
            randomizer.SetSeed($"shuffle-seed-{seed}");

            var result = randomizer.PerformWithResult(
                backupDir,
                destDir,
                NullProgressBar.Instance,
                host,
                TestContext.Current.CancellationToken);

            Assert.True(
                result.Status == RandomizerRunStatus.Succeeded,
                $"Seed {seed} failed: {result.Status} | {result.Message} | {result.Error}");

            foreach (string relPath in new[] { "s0/s002.hip", "w0/w025.hip" })
            {
                string levelName = Path.GetFileNameWithoutExtension(relPath);
                var originalPickups = ReadPickups(Path.Combine(backupDir, relPath)).ToDictionary(p => p.Id.Value);
                var savedPickups = ReadPickups(Path.Combine(destDir, relPath));

                foreach (var pkup in savedPickups)
                {
                    if (originalPickups[pkup.Id.Value].Position != pkup.Position)
                        sawPositionChange = true;

                    if (powerupIds.Contains(pkup.PickupHash))
                    {
                        Assert.True(
                            RandomizerHelper.ReplacementAllowed(levelName, (PickupReference)pkup.PickupHash, pkup.Position),
                            $"Seed {seed}: pickup {(PickupReference)pkup.PickupHash} violates ReplacementAllowed in {levelName} at final shuffled pos {pkup.Position}");
                    }
                }
            }
        }

        Assert.True(sawPositionChange, "Expected settings.Pickups to shuffle at least one pickup coordinate across seeds.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScoobyPowerups_IdenticalSeedsAndInputs_AreDeterministic(bool enablePickupShuffle)
    {
        var backupDir = Path.Combine(tempRoot, $"det_backup_{enablePickupShuffle}");
        var editorFilesDir = CreateScoobyPowerupEditorFiles($"det_editor_files_{enablePickupShuffle}");

        WriteSyntheticHip(Path.Combine(backupDir, "h0", "h001.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("H001_P", 4, i => new Vector3(i * 3f, 1f, 0f))
                .Append<Asset>(CreateConditionalRawAsset("CHECK SHOVEL CONDITIONAL", GameVersion.N100F, Platform.GameCube)));
        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s002.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("S002_P", 3, i => new Vector3(i * 3f, i == 0 ? 35f : 5f, 0f)));
        WriteSyntheticHip(Path.Combine(backupDir, "w0", "w025.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("W025_P", 3, i => new Vector3(i * 3f, i == 0 ? 10f : -12f, 0f)));

        (string ini, string settingsJson, Dictionary<string, byte[]> snapshots) RunOnce(string destName)
        {
            var destDir = Path.Combine(tempRoot, destName);
            Directory.CreateDirectory(destDir);

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Pickups = enablePickupShuffle;
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = false;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.settings.Include_GumSoap_Upgrades = true;
            randomizer.SetSeed("scooby-determinism-seed");

            var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
            var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);
            Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);

            var snaps = new Dictionary<string, byte[]>();
            foreach (string relPath in new[] { "h0/h001.hip", "s0/s002.hip", "w0/w025.hip" })
                snaps[relPath] = ReadDeterministicArchiveSnapshot(Path.Combine(destDir, relPath), GameVersion.N100F);

            return (result.Ini, File.ReadAllText(Path.Combine(destDir, "settings.json")), snaps);
        }

        var run1 = RunOnce($"det_dest_1_{enablePickupShuffle}");
        var run2 = RunOnce($"det_dest_2_{enablePickupShuffle}");

        Assert.Equal(run1.ini, run2.ini);
        Assert.Equal(run1.settingsJson, run2.settingsJson);
        foreach (var kvp in run1.snapshots)
            Assert.Equal(kvp.Value, run2.snapshots[kvp.Key]);
    }

    [Fact]
    public void ScoobyPowerups_UnsatisfiablePool_FailsCleanlyWithDiagnosticAndNoPartialMutations()
    {
        var editorFilesDir = CreateScoobyPowerupEditorFiles("unsat_editor_files");

        // Case 1: s002 has a pickup at Y=35f (> 30.5f), which rejects all 13 core power-ups.
        // With monster tokens and gum/soap upgrades disabled, no candidate in powerupsTo is allowed.
        {
            var backupDir = Path.Combine(tempRoot, "unsat_s002_backup");
            var destDir = Path.Combine(tempRoot, "unsat_s002_dest");
            Directory.CreateDirectory(destDir);

            WriteSyntheticHip(Path.Combine(backupDir, "boot.hip"), GameVersion.N100F, Platform.GameCube,
                [CreateFogRaw("BOOT_CNTR", 1f)]);
            WriteSyntheticHip(Path.Combine(backupDir, "h0", "h001.hip"), GameVersion.N100F, Platform.GameCube,
                CreatePowerupPickups("H001_P", 1, _ => new Vector3(0f, 1f, 0f)));
            WriteSyntheticHip(Path.Combine(backupDir, "s0", "s002.hip"), GameVersion.N100F, Platform.GameCube,
                CreatePowerupPickups("S002_BLOCKED", 1, _ => new Vector3(0f, 35f, 0f)));

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = false;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.settings.Include_GumSoap_Upgrades = false;
            randomizer.SetSeed("unsat-s002");

            var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
            var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Failed, result.Status);
            Assert.Null(result.Error);
            var diag = Assert.Single(host.Diagnostics);
            Assert.Equal(RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups, diag.Code);
            Assert.Equal(RandomizerDiagnosticSeverity.Error, diag.Severity);
            Assert.Contains("s002", diag.Message, StringComparison.OrdinalIgnoreCase);

            // Must abort before writing any archives or settings.json to destinationDir.
            Assert.Empty(Directory.GetFiles(destDir, "*", SearchOption.AllDirectories));
        }

        // Case 2: More pickup slots (15) than pool items (11 when slippers/lampshade/tokens/upgrades are off).
        {
            var backupDir = Path.Combine(tempRoot, "unsat_shortfall_backup");
            var destDir = Path.Combine(tempRoot, "unsat_shortfall_dest");
            Directory.CreateDirectory(destDir);

            WriteSyntheticHip(Path.Combine(backupDir, "w0", "w028.hip"), GameVersion.N100F, Platform.GameCube,
                CreatePowerupPickups("W028_P", 15, i => new Vector3(i * 2f, 0f, 0f)));

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Skip_Slippers_Lampshade = true;
            randomizer.settings.Include_MonsterTokens = false;
            randomizer.settings.Include_GumSoap_Upgrades = false;
            randomizer.SetSeed("unsat-shortfall");

            var host = new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir);
            var result = randomizer.PerformWithResult(backupDir, destDir, NullProgressBar.Instance, host, TestContext.Current.CancellationToken);

            Assert.Equal(RandomizerRunStatus.Failed, result.Status);
            Assert.Null(result.Error);
            var diag = Assert.Single(host.Diagnostics);
            Assert.Equal(RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups, diag.Code);
            Assert.Equal(RandomizerDiagnosticSeverity.Error, diag.Severity);
            Assert.Contains("w028", diag.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Directory.GetFiles(destDir, "*", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public void ScoobyPowerupAssignmentPlanner_EmptyAndHallBottleneckPools_ReturnFailureDiagnosticImmediately()
    {
        // 1. Empty pool must return Failure diagnostic and never throw ArgumentOutOfRangeException.
        var emptyResult = ScoobyPowerupAssignmentPlanner.Plan(
            [new ScoobyPowerupSlot("s002.hip", "s002", 0x11111111u, new NumericVector3(0f, 35f, 0f))],
            Array.Empty<uint>(),
            new Random(42),
            TestContext.Current.CancellationToken);

        Assert.False(emptyResult.IsSuccess);
        Assert.NotNull(emptyResult.FailureDiagnostic);
        Assert.Equal(RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups, emptyResult.FailureDiagnostic.Code);
        Assert.Contains("s002", emptyResult.FailureDiagnostic.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Hall's bottleneck: 2 slots in s002 (Y > 30.5f) and 1 unconstrained slot in h001,
        // but pool has only 1 Soap_Pack + 2 core power-ups. Each slot individually has >=1 valid candidate,
        // yet the two s002 high slots compete for the single Soap_Pack -> globally unsatisfiable.
        var bottleneckSlots = new List<ScoobyPowerupSlot>
        {
            new("h001.hip", "h001", 0x10000001u, new NumericVector3(0f, 0f, 0f)),
            new("s002.hip", "s002", 0x20000001u, new NumericVector3(0f, 35f, 0f)),
            new("s002.hip", "s002", 0x20000002u, new NumericVector3(2f, 36f, 0f))
        };
        uint[] bottleneckPool =
        [
            (uint)PickupReference.Soap_Pack,
            (uint)PickupReference.Shovel,
            (uint)PickupReference.Springs
        ];

        var bottleneckResult = ScoobyPowerupAssignmentPlanner.Plan(
            bottleneckSlots,
            bottleneckPool,
            new Random(42),
            TestContext.Current.CancellationToken);

        Assert.False(bottleneckResult.IsSuccess);
        Assert.NotNull(bottleneckResult.FailureDiagnostic);
        Assert.Equal(RandomizerDiagnosticCodes.UnsatisfiableScoobyPowerups, bottleneckResult.FailureDiagnostic.Code);
        Assert.Contains("s002", bottleneckResult.FailureDiagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScoobyPowerups_CancellationToken_ReturnsCanceledAndDisposesArchives()
    {
        var backupDir = Path.Combine(tempRoot, "cancel_backup");
        var destDir = Path.Combine(tempRoot, "cancel_dest");
        Directory.CreateDirectory(destDir);
        var editorFilesDir = CreateScoobyPowerupEditorFiles("cancel_editor_files");

        WriteSyntheticHip(Path.Combine(backupDir, "h0", "h001.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("H001_P", 2, i => new Vector3(i * 2f, 1f, 0f)));
        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s002.hip"), GameVersion.N100F, Platform.GameCube,
            CreatePowerupPickups("S002_P", 2, i => new Vector3(i * 2f, 35f, 0f)));

        // 1. Pre-canceled token returns Canceled immediately.
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Include_GumSoap_Upgrades = true;
            randomizer.SetSeed("cancel-pre");

            var result = randomizer.PerformWithResult(
                backupDir,
                destDir,
                NullProgressBar.Instance,
                new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir),
                cts.Token);

            Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
        }

        // 2. Cancellation triggered mid-Pass 1 returns Canceled and disposes opened archives.
        {
            using var cts = new CancellationTokenSource();
            var openedArchives = new List<RandomizableArchive>();

            var randomizer = new RandomizerEngine(1);
            randomizer.settings.SetAllFalse();
            randomizer.settings.skipFiles = [];
            randomizer.settings.skipFilesWarps = [];
            randomizer.settings.Power_Up_Levels_Scooby = true;
            randomizer.settings.Include_GumSoap_Upgrades = true;
            randomizer.SetSeed("cancel-mid-pass1");
            randomizer.OnArchiveOpenedForTesting = openedArchives.Add;

            var cancelingProgress = new CallbackProgressBar(label =>
            {
                if (label.Contains("Opening", StringComparison.Ordinal))
                    cts.Cancel();
            });

            var result = randomizer.PerformWithResult(
                backupDir,
                destDir,
                cancelingProgress,
                new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir),
                cts.Token);

            Assert.Equal(RandomizerRunStatus.Canceled, result.Status);
            Assert.NotEmpty(openedArchives);
            Assert.All(openedArchives, archive => Assert.True(archive.IsDisposed));
        }

        // 3. Planner observes CancellationToken directly.
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>((Action)(() =>
                ScoobyPowerupAssignmentPlanner.Plan(
                    [new ScoobyPowerupSlot("h001.hip", "h001", 1u, NumericVector3.Zero)],
                    [(uint)PickupReference.Shovel],
                    new Random(1),
                    cts.Token)));
        }
    }

    [Fact]
    public void RandomizableArchive_RandomizePowerupLevels_DirectCallsWithEmptyIncompatibleOrCanceledPool_TerminateImmediately()
    {
        var s002Path = Path.Combine(tempRoot, "s002.hip");
        WriteSyntheticHip(s002Path, GameVersion.N100F, Platform.GameCube,
            [CreatePickupRaw("S002_HIGH", new Vector3(0f, 35f, 0f), PickupReference.Shovel)]);

        var powerupsFrom = new HashSet<PickupReference> { PickupReference.Shovel };
        var tokens = new Dictionary<uint, List<AssetHost>>();
        var pickEntries = new Dictionary<uint, uint>();

        // 1. Empty pool terminates immediately without throwing ArgumentOutOfRangeException.
        using (var archive = RandomizableArchive.Open(s002Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot))
        {
            var emptyPool = new List<uint>();
            bool changed = archive.RandomizePowerupLevels(powerupsFrom, emptyPool, false, tokens, pickEntries, cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(changed);
        }

        // 2. Incompatible pool (all disallowed at s002 Y > 30.5f) terminates immediately without spinning.
        using (var archive = RandomizableArchive.Open(s002Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot))
        {
            var incompatiblePool = new List<uint>
            {
                (uint)PickupReference.Shovel,
                (uint)PickupReference.Springs,
                (uint)PickupReference.Helmet
            };
            bool changed = archive.RandomizePowerupLevels(powerupsFrom, incompatiblePool, false, tokens, pickEntries, cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(changed);
            Assert.Equal(3, incompatiblePool.Count);
        }

        // 3. Canceled token throws OperationCanceledException immediately.
        using (var archive = RandomizableArchive.Open(s002Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot))
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            Assert.Throws<OperationCanceledException>((Action)(() =>
                archive.RandomizePowerupLevels(
                    powerupsFrom,
                    [(uint)PickupReference.Soap_Pack],
                    false,
                    tokens,
                    pickEntries,
                    cancellationToken: cts.Token)));
        }

        // 4. s005 is always skipped.
        var s005Path = Path.Combine(tempRoot, "s005.hip");
        WriteSyntheticHip(s005Path, GameVersion.N100F, Platform.GameCube,
            [CreatePickupRaw("S005_PWR", new Vector3(0f, 5f, 0f), PickupReference.Shovel)]);
        using (var archive = RandomizableArchive.Open(s005Path, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance
        }, new Random(1), tempRoot))
        {
            var pool = new List<uint> { (uint)PickupReference.Soap_Pack };
            Assert.False(archive.RandomizePowerupLevels(powerupsFrom, pool, false, tokens, pickEntries, cancellationToken: TestContext.Current.CancellationToken));
            Assert.Single(pool);
        }
    }

    [Fact]
    public void Randomizer_Pass1_ScoobyPowerupsOnly_DecodesOnlyPickupHostsAndSkipsS005()
    {
        var backupDir = Path.Combine(tempRoot, "pass1_filter_backup");
        var destDir = Path.Combine(tempRoot, "pass1_filter_dest");
        Directory.CreateDirectory(destDir);
        var editorFilesDir = CreateScoobyPowerupEditorFiles("pass1_filter_editor_files");

        WriteSyntheticHip(Path.Combine(backupDir, "h0", "h001.hip"), GameVersion.N100F, Platform.GameCube,
            [
                CreatePickupRaw("H001_SHOVEL", new Vector3(1f, 2f, 3f), PickupReference.Shovel),
                CreateFogRaw("H001_CNTR", 1f),
                CreateFogRaw("H001_FOG")
            ]);
        WriteSyntheticHip(Path.Combine(backupDir, "s0", "s005.hip"), GameVersion.N100F, Platform.GameCube,
            [
                CreatePickupRaw("S005_SHOVEL", new Vector3(1f, 2f, 3f), PickupReference.Shovel),
                CreateFogRaw("S005_CNTR", 1f)
            ]);

        var randomizer = new RandomizerEngine(1);
        randomizer.settings.SetAllFalse();
        randomizer.settings.skipFiles = [];
        randomizer.settings.skipFilesWarps = [];
        randomizer.settings.Power_Up_Levels_Scooby = true;
        randomizer.settings.Include_GumSoap_Upgrades = true;
        randomizer.SetSeed("pass1-pickup-filter");

        var opens = new List<(RandomizableArchive Archive, string LevelName, int HostCount, AssetType[] AssetTypes)>();
        randomizer.OnArchiveOpenedForTesting = archive => opens.Add((
            archive,
            Path.GetFileNameWithoutExtension(archive.CurrentFilePath).ToLowerInvariant(),
            archive.Hosts.Count(),
            archive.Hosts.Select(h => h.AssetType).Distinct().ToArray()));

        var result = randomizer.PerformWithResult(
            backupDir,
            destDir,
            NullProgressBar.Instance,
            new HeadlessRandomizerHost(editorFilesFolder: editorFilesDir),
            TestContext.Current.CancellationToken);

        Assert.Equal(RandomizerRunStatus.Succeeded, result.Status);

        // Pass 2 opens both archives last; earlier opens are Pass 1.
        var pass1Opens = opens.Take(opens.Count - 2).ToList();
        var h001Pass1 = Assert.Single(pass1Opens, o => o.LevelName == "h001");
        Assert.Equal(1, h001Pass1.HostCount);
        Assert.Equal([AssetType.Pickup], h001Pass1.AssetTypes);

        var s005Pass1 = pass1Opens.SingleOrDefault(o => o.LevelName == "s005");
        if (s005Pass1.Archive != null)
        {
            // Only opened if filesystem enumeration visited s005 before platformVerified; must decode 0 hosts.
            Assert.Equal(0, s005Pass1.HostCount);
            Assert.Empty(s005Pass1.AssetTypes);
        }

        Assert.All(opens, open => Assert.True(open.Archive.IsDisposed));
    }

    private string CreateScoobyPowerupEditorFiles(string folderName)
    {
        var editorFiles = Path.Combine(tempRoot, folderName);
        var powerupsDir = Path.Combine(editorFiles, "Scooby", "GameCube", "Powerups");
        var pickupsDir = Path.Combine(editorFiles, "Scooby", "GameCube", "Pickups");

        string[] powerupHips =
        [
            "shovel.hip", "springs.hip", "umbrella.hip", "helmet.hip", "knight_helmet.hip",
            "boots.hip", "smash.hip", "smash_stun.hip", "gum.hip", "soap.hip",
            "slippers.hip", "lampshade.hip", "plungers.hip"
        ];
        foreach (string hipName in powerupHips)
        {
            WriteSyntheticHip(
                Path.Combine(powerupsDir, hipName),
                GameVersion.N100F,
                Platform.GameCube,
                [new AssetMODL($"pwr_{Path.GetFileNameWithoutExtension(hipName)}_modl", [0x00, 0x00, 0x00, 0x00])]);
        }

        string[] pickupHips = ["gum_pack.hip", "soap_box.hip"];
        foreach (string hipName in pickupHips)
        {
            WriteSyntheticHip(
                Path.Combine(pickupsDir, hipName),
                GameVersion.N100F,
                Platform.GameCube,
                [new AssetMODL($"pkup_{Path.GetFileNameWithoutExtension(hipName)}_modl", [0x00, 0x00, 0x00, 0x00])]);
        }

        return editorFiles;
    }

    private static IEnumerable<Asset> CreatePowerupPickups(
        string prefix,
        int count,
        Func<int, Vector3> positionFactory,
        PickupReference initialReference = PickupReference.Shovel)
    {
        for (int i = 0; i < count; i++)
            yield return CreatePickupRaw($"{prefix}_{i:D2}", positionFactory(i), initialReference);
    }

    private static AssetGeneric CreatePickupRaw(string name, Vector3 position, PickupReference pickupRef)
    {
        return SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
            new PickupAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
                Name = name,
                Position = new NumericVector3(position.X, position.Y, position.Z),
                Scale = NumericVector3.One,
                PickupHash = (uint)pickupRef
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Pickup);
    }

    private static AssetGeneric CreateFogRaw(string name, float startDistance = 10f)
    {
        return SceneAssetHostTestFixtures.CreateRawAssetFromEvilHop(
            new FogAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
                Name = name,
                StartDistance = startDistance
            },
            GameVersion.N100F,
            Platform.GameCube,
            AssetType.Fog);
    }

    private static List<PickupAsset> ReadPickups(string hipPath)
    {
        using var fs = File.OpenRead(hipPath);
        var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.N100F, Platform.GameCube));
        return evil.ReadAssets().Layers.SelectMany(l => l.Assets).OfType<PickupAsset>().ToList();
    }

    private static void WriteSyntheticHip(
        string path,
        GameVersion game,
        Platform platform,
        IEnumerable<Asset> assets)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var staging = new Archive(
            platform,
            game,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var layerIndex = staging.AddLayer(LayerType.Default);
        foreach (var asset in assets)
            staging.AddNewAsset(asset, layerIndex);

        var records = staging.Hosts.Select(host => host.ToAssetRecord(game, platform)).ToList();
        var package = ArchiveService.GeneratePackage(
            platform,
            game,
            new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2004-05-01");

        var container = new ArchiveContainer(
            game: game,
            platform: platform,
            package: package,
            assets: records,
            layers:
            [
                new ArchiveLayerEntry
                {
                    Type = LayerType.Default,
                    AssetIds = records.Select(r => r.AssetID).ToList(),
                    DebugValue = -1
                }
            ],
            hipb: new ArchiveHipbMetadata
            {
                ScoobyPlatform = platform,
                IncrediblesGame = game
            });

        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }

    private static byte[] ReadDeterministicArchiveSnapshot(string path, GameVersion game)
    {
        var adapter = new EvilHopContainerAdapter();
        var container = adapter.Load(path, knownGame: game);
        Assert.NotEmpty(container.Assets);

        var normalized = new ArchiveContainer(
            game: container.Game,
            platform: container.Platform,
            package: container.Package with { ModifiedDate = 0 },
            assets: container.Assets,
            layers: container.Layers,
            hipb: container.Hipb,
            assetTableInf: container.AssetTableInf,
            layerTableInf: container.LayerTableInf);
        return adapter.SaveToBytes(normalized, includeHipb: true);
    }

    private static AssetGeneric CreateConditionalRawAsset(string name, GameVersion game, Platform platform)
    {
        var cond = new ConditionalAsset
        {
            Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
            Name = name,
        };
        byte[] data = AssetCodec.Write(cond, Serializer.Create(game, platform).Profile);
        return new AssetGeneric(name, AssetType.Conditional, data) { assetID = cond.Id.Value };
    }

    private sealed class CallbackProgressBar : IProgressBar
    {
        private readonly Action<string> onStep;

        public CallbackProgressBar(Action<string> onStep)
        {
            this.onStep = onStep;
        }

        public void SetProgressBar(int min, int max, int step)
        {
        }

        public void PerformStep(string label = "")
        {
            onStep(label ?? "");
        }
    }
}
