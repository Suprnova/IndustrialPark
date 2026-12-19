using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using static IndustrialPark.Randomizer.RandomizerHelper;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilLink = EvilHop.Assets.Link;
using LegacyBaseAsset = IndustrialPark.Assets.BaseAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Phase 3a EvilHop / <see cref="AssetHost"/> port for <see cref="RandomizableArchive"/>.
    /// Kept strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public partial class RandomizableArchive
    {
        /// <summary>
        /// Resolves an <see cref="AssetHost"/> for an asset in this archive, returning repository-owned
        /// EvilHop-backed hosts directly and otherwise preferring <see cref="EvilHop.Assets.Asset"/> via
        /// <see cref="AssetCodec"/> whenever <see cref="EvilHopStoragePolicy.ShouldPromoteToEvilHop(AssetHost, GameVersion)"/> allows it.
        /// </summary>
        public AssetHost GetAssetHost(uint assetId)
        {
            var host = assetRepository.GetHost(assetId);
            return EnsurePreferredHost(host);
        }

        /// <summary>
        /// Enumerates all assets in this archive as <see cref="AssetHost"/> instances in archive order.
        /// </summary>
        public IReadOnlyList<AssetHost> GetAssetHosts()
        {
            var hosts = new List<AssetHost>();
            foreach (var host in assetRepository.Hosts)
                hosts.Add(EnsurePreferredHost(host));
            return hosts;
        }

        /// <summary>
        /// Attempts to host the specified asset as a strongly-typed <see cref="EvilHop.Assets.Asset"/>.
        /// </summary>
        public bool TryGetEvilHopHost<T>(uint assetId, out AssetHost host, out T evilAsset) where T : EvilAsset
        {
            if (assetRepository.TryGetHost(assetId, out var existing))
            {
                var candidate = EnsurePreferredHost(existing);
                if (candidate.IsEvilHopBacked && candidate.TryGetEvilHopAsset(out evilAsset))
                {
                    host = candidate;
                    return true;
                }
            }

            host = null;
            evilAsset = null;
            return false;
        }

        /// <summary>
        /// Commits a mutated <see cref="AssetHost"/> in place inside the archive repository.
        /// EvilHop-backed hosts are stored natively in <see cref="AssetRepository"/> without converting
        /// back to legacy <see cref="IndustrialPark.Assets.Asset"/> models, so <see cref="Archive.Save"/>
        /// serializes them directly via <see cref="AssetHost.ToAssetRecord()"/>.
        /// </summary>
        public void CommitAssetHost(AssetHost host)
        {
            ArgumentNullException.ThrowIfNull(host);

            if (host.IsEvilHopBacked)
            {
                assetRepository.AddHost(host);
                host.NotifyAssetChanged();
                return;
            }

            host.NotifyAssetChanged();
        }

        private AssetHost EnsurePreferredHost(AssetHost host)
        {
            if (host.IsEvilHopBacked || host.LegacyAsset == null)
                return host;

            if (!EvilHopStoragePolicy.ShouldPromoteToEvilHop(host, Game))
                return host;

            var preferred = CreateAssetHost(host.LegacyAsset);
            return preferred.IsEvilHopBacked ? preferred : host;
        }

        private AssetHost CreateAssetHost(IndustrialPark.Assets.Asset legacy)
        {
            legacy.SetGame(Game);
            var record = AssetService.BuildAssetRecord(legacy, Platform);
            return AssetHost.FromRecord(record, preferEvilHop: true, legacyFallback: _ => legacy, formatProfile: FormatProfile);
        }

        private List<(AssetHost Host, T Asset)> GetEvilHopHostsByType<T>(AssetType assetType) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                var host = EnsurePreferredHost(existing);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }

            return result;
        }

        internal List<AssetHost> GetHostsByType(AssetType assetType)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetType != assetType)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        private List<AssetHost> GetHostsByKind(AssetKind kind)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetKind != kind)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        private void CommitAssetHosts(IEnumerable<AssetHost> hosts)
        {
            foreach (var host in hosts)
                CommitAssetHost(host);
        }

        private new bool TryGetHost(uint assetId, out AssetHost host)
        {
            if (assetRepository.TryGetHost(assetId, out var existing))
            {
                host = EnsurePreferredHost(existing);
                return true;
            }

            host = null;
            return false;
        }

        private List<AssetHost> GetHostsByTypes(params AssetType[] assetTypes)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (Array.IndexOf(assetTypes, existing.AssetType) < 0)
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        internal List<AssetHost> GetHostsWhere(Func<AssetHost, bool> predicate)
        {
            var result = new List<AssetHost>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (!predicate(existing))
                    continue;

                result.Add(EnsurePreferredHost(existing));
            }

            return result;
        }

        private List<(AssetHost Host, T Asset)> GetEvilHopHostsByKind<T>(AssetKind kind) where T : EvilAsset
        {
            var result = new List<(AssetHost, T)>();
            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.AssetKind != kind)
                    continue;

                var host = EnsurePreferredHost(existing);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out T typed))
                    result.Add((host, typed));
            }

            return result;
        }

        private bool TryMutateHost<TEvil>(
            AssetHost host,
            Func<TEvil, bool> mutateEvil)
            where TEvil : EvilAsset
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset) && mutateEvil(evilAsset))
            {
                CommitAssetHost(host);
                return true;
            }

            return false;
        }

        private bool MutateHost<TEvil>(
            AssetHost host,
            Action<TEvil> mutateEvil)
            where TEvil : EvilAsset =>
            TryMutateHost<TEvil>(host, evil => { mutateEvil(evil); return true; });

        private bool MutateHostById<TEvil>(
            uint assetId,
            Action<TEvil> mutateEvil)
            where TEvil : EvilAsset
        {
            if (!TryGetHost(assetId, out var host))
                return false;

            return MutateHost(host, mutateEvil);
        }

        private bool MutateHosts<TEvil>(
            IEnumerable<AssetHost> hosts,
            Func<AssetHost, TEvil, bool> mutateEvil)
            where TEvil : EvilAsset
        {
            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset) && mutateEvil(host, evilAsset))
                    committed.Add(host);
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        private bool TryMutateHost<TEvil, TLegacy>(
            AssetHost host,
            Func<TEvil, bool> mutateEvil,
            Func<TLegacy, bool> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset
        {
            bool mutated = false;
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset))
            {
                mutated = mutateEvil(evilAsset);
            }
            else if (mutateLegacy != null && host.TryGetLegacyAsset(out TLegacy legacyAsset))
            {
                mutated = mutateLegacy(legacyAsset);
            }

            if (mutated)
                CommitAssetHost(host);

            return mutated;
        }

        private bool MutateHost<TEvil, TLegacy>(
            AssetHost host,
            Action<TEvil> mutateEvil,
            Action<TLegacy> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset =>
            TryMutateHost<TEvil, TLegacy>(
                host,
                evil => { mutateEvil(evil); return true; },
                mutateLegacy != null ? legacy => { mutateLegacy(legacy); return true; } : null);

        private bool MutateHostById<TEvil, TLegacy>(
            uint assetId,
            Action<TEvil> mutateEvil,
            Action<TLegacy> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset
        {
            if (!TryGetHost(assetId, out var host))
                return false;

            return MutateHost(host, mutateEvil, mutateLegacy);
        }

        private bool MutateHosts<TEvil, TLegacy>(
            IEnumerable<AssetHost> hosts,
            Func<AssetHost, TEvil, bool> mutateEvil,
            Func<AssetHost, TLegacy, bool> mutateLegacy = null)
            where TEvil : EvilAsset
            where TLegacy : IndustrialPark.Assets.Asset
        {
            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                bool mutated = false;
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TEvil evilAsset))
                {
                    mutated = mutateEvil(host, evilAsset);
                }
                else if (mutateLegacy != null && host.TryGetLegacyAsset(out TLegacy legacyAsset))
                {
                    mutated = mutateLegacy(host, legacyAsset);
                }

                if (mutated)
                    committed.Add(host);
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        private bool TryGetPayloadData(AssetHost host, out byte[] data) =>
            host.TryGetPayloadBytes(out data);

        private bool SetPayloadData(AssetHost host, byte[] data) =>
            host.TrySetPayloadBytes(data);

        internal AssetHost PlaceTemplateHost(AssetTemplate template, string assetName = null, Vector3 position = default)
        {
            string baseName = string.IsNullOrEmpty(assetName)
                ? template.ToString().ToUpperInvariant()
                : assetName;
            string resolvedName = AssetService.GetUniqueAssetName(
                baseName,
                BKDRHash.Calculate(baseName),
                forceNumber: true,
                ignoreNumber: false,
                ContainsAsset);

            var (evilAsset, assetType) = CreateRandomizerTemplateAsset(template, resolvedName, position);
            AssetFlags flags = AssetService.AssetFlagsFromAssetType(assetType, Game, Platform);
            evilAsset.Physical.Flags = flags;

            var host = AssetHost.FromEvilHop(evilAsset, Game, Platform, flags: flags, formatProfile: FormatProfile);
            return AddNewAssetHost(host, -1);
        }

        private (EvilBaseAsset Asset, AssetType AssetType) CreateRandomizerTemplateAsset(AssetTemplate template, string assetName, Vector3 position)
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
                        Flags = Game != GameVersion.N100F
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
                        Game >= GameVersion.Incredibles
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

        private AssetHost DuplicateHost(AssetHost host)
        {
            var (clonedHost, layerIndex) = AssetService
                .DuplicateAssetHosts([host], GetLayerFromAssetID, ContainsAsset, true)
                .FirstOrDefault();
            AddNewAssetHost(clonedHost, layerIndex);
            return GetAssetHost(clonedHost.AssetID);
        }

        private static Parameter ZeroParam() => new RawParameter(new byte[4]);

        private static EvilLink CreateEvilLink(BFBBEvent receiveEvent, BFBBEvent sendEvent, uint targetAssetId, float? floatParam1 = null) =>
            CreateEvilLink((short)receiveEvent, (short)sendEvent, targetAssetId, floatParam1);

        private static EvilLink CreateEvilLink(N100FEvent receiveEvent, N100FEvent sendEvent, uint targetAssetId, float? floatParam1 = null) =>
            CreateEvilLink((short)receiveEvent, (short)sendEvent, targetAssetId, floatParam1);

        private static EvilLink CreateEvilLink(short receiveEvent, short sendEvent, uint targetAssetId, float? floatParam1 = null)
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

        private static void SetEvilLinkFloatParam1(EvilLink link, float value)
        {
            var existing = link.Params;
            var p1 = existing.Length > 1 ? existing[1] : ZeroParam();
            var p2 = existing.Length > 2 ? existing[2] : ZeroParam();
            var p3 = existing.Length > 3 ? existing[3] : ZeroParam();
            link.Params = ImmutableArray.Create<Parameter>(new FloatParameter(value), p1, p2, p3);
        }

        private static EvilLink CloneEvilLink(EvilLink link) => new()
        {
            SourceEvent = link.SourceEvent,
            DestinationEvent = link.DestinationEvent,
            DestinationAssetId = link.DestinationAssetId,
            Params = link.Params,
            ParamWidgetAssetId = link.ParamWidgetAssetId,
            CheckAssetId = link.CheckAssetId
        };

        private static EvilLink ConvertLegacyLinkToEvil(LegacyLink legacy) => new()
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

        private static uint EvilParameterToUInt32(ImmutableArray<Parameter> parameters, int index, bool isBigEndian)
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

        private static LegacyLink ConvertEvilLinkToLegacy(EvilLink evil, GameVersion game, bool isBigEndian) => new(game)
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

        private bool TryGetHostLinksAsEvil(AssetHost host, out List<EvilLink> links)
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

        private bool TryGetHostLinksAsLegacy(AssetHost host, out List<LegacyLink> links)
        {
            bool isBigEndian = Platform == Platform.GameCube;

            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilBaseAsset evilBase))
            {
                links = evilBase.Links.Select(l => ConvertEvilLinkToLegacy(l, Game, isBigEndian)).ToList();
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

        private float NextRandomFloat(float min, float max) =>
            min + (max - min) * (float)random.NextDouble();

        private Vector3 GetRandomColorVector(bool brightColors, bool strongColors)
        {
            float colorMin = brightColors ? 0.5f : 0f;
            float colorMax = 1f;

            var v = new Vector3(
                NextRandomFloat(colorMin, colorMax),
                NextRandomFloat(colorMin, colorMax),
                NextRandomFloat(colorMin, colorMax));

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

        private float ClampFloat(float value, float min = 0f, float max = 1f)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }

        private bool RandomizeTimers(float timerMin, float timerMax)
        {
            var timers = GetEvilHopHostsByType<TimerAsset>(AssetType.Timer);
            foreach (var (_, timr) in timers)
                timr.Seconds *= NextRandomFloat(timerMin, timerMax);

            CommitAssetHosts(timers.Select(t => t.Host));
            return timers.Count > 0;
        }

        private bool RandomizeSurfs(float surfMin, float surfMax)
        {
            var surfs = GetEvilHopHostsByType<SurfaceAsset>(AssetType.Surface);
            foreach (var (_, surf) in surfs)
            {
                if (surf.Uvfxs.Length == 0)
                    continue;

                var uvfx = surf.Uvfxs[0];
                var speed = uvfx.TranslationSpeed;
                float newX = speed.X == 0 ? NextRandomFloat(surfMin, surfMax) : speed.X * NextRandomFloat(surfMin, surfMax);
                float newY = speed.Y == 0 ? NextRandomFloat(surfMin, surfMax) : speed.Y * NextRandomFloat(surfMin, surfMax);
                uvfx.TranslationSpeed = new Vector3(newX, newY, speed.Z);
            }

            CommitAssetHosts(surfs.Select(s => s.Host));
            return surfs.Count > 0;
        }

        private bool DisableFlys()
        {
            var committed = new List<AssetHost>();
            foreach (var host in GetHostsByType(AssetType.Fly))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out FlyAsset fly))
                {
                    if (fly.Keys.Count <= 1)
                        continue;

                    var firstKey = fly.Keys[0];
                    fly.Keys.Clear();
                    fly.Keys.Add(firstKey);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetFLY legacyFly))
                {
                    if (legacyFly.Frames == null || legacyFly.Frames.Length <= 1)
                        continue;

                    legacyFly.Frames = [legacyFly.Frames[0]];
                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        public bool RandomizePickupPositions(bool skipSprings)
        {
            var pickups = GetHostsByType(AssetType.Pickup)
                .Where(IsSupportedPickupHost)
                .ToList();

            if (pickups.Count < 2)
                return false;

            if (Game == GameVersion.BFBB)
                VerifyPickupsBFBB(ref pickups);
            else if (Game.IsIncrediblesOrTssm())
                VerifyPickupsMovie(ref pickups);
            else if (Game == GameVersion.N100F)
                VerifyPickupsScooby(ref pickups, skipSprings);

            var positions = new List<Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                if (TryGetPickupPosition(host, out var position))
                    positions.Add(position);
            }

            var removedPickupIds = Game.IsIncrediblesOrTssm()
                ? new HashSet<AssetId>(pickups.Count)
                : null;

            foreach (var host in pickups)
            {
                int value = random.Next(0, positions.Count);
                SetPickupPosition(host, positions[value]);
                positions.RemoveAt(value);

                removedPickupIds?.Add(new AssetId(host.AssetID));
            }

            if (removedPickupIds is { Count: > 0 })
                RemoveFromVolumes(removedPickupIds);

            CommitAssetHosts(pickups);
            return true;
        }

        internal Dictionary<uint, Vector3> PlanScoobyPickupPositions(bool skipSprings, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pickups = GetHostsByType(AssetType.Pickup)
                .Where(IsSupportedPickupHost)
                .ToList();

            if (pickups.Count < 2)
                return null;

            VerifyPickupsScooby(ref pickups, skipSprings);

            if (pickups.Count < 2)
                return null;

            var positions = new List<Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryGetPickupPosition(host, out var position))
                    positions.Add(position);
            }

            if (positions.Count == 0)
                return null;

            var planned = new Dictionary<uint, Vector3>(pickups.Count);
            foreach (var host in pickups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int value = random.Next(0, positions.Count);
                planned[host.AssetID] = positions[value];
                positions.RemoveAt(value);
            }

            return planned;
        }

        internal bool ApplyScoobyPickupPositions(IReadOnlyDictionary<uint, Vector3> plannedPositions, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (plannedPositions == null || plannedPositions.Count == 0)
                return false;

            var mutated = new List<AssetHost>(plannedPositions.Count);
            foreach (var host in GetHostsByType(AssetType.Pickup))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsSupportedPickupHost(host) && plannedPositions.TryGetValue(host.AssetID, out var targetPos))
                {
                    SetPickupPosition(host, targetPos);
                    mutated.Add(host);
                }
            }

            if (mutated.Count == 0)
                return false;

            CommitAssetHosts(mutated);
            return true;
        }

        internal void CollectScoobyPowerupSlots(
            HashSet<PickupReference> powerupsFrom,
            IReadOnlyDictionary<uint, Vector3> plannedPositions,
            List<ScoobyPowerupSlot> destination,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (LevelName == "s005" || powerupsFrom == null || powerupsFrom.Count == 0)
                return;

            foreach (var pkupHost in GetHostsByType(AssetType.Pickup))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryGetPickupHash(pkupHost, out var hash) || !powerupsFrom.Contains((PickupReference)hash))
                    continue;

                Vector3 finalPos;
                if (plannedPositions == null || !plannedPositions.TryGetValue(pkupHost.AssetID, out finalPos))
                    TryGetPickupPosition(pkupHost, out finalPos);

                destination.Add(new ScoobyPowerupSlot(CurrentFilePath, LevelName, pkupHost.AssetID, finalPos));
            }
        }

        private static bool IsSupportedPickupHost(AssetHost host) =>
            (host.IsEvilHopBacked && host.TryGetEvilHopAsset<PickupAsset>(out _)) ||
            host.TryGetLegacyAsset<AssetPKUP>(out _);

        private static bool TryGetPickupPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                position = evilPickup.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                position = new Vector3(legacyPickup.PositionX, legacyPickup.PositionY, legacyPickup.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetPickupPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                evilPickup.Position = position;
            }
            else if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                legacyPickup.PositionX = position.X;
                legacyPickup.PositionY = position.Y;
                legacyPickup.PositionZ = position.Z;
            }
        }

        private static bool TryGetPickupHash(AssetHost host, out uint pickupHash)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                pickupHash = evilPickup.PickupHash;
                return true;
            }

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                pickupHash = legacyPickup.PickReferenceID;
                return true;
            }

            pickupHash = 0;
            return false;
        }

        private static bool HasBfbbMountLink(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
                return evilPickup.Links.Any(link => link.DestinationEvent == (short)BFBBEvent.Mount);

            if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
                return legacyPickup.Links.Any(link => link.EventSendBFBB == BFBBEvent.Mount);

            return false;
        }

        private static void EnableAndShowPickup(AssetHost host)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupAsset evilPickup))
            {
                evilPickup.Flags = PickupAsset.Behavior.EnabledOnStart;
                evilPickup.EntityFlags = EntityFlags.Visible;
            }
            else if (host.TryGetLegacyAsset(out AssetPKUP legacyPickup))
            {
                legacyPickup.PickupFlags = EPickupFlags.InitiallyVisible;
                legacyPickup.VisibilityFlags.FlagValueByte = 1;
            }
        }

        public bool RandomizeFood()
        {
            var pickups = GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => Food.Contains((PickupReference)p.Asset.PickupHash))
                .ToList();

            if (pickups.Count == 0)
                return false;

            var food = new List<PickupReference>();

            foreach (var (_, pickup) in pickups)
            {
                if (food.Count == 0)
                    food.AddRange(Food.OrderBy(f => f));

                int index = random.Next(0, food.Count);
                pickup.PickupHash = (uint)food[index];
                food.RemoveAt(index);
            }

            CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
        }

        private bool RandomizeSnackGates(float snackGateMin, float snackGateMax)
        {
            var pickups = GetEvilHopHostsByType<PickupAsset>(AssetType.Pickup)
                .Where(p => p.Asset.PickupHash == (uint)PickupReference.Snack_Gate)
                .ToList();

            if (pickups.Count == 0)
                return false;

            foreach (var (_, pickup) in pickups)
                pickup.PickupValue = (short)(pickup.PickupValue * NextRandomFloat(snackGateMin, snackGateMax));

            CommitAssetHosts(pickups.Select(p => p.Host));
            return true;
        }

        private static void RemovePickupHostsByName(ref List<AssetHost> assets, params string[] names)
        {
            for (int i = 0; i < assets.Count; i++)
                foreach (string s in names)
                    if (assets[i].AssetName.Equals(s))
                    {
                        assets.RemoveAt(i--);
                        break;
                    }
        }

        private static void RemovePickupHostsByContains(ref List<AssetHost> assets, params string[] names)
        {
            for (int i = 0; i < assets.Count; i++)
                foreach (string s in names)
                    if (assets[i].AssetName.Contains(s))
                    {
                        assets.RemoveAt(i--);
                        break;
                    }
        }

        private void VerifyPickupsBFBB(ref List<AssetHost> assets)
        {
            switch (LevelName)
            {
                case "hb01":
                    RemovePickupHostsByName(ref assets, "GREENSHINY_PICKUP_02", "GREENSHINY_PICKUP_03", "GREENSHINY_PICKUP_18", "GREENSHINY_PICKUP_20", "YELLOWSHINY_PICKUP_21");
                    RemovePickupHostsByContains(ref assets, "GS_MRKRABS_PICKUP", "GS_PATRICK_PICKUP");
                    break;
                case "hb02":
                    for (int i = 0; i < assets.Count; i++)
                        if (assets[i].AssetName.Contains("RED"))
                        {
                            int shinyNum = Convert.ToInt32(assets[i].AssetName.Split('_')[2]);
                            if (shinyNum >= 32 && shinyNum <= 47 && shinyNum != 42)
                            {
                                assets.RemoveAt(i);
                                i--;
                            }
                        }
                    break;
                case "bb01":
                    RemovePickupHostsByName(ref assets, "SHINY_RED_018", "SHINY_RED_019");
                    break;
                case "gl01":
                    RemovePickupHostsByName(ref assets, "SHINY_YELLOW_004");
                    uint goldenSpatulaId = BKDRHash.Calculate("GOLDENSPATULA_04");
                    var existingSpatula = assets.FirstOrDefault(p => p.AssetID == goldenSpatulaId);
                    if (existingSpatula != null && TryGetPickupPosition(existingSpatula, out var existingPos))
                    {
                        SetPickupPosition(existingSpatula, new Vector3(existingPos.X, existingPos.Y + 2f, existingPos.Z));
                    }
                    else if (assetRepository.Contains(goldenSpatulaId))
                    {
                        var spatulaHost = GetAssetHost(goldenSpatulaId);
                        if (IsSupportedPickupHost(spatulaHost) && TryGetPickupPosition(spatulaHost, out var pos))
                        {
                            SetPickupPosition(spatulaHost, new Vector3(pos.X, pos.Y + 2f, pos.Z));
                            CommitAssetHost(spatulaHost);
                        }
                    }
                    break;
                case "gl03":
                    if (TryGetHost(0x0B48E8ACu, out var dynaHost) &&
                        MutateHost<EvilBaseAsset, LegacyBaseAsset>(
                            dynaHost,
                            evil => evil.Links.Clear(),
                            legacy => legacy.Links = []))
                    {
                        var targetEntry = assets.FirstOrDefault(p => p.AssetID == 0xF70F6FEEu);
                        if (targetEntry != null)
                        {
                            EnableAndShowPickup(targetEntry);
                        }
                        else if (assetRepository.Contains(0xF70F6FEEu))
                        {
                            var targetHost = GetAssetHost(0xF70F6FEEu);
                            if (IsSupportedPickupHost(targetHost))
                            {
                                EnableAndShowPickup(targetHost);
                                CommitAssetHost(targetHost);
                            }
                        }
                    }
                    break;
                case "sm02":
                    RemovePickupHostsByName(ref assets, "PU_SHINY_RED", "PU_SHINY_GREEN", "PU_SHINY_YELLOW", "PU_SHINY_BLUE", "PU_SHINY_PURPLE");
                    break;
                case "jf01":
                case "bc01":
                case "rb03":
                case "sm01":
                    for (int i = 0; i < assets.Count; i++)
                    {
                        if (HasBfbbMountLink(assets[i]))
                        {
                            assets.RemoveAt(i);
                            i--;
                        }
                    }
                    break;
            }
        }

        private void VerifyPickupsMovie(ref List<AssetHost> assets)
        {
            switch (LevelName)
            {
                case "am04":
                case "b101":
                case "b201":
                case "b301":
                case "b401":
                case "bb01":
                case "de02":
                case "fb01":
                case "fb02":
                case "fb03":
                case "gg02":
                case "pt02":
                case "pt03":
                case "sc02":
                case "tr01":
                case "tt02":
                    for (int i = 0; i < assets.Count; i++)
                        if (TryGetPickupHash(assets[i], out var pickupHash) && pickupHash == 0x60F808B7u)
                            assets.RemoveAt(i--);
                    break;
            }
        }

        private void VerifyPickupsScooby(ref List<AssetHost> assets, bool skipSprings)
        {
            switch (LevelName)
            {
                case "e002":
                    RemovePickupHostsByContains(ref assets, "SLIPPERS");
                    RemovePickupHostsByContains(ref assets, "LAMPSHADE");
                    break;
                case "f010" when skipSprings:
                    RemovePickupHostsByContains(ref assets, "SPRINGS");
                    break;
                case "g009":
                    RemovePickupHostsByContains(ref assets, "FLOAT");
                    break;
                case "o008":
                    RemovePickupHostsByContains(ref assets, "BOOTS");
                    break;
                case "w028":
                    RemovePickupHostsByContains(ref assets, "GUMMACHINE");
                    break;
            }
            if (DontRandomizeKeys.Contains(LevelName))
                assets.RemoveAll(entry => TryGetPickupHash(entry, out var pickupHash) && pickupHash == 0x6F24CBD8u); // keys
        }

        private bool ShuffleCameras()
        {
            var cameras = GetEvilHopHostsByType<CameraAsset>(AssetType.Camera)
                .Where(c => c.Host.AssetName != "STARTCAM")
                .ToList();

            if (cameras.Count == 0)
                return false;

            HashSet<uint> excludedCameraIds = null;
            foreach (var host in assetRepository.Hosts)
            {
                if (host.AssetKind.DynamicKind is DynamicKind.BusStop or DynamicKind.Taxi)
                {
                    excludedCameraIds ??= new HashSet<uint>();
                    foreach (uint referencedId in host.GetHierarchy())
                        excludedCameraIds.Add(referencedId);
                }
            }

            if (excludedCameraIds != null)
                cameras.RemoveAll(c => excludedCameraIds.Contains(c.Host.AssetID));

            var positions = cameras.Select(c => c.Asset.Position).ToList();
            var angles = cameras.Select(c => new Vector3[]
            {
                c.Asset.Forward,
                c.Asset.Up,
                c.Asset.Left,
                c.Asset.ViewOffset
            }).ToList();

            foreach (var (_, cam) in cameras)
            {
                int value1 = random.Next(0, positions.Count);
                int value2 = random.Next(0, angles.Count);

                cam.Position = positions[value1];
                cam.Forward = angles[value2][0];
                cam.Up = angles[value2][1];
                cam.Left = angles[value2][2];
                cam.ViewOffset = angles[value2][3];

                positions.RemoveAt(value1);
                angles.RemoveAt(value2);
            }

            CommitAssetHosts(cameras.Select(c => c.Host));
            return true;
        }

        private bool ShuffleRingScales(RandomizerSettings settings)
        {
            var rings = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Ring))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is RingDynamicAsset)
                .Select(h => (Host: h, Ring: (RingDynamicAsset)h.EvilHopAsset))
                .ToList();

            bool result = rings.Count != 0;
            var committed = new List<AssetHost>(rings.Count);

            while (rings.Count > 0)
            {
                int index = random.Next(0, rings.Count);
                float scale = NextRandomFloat(settings.ringScaleMin, settings.ringScaleMax);

                rings[index].Ring.Physical.Scale *= scale;
                rings[index].Ring.Physical.Radius *= 2 * scale;

                committed.Add(rings[index].Host);
                rings.RemoveAt(index);
            }

            CommitAssetHosts(committed);
            return result;
        }

        private bool ShuffleBusStops()
        {
            var busStops = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.BusStop))
                .Where(h => h.IsEvilHopBacked && h.EvilHopAsset is BusStopDynamicAsset)
                .Select(h => (Host: h, BusStop: (BusStopDynamicAsset)h.EvilHopAsset))
                .ToList();

            bool result = false;
            foreach (var (_, busStop) in busStops)
            {
                busStop.Physical.Character = (uint)random.Next(0, 2);
                result = true;
            }

            CommitAssetHosts(busStops.Select(b => b.Host));

            if (LevelName == "hb01")
            {
                for (int i = 1; i < 4; i++)
                {
                    SetTaskDynasForVil("BUBBLEBUDDY_NPC_0" + i.ToString());
                    SetTaskDynasForVil("MRKRABS_NPC_0" + i.ToString());
                    SetTaskDynasForVil("PLANKTON_NPC_0" + i.ToString());
                }
                SetTaskDynasForVil("PATRICK_NPC_01");
            }
            else if (LevelName == "db04")
                SetTaskDynasForVil("NPC_SQUIDWARD");
            else if (LevelName == "db06")
                SetTaskDynasForVil("NPC_PATRICK");

            return result;
        }

        /// <summary>
        /// Shuffles TSSM/Incredibles supply crate DYNA types. Uses EvilHop 0.9.0's typed
        /// <see cref="EnemySBSupplyCrateDynamicAsset"/> on TSSM and falls back cleanly to the
        /// transitional legacy <see cref="DynaEnemySupplyCrate"/> via <see cref="AssetHost"/> on Incredibles
        /// (where EvilHop 0.9.0 leaves Enemy:SB:SupplyCrate Untyped).
        /// </summary>
        private bool ShuffleBoxDynaTypes(List<EnemySupplyCrateType> chooseFrom, List<EnemySupplyCrateType> setTo)
        {
            if (setTo.Count == 0)
                return false;

            var crateHosts = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBSupplyCrate))
                .Where(h => TryGetSupplyCrateType(h, out var crateType) && chooseFrom.Contains(crateType))
                .ToList();

            var committed = new List<AssetHost>();
            foreach (var host in crateHosts)
            {
                int index = random.Next(0, setTo.Count);
                var nextType = setTo[index];

                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
                {
                    evilCrate.Physical.ModelId = new AssetId((uint)nextType);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate))
                {
                    legacyCrate.CrateType = nextType;
                    committed.Add(host);
                }

                ImportCrateType(nextType, false);
            }

            CommitAssetHosts(committed);
            return crateHosts.Count != 0;
        }

        private static bool TryGetSupplyCrateType(AssetHost host, out EnemySupplyCrateType crateType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBSupplyCrateDynamicAsset evilCrate))
            {
                crateType = (EnemySupplyCrateType)evilCrate.Physical.ModelId.Value;
                return true;
            }

            if (host.TryGetLegacyAsset(out DynaEnemySupplyCrate legacyCrate))
            {
                crateType = legacyCrate.CrateType;
                return true;
            }

            crateType = default;
            return false;
        }

        /// <summary>
        /// Shuffles TSSM/Incredibles standard enemy DYNA types. Uses EvilHop 0.9.0's typed
        /// <see cref="EnemySBStandardDynamicAsset"/> on TSSM and falls back cleanly to the
        /// transitional legacy <see cref="DynaEnemyStandard"/> via <see cref="AssetHost"/> on Incredibles
        /// (where EvilHop 0.9.0 leaves Enemy:SB:Standard Untyped).
        /// </summary>
        private bool ShuffleEnemyDynaTypes(List<EnemyStandardType> chooseFrom, List<EnemyStandardType> setTo, bool veryRandom)
        {
            if (setTo.Count == 0)
                return false;

            var enemyHosts = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.EnemySBStandard))
                .Where(h => TryGetStandardEnemyType(h, out var enemyType) && chooseFrom.Contains(enemyType))
                .ToList();

            var altSetTo = enemyHosts
                .Select(h => TryGetStandardEnemyType(h, out var enemyType) ? enemyType : default)
                .ToList();

            var committed = new List<AssetHost>();
            foreach (var host in enemyHosts)
            {
                EnemyStandardType nextType;
                if (veryRandom)
                {
                    int index = random.Next(0, setTo.Count);
                    nextType = setTo[index];

                    if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
                    {
                        evilEnemy.Physical.ModelId = new AssetId((uint)nextType);
                        evilEnemy.Physical.EnemyFlags = 12;
                        evilEnemy.Physical.Unknown1 = 0;
                        evilEnemy.Physical.Unknown2 = 0;
                        evilEnemy.Physical.Unknown3 = 0;
                        evilEnemy.Physical.Unknown4 = 0;
                        committed.Add(host);
                    }
                    else if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
                    {
                        legacyEnemy.EnemyType = nextType;
                        legacyEnemy.EnemyFlags.FlagValueInt = 12;
                        legacyEnemy.Unknown5C = 0;
                        legacyEnemy.Unknown60 = 0;
                        legacyEnemy.Unknown64 = 0;
                        legacyEnemy.Unknown68 = 0;
                        committed.Add(host);
                    }
                }
                else
                {
                    int index = random.Next(0, altSetTo.Count);
                    nextType = altSetTo[index];
                    altSetTo.RemoveAt(index);

                    if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
                    {
                        evilEnemy.Physical.ModelId = new AssetId((uint)nextType);
                        committed.Add(host);
                    }
                    else if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
                    {
                        legacyEnemy.EnemyType = nextType;
                        committed.Add(host);
                    }
                }

                ImportDynaEnemyTypes(nextType, false);
            }

            CommitAssetHosts(committed);
            return enemyHosts.Count != 0;
        }

        private static bool TryGetStandardEnemyType(AssetHost host, out EnemyStandardType enemyType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EnemySBStandardDynamicAsset evilEnemy))
            {
                enemyType = (EnemyStandardType)evilEnemy.Physical.ModelId.Value;
                return true;
            }

            if (host.TryGetLegacyAsset(out DynaEnemyStandard legacyEnemy))
            {
                enemyType = legacyEnemy.EnemyType;
                return true;
            }

            enemyType = default;
            return false;
        }

        private bool ShuffleCombatArenas(int combatMin, int combatMax)
        {
            switch (LevelName)
            {
                case "am01":
                case "am02":
                case "am03":
                    short count1 = (short)random.Next(combatMin, combatMax + 1);
                    short count2 = (short)random.Next(combatMin, combatMax + 1);
                    short count3 = (short)random.Next(combatMin, combatMax + 1);
                    SetCounterInitialValue("WAVE_1_COUNTER_01", count1);
                    SetCounterInitialValue("WAVE_1_DONE_COUNTER_01", count1);
                    SetCounterInitialValue("WAVE_2_COUNTER_01", count2);
                    SetCounterInitialValue("WAVE_2_DONE_COUNTER_01", count2);
                    SetCounterInitialValue("WAVE_3_COUNTER_01", count3);
                    SetCounterInitialValue("WAVE_3_DONE_COUNTER_01", count3);
                    return true;
            }
            return false;
        }

        private void SetCounterInitialValue(string counterName, short value)
        {
            uint id = BKDRHash.Calculate(counterName);
            if (!TryGetEvilHopHost(id, out var host, out CounterAsset counter))
                throw new KeyNotFoundException($"Counter asset '{counterName}' [{id:X8}] not present in archive.");

            counter.InitialValue = value;
            CommitAssetHost(host);
        }

        private bool RandomizeBoulderSettings(RandomizerSettings settings)
        {
            float min = settings.boulderMin;
            float max = settings.boulderMax;

            var committed = new List<AssetHost>();
            foreach (var host in GetHostsByType(AssetType.Boulder))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out BoulderAsset boul))
                {
                    boul.Gravity *= NextRandomFloat(min, max);
                    boul.Mass *= NextRandomFloat(min, max);
                    boul.Bounce *= NextRandomFloat(min, max);
                    boul.Friction *= NextRandomFloat(min, max);
                    boul.StaticFriction *= NextRandomFloat(min, max);
                    boul.MaxVelocity *= NextRandomFloat(min, max);
                    boul.MaxAngularVelocity *= NextRandomFloat(min, max);
                    boul.Stickiness *= NextRandomFloat(min, max);
                    boul.BounceDamping *= NextRandomFloat(min, max);
                    boul.KillTimer *= NextRandomFloat(min, max);
                    boul.InnerRadius *= NextRandomFloat(min, max);
                    boul.OuterRadius *= NextRandomFloat(min, max);
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetBOUL legacyBoul))
                {
                    legacyBoul.Gravity *= NextRandomFloat(min, max);
                    legacyBoul.Mass *= NextRandomFloat(min, max);
                    legacyBoul.BounceFactor *= NextRandomFloat(min, max);
                    legacyBoul.Friction *= NextRandomFloat(min, max);
                    legacyBoul.StartFriction *= NextRandomFloat(min, max);
                    legacyBoul.MaxLinearVelocity *= NextRandomFloat(min, max);
                    legacyBoul.MaxAngularVelocity *= NextRandomFloat(min, max);
                    legacyBoul.Stickiness *= NextRandomFloat(min, max);
                    legacyBoul.BounceDamp *= NextRandomFloat(min, max);
                    legacyBoul.KillTimer *= NextRandomFloat(min, max);
                    legacyBoul.InnerRadius *= NextRandomFloat(min, max);
                    legacyBoul.OuterRadius *= NextRandomFloat(min, max);
                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        private bool RandomizeMovePointRadius(RandomizerSettings settings)
        {
            float min = settings.mvptMin;
            float max = settings.mvptMax;

            var movePoints = GetEvilHopHostsByType<MovePointAsset>(AssetType.MovePoint);

            foreach (var (host, mvpt) in movePoints)
            {
                if (mvpt.ArenaRadius != -1)
                    mvpt.ArenaRadius *= NextRandomFloat(min, max);
                if (host.Game != GameVersion.N100F)
                {
                    if (mvpt.ZoneRadius != -1)
                        mvpt.ZoneRadius *= NextRandomFloat(min, max);
                    if (mvpt.Delay != -1)
                        mvpt.Delay *= NextRandomFloat(min, max);
                }
            }

            CommitAssetHosts(movePoints.Select(m => m.Host));
            return movePoints.Count != 0;
        }

        public List<(AssetHost Host, PortalAsset Portal)> ValidWarpHosts(List<string> toSkip) =>
            GetEvilHopHostsByType<PortalAsset>(AssetType.Portal)
                .Where(p => !IsWarpToSameLevel(LevelName, p.Asset.SceneId) &&
                            !PortInToSkip(Game, LevelName, p.Host.AssetName, p.Asset.SceneId, toSkip))
                .ToList();

        public List<string> GetWarpNames(List<string> toSkip) =>
            ValidWarpHosts(toSkip).Select(p => p.Portal.SceneId).ToList();

        public bool SetWarpNames(List<string> toSkip, ref List<string> warpNames, ref List<(string, string, string)> warpRandomizerOutput, HashSet<string> unique, ref Dictionary<string, List<string>> markerNames)
        {
            var warpsRandomizer = ValidWarpHosts(toSkip);
            var modifiedHosts = new List<AssetHost>(warpsRandomizer.Count);

            foreach (var (host, port) in warpsRandomizer)
            {
                if (ShouldFillWithUnique(warpNames))
                    warpNames.AddRange(unique.OrderBy(x => x));

                var localWarpNames = warpNames.Where(name => !IsWarpToSameLevel(LevelName, name)).ToList();
                if (localWarpNames.Count == 0)
                    continue;

                int index = random.Next(0, localWarpNames.Count);

                warpRandomizerOutput.Add((LevelName.ToUpper(), port.SceneId.ToUpper(), localWarpNames[index].ToUpper()));

                port.SceneId = localWarpNames[index];
                port.Angle = NextRandomFloat(0f, 360f);
                port.MarkerId = default;

                if (markerNames.TryGetValue(port.SceneId.ToLower(), out var localMarkerNames))
                {
                    if (localMarkerNames.Count == 0 && Game == GameVersion.N100F)
                        localMarkerNames.AddRange(GetMarkerNamesScooby(localWarpNames[index]));

                    if (localMarkerNames.Count > 0)
                    {
                        var mrkrIndex = random.Next(0, localMarkerNames.Count);
                        port.MarkerId = new AssetId(BKDRHash.Calculate(localMarkerNames[mrkrIndex]));
                        localMarkerNames.RemoveAt(mrkrIndex);
                    }
                }

                warpNames.Remove(localWarpNames[index]);
                modifiedHosts.Add(host);
            }

            CommitAssetHosts(modifiedHosts);

            if (Game == GameVersion.N100F && LevelName == "w026")
            {
                RemoveAsset(new AssetID("BLOCKER_SO"));
                RemoveAsset(new AssetID("GUM_COND"));
            }

            return modifiedHosts.Count != 0;
        }

        public bool MultiplyLODT(float value)
        {
            var lodTables = GetHostsByType(AssetType.LODTable);
            var committed = new List<AssetHost>();

            foreach (var host in lodTables)
            {
                if (host.AssetFileName == "lodt_doubled")
                    continue;

                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out LODTableAsset lodt))
                {
                    host.AssetFileName = "lodt_doubled";

                    foreach (var entry in lodt.Entries)
                    {
                        entry.NoRenderDistance *= value;
                        entry.Lod1Distance *= value;
                        entry.Lod2Distance *= value;
                        entry.Lod3Distance *= value;
                    }

                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out AssetLODT legacyLodt))
                {
                    host.AssetFileName = "lodt_doubled";

                    foreach (var entry in legacyLodt.Entries)
                    {
                        entry.MaxDistance *= value;
                        entry.LOD1_MinDistance *= value;
                        entry.LOD2_MinDistance *= value;
                        entry.LOD3_MinDistance *= value;
                    }

                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return committed.Count > 0;
        }

        #region Wave 1 Passes (Entity, Platform, Scale, Color, Visibility, UI)

        private bool ShufflePlatSpeeds(RandomizerSettings settings)
        {
            if (Game == GameVersion.N100F && scoobySkipPlats.Contains(LevelName))
                return false;

            float minMultiSpeed = settings.speedMin;
            float maxMultiSpeed = settings.speedMax;
            float minMultiTime = settings.speedMax == 0 ? 0 : 1f / settings.speedMax;
            float maxMultiTime = settings.speedMin == 0 ? 0 : 1f / settings.speedMin;

            var hosts = GetHostsByTypes(AssetType.Platform, AssetType.Pendulum);
            return MutateHosts<EvilAsset>(
                hosts,
                (_, evilAsset) =>
                {
                    if (evilAsset is PlatformAsset plat)
                    {
                        MutateEvilMotion(plat.Motion, minMultiSpeed, maxMultiSpeed, minMultiTime, maxMultiTime);
                        return true;
                    }

                    if (evilAsset is PendulumAsset pend)
                    {
                        MutateEvilMotion(pend.Motion, minMultiSpeed, maxMultiSpeed, minMultiTime, maxMultiTime);
                        return true;
                    }

                    return false;
                });
        }

        private void MutateEvilMotion(EvilHop.Assets.Motion motion, float minMultiSpeed, float maxMultiSpeed, float minMultiTime, float maxMultiTime)
        {
            switch (motion)
            {
                case PlatformMotion.ConveyorBelt conveyor:
                    conveyor.Speed *= NextRandomFloat(minMultiSpeed, maxMultiSpeed);
                    break;
                case PlatformMotion.Falling falling:
                    falling.Speed *= NextRandomFloat(minMultiSpeed, maxMultiSpeed);
                    break;
                case PlatformMotion.Breakaway breakaway:
                    breakaway.BreakDelay *= NextRandomFloat(minMultiTime, maxMultiTime);
                    breakaway.ResetDelay *= NextRandomFloat(minMultiTime, maxMultiTime);
                    break;
                case PlatformMotion.TeeterTotter teeterTotter:
                    teeterTotter.InverseMass *= NextRandomFloat(minMultiSpeed, maxMultiSpeed);
                    break;
                case EntityMotion.MovePoint movePoint:
                    movePoint.Speed *= NextRandomFloat(minMultiSpeed, maxMultiSpeed);
                    break;
                case EntityMotion.Mechanism mechanism:
                    mechanism.PostReturnDelay *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.ReturnDelay *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.RotateAccelTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.RotateDecelTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.RotateTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.SlideAccelTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.SlideDecelTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    mechanism.SlideTime *= NextRandomFloat(minMultiTime, maxMultiTime);
                    break;
                case EntityMotion.Pendulum pendulum:
                    pendulum.Length *= NextRandomFloat(minMultiTime, maxMultiTime);
                    pendulum.Period *= NextRandomFloat(minMultiTime, maxMultiTime);
                    pendulum.Phase *= NextRandomFloat(minMultiTime, maxMultiTime);
                    pendulum.Range *= NextRandomFloat(minMultiTime, maxMultiTime);
                    break;
            }
        }

        private bool ShuffleScales(RandomizerSettings settings)
        {
            var types = new[]
            {
                AssetType.Boulder,
                AssetType.Button,
                AssetType.DestructibleObject,
                AssetType.Platform,
                AssetType.SimpleObject
            };

            var hosts = GetHostsWhere(h =>
                Array.IndexOf(types, h.AssetType) >= 0 &&
                !h.AssetName.Contains("track", StringComparison.OrdinalIgnoreCase));

            var committed = new List<AssetHost>();
            foreach (var host in hosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    if (evilEntity.Links.Any(l =>
                        l.DestinationEvent == (short)BFBBEvent.SetSkyDome &&
                        l.DestinationAssetId.Value == host.AssetID))
                    {
                        continue;
                    }

                    float scale = NextRandomFloat(settings.scaleMin, settings.scaleMax);
                    evilEntity.Scale *= scale;

                    if (evilEntity is PlatformAsset plat && plat.Motion is PlatformMotion.Springboard springboard)
                    {
                        var heights = springboard.JumpHeights;
                        if (heights != null && heights.Length == 3)
                        {
                            springboard.JumpHeights = [heights[0] * scale, heights[1] * scale, heights[2] * scale];
                        }
                        springboard.BounceHeight *= scale;
                    }

                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
                {
                    bool isSkydome = false;
                    foreach (var l in legacyEntity.Links)
                    {
                        if (l.EventSendBFBB == BFBBEvent.SetSkyDome && l.TargetAsset.Equals(legacyEntity.assetID))
                        {
                            isSkydome = true;
                            break;
                        }
                    }

                    if (isSkydome)
                        continue;

                    float scale = NextRandomFloat(settings.scaleMin, settings.scaleMax);
                    legacyEntity.ScaleX *= scale;
                    legacyEntity.ScaleY *= scale;
                    legacyEntity.ScaleZ *= scale;

                    if (legacyEntity is AssetPLAT plat && plat.PlatformSpecific is PlatSpecific_Springboard springboard)
                    {
                        springboard.Height1 *= scale;
                        springboard.Height2 *= scale;
                        springboard.Height3 *= scale;
                        springboard.HeightBubbleBounce *= scale;
                    }

                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return hosts.Count != 0;
        }

        private bool ShuffleFloatingBlocks()
        {
            switch (LevelName)
            {
                case "fb01":
                case "fb02":
                case "fb03":
                {
                    uint fbPlatformHash = BKDRHash.Calculate("fb_platform");
                    var platforms = GetHostsByType(AssetType.Platform);

                    for (int i = 0; i < platforms.Count; i++)
                    {
                        var host = platforms[i];
                        bool exclude =
                            host.AssetName.Contains("dizzy", StringComparison.OrdinalIgnoreCase) ||
                            (LevelName == "fb03" && (host.AssetName.Equals("SPRING_SPRING_06") || host.AssetName.Equals("SPRING_DRIVE_MECH_06")));

                        if (!exclude && host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PlatformAsset evilPlat))
                        {
                            exclude = evilPlat.Physical.ModelId.Value == fbPlatformHash ||
                                      evilPlat.Links.Any(l => l.DestinationEvent == (short)TSSMEvent.Drivenby);
                        }

                        if (exclude)
                            platforms.RemoveAt(i--);
                    }

                    var positions = new List<Vector3>(platforms.Count);
                    foreach (var host in platforms)
                    {
                        if (TryGetEntityPosition(host, out var pos))
                            positions.Add(pos);
                    }

                    var drivenByPlatform = platforms.Count > 0 ? BuildDrivenByEntityIndex() : null;

                    foreach (var host in platforms)
                    {
                        int value = random.Next(0, positions.Count);
                        TryGetEntityPosition(host, out var currentPos);
                        var delta = positions[value] - currentPos;

                        SetEntityPosition(host, positions[value]);
                        SetDeltaToDriven(host.AssetID, delta, drivenByPlatform);

                        positions.RemoveAt(value);
                    }

                    CommitAssetHosts(platforms);
                    return true;
                }
                default:
                    return false;
            }
        }

        private Dictionary<uint, List<AssetHost>> BuildDrivenByEntityIndex()
        {
            var drivenByPlatform = new Dictionary<uint, List<AssetHost>>();

            foreach (var existing in assetRepository.Hosts)
            {
                if (existing.IsEvilHopBacked && existing.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    foreach (var link in evilEntity.Links)
                    {
                        if (link.DestinationEvent == (short)TSSMEvent.Drivenby)
                            AddDrivenHost(drivenByPlatform, link.DestinationAssetId.Value, existing);
                    }
                }
                else if (existing.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity) && legacyEntity.Links != null)
                {
                    foreach (var link in legacyEntity.Links)
                    {
                        if (link.EventSendTSSM == TSSMEvent.Drivenby)
                            AddDrivenHost(drivenByPlatform, link.TargetAsset, existing);
                    }
                }
            }

            return drivenByPlatform;
        }

        private static void AddDrivenHost(
            Dictionary<uint, List<AssetHost>> drivenByPlatform,
            uint driverAssetId,
            AssetHost drivenHost)
        {
            if (!drivenByPlatform.TryGetValue(driverAssetId, out var drivenHosts))
            {
                drivenHosts = new List<AssetHost>(1);
                drivenByPlatform[driverAssetId] = drivenHosts;
            }

            if (drivenHosts.Count == 0 || !ReferenceEquals(drivenHosts[^1], drivenHost))
                drivenHosts.Add(drivenHost);
        }

        private void SetDeltaToDriven(uint assetID, Vector3 delta, Dictionary<uint, List<AssetHost>> drivenByPlatform)
        {
            if (drivenByPlatform == null || !drivenByPlatform.TryGetValue(assetID, out var drivenHosts))
                return;

            var committed = new List<AssetHost>(drivenHosts.Count);
            foreach (var existing in drivenHosts)
            {
                var current = assetRepository.TryGetHost(existing.AssetID, out var liveHost) ? liveHost : existing;
                var host = EnsurePreferredHost(current);
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
                {
                    evilEntity.Position += delta;
                    committed.Add(host);
                }
                else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
                {
                    legacyEntity.PositionX += delta.X;
                    legacyEntity.PositionY += delta.Y;
                    legacyEntity.PositionZ += delta.Z;
                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
        }

        private static bool TryGetEntityPosition(AssetHost host, out Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
            {
                position = evilEntity.Position;
                return true;
            }

            if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
            {
                position = new Vector3(legacyEntity.PositionX, legacyEntity.PositionY, legacyEntity.PositionZ);
                return true;
            }

            position = default;
            return false;
        }

        private static void SetEntityPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out EvilEntityAsset evilEntity))
            {
                evilEntity.Position = position;
            }
            else if (host.TryGetLegacyAsset(out LegacyEntityAsset legacyEntity))
            {
                legacyEntity.PositionX = position.X;
                legacyEntity.PositionY = position.Y;
                legacyEntity.PositionZ = position.Z;
            }
        }

        private bool ShufflePlaceableColors(bool brightColors, bool strongColors)
        {
            var allowed = new[]
            {
                AssetType.Boulder, AssetType.Button, AssetType.DestructibleObject, AssetType.Hangable,
                AssetType.NPC, AssetType.Pendulum, AssetType.Pickup, AssetType.Platform,
                AssetType.Player, AssetType.SimpleObject, AssetType.Villain
            };

            var hosts = GetHostsByTypes(allowed);
            return MutateHosts<EvilEntityAsset, LegacyEntityAsset>(
                hosts,
                (_, evilEntity) =>
                {
                    var color = GetRandomColorVector(brightColors, strongColors);
                    evilEntity.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, evilEntity.ColorMultiplier.A);
                    return true;
                },
                (_, legacyEntity) =>
                {
                    var color = GetRandomColorVector(brightColors, strongColors);
                    legacyEntity.ColorRed = color.X;
                    legacyEntity.ColorGreen = color.Y;
                    legacyEntity.ColorBlue = color.Z;
                    return true;
                });
        }

        private bool ShufflePlaceableDynaColors(bool brightColors, bool strongColors)
        {
            var hosts = GetHostsWhere(h => h.AssetKind.IsDynamic);
            return MutateHosts<DynamicAsset, DynaEnemy>(
                hosts,
                (_, evilDynamic) =>
                {
                    switch (evilDynamic)
                    {
                        case EnemySBDynamicAsset enemySb:
                        {
                            var color = GetRandomColorVector(brightColors, strongColors);
                            enemySb.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemySb.ColorMultiplier.A);
                            return true;
                        }
                        case EnemyIN2DynamicAsset enemyIn2:
                        {
                            var color = GetRandomColorVector(brightColors, strongColors);
                            enemyIn2.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemyIn2.ColorMultiplier.A);
                            return true;
                        }
                        case EnemyRATSDynamicAsset enemyRats:
                        {
                            var color = GetRandomColorVector(brightColors, strongColors);
                            enemyRats.ColorMultiplier = new Rgba(color.X, color.Y, color.Z, enemyRats.ColorMultiplier.A);
                            return true;
                        }
                        default:
                            return false;
                    }
                },
                (_, legacyEnemy) =>
                {
                    var color = GetRandomColorVector(brightColors, strongColors);
                    legacyEnemy.ColorRed = color.X;
                    legacyEnemy.ColorGreen = color.Y;
                    legacyEnemy.ColorBlue = color.Z;
                    return true;
                });
        }

        private bool MakeObjectsInvisible()
        {
            uint[] keepVisible =
            [
                BKDRHash.Calculate("fruit_throw.MINF"),
                BKDRHash.Calculate("fruit_freezy_bind.MINF"),
                BKDRHash.Calculate("trailer_hitch")
            ];

            var hosts = GetHostsByType(AssetType.SimpleObject);
            return MutateHosts<SimpleObjectAsset>(
                hosts,
                (_, simp) =>
                {
                    if (Array.IndexOf(keepVisible, simp.Physical.ModelId.Value) >= 0)
                        return false;

                    var c = simp.ColorMultiplier;
                    simp.ColorMultiplier = new Rgba(c.R, c.G, c.B, 0f);
                    simp.EntityFlags = EntityFlags.None;
                    return true;
                });
        }

        public bool WidescreenMenu()
        {
            uint[] scaledIds =
            [
                BKDRHash.Calculate("AAA MNU4 CAUSTICS SURFACE UI"),
                BKDRHash.Calculate("BLUE ALPHA 1 BAMBOO UI"),
                BKDRHash.Calculate("BLUE ALPHA 2 BAMBOO UI"),
                BKDRHash.Calculate("BLUE ALPHA 3 BAMBOO UI")
            ];

            foreach (var id in scaledIds)
            {
                var host = GetAssetHost(id);
                MutateHost<UIAsset>(
                    host,
                    ui => ui.Scale = new Vector3(ui.Scale.X * 4f / 3f, ui.Scale.Y, ui.Scale.Z));
            }

            uint[] widenedIds =
            [
                BKDRHash.Calculate("BLUE ALPHA 1 UI"),
                BKDRHash.Calculate("BLUE ALPHA 2 UI"),
                BKDRHash.Calculate("BLUE ALPHA 3 UI")
            ];

            foreach (var id in widenedIds)
            {
                var host = GetAssetHost(id);
                MutateHost<UIAsset>(
                    host,
                    ui =>
                    {
                        ui.Width = unchecked((ushort)(short)(ui.Width * 4f / 3f));
                        ui.Position = new Vector3(ui.Position.X - 107f, ui.Position.Y, ui.Position.Z);
                    });
            }

            return true;
        }

        #endregion

        #region Wave 2 Passes (Group, Position, Villain, Cutscene, Gate, Playlist, N100F)

        private void RemoveFromVolumes(HashSet<AssetId> assetIds)
        {
            if (assetIds == null || assetIds.Count == 0)
                return;

            var volumeGroups = GetHostsWhere(h =>
                h.AssetType == AssetType.Group &&
                h.AssetName.Contains("volume", StringComparison.OrdinalIgnoreCase));

            if (volumeGroups.Count == 0)
                return;

            MutateHosts<GroupAsset>(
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

        private void SetTaskDynasForVil(string vilAssetID) =>
            SetTaskDynasForVil(BKDRHash.Calculate(vilAssetID));

        private void SetTaskDynasForVil(uint vilAssetID)
        {
            MutateHostById<VillainAsset>(
                vilAssetID,
                vil => vil.TaskWidgetSecondId = vil.TaskWidgetPrimeId);
        }

        private bool OpenTeleportBoxes()
        {
            var teleportBoxes = GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Teleport));
            if (teleportBoxes.Count == 0)
                return false;

            var dispatcherHost = PlaceTemplateHost(AssetTemplate.Dispatcher, "IP_TELEBOX");
            MutateHost<DispatcherAsset>(
                dispatcherHost,
                dispatcher =>
                {
                    dispatcher.Links.Clear();
                    foreach (var box in teleportBoxes)
                    {
                        dispatcher.Links.Add(CreateEvilLink(
                            BFBBEvent.SceneBegin,
                            BFBBEvent.OpenTBox,
                            box.AssetID));
                    }
                });

            return true;
        }

        public bool RandomizePlayerOnSpawn()
        {
            var groupHost = PlaceTemplateHost(AssetTemplate.Group, "IP_RANDO_PLAYER_GRUP");
            uint spongebobId = BKDRHash.Calculate("SPONGEBOB");

            var timerIds = new List<uint>(3);
            for (int i = 0; i < 3; i++)
            {
                int characterIndex = i;
                var timerHost = PlaceTemplateHost(AssetTemplate.Timer, "IP_RANDO_PLAYER_TIMR");
                MutateHost<TimerAsset>(
                    timerHost,
                    timer =>
                    {
                        timer.Seconds = 0.1f;
                        timer.Links.Clear();
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.PlrSwitchCharacter,
                            spongebobId,
                            characterIndex));
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.Reset,
                            timerHost.AssetID));
                    });

                timerIds.Add(timerHost.AssetID);
            }

            MutateHost<GroupAsset>(
                groupHost,
                group =>
                {
                    group.GroupFlags = GroupAsset.EventMode.Random;
                    group.Links.Clear();
                    group.Links.Add(CreateEvilLink(
                        BFBBEvent.SceneBegin,
                        BFBBEvent.Run,
                        groupHost.AssetID));
                    group.Items.Clear();
                    foreach (var id in timerIds)
                        group.Items.Add(new AssetId(id));
                });

            return true;
        }

        private bool ShuffleVilTypes(List<NpcType_BFBB> chooseFrom, List<NpcType_BFBB> setTo, bool mixModels, bool veryRandom, bool enemies)
        {
            if (veryRandom && (LevelName == "sm01" || LevelName == "gl01" || LevelName == "bb01" || LevelName == "bb02"))
            {
                HashSet<NpcType_BFBB> uniqueSetTo = [.. setTo];

                while (uniqueSetTo.Count > 6)
                {
                    NpcType_BFBB randomRemove = setTo[random.Next(0, setTo.Count)];
                    setTo.RemoveAll(s => s == randomRemove);
                    uniqueSetTo.Remove(randomRemove);
                }
            }

            if (setTo.Count == 0)
                return false;

            var vilHosts = GetHostsByType(AssetType.Villain)
                .Where(h => TryGetVillainNpcType(h, out var npcType) && chooseFrom.Contains(npcType))
                .ToList();

            var vilTypes = vilHosts.Select(h => TryGetVillainNpcType(h, out var npcType) ? npcType : default).ToList();
            var models = vilHosts.Select(h => TryGetVillainModelId(h, out var modelId) ? modelId : 0u).ToList();

            foreach (var host in vilHosts)
            {
                if (TryGetVillainNpcType(host, out var currentType) &&
                    (currentType == NpcType_BFBB.robot_arf_bind || currentType == NpcType_BFBB.tubelet_bind))
                {
                    KillKids(host);
                }

                int vilTypesIndex = random.Next(0, vilTypes.Count);
                int modelIndex = mixModels ? random.Next(0, vilTypes.Count) : vilTypesIndex;

                var nextType = veryRandom ? setTo[random.Next(0, setTo.Count)] : vilTypes[vilTypesIndex];
                uint nextModelId = enemies && veryRandom
                    ? BKDRHash.Calculate(nextType == NpcType_BFBB.robot_sleepytime_bind
                        ? "robot_sleepy-time_bind.MINF"
                        : nextType + ".MINF")
                    : models[modelIndex];

                SetVillainTypeAndModel(host, nextType, nextModelId);

                vilTypes.RemoveAt(vilTypesIndex);
                models.RemoveAt(modelIndex);

                if (nextType == NpcType_BFBB.robot_arf_bind || nextType == NpcType_BFBB.tubelet_bind)
                    CreateKids(host);

                CommitAssetHost(host);
                ImportNpcFile(nextType);
            }

            return vilHosts.Count != 0;
        }

        private static bool TryGetVillainNpcType(AssetHost host, out NpcType_BFBB npcType)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                npcType = (NpcType_BFBB)vil.NpcModelId.Value;
                return true;
            }

            npcType = default;
            return false;
        }

        private static bool TryGetVillainModelId(AssetHost host, out uint modelId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                modelId = vil.Physical.ModelId.Value;
                return true;
            }

            modelId = 0;
            return false;
        }

        private static void SetVillainTypeAndModel(AssetHost host, NpcType_BFBB npcType, uint modelId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out VillainAsset vil))
            {
                vil.NpcModelId = new AssetId((uint)npcType);
                vil.Physical.ModelId = new AssetId(modelId);
            }
        }

        private void KillKids(AssetHost vilHost)
        {
            switch (LevelName)
            {
                case "bc01":
                case "bc03":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        RemoveAsset(new AssetID("ARFDOG_NPC_01"));
                        RemoveAsset(new AssetID("ARFDOG_NPC_010"));
                        RemoveAsset(new AssetID("ARFDOG_NPC_011"));
                    }
                    break;
                case "bc02":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        foreach (var name in new[] { "ARF_01_DOG_01", "ARF_01_DOG_02", "ARF_01_DOG_03", "ARF_01_DOG_04", "ARF_01_DOG_05" })
                            RemoveAsset(new AssetID(name));
                    }
                    break;
                case "kf01":
                    if (vilHost.AssetName == "ROBOT_ARF_NPC_01")
                    {
                        RemoveAsset(new AssetID("ROBOT_ARFDOG_NPC_011"));
                        RemoveAsset(new AssetID("ROBOT_ARFDOG_NPC_012"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_01")
                    {
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_011"));
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_012"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_02")
                    {
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_021"));
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_022"));
                    }
                    else if (vilHost.AssetName == "ROBOTTUBELET_NPC_03")
                    {
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_031"));
                        RemoveAsset(new AssetID("ROBOTTUBELETSLAVE_NPC_032"));
                    }
                    break;
                case "kf02":
                    if (vilHost.AssetName == "ARF_NPC_01")
                    {
                        RemoveAsset(new AssetID("ARF_NPC_1_DOG_1"));
                        RemoveAsset(new AssetID("ARF_NPC_1_DOG_2"));
                        RemoveAsset(new AssetID("ARF_NPC_1_DOG_3"));
                    }
                    else if (vilHost.AssetName == "ARF_NPC_02")
                    {
                        RemoveAsset(new AssetID("ARF_NPC_2_DOG_1"));
                        RemoveAsset(new AssetID("ARF_NPC_2_DOG_2"));
                        RemoveAsset(new AssetID("ARF_NPC_2_DOG_3"));
                    }
                    break;
                case "gy01":
                    if (vilHost.AssetName == "TUBE_MAST_NPC_01")
                    {
                        RemoveAsset(new AssetID("TUBE_SLAV1_NPC_01"));
                        RemoveAsset(new AssetID("TUBE_SLAV2_NPC_01"));
                    }
                    break;
                case "gy02":
                    if (vilHost.AssetName == "TUBETRIP_NPC_01")
                    {
                        RemoveAsset(new AssetID("TUBETRIP_NPC_01A"));
                        RemoveAsset(new AssetID("TUBETRIP_NPC_01B"));
                    }
                    break;
            }

            if (vilHost.IsEvilHopBacked && vilHost.TryGetEvilHopAsset(out VillainAsset vil))
            {
                for (int i = vil.Links.Count - 1; i >= 0; i--)
                {
                    if (vil.Links[i].DestinationEvent == (short)BFBBEvent.ConnectToChild)
                        vil.Links.RemoveAt(i);
                }
            }
        }

        private void CreateKids(AssetHost vilHost)
        {
            TryGetEntityPosition(vilHost, out var position);
            TryGetVillainNpcType(vilHost, out var npcType);

            var childIds = new List<uint>();
            if (npcType == NpcType_BFBB.robot_arf_bind)
            {
                for (int i = 0; i < 3; i++)
                {
                    var dog = PlaceTemplateHost(AssetTemplate.ArfDog, vilHost.AssetName + "_DOG" + i, position);
                    childIds.Add(dog.AssetID);
                }
            }
            else if (npcType == NpcType_BFBB.tubelet_bind)
            {
                for (int i = 0; i < 2; i++)
                {
                    var slave = PlaceTemplateHost(AssetTemplate.TubeletSlave, vilHost.AssetName + "_SLAVE" + i, position);
                    childIds.Add(slave.AssetID);
                }
            }

            if (vilHost.IsEvilHopBacked && vilHost.TryGetEvilHopAsset(out VillainAsset vil))
            {
                var newLinks = new List<EvilLink>(childIds.Count * 3 + vil.Links.Count);
                foreach (var childId in childIds)
                {
                    newLinks.Add(CreateEvilLink(BFBBEvent.SceneBegin, BFBBEvent.ConnectToChild, childId));
                    newLinks.Add(CreateEvilLink(BFBBEvent.NPCSetActiveOff, BFBBEvent.NPCSetActiveOff, childId));
                    newLinks.Add(CreateEvilLink(BFBBEvent.NPCSetActiveOn, BFBBEvent.NPCSetActiveOn, childId));
                }
                newLinks.AddRange(vil.Links);
                vil.Links.Clear();
                foreach (var link in newLinks)
                    vil.Links.Add(link);
            }
        }

        public HashSet<NpcType_BFBB> GetEnemyTypes()
        {
            var outSet = new HashSet<NpcType_BFBB>();
            foreach (var host in GetHostsByType(AssetType.Villain))
            {
                if (!TryGetVillainNpcType(host, out var npcType) || !importVilTypes.Contains(npcType))
                    continue;

                if (TryGetVillainModelId(host, out var modelId) && !ContainsAsset(modelId))
                    outSet.Add(npcType);
            }
            return outSet;
        }

        private bool DisableCutscenes()
        {
            switch (LevelName)
            {
                case "bb01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("GLOVE_INTRO_DISP"), false);
                    SetBaseAssetEnabled(BKDRHash.Calculate("GLOVE_INTRO_TRIG"), false);
                    return true;

                case "bb02":
                    SetBaseAssetEnabled(BKDRHash.Calculate("CHUCK_CINEMATIC_OFF_DISP"), false);
                    return true;

                case "bc01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("ARF_INTRO_TRIG_DISP"), false);
                    return true;

                case "gl01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("MONSOON_INTRO_TRIG"), false);
                    return true;

                case "gy01":
                    SetBaseAssetEnabled(BKDRHash.Calculate("SLICK_INTRO_TRIG_DISP'"), false);
                    return true;

                case "jf01":
                    RemoveFirstBfbbPreloadLink(BKDRHash.Calculate("JF01_FLYTHOUGH_WIDGET"));
                    SetBaseAssetEnabled(BKDRHash.Calculate("SWCINEMA_DISP_01"), true);
                    SetBaseAssetEnabled(BKDRHash.Calculate("HAMMERCINEMA_DISP_01"), true);
                    return true;

                case "jf03":
                    SetBaseAssetEnabled(BKDRHash.Calculate("TARTAR_CUTSCENE_OFF_DISP"), true);
                    return true;

                case "kf01":
                {
                    uint kf01csnm = BKDRHash.Calculate("TUBELET_CUTSCENE_MGR");
                    uint kf01fly = BKDRHash.Calculate("KF01_FLYTHOUGH_WIDGET");

                    List<EvilLink> csnmEvilLinks = null;
                    List<LegacyLink> csnmLegacyLinks = null;

                    if (TryGetHost(kf01csnm, out var csnmHost))
                    {
                        TryGetHostLinksAsEvil(csnmHost, out csnmEvilLinks);
                        TryGetHostLinksAsLegacy(csnmHost, out csnmLegacyLinks);
                    }

                    MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        kf01fly,
                        evilFly =>
                        {
                            if (csnmEvilLinks != null)
                            {
                                foreach (var link in csnmEvilLinks)
                                    evilFly.Links.Add(CloneEvilLink(link));
                            }

                            for (int i = 0; i < evilFly.Links.Count; i++)
                            {
                                if (evilFly.Links[i].SourceEvent == (short)BFBBEvent.Done)
                                    evilFly.Links[i].SourceEvent = (short)BFBBEvent.Stop;
                                else if (evilFly.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                                    evilFly.Links.RemoveAt(i--);
                            }
                        },
                        legacyFly =>
                        {
                            var flyLinks = legacyFly.Links.ToList();
                            if (csnmLegacyLinks != null)
                                flyLinks.AddRange(csnmLegacyLinks.Select(l => l.Clone()));

                            for (int i = 0; i < flyLinks.Count; i++)
                            {
                                if (flyLinks[i].EventReceiveBFBB == BFBBEvent.Done)
                                    flyLinks[i].EventReceiveBFBB = BFBBEvent.Stop;
                                else if (flyLinks[i].EventSendBFBB == BFBBEvent.Preload)
                                    flyLinks.RemoveAt(i--);
                            }

                            legacyFly.Links = flyLinks.ToArray();
                        });

                    return true;
                }

                case "rb01":
                    RemoveFirstBfbbPreloadLink(BKDRHash.Calculate("RB01_FLYTHOUGH_WIDGET"));
                    MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        BKDRHash.Calculate("SLEEPY_DESP_02"),
                        evil => evil.IsPersistent = false,
                        legacy => legacy.StateIsPersistent = false);
                    return true;
            }

            return false;
        }

        private void SetBaseAssetEnabled(uint assetId, bool enabled)
        {
            MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                assetId,
                evil => evil.IsEnabled = enabled,
                legacy => legacy.EnabledOnStart = enabled);
        }

        private void RemoveFirstBfbbPreloadLink(uint assetId)
        {
            MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                assetId,
                evil =>
                {
                    for (int i = 0; i < evil.Links.Count; i++)
                    {
                        if (evil.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                        {
                            evil.Links.RemoveAt(i);
                            break;
                        }
                    }
                },
                legacy =>
                {
                    var links = legacy.Links.ToList();
                    int idx = links.FindIndex(l => l.EventSendBFBB == BFBBEvent.Preload);
                    if (idx >= 0)
                    {
                        links.RemoveAt(idx);
                        legacy.Links = links.ToArray();
                    }
                });
        }

        private bool DisableCutscenesMovie()
        {
            switch (LevelName)
            {
                case "b101":
                {
                    uint frenchNarrId = BKDRHash.Calculate("FRENCH_NARR2PORTAL_SCRIPT");
                    MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                        BKDRHash.Calculate("AUTOSAVE_DONE_DISP"),
                        evil =>
                        {
                            if (evil.Links.Count > 0)
                            {
                                evil.Links[0].DestinationEvent = (short)TSSMEvent.Run;
                                evil.Links[0].DestinationAssetId = new AssetId(frenchNarrId);
                            }
                        },
                        legacy =>
                        {
                            var links = legacy.Links;
                            if (links.Length > 0)
                            {
                                links[0].EventSendTSSM = TSSMEvent.Run;
                                links[0].TargetAsset = "FRENCH_NARR2PORTAL_SCRIPT";
                                legacy.Links = links;
                            }
                        });

                    MutateHostById<ScriptAsset>(
                        BKDRHash.Calculate("BOSS_DEATH_HAVE_TOKEN_SCRIPT"),
                        script =>
                        {
                            if (script.Events.Count > 0)
                            {
                                script.Events[0].ParamEvent = (uint)TSSMEvent.Run;
                                script.Events[0].WidgetId = new AssetId(frenchNarrId);
                            }
                        });

                    uint frogFishId = BKDRHash.Calculate("FROG_FISH_NME");
                    MutateHostById<DispatcherAsset>(
                        BKDRHash.Calculate("CIN_PLAY_DISP"),
                        dpat =>
                        {
                            if (dpat.Links.Count > 0)
                            {
                                dpat.Links[0].DestinationEvent = (short)TSSMEvent.BossStageSet;
                                dpat.Links[0].DestinationAssetId = new AssetId(frogFishId);
                            }
                        });

                    return true;
                }

                case "b201":
                {
                    uint introDispId = BKDRHash.Calculate("INTRO_CINE_DISP_01");
                    if (ContainsAsset(introDispId))
                        RemoveAsset(introDispId);

                    MutateHostById<ScriptAsset>(
                        BKDRHash.Calculate("PRE_END_CUTSCENE_SCRIPT"),
                        script =>
                        {
                            if (script.Events.Count > 6)
                                script.Events[6].ParamEvent = (uint)TSSMEvent.Done;
                        });

                    return true;
                }
            }

            return false;
        }

        private bool ShufflePositionAssets(bool markers, bool pointers, bool teleBox)
        {
            var positionHosts = new List<AssetHost>();

            if (markers && Game == GameVersion.BFBB)
            {
                foreach (var name in GetMarkerNamesBfbb(LevelName))
                    positionHosts.Add(GetAssetHost(BKDRHash.Calculate(name)));
            }

            if (Game == GameVersion.BFBB && LevelName == "sm02")
            {
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_01"), 0.5f, positionHosts);
                OffsetMarkerY(BKDRHash.Calculate("CHECKPOINT_MK_02"), 0.5f, positionHosts);
            }

            if (pointers && Game.IsIncrediblesOrTssm())
            {
                foreach (var host in GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Pointer)))
                {
                    if (VerifyPointer(host))
                        positionHosts.Add(host);
                }
            }

            if (teleBox)
            {
                foreach (var teleHost in GetHostsByKind(AssetKind.FromDynamic(DynamicKind.Teleport)))
                {
                    if (TryGetTeleportMarkerId(teleHost, out var markerId))
                        positionHosts.Add(GetAssetHost(markerId));
                }
            }

            var positions = new List<Vector3>(positionHosts.Count);
            foreach (var host in positionHosts)
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                    positions.Add(pos);
            }

            foreach (var host in positionHosts)
            {
                int value = random.Next(0, positions.Count);
                SetPositionableHostPosition(host, positions[value]);
                positions.RemoveAt(value);
            }

            CommitAssetHosts(positionHosts);
            return positionHosts.Count != 0;
        }

        private void OffsetMarkerY(uint markerId, float deltaY, List<AssetHost> activeList)
        {
            var existing = activeList.FirstOrDefault(h => h.AssetID == markerId);
            if (existing != null)
            {
                if (TryGetPositionableHostPosition(existing, out var pos))
                    SetPositionableHostPosition(existing, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
            }
            else if (TryGetHost(markerId, out var host))
            {
                if (TryGetPositionableHostPosition(host, out var pos))
                {
                    SetPositionableHostPosition(host, new Vector3(pos.X, pos.Y + deltaY, pos.Z));
                    CommitAssetHost(host);
                }
            }
        }

        private static bool TryGetTeleportMarkerId(AssetHost host, out uint markerId)
        {
            if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out TeleportDynamicAsset tele))
            {
                markerId = tele.MarkerId.Value;
                return true;
            }

            markerId = 0;
            return false;
        }

        private static bool TryGetPositionableHostPosition(AssetHost host, out Vector3 position)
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

        private static void SetPositionableHostPosition(AssetHost host, Vector3 position)
        {
            if (host.IsEvilHopBacked)
            {
                if (host.TryGetEvilHopAsset(out MarkerAsset marker))
                {
                    marker.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out PointerDynamicAsset pointer))
                {
                    pointer.Position = position;
                    return;
                }
                if (host.TryGetEvilHopAsset(out EvilEntityAsset entity))
                {
                    entity.Position = position;
                    return;
                }
            }

            if (host.LegacyAsset is IPositionableAsset legacyPos)
            {
                legacyPos.PositionX = position.X;
                legacyPos.PositionY = position.Y;
                legacyPos.PositionZ = position.Z;
            }
        }

        private bool VerifyPointer(AssetHost pointer)
        {
            if (Game.IsIncrediblesOrTssm())
            {
                switch (LevelName)
                {
                    case "bb03":
                    case "jk01":
                        if (pointer.AssetName.Contains("RINGRACE_POINTER"))
                            return false;
                        break;
                    case "tt01":
                        if (pointer.AssetName.Contains("SONICGUITAR_POINTER"))
                            return false;
                        break;
                    case "pt03":
                        if (pointer.AssetName.Contains("GGTOKEN_POINTER"))
                            return false;
                        break;
                }
            }
            return true;
        }

        public bool FixTreedome()
        {
            if (LevelName != "hb01")
                return false;

            var spatulaHost = PlaceTemplateHost(AssetTemplate.Spatula, "SPATULA_EXTRA_FIX", new Vector3(8.774022f, 5.877692f, -23.492590f));
            MutateHost<PickupAsset>(
                spatulaHost,
                spatula =>
                {
                    spatula.Links.Clear();
                    spatula.Links.Add(CreateEvilLink(
                        BFBBEvent.Pickup,
                        BFBBEvent.Count2,
                        0x5F45B82Au));
                });

            MutateHostById<EvilBaseAsset, LegacyBaseAsset>(
                BKDRHash.Calculate("EXIT_TALKBOX_HB05"),
                talkbox => talkbox.Links.Clear(),
                legacyTalkbox => legacyTalkbox.Links = []);

            MutateHostById<TextAsset>(
                BKDRHash.Calculate("exit_hb05_text"),
                text => text.Text = "You have been forbidden from entering this level :3.");

            return true;
        }

        public bool KillFinalBossCutscenes()
        {
            switch (LevelName)
            {
                case "b302":
                {
                    uint dpatId = BKDRHash.Calculate("BOSS3_OPEN_DISP");
                    if (TryGetHost(dpatId, out var dpatHost) &&
                        dpatHost.TryGetEvilHopAsset<DispatcherAsset>(out _))
                    {
                        MutateHost<DispatcherAsset>(
                            dpatHost,
                            dpat => dpat.IsEnabled = false);

                        var timerHost = PlaceTemplateHost(AssetTemplate.Timer);
                        MutateHost<TimerAsset>(
                            timerHost,
                            t => t.Seconds = 1f);

                        uint bossId = BKDRHash.Calculate("BOSS_NPC");
                        if (TryGetHost(bossId, out var bossHost) &&
                            bossHost.TryGetEvilHopAsset<VillainAsset>(out _))
                        {
                            MutateHost<VillainAsset>(
                                bossHost,
                                vil =>
                                {
                                    foreach (var link in vil.Links)
                                    {
                                        if (link.DestinationEvent == (short)BFBBEvent.Preload)
                                        {
                                            link.DestinationAssetId = new AssetId(timerHost.AssetID);
                                            link.DestinationEvent = (short)BFBBEvent.Run;
                                        }
                                    }
                                });

                            uint transCutId = BKDRHash.Calculate("BOSS3_TRANSITION_CSNMANAGER");
                            if (TryGetHost(transCutId, out var cutHost) &&
                                TryGetHostLinksAsEvil(cutHost, out var evilCutLinks))
                            {
                                MutateHost<TimerAsset>(
                                    timerHost,
                                    timer =>
                                    {
                                        timer.Links.Clear();
                                        foreach (var link in evilCutLinks)
                                        {
                                            var remapped = CloneEvilLink(link);
                                            if (remapped.SourceEvent == (short)BFBBEvent.Play)
                                                remapped.SourceEvent = (short)BFBBEvent.Run;
                                            else if (remapped.SourceEvent == (short)BFBBEvent.Done)
                                                remapped.SourceEvent = (short)BFBBEvent.Expired;
                                            timer.Links.Add(remapped);
                                        }
                                    });
                            }
                        }

                        return true;
                    }
                    break;
                }

                case "b303":
                {
                    uint cutTimerId = BKDRHash.Calculate("CUTSCN_TIMER");
                    if (TryGetHost(cutTimerId, out var cutTimerHost) &&
                        cutTimerHost.TryGetEvilHopAsset<TimerAsset>(out _))
                    {
                        uint cutId = BKDRHash.Calculate("WIN_GAME_CTSNMANAGER");
                        if (TryGetHost(cutId, out var cutHost) &&
                            TryGetHostLinksAsEvil(cutHost, out var evilCutLinks))
                        {
                            MutateHost<TimerAsset>(
                                cutTimerHost,
                                timer =>
                                {
                                    foreach (var link in evilCutLinks)
                                        timer.Links.Add(CloneEvilLink(link));

                                    for (int i = 0; i < timer.Links.Count; i++)
                                    {
                                        if (timer.Links[i].DestinationEvent == (short)BFBBEvent.Preload)
                                            timer.Links.RemoveAt(i--);
                                        else if (timer.Links[i].SourceEvent == (short)BFBBEvent.Play)
                                            timer.Links[i].SourceEvent = (short)BFBBEvent.Run;
                                        else if (timer.Links[i].SourceEvent == (short)BFBBEvent.Done)
                                            timer.Links[i].SourceEvent = (short)BFBBEvent.Expired;
                                    }
                                });
                        }

                        return true;
                    }
                    break;
                }
            }

            return false;
        }

        private string MusicDispAssetName => "IP_RANDO_DISP";
        private string MusicGroupAssetName => "IP_RANDO_GROUP";

        public bool RandomizePlaylistLocal()
        {
            uint musicDispId = BKDRHash.Calculate("MUSIC_DISP");
            if (!ContainsAsset(musicDispId))
                return false;

            uint targetGroupId = BKDRHash.Calculate(MusicGroupAssetName + "_01");
            var targetingHosts = FindWhoTargetsHosts(musicDispId);

            MutateHosts<EvilBaseAsset, LegacyBaseAsset>(
                targetingHosts,
                (_, evilBase) =>
                {
                    bool changed = false;
                    foreach (var link in evilBase.Links)
                    {
                        if (link.DestinationEvent == (short)BFBBEvent.PlayMusic)
                        {
                            link.DestinationEvent = (short)BFBBEvent.Run;
                            link.DestinationAssetId = new AssetId(targetGroupId);
                            changed = true;
                        }
                    }
                    return changed;
                },
                (_, legacyBase) =>
                {
                    bool changed = false;
                    var links = legacyBase.Links;
                    foreach (var link in links)
                    {
                        if (link.EventSendBFBB == BFBBEvent.PlayMusic)
                        {
                            link.EventSendBFBB = BFBBEvent.Run;
                            link.TargetAsset = MusicGroupAssetName + "_01";
                            changed = true;
                        }
                    }
                    if (changed)
                        legacyBase.Links = links;
                    return changed;
                });

            return true;
        }

        public bool RandomizePlaylist()
        {
            if (ContainsAsset(BKDRHash.Calculate(MusicDispAssetName + "_01")) &&
                ContainsAsset(BKDRHash.Calculate(MusicGroupAssetName + "_01")))
            {
                return false;
            }

            var dpatHost = PlaceTemplateHost(AssetTemplate.Dispatcher, MusicDispAssetName);
            var groupHost = PlaceTemplateHost(AssetTemplate.Group, MusicGroupAssetName);

            var timerIds = new List<uint>();
            for (int i = 0; i < 17; i++)
            {
                if (i == 7 || i == 14)
                    continue;

                int trackIndex = i;
                var timerHost = PlaceTemplateHost(AssetTemplate.Timer, "IP_RANDO_TIMR");
                MutateHost<TimerAsset>(
                    timerHost,
                    timer =>
                    {
                        timer.Seconds = 0.1f;
                        timer.Links.Clear();
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.PlayMusic,
                            dpatHost.AssetID,
                            trackIndex));
                        timer.Links.Add(CreateEvilLink(
                            BFBBEvent.Expired,
                            BFBBEvent.Reset,
                            timerHost.AssetID));
                    });

                timerIds.Add(timerHost.AssetID);
            }

            MutateHost<GroupAsset>(
                groupHost,
                group =>
                {
                    group.GroupFlags = GroupAsset.EventMode.Random;
                    group.Links.Clear();
                    group.Links.Add(CreateEvilLink(
                        BFBBEvent.SceneBegin,
                        BFBBEvent.Run,
                        groupHost.AssetID));
                    group.Items.Clear();
                    foreach (var id in timerIds)
                        group.Items.Add(new AssetId(id));
                });

            return true;
        }

        private bool ShuffleSpatulaGates(bool shuffleSpatulaGates, RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (LevelName)
            {
                case "hb01":
                {
                    if (!shuffleSpatulaGates)
                        return false;

                    // Downtown
                    {
                        uint spatMechAssetID = BKDRHash.Calculate("SPATULA_BB_MECH_01");
                        MutateHostById<PlatformAsset>(
                            spatMechAssetID,
                            plat => plat.Position = new Vector3(87.315510f, plat.Position.Y, 10.411270f));

                        var platAssetIDs = new List<uint>();

                        uint numRightAssetID = BKDRHash.Calculate("NUMBER_5_BB_MECH_01");
                        if (TryGetHost(numRightAssetID, out var numRightHost))
                        {
                            MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Position = new Vector3(87.481760f, plat.Position.Y, 9.643267f));

                            var plat2Host = DuplicateHost(numRightHost);
                            MutateHost<PlatformAsset>(
                                plat2Host,
                                plat2 => plat2.Position = new Vector3(87.692600f, plat2.Position.Y, 8.692189f));

                            platAssetIDs.Add(numRightAssetID);
                            platAssetIDs.Add(plat2Host.AssetID);

                            MutateHost<PlatformAsset>(
                                numRightHost,
                                plat => plat.Links.Add(CreateEvilLink(
                                    BFBBEvent.Invisible,
                                    BFBBEvent.Invisible,
                                    plat2Host.AssetID,
                                    77f)));
                        }

                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_BB_COND_01"));
                        int i = 0;
                        foreach (uint u in platAssetIDs)
                            SetNumberPlats(value, i++, u);

                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_bb01_text"), "5", value.ToString());
                    }

                    // GL
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_GL_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_1_GL_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_gl01_text"), "10", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_GL_MECH_01"));
                    }
                    // H2
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_H2_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_H2_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_1_H2_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_hub2_text"), "15", value.ToString());
                    }
                    // RB
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_RB_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_RB_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_2_RB_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_rb01_text"), "25", value.ToString());
                    }
                    // SM
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_SM_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_3_SM_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_sm01_text"), "30", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_SM_MECH_01"));
                    }
                    // H3
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_H3_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_4_H3_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_hub3_text"), "40", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_H3_MECH_01"));
                    }
                    // KF
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_KF_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_5_KF_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_kf01_text"), "50", value.ToString());
                        RotatePlatformYaw180(BKDRHash.Calculate("NUMBER_0_KF_MECH_01"));
                    }
                    // GY
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);
                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_BOOTH_GY_COND_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_0_GY_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_6_GY_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("Spatula_exit_gy01_text"), "60", value.ToString());
                    }

                    needToAddNumbers = true;
                    break;
                }
                case "hb08":
                {
                    if (ContainsAssetWithType(AssetType.Conditional))
                    {
                        int value = random.Next(settings.spatReqMin, settings.spatReqMax + 1);

                        if (settings.spatReqChum != -1)
                            value = settings.spatReqChum;

                        SetCondEvaluationAmount(value - 1, BKDRHash.Calculate("TOLL_DOOR_CONDITIONAL_01"));
                        SetNumberPlats(value, 0, BKDRHash.Calculate("NUMBER_5_MECH_01"));
                        SetNumberPlats(value, 1, BKDRHash.Calculate("NUMBER_7_MECH_01"));
                        ReplaceInText(BKDRHash.Calculate("exit_b301_denial_text"), "75", value.ToString());
                        ReplaceInText(BKDRHash.Calculate("exit_b301_description_text"), "75", value.ToString());

                        if (value != 75)
                            needToAddNumbers = true;
                    }
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        private void RotatePlatformYaw180(uint assetId)
        {
            MutateHostById<PlatformAsset>(
                assetId,
                plat => plat.Angle = new Vector3(plat.Angle.X + MathF.PI, plat.Angle.Y, plat.Angle.Z));
        }

        private bool ShuffleShinyGates(RandomizerSettings settings, out bool needToAddNumbers)
        {
            needToAddNumbers = false;

            switch (LevelName)
            {
                case "bb01":
                case "bb02":
                {
                    int originalShinyAmount = 2100;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE" + (LevelName == "bb01" ? "D" : "") + "_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    break;
                }
                case "bc02":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_2_COND"), BKDRHash.Calculate("SHINYGATE_2_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_2_TALKBOX"), BKDRHash.Calculate("SHINYGATE_2_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x03A7AC42u, BKDRHash.Calculate("shinyobjectgate_patteeter_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "bc03":
                {
                    int originalShinyAmount = 2300;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_highpath_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "db01":
                {
                    for (int i = 1; i <= 3; i++)
                    {
                        List<uint> numberPlats = i switch
                        {
                            1 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                            2 => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_09"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_08"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_07"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_06")],
                            _ => [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_14"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_13"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_12"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_11")]
                        };

                        int originalShinyAmount = 1000;
                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_COND"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYGATE_" + i + "_TALKBOX"), BKDRHash.Calculate("SHINYGATE_" + i + "_FORCE_TALKBOX")],
                            numberPlats,
                            [BKDRHash.Calculate("shinyobjectgate_path_text_" + i), (uint)(0x03A7AC40 + i)]);
                    }
                    needToAddNumbers = true;
                    break;
                }
                case "db02":
                {
                    int originalShinyAmount = 2800;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_force_text"), BKDRHash.Calculate("shinyobjectgate_1_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl01":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CASTLE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CASTLE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_castle_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gl03":
                {
                    int originalShinyAmount = 2200;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_1_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX"), BKDRHash.Calculate("SHINYGATE_1_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_bungee_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy01":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_CHEST_COND"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_CHEST_TALKBOX"), BKDRHash.Calculate("SHINYGATE_CHEST_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_chest_text"), BKDRHash.Calculate("shinyobjectgate_notenough_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "gy02":
                {
                    int originalShinyAmount = 2700;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_COND_1"), BKDRHash.Calculate("SHINYGATE_FORCE_COND")],
                        [BKDRHash.Calculate("SHINYGATE_BUNGEE_TALKBOX"), BKDRHash.Calculate("SHINYGATE_BUNGEE_FORCE_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [0x230ED0EDu, BKDRHash.Calculate("shinyobjectgate_bungee_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "hb01":
                {
                    int originalShinyAmount = 40000;
                    int shinyAmount = (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax));
                    SetGate(originalShinyAmount, shinyAmount,
                        [BKDRHash.Calculate("THEATER_CONDIT_01")],
                        [BKDRHash.Calculate("BOGUY_TALKBOX_01")],
                        [BKDRHash.Calculate("THEATRE_MECH_06"), BKDRHash.Calculate("THEATRE_MECH_05"), BKDRHash.Calculate("THEATRE_MECH_04"), BKDRHash.Calculate("THEATRE_MECH_03"), BKDRHash.Calculate("THEATRE_MECH_02")],
                        []);

                    string fortyThousand = "40,000";
                    ReplaceInText(0x0001A923u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x576E065Eu, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xD4F84AE7u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x4C5ECE3Fu, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xEFFC2BB5u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0xEFFC2BB6u, fortyThousand, shinyAmount.ToString());
                    ReplaceInText(0x65BF2EE7u, fortyThousand, shinyAmount.ToString());

                    needToAddNumbers = true;
                    break;
                }
                case "hb02":
                {
                    int originalShinyAmount50 = 50;
                    SetGate(originalShinyAmount50, (int)(originalShinyAmount50 * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SOGATE_COND_01")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_04"), BKDRHash.Calculate("SHINY_OBJ_MECH_03")],
                        [0xB5FF7865u, 0x9AA7AE41u]);

                    int originalShinyAmount10 = 10;
                    SetGate(originalShinyAmount10, (int)(originalShinyAmount10 * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SOGATE_COND_02")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_07"), BKDRHash.Calculate("SHINY_OBJ_MECH_06")],
                        [0x21BA9BE1u, 0x23CE2B75u]);

                    int originalShinyAmount20 = 20;
                    SetGate(originalShinyAmount20, (int)(originalShinyAmount20 * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SOGATE_COND_03")],
                        [BKDRHash.Calculate("SHINY_OBJ_MECH_10"), BKDRHash.Calculate("SHINY_OBJ_MECH_09")],
                        [0x21BA9BE2u, 0x23CE2B76u]);
                    needToAddNumbers = true;
                    break;
                }
                case "jf01":
                {
                    int originalShinyAmount = 125;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    break;
                }
                case "jf03":
                {
                    int originalShinyAmount = 2000;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "kf02":
                {
                    int originalShinyAmount = 2600;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_ 0_MECH_03"), BKDRHash.Calculate("SO_NUMBER_ 0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_6_MECH_01"), BKDRHash.Calculate("SO_NUMBER_ 2_MECH")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "rb03":
                {
                    int originalShinyAmount = 2400;
                    SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("SO_NUMBER_0_MECH_01"), BKDRHash.Calculate("SO_NUMBER_0_MECH_02"), BKDRHash.Calculate("SO_NUMBER_4_MECH"), BKDRHash.Calculate("SO_NUMBER_2_MECH_01")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = true;
                    break;
                }
                case "sm01":
                {
                    for (int i = 2; i <= 4; i++)
                    {
                        int originalShinyAmount = 1500;
                        var texts = new List<uint>
                        {
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_force_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_notenough_text"),
                            BKDRHash.Calculate("shinydoor_2sm0" + i + "_text")
                        };

                        if (i == 2)
                            texts.Add(0xFB25C8DCu);
                        else if (i == 3)
                            texts.Add(0x586D0E0Fu);
                        else
                            texts.Add(0xB5B45342u);

                        SetGate(originalShinyAmount, (int)(originalShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_COND"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_FORCE_COND")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_TALKBOX")],
                            [BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_05"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_04"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_03"), BKDRHash.Calculate("SHINYDOOR_2SM0" + i + "_MECH_02")],
                            texts);
                    }

                    int bungeeShinyAmount = 2500;
                    SetGate(bungeeShinyAmount, (int)(bungeeShinyAmount * NextRandomFloat(settings.shinyReqMin, settings.shinyReqMax)),
                        [BKDRHash.Calculate("SHINYGATE_1_COND"), BKDRHash.Calculate("SHINYGATE_FORCE_COND_01")],
                        [BKDRHash.Calculate("SHINYGATE_1_TALKBOX")],
                        [BKDRHash.Calculate("CLAMGATE_SHINY_MECH_05"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_04"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_03"), BKDRHash.Calculate("CLAMGATE_SHINY_MECH_02")],
                        [BKDRHash.Calculate("shinyobjectgate_notenough_text"), 0xCD5C904Bu, BKDRHash.Calculate("shinyobjectgate_1_text"), BKDRHash.Calculate("shinyobjectgate_force_text")]);
                    needToAddNumbers = false;
                    break;
                }
                default:
                    return false;
            }

            return true;
        }

        private void SetGate(int originalValue, int newValue, List<uint> condAssetIDs, List<uint> shinyGiverAssetIDs, List<uint> numberPlatAssetIDs, List<uint> textAssetIDs)
        {
            foreach (uint u in condAssetIDs)
                SetCondEvaluationAmount(newValue, u);
            foreach (uint u in shinyGiverAssetIDs)
                SetGiveShinyObjects(-newValue, u);
            int i = 0;
            foreach (uint u in numberPlatAssetIDs)
                SetNumberPlats(newValue, i++, u);
            foreach (uint u in textAssetIDs)
                ReplaceInText(u, originalValue.ToString(), newValue.ToString());
        }

        private void ReplaceInText(uint assetID, string originalText, string newText)
        {
            if (!TryGetHost(assetID, out var host))
                return;

            TryMutateHost<TextAsset>(
                host,
                text =>
                {
                    if (text.Text == null || !text.Text.Contains(originalText))
                        return false;
                    text.Text = text.Text.Replace(originalText, newText);
                    return true;
                });
        }

        private void SetCondEvaluationAmount(int shinyAmount, uint assetID)
        {
            MutateHostById<ConditionalAsset>(
                assetID,
                cond => cond.EvaluationAmount = unchecked((uint)shinyAmount));
        }

        private void SetGiveShinyObjects(int shinyAmount, uint assetID)
        {
            if (!TryGetHost(assetID, out var host))
                return;

            TryMutateHost<EvilBaseAsset, LegacyBaseAsset>(
                host,
                evilBase =>
                {
                    bool changed = false;
                    foreach (var link in evilBase.Links)
                    {
                        if (link.DestinationEvent == (short)BFBBEvent.GiveShinyObjects)
                        {
                            SetEvilLinkFloatParam1(link, shinyAmount);
                            changed = true;
                        }
                    }
                    return changed;
                },
                legacyBase =>
                {
                    bool changed = false;
                    var links = legacyBase.Links;
                    for (int i = 0; i < links.Length; i++)
                    {
                        if (links[i].EventSendBFBB == BFBBEvent.GiveShinyObjects)
                        {
                            links[i].FloatParameter1 = shinyAmount;
                            changed = true;
                        }
                    }
                    if (changed)
                        legacyBase.Links = links;
                    return changed;
                });
        }

        private void SetNumberPlats(int shinyAmount, int power, uint assetID)
        {
            if (ContainsAsset(assetID))
            {
                int newNumber = (shinyAmount / (int)Math.Pow(10, power)) % 10;
                SetPlaceableAssetModel(assetID, "number_" + newNumber);
            }
        }

        private void SetPlaceableAssetModel(uint assetID, string modelName)
        {
            uint modelHash = BKDRHash.Calculate(modelName);
            MutateHostById<EvilEntityAsset, LegacyEntityAsset>(
                assetID,
                entity => entity.Physical.ModelId = new AssetId(modelHash),
                legacyEntity => legacyEntity.Model = modelName);
        }

        public void GetPickEntries(Dictionary<uint, uint> pickEntries)
        {
            foreach (var host in GetHostsByType(AssetType.PickupTable))
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out PickupTableAsset pickTable))
                {
                    foreach (var entry in pickTable.Entries)
                        pickEntries[entry.PickupHash] = entry.ModelId.Value;
                }
            }
        }

        public bool RandomizePowerupLevels(
            HashSet<PickupReference> powerupsFrom,
            List<uint> powerupsTo,
            bool createBossHints,
            Dictionary<uint, List<AssetHost>> tokens,
            Dictionary<uint, uint> pickEntries) =>
            RandomizePowerupLevels(
                powerupsFrom,
                powerupsTo,
                createBossHints,
                tokens,
                pickEntries,
                plannedAssignments: null,
                cancellationToken: default);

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

            if (LevelName == "s005") // mastermind 2
                return false;

            var pickups = GetHostsByType(AssetType.Pickup)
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
                        if (ReplacementAllowedAt(LevelName, (PickupReference)powerupsTo[i], pkupPos.X, pkupPos.Y, pkupPos.Z))
                        {
                            validIndices ??= new List<int>(powerupsTo.Count);
                            validIndices.Add(i);
                        }
                    }

                    if (validIndices == null || validIndices.Count == 0)
                        continue;

                    int chosenCandidateIndex = validIndices[random.Next(validIndices.Count)];
                    selectedPickupId = powerupsTo[chosenCandidateIndex];
                    powerupsTo.RemoveAt(chosenCandidateIndex);
                }

                anyPlaced = true;
                var selectedRef = (PickupReference)selectedPickupId;
                byte shapeByte = BitConverter.GetBytes(selectedPickupId)[0];
                float targetScale = selectedRef is PickupReference.Helmet or PickupReference.Knight_Helmet ? 2f : 1f;

                MutateHost<PickupAsset, AssetPKUP>(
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
                                AddNewAssetHost(tokenHost, -1);
                        }
                        break;
                }

                if (hipImportName != null)
                {
                    var imported = ProgImportHip(hipFolderName, hipImportName);
                    var modelHost = imported
                        .Select(id => TryGetHost(id, out var h) ? h : null)
                        .FirstOrDefault(h => h != null && h.AssetType == AssetType.Model);
                    modelAssetId = modelHost?.AssetID ?? 0;
                }

                if (modelAssetId == 0)
                    throw new Exception("Unsupported powerup.");

                switch (LevelName)
                {
                    case "h001":
                    {
                        var condVar = GetConditionalVariableScooby(selectedRef);
                        MutateHostById<ConditionalAsset>(
                            BKDRHash.Calculate("CHECK SHOVEL CONDITIONAL"),
                            cond => cond.Variable = (ConditionalAsset.VariableKind)(uint)condVar);
                        break;
                    }
                    case "e002":
                    {
                        MutateHostById<PlatformAsset>(
                            0x5E356230u,
                            plat =>
                            {
                                plat.Physical.ModelId = new AssetId(modelAssetId);
                                plat.Scale = new Vector3(targetScale, targetScale, targetScale);
                            });

                        MutateHostById<CounterAsset>(
                            BKDRHash.Calculate("GROUNDSGONE COUNTER"),
                            cntr => cntr.Links.Clear());
                        break;
                    }
                    case "e007":
                    {
                        MutateHostById<TriggerAsset>(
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
                    switch (LevelName)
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

                    var platHost = PlaceTemplateHost(AssetTemplate.Platform, position: position);
                    MutateHost<PlatformAsset>(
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

                    MutateHost<PickupAsset, AssetPKUP>(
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
            if (LevelName != "h001")
                return false;

            var host = GetAssetHost(BKDRHash.Calculate("SHOVEL"));
            MutateHost<PickupAsset, AssetPKUP>(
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
            if (LevelName != "b001")
                return false;

            uint wineButtonId = BKDRHash.Calculate("WINEBUTTON0");
            var host = GetAssetHost(0xCC43FFE8u);
            MutateHost<HangableAsset>(
                host,
                chain => chain.Links.Add(CreateEvilLink(
                    N100FEvent.Mount,
                    N100FEvent.Press,
                    wineButtonId)));

            return true;
        }

        public bool Hedge1_UnlockGate()
        {
            if (LevelName != "e001")
                return false;

            var host = GetAssetHost(0xC91CA497u);
            MutateHost<TriggerAsset>(
                host,
                trig => trig.IsEnabled = true);

            return true;
        }

        public bool Aghast1_PlungersOnDeck()
        {
            if (LevelName != "w023")
                return false;

            var host = GetAssetHost(BKDRHash.Calculate("DECK_OF_SHIP"));
            MutateHost<SurfaceAsset>(
                host,
                surf => surf.PhysFlags = (SurfaceAsset.PhysicsBehavior)3);

            return true;
        }

        public bool Wreck1_Softlock()
        {
            if (LevelName != "w020")
                return false;

            var playerHost = GetAssetHost(BKDRHash.Calculate("SCOOBY"));
            var markerHost = GetAssetHost(BKDRHash.Calculate("FROMLIGHTHOUSE"));

            if (TryGetPositionableHostPosition(markerHost, out var markerPos))
            {
                MutateHost<PlayerAsset>(
                    playerHost,
                    player => player.Position = markerPos);
            }

            return true;
        }

        public void AddWarpGateToRedbeard()
        {
            if (Game != GameVersion.N100F || LevelName != "w028")
                return;

            ProgImportHip("Pickups", "warp_gate.hip");

            var warpGateHost = PlaceTemplateHost(AssetTemplate.Warp_Gate, position: new Vector3(1.75f, 1.38f, 11.0f));
            MutateHost<PickupAsset>(
                warpGateHost,
                wg => wg.EntityFlags = EntityFlags.None);

            var noHelmetHost = PlaceTemplateHost(AssetTemplate.Conditional, "NoHelmetCond");
            MutateHost<ConditionalAsset>(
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

            var noSmashHost = PlaceTemplateHost(AssetTemplate.Conditional, "NoSmashCond");
            MutateHost<ConditionalAsset>(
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
            if (Game != GameVersion.N100F || LevelName != "r005")
                return;

            ProgImportHip("Pickups", "warp_gate.hip");
            PlaceTemplateHost(AssetTemplate.Warp_Gate, position: new Vector3(24.54f, 24f, -187.34f));
        }

        #endregion

        #region Wave 3: Payload & SoundInfo Randomizer Passes

        private bool RandomizeTextures(bool hud)
        {
            var hosts = GetHostsWhere(
                host => host.AssetType == AssetType.Texture &&
                        (!hud || host.AssetName.ToLowerInvariant().Contains("rw3")));

            var validHosts = new List<AssetHost>(hosts.Count);
            var datas = new List<byte[]>(hosts.Count);
            foreach (var host in hosts)
            {
                if (!TryGetPayloadData(host, out var data))
                    continue;
                validHosts.Add(host);
                datas.Add(data);
            }

            if (validHosts.Count < 2)
                return false;

            foreach (var host in validHosts)
            {
                int index = random.Next(0, datas.Count);
                SetPayloadData(host, datas[index]);
                datas.RemoveAt(index);
            }

            CommitAssetHosts(validHosts);
            return true;
        }

        public bool RandomizeSounds(bool mixTypes, bool scoobyBoot = false, bool limited = false)
        {
            var sndiHosts = GetHostsByType(AssetType.SoundInfo);
            if (sndiHosts.Count == 0)
                return false;

            bool result = false;
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in sndiHosts)
            {
                if (host.SupportState == SupportState.Typed && host.TryGetEvilHopAsset(out SoundInfoAsset sndi))
                {
                    if (sndi.SoundBanks.Count > 0 || sndi.Sounds.Count > 0)
                    {
                        result |= RandomizeSoundInfoGcnV2(sndi);
                        modifiedHosts.Add(host);
                    }
                    else
                    {
                        result |= RandomizeSoundInfoHeaders(sndi, mixTypes, scoobyBoot, limited, modifiedHosts);
                        modifiedHosts.Add(host);
                    }
                }
                else
                {
                    if (RandomizeSoundInfoLegacyFallback(host, mixTypes, scoobyBoot, limited, modifiedHosts))
                    {
                        result = true;
                        modifiedHosts.Add(host);
                    }
                }
            }

            CommitAssetHosts(modifiedHosts);
            return result;
        }

        private bool RandomizeSoundInfoGcnV2(SoundInfoAsset sndi)
        {
            var nonStreaming = new List<SoundInfoAsset.Sound>();
            var streaming = new List<SoundInfoAsset.Sound>();
            foreach (var sound in sndi.Sounds)
            {
                if ((sound.Flags & SoundInfoAsset.Sound.Identity.Streaming) != 0)
                    streaming.Add(sound);
                else
                    nonStreaming.Add(sound);
            }

            var nonStreamingIds = nonStreaming.Select(s => s.SoundAssetId).ToList();
            foreach (var sound in nonStreaming)
            {
                int index = random.Next(0, nonStreamingIds.Count);
                sound.SoundAssetId = nonStreamingIds[index];
                nonStreamingIds.RemoveAt(index);
            }

            var streamingIds = streaming.Select(s => s.SoundAssetId).ToList();
            foreach (var sound in streaming)
            {
                int index = random.Next(0, streamingIds.Count);
                sound.SoundAssetId = streamingIds[index];
                streamingIds.RemoveAt(index);
            }

            return true;
        }

        private bool RandomizeSoundInfoHeaders(
            SoundInfoAsset sndi,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts)
        {
            var soundHostsById = new Dictionary<uint, AssetHost>();
            var modifiedHostSet = new HashSet<AssetHost>(modifiedHosts);

            AssetHost ResolveSoundHost(uint soundAssetId)
            {
                if (!soundHostsById.TryGetValue(soundAssetId, out var soundHost))
                {
                    soundHost = GetAssetHost(soundAssetId);
                    soundHostsById[soundAssetId] = soundHost;
                }
                return soundHost;
            }

            byte[] ReadSoundPayload(uint soundAssetId)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                return TryGetPayloadData(soundHost, out var data) ? data : [];
            }

            void WriteSoundPayload(uint soundAssetId, byte[] data)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                SetPayloadData(soundHost, data);
                if (modifiedHostSet.Add(soundHost))
                    modifiedHosts.Add(soundHost);
            }

            if (scoobyBoot)
            {
                var pool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < sndi.Streams.Count; i++)
                {
                    uint soundId = sndi.Streams[i].SoundAssetId.Value;
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        pool.Add((sndi.Streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                foreach (var (i, originalId) in targets)
                {
                    int index = random.Next(0, pool.Count);
                    var (pickedHeader, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Streams[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                var pool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(
                    sndi.Effects.Count + sndi.Streams.Count);
                var originalEffectIds = new uint[sndi.Effects.Count];
                var originalStreamIds = new uint[sndi.Streams.Count];

                for (int i = 0; i < sndi.Effects.Count; i++)
                {
                    uint id = sndi.Effects[i].SoundAssetId.Value;
                    originalEffectIds[i] = id;
                    pool.Add((sndi.Effects[i], ReadSoundPayload(id)));
                }

                for (int i = 0; i < sndi.Streams.Count; i++)
                {
                    uint id = sndi.Streams[i].SoundAssetId.Value;
                    originalStreamIds[i] = id;
                    var pooledHeader = Platform == Platform.PlayStation2
                        ? CloneSoundHeader(sndi.Streams[i])
                        : sndi.Streams[i];
                    pool.Add((pooledHeader, ReadSoundPayload(id)));
                }

                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = random.Next(0, pool.Count);
                    var (pickedHeader, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Effects[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = random.Next(0, pool.Count);
                        var (pickedHeader, pickedData) = pool[index];
                        pool.RemoveAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Streams[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                var effectPool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>();
                var effectTargets = new List<(int Index, uint OriginalId)>();

                if (limited)
                {
                    foreach (string soundName in GetLimitedSoundRandomizerNamesBfbb(LevelName))
                    {
                        uint targetId = new AssetID(soundName);
                        int idx = -1;
                        for (int j = 0; j < sndi.Effects.Count; j++)
                        {
                            if (sndi.Effects[j].SoundAssetId.Value == targetId)
                            {
                                idx = j;
                                break;
                            }
                        }
                        if (idx >= 0)
                        {
                            effectPool.Add((sndi.Effects[idx], ReadSoundPayload(targetId)));
                            effectTargets.Add((idx, targetId));
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < sndi.Effects.Count; i++)
                    {
                        uint id = sndi.Effects[i].SoundAssetId.Value;
                        effectPool.Add((sndi.Effects[i], ReadSoundPayload(id)));
                        effectTargets.Add((i, id));
                    }
                }

                foreach (var (i, originalId) in effectTargets)
                {
                    int index = random.Next(0, effectPool.Count);
                    var (pickedHeader, pickedData) = effectPool[index];
                    effectPool.RemoveAt(index);

                    pickedHeader.SoundAssetId = new AssetId(originalId);
                    sndi.Effects[i] = pickedHeader;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (!limited)
                {
                    var streamPool = new List<(SoundInfoAsset.SoundHeader Header, byte[] Data)>(sndi.Streams.Count);
                    var originalStreamIds = new uint[sndi.Streams.Count];
                    for (int i = 0; i < sndi.Streams.Count; i++)
                    {
                        uint id = sndi.Streams[i].SoundAssetId.Value;
                        originalStreamIds[i] = id;
                        streamPool.Add((sndi.Streams[i], ReadSoundPayload(id)));
                    }

                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = random.Next(0, streamPool.Count);
                        var (pickedHeader, pickedData) = streamPool[index];
                        streamPool.RemoveAt(index);

                        pickedHeader.SoundAssetId = new AssetId(originalId);
                        sndi.Streams[i] = pickedHeader;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }

            return true;
        }

        private static SoundInfoAsset.SoundHeader CloneSoundHeader(SoundInfoAsset.SoundHeader header)
        {
            ArgumentNullException.ThrowIfNull(header);

            switch (header)
            {
                case SoundInfoAsset.VagHeader vag:
                {
                    var clone = new SoundInfoAsset.VagHeader
                    {
                        Magic = vag.Magic,
                        Version = vag.Version,
                        SoundAssetId = vag.SoundAssetId,
                        DataSize = vag.DataSize,
                        SampleRate = vag.SampleRate
                    };

                    clone.Unknown.Clear();
                    if (vag.Unknown != null)
                    {
                        foreach (byte b in vag.Unknown)
                            clone.Unknown.Add(b);
                    }

                    clone.Name.Clear();
                    if (vag.Name != null)
                    {
                        foreach (byte b in vag.Name)
                            clone.Name.Add(b);
                    }

                    return clone;
                }
                case SoundInfoAsset.DspHeader dsp:
                {
                    var clone = new SoundInfoAsset.DspHeader
                    {
                        SoundAssetId = dsp.SoundAssetId,
                        SampleCount = dsp.SampleCount,
                        NibbleCount = dsp.NibbleCount,
                        SampleRate = dsp.SampleRate,
                        IsLooped = dsp.IsLooped,
                        Format = dsp.Format,
                        LoopStart = dsp.LoopStart,
                        LoopEnd = dsp.LoopEnd,
                        InitialOffset = dsp.InitialOffset,
                        Gain = dsp.Gain,
                        PredictorScale = dsp.PredictorScale,
                        History1 = dsp.History1,
                        History2 = dsp.History2,
                        LoopPredictorScale = dsp.LoopPredictorScale,
                        LoopHistory1 = dsp.LoopHistory1,
                        LoopHistory2 = dsp.LoopHistory2
                    };

                    clone.Coefficients.Clear();
                    if (dsp.Coefficients != null)
                    {
                        foreach (short c in dsp.Coefficients)
                            clone.Coefficients.Add(c);
                    }

                    clone.Unknown.Clear();
                    if (dsp.Unknown != null)
                    {
                        foreach (byte b in dsp.Unknown)
                            clone.Unknown.Add(b);
                    }

                    return clone;
                }
                case SoundInfoAsset.WaveHeader wave:
                {
                    return new SoundInfoAsset.WaveHeader
                    {
                        SoundAssetId = wave.SoundAssetId,
                        Format = wave.Format,
                        ChannelCount = wave.ChannelCount,
                        SampleRate = wave.SampleRate,
                        AverageBytesPerSecond = wave.AverageBytesPerSecond,
                        BlockAlign = wave.BlockAlign,
                        BitsPerSample = wave.BitsPerSample,
                        ExtraSize = wave.ExtraSize,
                        SamplesPerBlock = wave.SamplesPerBlock,
                        DataSize = wave.DataSize,
                        Playback = wave.Playback
                    };
                }
                default:
                    throw new NotSupportedException($"Unsupported SoundHeader type: {header.GetType().FullName}");
            }
        }

        internal bool RandomizeSoundInfoLegacyFallback(
            AssetHost host,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts)
        {
            if (host.LegacyAsset is AssetSNDI_GCN_V2 sndi2)
            {
                var assetIds = new List<uint>();
                if (sndi2.Entry_Sounds != null)
                {
                    foreach (var u in sndi2.Entry_Sounds.SampleHeader)
                        assetIds.Add(u.Sound);

                    foreach (var u in sndi2.Entry_Sounds.SampleHeader)
                    {
                        int index = random.Next(0, assetIds.Count);
                        u.Sound = assetIds[index];
                        assetIds.RemoveAt(index);
                    }
                }

                assetIds.Clear();
                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                        assetIds.Add(u.Sound);

                foreach (var v in sndi2.Entries_StreamingSounds)
                    foreach (var u in v.SampleHeader)
                    {
                        int index = random.Next(0, assetIds.Count);
                        u.Sound = assetIds[index];
                        assetIds.RemoveAt(index);
                    }

                return true;
            }

            if (host.LegacyAsset is AssetSNDI_GCN_V1 sndi1)
            {
                return RandomizeLegacySoundEntries(
                    sndi1.Entries_SND ?? [],
                    sndi1.Entries_SNDS ?? [],
                    e => (uint)e.Sound,
                    (e, id) => e.Sound = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts);
            }

            if (host.LegacyAsset is AssetSNDI_PS2 sndiPs2)
            {
                return RandomizeLegacySoundEntries(
                    sndiPs2.Entries_SND ?? [],
                    sndiPs2.Entries_SNDS ?? [],
                    e => (uint)e.SoundAssetID,
                    (e, id) => e.SoundAssetID = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts,
                    cloneEntry: e => e.Clone());
            }

            if (host.LegacyAsset is AssetSNDI_XBOX sndiXbox)
            {
                return RandomizeLegacySoundEntries(
                    sndiXbox.Entries_SND ?? [],
                    sndiXbox.Entries_SNDS ?? [],
                    e => (uint)e.Sound,
                    (e, id) => e.Sound = id,
                    mixTypes,
                    scoobyBoot,
                    limited,
                    modifiedHosts);
            }

            return false;
        }

        private bool RandomizeLegacySoundEntries<TEntry>(
            TEntry[] effects,
            TEntry[] streams,
            Func<TEntry, uint> getId,
            Action<TEntry, uint> setId,
            bool mixTypes,
            bool scoobyBoot,
            bool limited,
            List<AssetHost> modifiedHosts,
            Func<TEntry, TEntry> cloneEntry = null)
        {
            var soundHostsById = new Dictionary<uint, AssetHost>();

            AssetHost ResolveSoundHost(uint soundAssetId)
            {
                if (!soundHostsById.TryGetValue(soundAssetId, out var soundHost))
                {
                    soundHost = GetAssetHost(soundAssetId);
                    soundHostsById[soundAssetId] = soundHost;
                }
                return soundHost;
            }

            byte[] ReadSoundPayload(uint soundAssetId)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                return TryGetPayloadData(soundHost, out var data) ? data : [];
            }

            void WriteSoundPayload(uint soundAssetId, byte[] data)
            {
                var soundHost = ResolveSoundHost(soundAssetId);
                SetPayloadData(soundHost, data);
                if (!modifiedHosts.Contains(soundHost))
                    modifiedHosts.Add(soundHost);
            }

            if (scoobyBoot)
            {
                var pool = new List<(TEntry Entry, byte[] Data)>();
                var targets = new List<(int Index, uint OriginalId)>();

                for (int i = 0; i < streams.Length; i++)
                {
                    uint soundId = getId(streams[i]);
                    var soundHost = ResolveSoundHost(soundId);
                    if (!soundHost.AssetName.Contains("thera"))
                    {
                        pool.Add((streams[i], ReadSoundPayload(soundId)));
                        targets.Add((i, soundId));
                    }
                }

                foreach (var (i, originalId) in targets)
                {
                    int index = random.Next(0, pool.Count);
                    var (pickedEntry, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    streams[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }
            }
            else if (mixTypes)
            {
                var pool = new List<(TEntry Entry, byte[] Data)>(effects.Length + streams.Length);
                var originalEffectIds = new uint[effects.Length];
                var originalStreamIds = new uint[streams.Length];

                for (int i = 0; i < effects.Length; i++)
                {
                    uint id = getId(effects[i]);
                    originalEffectIds[i] = id;
                    pool.Add((effects[i], ReadSoundPayload(id)));
                }

                for (int i = 0; i < streams.Length; i++)
                {
                    uint id = getId(streams[i]);
                    originalStreamIds[i] = id;
                    TEntry pooledEntry = Platform == Platform.PlayStation2 && cloneEntry != null
                        ? cloneEntry(streams[i])
                        : streams[i];
                    pool.Add((pooledEntry, ReadSoundPayload(id)));
                }

                for (int i = 0; i < originalEffectIds.Length; i++)
                {
                    uint originalId = originalEffectIds[i];
                    int index = random.Next(0, pool.Count);
                    var (pickedEntry, pickedData) = pool[index];
                    pool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    effects[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (Platform != Platform.PlayStation2)
                {
                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = random.Next(0, pool.Count);
                        var (pickedEntry, pickedData) = pool[index];
                        pool.RemoveAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }
            else
            {
                var effectPool = new List<(TEntry Entry, byte[] Data)>();
                var effectTargets = new List<(int Index, uint OriginalId)>();

                if (limited)
                {
                    foreach (string soundName in GetLimitedSoundRandomizerNamesBfbb(LevelName))
                    {
                        uint targetId = new AssetID(soundName);
                        int idx = -1;
                        for (int j = 0; j < effects.Length; j++)
                        {
                            if (getId(effects[j]) == targetId)
                            {
                                idx = j;
                                break;
                            }
                        }
                        if (idx >= 0)
                        {
                            effectPool.Add((effects[idx], ReadSoundPayload(targetId)));
                            effectTargets.Add((idx, targetId));
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < effects.Length; i++)
                    {
                        uint id = getId(effects[i]);
                        effectPool.Add((effects[i], ReadSoundPayload(id)));
                        effectTargets.Add((i, id));
                    }
                }

                foreach (var (i, originalId) in effectTargets)
                {
                    int index = random.Next(0, effectPool.Count);
                    var (pickedEntry, pickedData) = effectPool[index];
                    effectPool.RemoveAt(index);

                    setId(pickedEntry, originalId);
                    effects[i] = pickedEntry;
                    WriteSoundPayload(originalId, pickedData);
                }

                if (!limited)
                {
                    var streamPool = new List<(TEntry Entry, byte[] Data)>(streams.Length);
                    var originalStreamIds = new uint[streams.Length];
                    for (int i = 0; i < streams.Length; i++)
                    {
                        uint id = getId(streams[i]);
                        originalStreamIds[i] = id;
                        streamPool.Add((streams[i], ReadSoundPayload(id)));
                    }

                    for (int i = 0; i < originalStreamIds.Length; i++)
                    {
                        uint originalId = originalStreamIds[i];
                        int index = random.Next(0, streamPool.Count);
                        var (pickedEntry, pickedData) = streamPool[index];
                        streamPool.RemoveAt(index);

                        setId(pickedEntry, originalId);
                        streams[i] = pickedEntry;
                        WriteSoundPayload(originalId, pickedData);
                    }
                }
            }

            return true;
        }

        private bool MakeLevelInvisible()
        {
            var hosts = GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!TryGetPayloadData(host, out var data))
                        continue;

                    RWSection[] sections = ModelAsRWSections(data, out int renderWareVersion);

                    foreach (var rws in sections)
                        if (rws is Clump_0010 clump)
                            foreach (var atomic in clump.atomicList)
                                atomic.atomicStruct.flags = AtomicFlags.None;

                    SetPayloadData(host, ModelToRWSections(sections, renderWareVersion));
                    modifiedHosts.Add(host);
                }
                catch { }
            }

            CommitAssetHosts(modifiedHosts);
            return hosts.Count != 0;
        }

        internal bool ShuffleLevelModelMaterialColors(bool brightColors, bool strongColors)
        {
            var hosts = GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();
            Func<Vector3> nextColorVector = () => GetRandomColorVector(brightColors, strongColors);

            foreach (var host in hosts)
            {
                try
                {
                    if (!TryGetPayloadData(host, out var data))
                        continue;

                    if (!TryApplyMaterialColorsToRwModel(data, nextColorVector, out var updated))
                        continue;

                    SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            CommitAssetHosts(modifiedHosts);
            return colored;
        }

        internal static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            out byte[] updatedData)
            => TryApplyMaterialColorsToRwModel(data, nextColorVector, ParseModelSections, out updatedData);

        internal static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            Func<byte[], (RWSection[] Sections, int RenderWareVersion)> parseModel,
            out byte[] updatedData)
        {
            const float max = 255f;
            var (sections, renderWareVersion) = parseModel(data);
            bool hasMaterials = false;

            foreach (RWSection rws in sections)
                if (rws is Clump_0010 clump)
                    foreach (Geometry_000F geo in clump.geometryList.geometryList)
                        foreach (Material_0007 mat in geo.materialList.materialList)
                        {
                            var color = nextColorVector();
                            mat.materialStruct.color = new RenderWareFile.Color(
                                (byte)(color.X * max),
                                (byte)(color.Y * max),
                                (byte)(color.Z * max),
                                mat.materialStruct.color.A);
                            hasMaterials = true;
                        }

            if (!hasMaterials)
            {
                updatedData = null;
                return false;
            }

            updatedData = ModelToRWSections(sections, renderWareVersion);
            return true;
        }

        private static (RWSection[] Sections, int RenderWareVersion) ParseModelSections(byte[] data)
        {
            RWSection[] sections = ModelAsRWSections(data, out int renderWareVersion);
            return (sections, renderWareVersion);
        }

        private static RWSection[] ModelAsRWSections(byte[] data, out int renderWareVersion, bool treatStuffAsByteArray = true)
        {
            ReadFileMethods.treatStuffAsByteArray = treatStuffAsByteArray;
            try
            {
                RWSection[] sections = ReadFileMethods.ReadRenderWareFile(data);
                renderWareVersion = sections[0].renderWareVersion;
                return sections;
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = false;
            }
        }

        private static byte[] ModelToRWSections(RWSection[] sections, int renderWareVersion)
        {
            ReadFileMethods.treatStuffAsByteArray = true;
            try
            {
                return ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion);
            }
            finally
            {
                ReadFileMethods.treatStuffAsByteArray = false;
            }
        }

        private bool RandomizeDisco()
        {
            var discoHosts = GetHostsByType(AssetType.DiscoFloor);
            var committed = new List<AssetHost>(discoHosts.Count);

            foreach (var host in discoHosts)
            {
                if (host.IsEvilHopBacked && host.TryGetEvilHopAsset(out DiscoFloorAsset evilDsco))
                {
                    foreach (var state in evilDsco.States)
                    {
                        for (int i = 0; i < state.Tiles.Count; i++)
                            state.Tiles[i] = (DiscoFloorAsset.TileState)random.Next(0, 3);
                    }
                    committed.Add(host);
                }
            }

            CommitAssetHosts(committed);
            return true;
        }

        private bool ShuffleLevelModelVertexColors(bool brightColors, bool strongColors)
        {
            var hosts = GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!TryGetPayloadData(host, out var data))
                        continue;

                    var updated = ApplyVertexColorsToRwModel(data, oldColor =>
                    {
                        var c = GetRandomColorVector(brightColors, strongColors);
                        return new Vector4(c.X, c.Y, c.Z, oldColor.W);
                    });

                    SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            CommitAssetHosts(modifiedHosts);
            return colored;
        }

        private static byte[] ApplyVertexColorsToRwModel(byte[] data, Func<Vector4, Vector4> getColor)
        {
            ReadFileMethods.treatStuffAsByteArray = false;
            RWSection[] sections = ReadFileMethods.ReadRenderWareFile(data);
            int renderWareVersion = sections[0].renderWareVersion;

            foreach (RWSection rws in sections)
            {
                if (rws is Clump_0010 clump)
                {
                    for (int i = 0; i < clump.geometryList.geometryList.Length; i++)
                    {
                        var geometry = clump.geometryList.geometryList[i];
                        if (geometry.geometryStruct.vertexColors != null)
                        {
                            for (int j = 0; j < geometry.geometryStruct.vertexColors.Length; j++)
                            {
                                var oldColor = geometry.geometryStruct.vertexColors[j];
                                var newColor = getColor(new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                                geometry.geometryStruct.vertexColors[j] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                            }
                        }
                        else
                        {
                            foreach (var ex in geometry.geometryExtension.extensionSectionList)
                            {
                                if (ex is NativeDataPLG_0510 nativeData)
                                {
                                    if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                                    {
                                        var gc = nativeData.nativeDataStruct.nativeData;
                                        for (int j = 0; j < gc.attr.Length; j++)
                                        {
                                            if (gc.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                                            {
                                                var vd = (VertexAttribute<RenderWareFile.Color>)gc.attr[j];
                                                for (int k = 0; k < vd.entries.Count; k++)
                                                {
                                                    var oldColor = vd.entries[k];
                                                    var newColor = getColor(new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                                                    vd.entries[k] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                                                }
                                            }
                                        }
                                    }
                                    else if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.PS2)
                                    {
                                        var ps2 = nativeData.nativeDataStruct.nativeDataPs2;
                                        foreach (var batch in ps2.Batches)
                                            foreach (var cluster in batch.Clusters)
                                                if (cluster is Cluster<RenderWareFile.Color> clusterColor)
                                                {
                                                    for (int k = 0; k < clusterColor.entryList.Count; k++)
                                                    {
                                                        var oldColor = clusterColor.entryList[k];
                                                        var newColor = getColor(new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                                                        clusterColor.entryList[k] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                                                    }
                                                }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            return ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion);
        }

        public void GetMonsterTokens(Dictionary<uint, List<AssetHost>> tokens)
        {
            if (tokens == null || LevelName == "h003")
                return;

            var modelHosts = GetHostsWhere(h => h.AssetType == AssetType.Model && h.AssetName.Contains("token"));
            foreach (var modelHost in modelHosts)
            {
                if (!tokens.TryGetValue(modelHost.AssetID, out var list))
                {
                    list = new List<AssetHost>();
                    tokens[modelHost.AssetID] = list;
                }

                list.Add(modelHost);

                var textureNames = TryGetPayloadData(modelHost, out var data)
                    ? ExtractRwModelTextureNames(data)
                    : Array.Empty<string>();

                if (textureNames.Length > 0)
                {
                    var textureHosts = GetHostsWhere(
                        h => h.AssetType == AssetType.Texture &&
                             textureNames.Any(t => h.AssetName.Contains(t)));
                    list.AddRange(textureHosts);
                }
            }
        }

        private static string[] ExtractRwModelTextureNames(byte[] data)
        {
            var names = new List<string>();
            try
            {
                foreach (RWSection rws in ModelAsRWSections(data, out _, treatStuffAsByteArray: false))
                {
                    if (rws is Clump_0010 clump)
                    {
                        foreach (Geometry_000F geo in clump.geometryList.geometryList)
                            if (geo.materialList?.materialList != null)
                                foreach (Material_0007 mat in geo.materialList.materialList)
                                    if (mat.texture?.diffuseTextureName != null &&
                                        !names.Contains(mat.texture.diffuseTextureName.stringString))
                                        names.Add(mat.texture.diffuseTextureName.stringString);
                    }
                    else if (rws is World_000B world)
                    {
                        if (world.materialList?.materialList != null)
                            foreach (Material_0007 mat in world.materialList.materialList)
                                if (mat.texture?.diffuseTextureName != null &&
                                    !names.Contains(mat.texture.diffuseTextureName.stringString))
                                    names.Add(mat.texture.diffuseTextureName.stringString);
                    }
                }
            }
            catch { }

            return names.ToArray();
        }

        #endregion
    }
}
