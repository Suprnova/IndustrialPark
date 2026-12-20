using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Shared EvilHop / RNG / link / template utilities used across randomizer pass services.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    internal static class RandomizerEvilHopHelpers
    {
        public static (EvilBaseAsset Asset, AssetType AssetType) CreateRandomizerTemplateAsset(
            AssetTemplate template,
            string assetName,
            Vector3 position,
            GameVersion game)
        {
            const BaseAssetFlags DefaultBaseFlags =
                BaseAssetFlags.Enabled |
                BaseAssetFlags.Valid |
                BaseAssetFlags.VisibleDuringCutscenes |
                BaseAssetFlags.ReceiveShadows;

            static void InitializeBase(EvilBaseAsset asset, string name, BaseAssetFlags baseFlags = DefaultBaseFlags)
            {
                asset.Id = new AssetId(BKDRHash.Calculate(name));
                asset.Name = name;
                asset.Physical.BaseFlags = baseFlags;
            }

            static void InitializeEntity(EvilEntityAsset entity, string name, Vector3 pos, BaseAssetFlags baseFlags = DefaultBaseFlags)
            {
                InitializeBase(entity, name, baseFlags);
                entity.EntityFlags = EntityFlags.Visible;
                entity.Physical.CollisionFlags = CollisionFlags.PreciseCollision;
                entity.Position = pos;
                entity.Scale = Vector3.One;
                entity.ColorMultiplier = new Rgba(1f, 1f, 1f, 1f);
                entity.Physical.SeeThroughSpeed = 255f;
            }

            switch (template)
            {
                case AssetTemplate.Dispatcher:
                {
                    var dpat = new DispatcherAsset();
                    InitializeBase(dpat, assetName);
                    return (dpat, AssetType.Dispatcher);
                }
                case AssetTemplate.Group:
                {
                    var grup = new GroupAsset();
                    InitializeBase(grup, assetName);
                    return (grup, AssetType.Group);
                }
                case AssetTemplate.Timer:
                {
                    var timr = new TimerAsset { Seconds = 1f };
                    InitializeBase(timr, assetName);
                    return (timr, AssetType.Timer);
                }
                case AssetTemplate.Conditional:
                {
                    var cond = new ConditionalAsset();
                    InitializeBase(cond, assetName);
                    return (cond, AssetType.Conditional);
                }
                case AssetTemplate.Platform:
                {
                    var plat = new PlatformAsset
                    {
                        Motion = new EntityMotion.Mechanism()
                    };
                    InitializeEntity(plat, assetName, position);
                    plat.Physical.PlatformType = PlatformType.Mechanism;
                    plat.Physical.PlatformFlags = PlatformAsset.Behavior.Solid;
                    if (AssetFactoryService.TemplateModelAssetID != 0)
                        plat.Physical.ModelId = new AssetId(AssetFactoryService.TemplateModelAssetID);
                    return (plat, AssetType.Platform);
                }
                case AssetTemplate.Spatula:
                case AssetTemplate.Warp_Gate:
                {
                    uint pickupHash = template == AssetTemplate.Spatula ? 0x8BDFE8DDu : 0xE16EE363u;
                    var pkup = new PickupAsset
                    {
                        Kind = (PickupAsset.PickupKind)(byte)(pickupHash >> 24),
                        Flags = game != GameVersion.N100F
                            ? PickupAsset.Behavior.EnabledOnStart
                            : PickupAsset.Behavior.None,
                        PickupHash = pickupHash,
                        PickupValue = template == AssetTemplate.Spatula ? (short)4 : (short)0
                    };
                    InitializeEntity(
                        pkup,
                        assetName,
                        new Vector3(position.X, position.Y + 0.5f, position.Z),
                        DefaultBaseFlags | BaseAssetFlags.Persistent);
                    pkup.Physical.ModelId = new AssetId(
                        game >= GameVersion.Incredibles
                            ? 0x94E25463u
                            : BKDRHash.Calculate(AssetFactory.pkupsMinfName));
                    return (pkup, AssetType.Pickup);
                }
                case AssetTemplate.ArfDog:
                {
                    var vil = new VillainAsset
                    {
                        NpcModelId = new AssetId((uint)NpcType_BFBB.robot_arf_dog_bind)
                    };
                    InitializeEntity(vil, assetName, position);
                    vil.Physical.ModelId = new AssetId(BKDRHash.Calculate("robot_arf_dog_bind.MINF"));
                    return (vil, AssetType.Villain);
                }
                case AssetTemplate.TubeletSlave:
                {
                    var vil = new VillainAsset
                    {
                        NpcModelId = new AssetId((uint)NpcType_BFBB.tubelet_slave_bind)
                    };
                    InitializeEntity(vil, assetName, position);
                    vil.Physical.ModelId = new AssetId(BKDRHash.Calculate("tubelet_slave_bind.MINF"));
                    return (vil, AssetType.Villain);
                }
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(template),
                        template,
                        $"Unsupported randomizer template: {template}");
            }
        }

        public static Parameter ZeroParam() => new RawParameter(new byte[4]);

        public static EvilLink CreateEvilLink(BFBBEvent receiveEvent, BFBBEvent sendEvent, uint targetAssetId, float? floatParam1 = null) =>
            CreateEvilLink((short)receiveEvent, (short)sendEvent, targetAssetId, floatParam1);

        public static EvilLink CreateEvilLink(N100FEvent receiveEvent, N100FEvent sendEvent, uint targetAssetId, float? floatParam1 = null) =>
            CreateEvilLink((short)receiveEvent, (short)sendEvent, targetAssetId, floatParam1);

        public static EvilLink CreateEvilLink(short receiveEvent, short sendEvent, uint targetAssetId, float? floatParam1 = null)
        {
            var p0 = floatParam1.HasValue ? (Parameter)new FloatParameter(floatParam1.Value) : ZeroParam();
            return new EvilLink
            {
                SourceEvent = receiveEvent,
                DestinationEvent = sendEvent,
                DestinationAssetId = new AssetId(targetAssetId),
                Params = ImmutableArray.Create(p0, ZeroParam(), ZeroParam(), ZeroParam())
            };
        }

        public static void SetEvilLinkFloatParam1(EvilLink link, float value)
        {
            var existing = link.Params;
            var p1 = existing.Length > 1 ? existing[1] : ZeroParam();
            var p2 = existing.Length > 2 ? existing[2] : ZeroParam();
            var p3 = existing.Length > 3 ? existing[3] : ZeroParam();
            link.Params = ImmutableArray.Create<Parameter>(new FloatParameter(value), p1, p2, p3);
        }

        public static EvilLink CloneEvilLink(EvilLink link) => new()
        {
            SourceEvent = link.SourceEvent,
            DestinationEvent = link.DestinationEvent,
            DestinationAssetId = link.DestinationAssetId,
            Params = link.Params,
            ParamWidgetAssetId = link.ParamWidgetAssetId,
            CheckAssetId = link.CheckAssetId
        };

        public static EvilLink ConvertLegacyLinkToEvil(LegacyLink legacy) => new()
        {
            SourceEvent = unchecked((short)legacy.EventReceiveID),
            DestinationEvent = unchecked((short)legacy.EventSendID),
            DestinationAssetId = new AssetId(legacy.TargetAsset),
            Params = ImmutableArray.Create<Parameter>(
                new IntParameter(unchecked((int)(uint)legacy.Parameter1)),
                new IntParameter(unchecked((int)(uint)legacy.Parameter2)),
                new IntParameter(unchecked((int)(uint)legacy.Parameter3)),
                new IntParameter(unchecked((int)(uint)legacy.Parameter4))),
            ParamWidgetAssetId = new AssetId(legacy.ArgumentAsset),
            CheckAssetId = new AssetId(legacy.SourceCheckAsset)
        };

        public static uint EvilParameterToUInt32(ImmutableArray<Parameter> parameters, int index, bool isBigEndian)
        {
            if (parameters.IsDefault || index < 0 || index >= parameters.Length)
                return 0u;

            return parameters[index] switch
            {
                FloatParameter fp => BitConverter.SingleToUInt32Bits(fp.Value),
                IntParameter ip => unchecked((uint)ip.Value),
                AssetIdParameter ap => ap.Value.Value,
                RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                    isBigEndian
                        ? BinaryPrimitives.ReadUInt32BigEndian(rp.Bytes.AsSpan())
                        : BinaryPrimitives.ReadUInt32LittleEndian(rp.Bytes.AsSpan()),
                _ => 0u
            };
        }

        public static LegacyLink ConvertEvilLinkToLegacy(EvilLink evil, GameVersion game, bool isBigEndian) => new(game)
        {
            EventReceiveID = unchecked((ushort)evil.SourceEvent),
            EventSendID = unchecked((ushort)evil.DestinationEvent),
            TargetAsset = evil.DestinationAssetId.Value,
            Parameter1 = EvilParameterToUInt32(evil.Params, 0, isBigEndian),
            Parameter2 = EvilParameterToUInt32(evil.Params, 1, isBigEndian),
            Parameter3 = EvilParameterToUInt32(evil.Params, 2, isBigEndian),
            Parameter4 = EvilParameterToUInt32(evil.Params, 3, isBigEndian),
            ArgumentAsset = evil.ParamWidgetAssetId.Value,
            SourceCheckAsset = evil.CheckAssetId.Value
        };

        public static bool TryGetHostLinksAsEvil(AssetHost host, out List<EvilLink> links)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilBaseAsset evilBase))
            {
                links = evilBase.Links.Select(CloneEvilLink).ToList();
                return true;
            }

            if (host.TryGetLegacyAsset(out LegacyBaseAsset legacyBase))
            {
                links = legacyBase.Links.Select(ConvertLegacyLinkToEvil).ToList();
                return true;
            }

            links = null;
            return false;
        }

        public static bool TryGetHostLinksAsLegacy(IRandomizerArchiveContext context, AssetHost host, out List<LegacyLink> links)
        {
            bool isBigEndian = context.Platform == Platform.GameCube;

            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilBaseAsset evilBase))
            {
                links = evilBase.Links.Select(l => ConvertEvilLinkToLegacy(l, context.Game, isBigEndian)).ToList();
                return true;
            }

            if (host.TryGetLegacyAsset(out LegacyBaseAsset legacyBase))
            {
                links = legacyBase.Links.Select(l => l.Clone()).ToList();
                return true;
            }

            links = null;
            return false;
        }

        public static float NextRandomFloat(Random random, float min, float max) =>
            min + (max - min) * (float)random.NextDouble();

        public static int NextRandomIntInclusive(Random random, int min, int max)
        {
            if (min > max)
                (min, max) = (max, min);

            if (min == max)
                return min;

            if (max < int.MaxValue)
                return random.Next(min, max + 1);

            return (int)random.NextInt64(min, (long)max + 1);
        }

        public static Vector3 GetRandomColorVector(Random random, bool brightColors, bool strongColors)
        {
            float colorMin = brightColors ? 0.5f : 0f;
            float colorMax = 1f;

            var v = new Vector3(
                NextRandomFloat(random, colorMin, colorMax),
                NextRandomFloat(random, colorMin, colorMax),
                NextRandomFloat(random, colorMin, colorMax));

            if (strongColors)
            {
                float strongFactor = brightColors ? 0.4f : 0.7f;
                float doublestrongFactor = 2 * strongFactor;

                v -= new Vector3(strongFactor);

                int strongColor = random.Next(0, 6);
                switch (strongColor)
                {
                    case 0:
                        v.X += doublestrongFactor;
                        break;
                    case 1:
                        v.Y += doublestrongFactor;
                        break;
                    case 2:
                        v.Z += doublestrongFactor;
                        break;
                    case 3:
                        v.X += doublestrongFactor;
                        v.Y += doublestrongFactor;
                        break;
                    case 4:
                        v.X += doublestrongFactor;
                        v.Z += doublestrongFactor;
                        break;
                    case 5:
                        v.Y += doublestrongFactor;
                        v.Z += doublestrongFactor;
                        break;
                }
            }

            return new Vector3(ClampFloat(v.X), ClampFloat(v.Y), ClampFloat(v.Z));
        }

        public static float ClampFloat(float value, float min = 0f, float max = 1f)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }

        public static bool IsSupportedPickupHost(AssetHost host) =>
            (host.IsEvilHopBacked && host.TryGetEvilHopAsset<PickupAsset>(out _)) ||
            host.TryGetLegacyAsset<AssetPKUP>(out _);

        public static bool TryGetEntityPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
            {
                position = evilEntity.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out IndustrialPark.Assets.EntityAsset legacyEntity))
            {
                position = new Vector3(legacyEntity.PositionX, legacyEntity.PositionY, legacyEntity.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        public static void RemoveFromVolumes(IRandomizerArchiveContext context, HashSet<AssetId> assetIds)
        {
            if (assetIds == null || assetIds.Count == 0)
                return;

            var volumeGroups = context.GetHostsWhere(h =>
                h.AssetType == AssetType.Group &&
                h.AssetName.Contains("volume", StringComparison.OrdinalIgnoreCase));

            if (volumeGroups.Count == 0)
                return;

            context.MutateHosts<GroupAsset>(
                volumeGroups,
                (_, group) =>
                {
                    bool removed = false;
                    for (int i = group.Items.Count - 1; i >= 0; i--)
                    {
                        if (assetIds.Contains(group.Items[i]))
                        {
                            group.Items.RemoveAt(i);
                            removed = true;
                        }
                    }
                    return removed;
                });
        }

        public static bool TryGetPickupPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPkup))
            {
                position = evilPkup.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPkup))
            {
                position = new Vector3(legacyPkup.PositionX, legacyPkup.PositionY, legacyPkup.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        public static void SetPickupPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPkup))
            {
                evilPkup.Position = position;
            }
            else if (host.TryGetLegacyAsset(out AssetPKUP legacyPkup))
            {
                legacyPkup.PositionX = position.X;
                legacyPkup.PositionY = position.Y;
                legacyPkup.PositionZ = position.Z;
            }
        }

        public static bool TryGetPositionableHostPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    position = marker.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    position = pointer.Position;
                    return true;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    position = entity.Position;
                    return true;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                position = new Vector3(legacyPos.PositionX, legacyPos.PositionY, legacyPos.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        public static bool TryGetPickupHash(AssetHost host, out uint pickupHash)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPkup))
            {
                pickupHash = evilPkup.PickupHash;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPkup))
            {
                pickupHash = (uint)legacyPkup.PickReferenceID;
                return true;
            }

            pickupHash = 0;
            return false;
        }
    }
}
