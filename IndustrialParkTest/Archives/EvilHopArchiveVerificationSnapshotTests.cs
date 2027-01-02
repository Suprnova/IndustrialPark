using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Xunit;
using IndustrialPark.AssetEditors;
using EvilLink = EvilHop.Assets.Link;

namespace IndustrialParkTest.Archives;

[Collection("Asset reference display")]
public sealed class EvilHopArchiveVerificationSnapshotTests
{
    private sealed class RecordingProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];
        public void Report(OperationProgress value) => Reports.Add(value);
    }

    private sealed class CancellingProgress(int cancelAtCompleted, CancellationTokenSource cts) : IProgress<OperationProgress>
    {
        public int ReportCount { get; private set; }

        public void Report(OperationProgress value)
        {
            ReportCount++;
            if (value.Completed >= cancelAtCompleted)
                cts.Cancel();
        }
    }

    private sealed class StubArchiveContext(params uint[] existingIds) : IArchiveContext
    {
        private readonly HashSet<uint> existing = [.. existingIds];

        public bool AssetExists(uint assetID) => existing.Contains(assetID);
        public string GetAssetName(uint assetID) => $"EXT_0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IndustrialPark.Assets.Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IndustrialPark.Assets.Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existing.Contains(assetID);
    }

    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "EVILHOP_VERIFY_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static ArchiveVerificationSnapshot CaptureBaselineRecordOnlySnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null)
    {
        List<AssetHost> orderedHosts = archive.Hosts
            .OrderBy(f => ArchiveVerificationSnapshotCapturer.GetAssetTypeSortName(f.AssetType))
            .ThenBy(f => f.AssetName)
            .ToList();

        var orderedRecords = new List<AssetRecord>(orderedHosts.Count);
        var knownAssetIds = new HashSet<uint>(orderedHosts.Count);
        var knownAssetNames = new Dictionary<uint, string>(orderedHosts.Count);
        var referencedAssetIds = new HashSet<uint>();

        foreach (AssetHost host in orderedHosts)
        {
            knownAssetIds.Add(host.AssetID);
            knownAssetNames[host.AssetID] = host.AssetName;
            orderedRecords.Add(host.ToAssetRecord(archive.Game, archive.Platform, includePayload: true));
        }

        if (fallbackContext != null)
        {
            foreach (AssetHost host in orderedHosts)
            {
                if (host.EvilHopAsset is EvilHop.Assets.BaseAsset evilBase)
                {
                    foreach (var link in evilBase.Links)
                    {
                        uint targetId = link.DestinationAssetId.Value;
                        if (targetId != 0 && !knownAssetIds.Contains(targetId) && fallbackContext.AssetExists(targetId))
                        {
                            knownAssetIds.Add(targetId);
                            knownAssetNames.TryAdd(targetId, fallbackContext.GetAssetName(targetId));
                        }
                    }
                }
            }
        }

        return new ArchiveVerificationSnapshot
        {
            Game = archive.Game,
            Platform = archive.Platform,
            FormatProfile = archive.FormatProfile,
            OrderedEntries = null,
            OrderedRecords = orderedRecords,
            KnownAssetIds = knownAssetIds,
            KnownAssetNames = knownAssetNames,
            ReferencedAssetIds = referencedAssetIds
        };
    }

    private static AnimationAsset CreateMinimalRevisedAnimation(uint id, string name)
    {
        var anim = new AnimationAsset
        {
            Id = new AssetId(id),
            Name = name,
            Scale = new System.Numerics.Vector3(1f, 1f, 1f)
        };
        anim.Physical.BoneCount = 1;
        anim.Physical.KeyCount = 2;
        anim.Times.Add(0f);
        anim.Times.Add(1f / 30f);
        anim.Translations.Add(new AnimationAsset.FixedVector3 { X = 0, Y = 0, Z = 0 });
        anim.Keys.Add(new AnimationAsset.Key { TimeIndex = 0, TranslationIndex = 0 });
        anim.Keys.Add(new AnimationAsset.Key { TimeIndex = 1, TranslationIndex = 0 });
        return anim;
    }

    [Fact]
    public void VerifyArchive_EvilHopSnapshot_MatchesBaselineAndLiveDiagnosticParityAcrossRules()
    {
        const uint existingPortalId = 0x7A000001u;
        const uint fallbackLinkTargetId = 0x7A000099u;
        const uint missingModelId = 0x7A00DEADu;
        const uint missingSurfaceId = 0x7A00BEEFu;
        const uint missingLinkTargetId = 0x7A00CAFEu;

        var archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        try
        {
            // Valid EvilHop asset with no warnings
            var validPortal = new PortalAsset
            {
                Id = new AssetId(existingPortalId),
                Name = "A_VALID_PORTAL",
                CameraId = new AssetId(existingPortalId),
                MarkerId = new AssetId(existingPortalId),
                SceneId = "HB01"
            };
            validPortal.Links.Add(new EvilLink
            {
                SourceEvent = (short)IncrediblesEvent.SceneBegin,
                DestinationEvent = (short)IncrediblesEvent.Enable,
                DestinationAssetId = new AssetId(fallbackLinkTargetId)
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(validPortal, GameVersion.Incredibles, Platform.GameCube), 0);

            // EvilHop PlatformAsset with broken ModelId, SurfaceId, broken Link target, and unknown event IDs
            var brokenPlat = new PlatformAsset
            {
                Id = new AssetId(0x7A000002u),
                Name = "B_BROKEN_PLAT"
            };
            brokenPlat.Physical.ModelId = new AssetId(missingModelId);
            brokenPlat.Physical.SurfaceId = new AssetId(missingSurfaceId);
            brokenPlat.Links.Add(new EvilLink
            {
                SourceEvent = 9999,
                DestinationEvent = 818,
                DestinationAssetId = new AssetId(missingLinkTargetId)
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(brokenPlat, GameVersion.Incredibles, Platform.GameCube), 0);

            // EvilHop TaskBoxDynamicAsset with required-zero TalkBoxId
            var zeroTaskBox = new TaskBoxDynamicAsset
            {
                Id = new AssetId(0x7A000003u),
                Name = "C_ZERO_TASKBOX"
            };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(zeroTaskBox, GameVersion.Incredibles, Platform.GameCube), 0);

            // EvilHop ScriptAsset with invalid event ID and missing WidgetId
            var brokenScript = new ScriptAsset
            {
                Id = new AssetId(0x7A000004u),
                Name = "D_BROKEN_SCRIPT"
            };
            brokenScript.Events.Add(new ScriptAsset.ScriptEvent
            {
                Time = 0.5f,
                WidgetId = new AssetId(missingLinkTargetId),
                ParamEvent = 818u
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(brokenScript, GameVersion.Incredibles, Platform.GameCube), 0);

            // EvilHop ProgressScriptAsset with invalid event ID (0)
            var brokenProgress = new ProgressScriptAsset
            {
                Id = new AssetId(0x7A000005u),
                Name = "E_BROKEN_PROGRESS"
            };
            brokenProgress.Events.Add(new ProgressScriptAsset.ProgressEvent
            {
                Percent = 0.25f,
                WidgetId = new AssetId(existingPortalId),
                ParamEvent = 0u
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(brokenProgress, GameVersion.Incredibles, Platform.GameCube), 0);

            var fallbackContext = new StubArchiveContext(fallbackLinkTargetId);

            ArchiveVerificationSnapshot lightweightSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive, fallbackContext);
            ArchiveVerificationSnapshot baselineSnapshot = CaptureBaselineRecordOnlySnapshot(archive, fallbackContext);

            // Every EvilHop asset must use the lightweight VerificationEntryKind.EvilHop path with no binary Record
            Assert.Equal(5, lightweightSnapshot.OrderedEntries.Count);
            Assert.All(lightweightSnapshot.OrderedEntries, entry =>
            {
                Assert.Equal(VerificationEntryKind.EvilHop, entry.Kind);
                Assert.Null(entry.Record);
            });
            Assert.Empty(lightweightSnapshot.OrderedRecords);

            var lightweightProgress = new RecordingProgress();
            var baselineProgress = new RecordingProgress();

            string actual = ArchiveTransformer.VerifyArchive(lightweightSnapshot, lightweightProgress, TestContext.Current.CancellationToken);
            string expected = ArchiveTransformer.VerifyArchive(baselineSnapshot, baselineProgress, TestContext.Current.CancellationToken);

            Assert.Equal(expected, actual);
            Assert.Equal(
                baselineProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray(),
                lightweightProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray());

            // Verify every diagnostic category was exercised and valid/fallback assets were not flagged
            Assert.DoesNotContain("A_VALID_PORTAL", actual, StringComparison.Ordinal);
            Assert.DoesNotContain($"0x{fallbackLinkTargetId:X8}", actual, StringComparison.Ordinal);
            Assert.Contains($"0x{missingModelId:X8}", actual, StringComparison.Ordinal);
            Assert.Contains($"0x{missingSurfaceId:X8}", actual, StringComparison.Ordinal);
            Assert.Contains($"0x{missingLinkTargetId:X8}", actual, StringComparison.Ordinal);
            Assert.Contains("Link receives event of unknown type: 9999", actual, StringComparison.Ordinal);
            Assert.Contains("Link sends event of unknown type: 818", actual, StringComparison.Ordinal);
            Assert.Contains("Link sends event of unknown type: 0", actual, StringComparison.Ordinal);
            Assert.Contains("TalkBoxId is 0", actual, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void VerifyArchive_RevisedAnimationAsset_UsesLightweightEvilHopEntryAndMatchesLiveParity()
    {
        var archive = CreateHeadlessArchive(GameVersion.ROTU, Platform.GameCube);
        try
        {
            var invalidAnim = CreateMinimalRevisedAnimation(0x7B000001u, "BAD_ROTU_ANIM");
            invalidAnim.Times[1] = -0.25f;
            invalidAnim.Keys[0] = new AnimationAsset.Key { TimeIndex = 9, TranslationIndex = 4 };
            invalidAnim.Physical.KeyCount = ushort.MaxValue + 1u;
            archive.AddNewAssetHost(AssetHost.FromEvilHop(invalidAnim, GameVersion.ROTU, Platform.GameCube), 0);

            var validAnim = CreateMinimalRevisedAnimation(0x7B000002u, "GOOD_ROTU_ANIM");
            archive.AddNewAssetHost(AssetHost.FromEvilHop(validAnim, GameVersion.ROTU, Platform.GameCube), 0);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(liveReport, snapshotReport);
            Assert.Equal(2, snapshot.OrderedEntries.Count);
            Assert.All(snapshot.OrderedEntries, entry =>
            {
                Assert.Equal(VerificationEntryKind.EvilHop, entry.Kind);
                Assert.Null(entry.Record);
            });
            Assert.Empty(snapshot.OrderedRecords);
            Assert.Contains("BAD_ROTU_ANIM", snapshotReport, StringComparison.Ordinal);
            Assert.DoesNotContain("GOOD_ROTU_ANIM", snapshotReport, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void VerifyArchive_EvilHopSnapshot_SupportsPreAndMidRunCancellation()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            for (int i = 0; i < 20; i++)
            {
                var plat = new PlatformAsset
                {
                    Id = new AssetId(0x7C000000u + (uint)i),
                    Name = $"CANCEL_PLAT_{i:D2}"
                };
                plat.Physical.ModelId = new AssetId(0x7C990000u + (uint)i);
                archive.AddNewAssetHost(AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube), 0);
            }

            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);

            // Pre-cancelled token throws immediately
            using (var preCancelled = new CancellationTokenSource())
            {
                preCancelled.Cancel();
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => ArchiveTransformer.VerifyArchive(snapshot, progress: null, preCancelled.Token)));
            }

            // Mid-run cancellation via progress callback stops before completing all entries
            using (var midCancel = new CancellationTokenSource())
            {
                var progress = new CancellingProgress(cancelAtCompleted: 5, midCancel);
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => ArchiveTransformer.VerifyArchive(snapshot, progress, midCancel.Token)));
                // Initial "Preparing verification..." report + 5 entry reports = 6 total
                Assert.Equal(6, progress.ReportCount);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void VerifyArchive_EvilHopSnapshot_RemainsIsolatedFromSubsequentUiThreadMutations()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var plat = new PlatformAsset
            {
                Id = new AssetId(0x7D000001u),
                Name = "ORIG_PLAT"
            };
            plat.Physical.ModelId = new AssetId(0x7D111111u);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube), 0);

            var portal = new PortalAsset
            {
                Id = new AssetId(0x7D000002u),
                Name = "ORIG_PORTAL",
                SceneId = "HB01",
                CameraId = new AssetId(0x7D222222u)
            };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(portal, GameVersion.BFBB, Platform.GameCube), 0);

            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);

            // Mutate live EvilHop assets and archive membership after snapshot capture
            plat.Name = "MUTATED_PLAT";
            plat.Physical.ModelId = new AssetId(0x7DAAAAAAu);
            plat.Links.Add(new EvilLink
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(0x7DBBBBBBu)
            });

            portal.Name = "MUTATED_PORTAL";
            portal.CameraId = new AssetId(0x7DCCCCCCu);

            var addedLater = new PlatformAsset
            {
                Id = new AssetId(0x7D111111u),
                Name = "ADDED_AFTER_CAPTURE"
            };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(addedLater, GameVersion.BFBB, Platform.GameCube), 0);

            string output = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Contains("ORIG_PLAT", output, StringComparison.Ordinal);
            Assert.Contains("0x7D111111", output, StringComparison.Ordinal);
            Assert.Contains("ORIG_PORTAL", output, StringComparison.Ordinal);
            Assert.Contains("0x7D222222", output, StringComparison.Ordinal);

            Assert.DoesNotContain("MUTATED_PLAT", output, StringComparison.Ordinal);
            Assert.DoesNotContain("MUTATED_PORTAL", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x7DAAAAAA", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x7DBBBBBB", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x7DCCCCCC", output, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void Benchmark_VerifyArchive_1500EvilHopAssets_EliminatesBinaryRoundTripAndAllocations()
    {
        const int assetCount = 1500;
        const uint sharedTargetId = 0x7E000000u;

        AssetMetadataRegistration.EnsureRegistered();
        var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube);
        try
        {
            // Seed a shared valid target so most references resolve cleanly (realistic archive)
            var sharedTarget = new PortalAsset
            {
                Id = new AssetId(sharedTargetId),
                Name = "SHARED_TARGET",
                SceneId = "HB01"
            };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(sharedTarget, GameVersion.TSSM, Platform.GameCube), 0);

            for (int i = 1; i < assetCount; i++)
            {
                uint id = 0x7E000000u + (uint)i;
                EvilHop.Assets.Asset evilAsset;
                switch (i % 6)
                {
                    case 0:
                    {
                        var plat = new PlatformAsset { Id = new AssetId(id), Name = $"PLAT_{i:D4}" };
                        plat.Physical.ModelId = new AssetId(sharedTargetId);
                        plat.Physical.SurfaceId = new AssetId(sharedTargetId);
                        plat.Links.Add(new EvilLink
                        {
                            SourceEvent = 1,
                            DestinationEvent = 2,
                            DestinationAssetId = new AssetId(sharedTargetId),
                            Params = ImmutableArray.Create<Parameter>(
                                new FloatParameter(1f),
                                new FloatParameter(2f),
                                new FloatParameter(0f),
                                new FloatParameter(0f))
                        });
                        evilAsset = plat;
                        break;
                    }
                    case 1:
                    {
                        var simp = new SimpleObjectAsset { Id = new AssetId(id), Name = $"SIMP_{i:D4}" };
                        ((IHasModel)simp).ModelId = new AssetId(sharedTargetId);
                        ((IHasSurface)simp).SurfaceId = new AssetId(sharedTargetId);
                        simp.Links.Add(new EvilLink
                        {
                            SourceEvent = 1,
                            DestinationEvent = 2,
                            DestinationAssetId = new AssetId(sharedTargetId)
                        });
                        evilAsset = simp;
                        break;
                    }
                    case 2:
                    {
                        var trigger = new TriggerAsset { Id = new AssetId(id), Name = $"TRIG_{i:D4}" };
                        trigger.Links.Add(new EvilLink
                        {
                            SourceEvent = 1,
                            DestinationEvent = 2,
                            DestinationAssetId = new AssetId(sharedTargetId)
                        });
                        evilAsset = trigger;
                        break;
                    }
                    case 3:
                    {
                        var rc = new RingControlDynamicAsset { Id = new AssetId(id), Name = $"RING_{i:D4}" };
                        rc.Physical.ModelForRings = new AssetId(sharedTargetId);
                        rc.Physical.Sounds = ImmutableArray.Create(
                            new AssetId(sharedTargetId),
                            AssetId.None,
                            AssetId.None,
                            AssetId.None);
                        evilAsset = rc;
                        break;
                    }
                    case 4:
                    {
                        evilAsset = new PortalAsset
                        {
                            Id = new AssetId(id),
                            Name = $"PORT_{i:D4}",
                            CameraId = new AssetId(sharedTargetId),
                            MarkerId = new AssetId(sharedTargetId),
                            SceneId = "HB01"
                        };
                        break;
                    }
                    default:
                    {
                        evilAsset = new TaskBoxDynamicAsset
                        {
                            Id = new AssetId(id),
                            Name = $"TBOX_{i:D4}",
                            TalkBoxId = new AssetId(sharedTargetId)
                        };
                        break;
                    }
                }

                archive.AddNewAssetHost(AssetHost.FromEvilHop(evilAsset, GameVersion.TSSM, Platform.GameCube), 0);
            }

            // Warm up JIT and caches for both paths
            ArchiveVerificationSnapshot warmupLight = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string warmupLightOut = ArchiveTransformer.VerifyArchive(warmupLight, progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot warmupBase = CaptureBaselineRecordOnlySnapshot(archive);
            string warmupBaseOut = ArchiveTransformer.VerifyArchive(warmupBase, progress: null, TestContext.Current.CancellationToken);
            Assert.Equal(warmupBaseOut, warmupLightOut);

            // Measure baseline binary serialize + deserialize path
            long baseAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long baseTicksBefore = Stopwatch.GetTimestamp();
            ArchiveVerificationSnapshot baselineSnapshot = CaptureBaselineRecordOnlySnapshot(archive);
            string baselineOutput = ArchiveTransformer.VerifyArchive(baselineSnapshot, progress: null, TestContext.Current.CancellationToken);
            long baseTicksAfter = Stopwatch.GetTimestamp();
            long baseAllocBytes = GC.GetAllocatedBytesForCurrentThread() - baseAllocBefore;
            double baseMs = (baseTicksAfter - baseTicksBefore) * 1000.0 / Stopwatch.Frequency;

            // Measure optimized lightweight EvilHop snapshot path
            long optAllocBefore = GC.GetAllocatedBytesForCurrentThread();
            long optTicksBefore = Stopwatch.GetTimestamp();
            ArchiveVerificationSnapshot optimizedSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string optimizedOutput = ArchiveTransformer.VerifyArchive(optimizedSnapshot, progress: null, TestContext.Current.CancellationToken);
            long optTicksAfter = Stopwatch.GetTimestamp();
            long optAllocBytes = GC.GetAllocatedBytesForCurrentThread() - optAllocBefore;
            double optMs = (optTicksAfter - optTicksBefore) * 1000.0 / Stopwatch.Frequency;

            TestContext.Current.TestOutputHelper?.WriteLine(
                $"1500 EvilHop assets | Baseline (binary round-trip): {baseMs:F2} ms, {baseAllocBytes / (1024.0 * 1024.0):F2} MB | " +
                $"Optimized (lightweight EvilHop): {optMs:F2} ms, {optAllocBytes / (1024.0 * 1024.0):F2} MB " +
                $"({(double)optAllocBytes / baseAllocBytes * 100.0:F1}% of baseline allocations)");

            Assert.Equal(baselineOutput, optimizedOutput);
            Assert.Equal(assetCount, optimizedSnapshot.OrderedEntries.Count);
            Assert.All(optimizedSnapshot.OrderedEntries, entry =>
            {
                Assert.Equal(VerificationEntryKind.EvilHop, entry.Kind);
                Assert.Null(entry.Record);
            });
            Assert.Empty(optimizedSnapshot.OrderedRecords);

            // Deterministic allocation invariant: lightweight path must allocate strictly below 15% of binary round-trip
            Assert.True(
                optAllocBytes < baseAllocBytes * 15 / 100,
                $"Expected lightweight EvilHop verification allocations ({optAllocBytes:N0} B) to be < 15% of binary round-trip ({baseAllocBytes:N0} B).");
        }
        finally
        {
            archive.Dispose();
        }
    }
}
