using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;
using static IndustrialPark.Randomizer.RandomizerHelper;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles Scooby-Doo! Night of 100 Frights progression, powerup level assignment,
    /// anti-softlock fixes, and warp gate placement.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class ScoobyProgressionPass
    {
        private readonly IRandomizerArchiveContext context;
        private readonly RandomizerHipImportService hipImportService;

        public ScoobyProgressionPass(
            IRandomizerArchiveContext context,
            RandomizerHipImportService hipImportService)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.hipImportService = hipImportService ?? throw new ArgumentNullException(nameof(hipImportService));
        }

        public void GetPickEntries(Dictionary<uint, uint> pickEntries)
        {
            foreach (var host in context.GetHostsByType(AssetType.PickupTable))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupTableAsset pickTable))
                {
                    foreach (var entry in pickTable.Entries)
                        pickEntries[entry.PickupHash] = entry.ModelId.Value;
                }
            }
        }

        public void CollectScoobyPowerupSlots(
            HashSet<PickupReference> powerupsFrom,
            IReadOnlyDictionary<uint, Vector3> plannedPositions,
            List<ScoobyPowerupSlot> destination,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (context.LevelName == "s005" || powerupsFrom == null || powerupsFrom.Count == 0)
                return;

            foreach (var pkupHost in context.GetHostsByType(AssetType.Pickup))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryGetPickupHash(pkupHost, out var hash) || !powerupsFrom.Contains((PickupReference)hash))
                    continue;

                Vector3 finalPos;
                if (plannedPositions == null || !plannedPositions.TryGetValue(pkupHost.AssetID, out finalPos))
                    TryGetPickupPosition(pkupHost, out finalPos);

                destination.Add(new ScoobyPowerupSlot(context.CurrentFilePath, context.LevelName, pkupHost.AssetID, finalPos));
            }
        }

        public bool RandomizePowerupLevels(
            HashSet<PickupReference> powerupsFrom,
            List<uint> powerupsTo,
            bool createBossHints,
            Dictionary<uint, List<AssetHost>> tokens,
            Dictionary<uint, uint> pickEntries,
            IReadOnlyDictionary<uint, uint> plannedAssignments = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (context.LevelName == "s005") // mastermind 2
                return false;

            var pickups = context.GetHostsByType(AssetType.Pickup)
                .Where(h => TryGetPickupHash(h, out var hash) && powerupsFrom.Contains((PickupReference)hash))
                .ToList();

            if (pickups.Count == 0)
                return false;

            bool anyPlaced = false;
            List<int> validIndices = null;

            foreach (var pkupHost in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();

                uint selectedPickupId;
                if (plannedAssignments != null)
                {
                    if (!plannedAssignments.TryGetValue(pkupHost.AssetID, out selectedPickupId))
                        continue;

                    if (powerupsTo != null)
                    {
                        int removeIndex = powerupsTo.IndexOf(selectedPickupId);
                        if (removeIndex >= 0)
                            powerupsTo.RemoveAt(removeIndex);
                    }
                }
                else
                {
                    if (powerupsTo == null || powerupsTo.Count == 0)
                        break;

                    TryGetPickupPosition(pkupHost, out var pkupPos);
                    validIndices?.Clear();
                    for (int i = 0; i < powerupsTo.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (ReplacementAllowed(context.LevelName, (PickupReference)powerupsTo[i], pkupPos.X, pkupPos.Y, pkupPos.Z))
                        {
                            validIndices ??= new List<int>(powerupsTo.Count);
                            validIndices.Add(i);
                        }
                    }

                    if (validIndices == null || validIndices.Count == 0)
                        continue;

                    int chosenCandidateIndex = validIndices[context.Random.Next(validIndices.Count)];
                    selectedPickupId = powerupsTo[chosenCandidateIndex];
                    powerupsTo.RemoveAt(chosenCandidateIndex);
                }

                anyPlaced = true;
                var selectedRef = (PickupReference)selectedPickupId;
                byte shapeByte = BitConverter.GetBytes(selectedPickupId)[0];
                float targetScale = selectedRef is PickupReference.Helmet or PickupReference.Knight_Helmet ? 2f : 1f;

                context.MutateHost<PickupAsset, AssetPKUP>(
                    pkupHost,
                    pkup =>
                    {
                        pkup.PickupHash = selectedPickupId;
                        pkup.Kind = (PickupAsset.PickupKind)shapeByte;
                        pkup.Scale = new Vector3(targetScale, targetScale, targetScale);
                    },
                    legacyPkup =>
                    {
                        legacyPkup.PickReferenceID = selectedPickupId;
                        legacyPkup.Shape = shapeByte;
                        legacyPkup.ScaleX = targetScale;
                        legacyPkup.ScaleY = targetScale;
                        legacyPkup.ScaleZ = targetScale;
                    });

                uint modelAssetId = 0;
                string hipFolderName = "Powerups";
                string hipImportName = null;
                switch (selectedRef)
                {
                    case PickupReference.Shovel:
                        hipImportName = "shovel.hip";
                        break;
                    case PickupReference.Springs:
                        hipImportName = "springs.hip";
                        break;
                    case PickupReference.Umbrella:
                        hipImportName = "umbrella.hip";
                        break;
                    case PickupReference.Helmet:
                        hipImportName = "helmet.hip";
                        break;
                    case PickupReference.Knight_Helmet:
                        hipImportName = "knight_helmet.hip";
                        break;
                    case PickupReference.Boots:
                        hipImportName = "boots.hip";
                        break;
                    case PickupReference.Super_Smash:
                        hipImportName = "smash.hip";
                        break;
                    case PickupReference.Super_Sonic_Smash:
                        hipImportName = "smash_stun.hip";
                        break;
                    case PickupReference.Gum_Machine:
                        hipImportName = "gum.hip";
                        break;
                    case PickupReference.Soap_Bubble:
                        hipImportName = "soap.hip";
                        break;
                    case PickupReference.Slippers:
                        hipImportName = "slippers.hip";
                        break;
                    case PickupReference.Lampshade:
                        hipImportName = "lampshade.hip";
                        break;
                    case PickupReference.Plungers:
                        hipImportName = "plungers.hip";
                        break;
                    case PickupReference.Gum_Pack:
                        hipImportName = "gum_pack.hip";
                        hipFolderName = "Pickups";
                        break;
                    case PickupReference.Soap_Pack:
                        hipImportName = "soap_box.hip";
                        hipFolderName = "Pickups";
                        break;
                    default:
                        if (selectedRef.ToString().StartsWith("Token"))
                        {
                            modelAssetId = pickEntries[selectedPickupId];
                            var tokenHosts = tokens[modelAssetId];
                            foreach (var tokenHost in tokenHosts)
                                context.AddNewAssetHost(tokenHost, -1);
                        }
                        break;
                }

                if (hipImportName != null)
                {
                    var imported = hipImportService.ProgImportHip(hipFolderName, hipImportName);
                    var modelHost = imported
                        .Select(id => context.TryGetHost(id, out var h) ? h : null)
                        .FirstOrDefault(h => h != null && h.AssetType == AssetType.Model);
                    modelAssetId = modelHost?.AssetID ?? 0;
                }

                if (modelAssetId == 0)
                    throw new Exception("Unsupported powerup.");

                switch (context.LevelName)
                {
                    case "h001":
                    {
                        var condVar = GetConditionalVariableScooby(selectedRef);
                        context.MutateHostById<ConditionalAsset>(
                            BKDRHash.Calculate("CHECK SHOVEL CONDITIONAL"),
                            cond => cond.Variable = (ConditionalAsset.VariableKind)(uint)condVar);
                        break;
                    }
                    case "e002":
                    {
                        context.MutateHostById<PlatformAsset>(
                            0x5E356230u,
                            plat =>
                            {
                                plat.Physical.ModelId = new AssetId(modelAssetId);
                                plat.Scale = new Vector3(targetScale, targetScale, targetScale);
                            });

                        context.MutateHostById<CounterAsset>(
                            BKDRHash.Calculate("GROUNDSGONE COUNTER"),
                            cntr => cntr.Links.Clear());
                        break;
                    }
                    case "e007":
                    {
                        context.MutateHostById<TriggerAsset>(
                            0xF5024627u,
                            trig => trig.Links.Add(CreateEvilLink(
                                N100FEvent.SceneBegin,
                                N100FEvent.EnterPlayer,
                                0xF5024627u)));
                        break;
                    }
                }

                if (createBossHints)
                {
                    Vector3 position;
                    switch (context.LevelName)
                    {
                        case "g009":
                            position = new Vector3(-30f, 18f, 36f);
                            break;
                        case "o008":
                            position = new Vector3(12.8f, 53.5f, -232f);
                            break;
                        case "w028":
                            position = new Vector3(-0.5f, 1.2f, -6.2f);
                            break;
                        default:
                            continue;
                    }

                    var platHost = context.PlaceTemplateHost(AssetTemplate.Platform, position: position);
                    context.MutateHost<PlatformAsset>(
                        platHost,
                        plat =>
                        {
                            plat.Physical.ModelId = new AssetId(modelAssetId);
                            var c = plat.ColorMultiplier;
                            plat.ColorMultiplier = new Rgba(c.R, c.G, c.B, 0.8f);
                            plat.Physical.CollisionFlags = (CollisionFlags)3;
                            plat.Physical.PlatformFlags = PlatformAsset.Behavior.None;
                            plat.Motion = new EntityMotion.Mechanism
                            {
                                Movement = EntityMotion.Mechanism.Sequence.Rotate,
                                RotateAxis = EntityMotion.Mechanism.Axis.Y,
                                RotateDistance = 360f,
                                RotateTime = 5f,
                                Flags = EvilHop.Assets.Motion.Behavior.None
                            };
                            plat.Scale = new Vector3(targetScale, targetScale, targetScale);
                            plat.IsPersistent = true;
                        });

                    context.MutateHost<PickupAsset, AssetPKUP>(
                        pkupHost,
                        pkup => pkup.Links.Add(CreateEvilLink(
                            N100FEvent.Pickup,
                            N100FEvent.Invisible,
                            platHost.AssetID)),
                        legacyPkup => legacyPkup.Links =
                        [
                            .. legacyPkup.Links,
                            new LegacyLink(GameVersion.N100F)
                            {
                                EventReceiveScooby = N100FEvent.Pickup,
                                EventSendScooby = N100FEvent.Invisible,
                                TargetAsset = platHost.AssetID
                            }
                        ]);
                }
            }

            return anyPlaced;
        }

        public bool UnlockGroundskeeper()
        {
            if (context.LevelName != "h001")
                return false;

            var host = context.GetAssetHost(BKDRHash.Calculate("SHOVEL"));
            context.MutateHost<PickupAsset, AssetPKUP>(
                host,
                pkup => pkup.Links.Add(CreateEvilLink(
                    N100FEvent.SceneBegin,
                    N100FEvent.False,
                    0x1F21DCB5u)),
                legacyPkup => legacyPkup.Links =
                [
                    .. legacyPkup.Links,
                    new LegacyLink(GameVersion.N100F)
                    {
                        EventReceiveScooby = N100FEvent.SceneBegin,
                        EventSendScooby = N100FEvent.False,
                        TargetAsset = 0x1F21DCB5u
                    }
                ]);

            return true;
        }

        public bool UnlockCellar1Door()
        {
            if (context.LevelName != "b001")
                return false;

            uint wineButtonId = BKDRHash.Calculate("WINEBUTTON0");
            var host = context.GetAssetHost(0xCC43FFE8u);
            context.MutateHost<HangableAsset>(
                host,
                chain => chain.Links.Add(CreateEvilLink(
                    N100FEvent.Mount,
                    N100FEvent.Press,
                    wineButtonId)));

            return true;
        }

        public bool Hedge1_UnlockGate()
        {
            if (context.LevelName != "e001")
                return false;

            var host = context.GetAssetHost(0xC91CA497u);
            context.MutateHost<TriggerAsset>(
                host,
                trig => trig.IsEnabled = true);

            return true;
        }

        public bool Aghast1_PlungersOnDeck()
        {
            if (context.LevelName != "w023")
                return false;

            var host = context.GetAssetHost(BKDRHash.Calculate("DECK_OF_SHIP"));
            context.MutateHost<SurfaceAsset>(
                host,
                surf => surf.PhysFlags = (SurfaceAsset.PhysicsBehavior)3);

            return true;
        }

        public bool Wreck1_Softlock()
        {
            if (context.LevelName != "w020")
                return false;

            var playerHost = context.GetAssetHost(BKDRHash.Calculate("SCOOBY"));
            var markerHost = context.GetAssetHost(BKDRHash.Calculate("FROMLIGHTHOUSE"));

            if (TryGetPositionableHostPosition(markerHost, out var markerPos))
            {
                context.MutateHost<PlayerAsset>(
                    playerHost,
                    player => player.Position = markerPos);
            }

            return true;
        }

        public void AddWarpGateToRedbeard()
        {
            if (context.Game != GameVersion.N100F || context.LevelName != "w028")
                return;

            hipImportService.ProgImportHip("Pickups", "warp_gate.hip");

            var warpGateHost = context.PlaceTemplateHost(AssetTemplate.Warp_Gate, position: new Vector3(1.75f, 1.38f, 11.0f));
            context.MutateHost<PickupAsset>(
                warpGateHost,
                wg => wg.EntityFlags = EntityFlags.None);

            var noHelmetHost = context.PlaceTemplateHost(AssetTemplate.Conditional, "NoHelmetCond");
            context.MutateHost<ConditionalAsset>(
                noHelmetHost,
                cond =>
                {
                    cond.Variable = (ConditionalAsset.VariableKind)(uint)ConditionalVariableScooby.FootballHelmet;
                    cond.Operation = ConditionalAsset.Operational.EqualTo;
                    cond.EvaluationAmount = 0;
                    cond.Links.Clear();
                    cond.Links.Add(CreateEvilLink(
                        N100FEvent.True,
                        N100FEvent.Visible,
                        warpGateHost.AssetID));
                });

            var noSmashHost = context.PlaceTemplateHost(AssetTemplate.Conditional, "NoSmashCond");
            context.MutateHost<ConditionalAsset>(
                noSmashHost,
                cond =>
                {
                    cond.Variable = (ConditionalAsset.VariableKind)(uint)ConditionalVariableScooby.LightningBolt;
                    cond.Operation = ConditionalAsset.Operational.EqualTo;
                    cond.EvaluationAmount = 0;
                    cond.Links.Clear();
                    cond.Links.Add(CreateEvilLink(
                        N100FEvent.SceneBegin,
                        N100FEvent.Evaluate,
                        noSmashHost.AssetID));
                    cond.Links.Add(CreateEvilLink(
                        N100FEvent.True,
                        N100FEvent.Evaluate,
                        noHelmetHost.AssetID));
                });
        }

        public void AddWarpGateToDontLookDown2()
        {
            if (context.Game != GameVersion.N100F || context.LevelName != "r005")
                return;

            hipImportService.ProgImportHip("Pickups", "warp_gate.hip");
            context.PlaceTemplateHost(AssetTemplate.Warp_Gate, position: new Vector3(24.54f, 24f, -187.34f));
        }
    }
}
