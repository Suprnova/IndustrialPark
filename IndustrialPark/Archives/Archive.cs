using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives;

public class Archive : IDisposable
{
    private bool disposed;
    protected readonly ArchiveSession session;
    protected readonly AssetRepository assetRepository;
    protected readonly LayerRepository layerRepository;
    private EvilHop.Archive evilArchive;
    private readonly IReadOnlyDictionary<uint, uint> emptyAssetOffsets;
    internal bool IsDisposed => disposed;
    internal bool OwnsRepository(AssetRepository repository) => ReferenceEquals(assetRepository, repository);
    internal EvilHop.Archive EvilHopArchive => evilArchive;
    internal EvilHop.Assets.AssetSession LiveAssetSession => layerRepository.AssetSession;
    public FormatProfile FormatProfile => session.FormatProfile;

    private List<(AssetJSP_INFO JspInfo, AssetJSP[] JspAssets)> pendingJspInfos;

    public readonly ArchiveSubscriber Subscriber;
    public readonly ArchiveTransformer Transformer;
    public readonly SoundManager SoundManager;
    public readonly TableAssetManager TableManager;
    public IArchiveHost Host { get; }

    public GameVersion Game => session.Game;
    public Platform Platform => session.Platform;
    public string CurrentFilePath => session.CurrentFilePath;
    public string LevelName => session.LevelName;
    public DateTime FileDate => DateTimeOffset.FromUnixTimeSeconds(session.Package.CreatedDate).UtcDateTime;
    public string DateString => session.Package.CreatedDateString;

    // New archive
    public Archive(
        Platform platform,
        GameVersion game,
        DateTime fileDate,
        string dateString,
        bool autoLayers,
        bool addDefaultAssets,
        bool subscriptions = true,
        IArchiveHost host = null,
        FormatProfile formatProfile = null)
    {
        Host = host ?? (subscriptions ? ArchiveHostDefaults.Current : HeadlessArchiveHost.Instance);

        session = new ArchiveSession(platform, game, fileDate, dateString, formatProfile);
        assetRepository = new AssetRepository(platform);
        layerRepository = new LayerRepository(autoLayers);

        InitializeLiveEvilHopArchive(
            retainedArchive: null,
            hipbMetadata: new ArchiveHipbMetadata
            {
                HasNoLayers = Convert.ToInt32(autoLayers),
                ScoobyPlatform = platform,
                IncrediblesGame = game
            },
            openSession: !autoLayers,
            populateLayersFromRepository: false);

        RegisterSessionLifecycleHandlers();

        Subscriber = new ArchiveSubscriber(this, session, assetRepository, layerRepository, Host);
        Transformer = new ArchiveTransformer(session, assetRepository, layerRepository, Host);
        SoundManager = new SoundManager(session, assetRepository, layerRepository);
        TableManager = new TableAssetManager(session, assetRepository, layerRepository);

        if (subscriptions)
            Subscriber.RegisterPreAssetsSubscriptions();

        if (addDefaultAssets)
        {
            (var layers, var hosts) = AssetFactory.GenerateDefaultAssetHosts(session.Game, session.Platform, session.FormatProfile);
            layerRepository.Add(layers);
            assetRepository.AddHost(hosts);
        }
    }

    // Open from path
    protected delegate Archive ArchiveFactory(ArchiveLoadContext context, out List<AssetError> errors);

    public static ArchiveOpenResult Open(string path, ArchiveOpenOptions options = null) =>
        Open(path, options, (ArchiveLoadContext context, out List<AssetError> errors) => new Archive(context, out errors));

    protected static ArchiveOpenResult Open(string path, ArchiveOpenOptions options, ArchiveFactory factory)
    {
        options ??= new ArchiveOpenOptions();

        ArchiveContainer container = ArchiveContainerAdapter.Default.Load(
            path,
            knownGame: options.KnownGame,
            resolveAmbiguousGame: options.ResolveUnknownGame);

        ArchiveVersionMismatch versionMismatch = container.Hipb?.VersionMismatch == true
            ? new ArchiveVersionMismatch(ArchiveHipbMetadata.CurrentVersion, container.Hipb.Version)
            : null;

        var fileGame = container.Game;
        if (fileGame is null && options.KnownGame.HasValue)
            fileGame = options.KnownGame;
        if (fileGame is null && options.ResolveUnknownGame != null)
            fileGame = options.ResolveUnknownGame([])
                ?? throw new OperationCanceledException("Game selection was canceled.");
        container.Game = fileGame;

        var filePlatform = container.Platform;
        if (filePlatform is null && options.KnownPlatform.HasValue)
            filePlatform = options.KnownPlatform;
        if (filePlatform is null && options.ResolveUnknownPlatform != null)
            filePlatform = options.ResolveUnknownPlatform()
                ?? throw new OperationCanceledException("Platform selection was canceled.");
        container.Platform = filePlatform;

        options.ValidateMetadata?.Invoke(fileGame, filePlatform);
        FormatProfileDetector.Apply(container);

        if (options.AssetTypeFilter != null)
        {
            var ids = container.Assets
                .Where(a => options.AssetTypeFilter(a.AssetKind))
                .Select(a => a.AssetID)
                .ToHashSet();
            container.Assets.RemoveAll(a => !ids.Contains(a.AssetID));
            foreach (var layer in container.Layers)
                layer.AssetIds.RemoveAll(id => !ids.Contains(id));
        }

        var initialAssetBytes = new Dictionary<uint, byte[]>(container.Assets.Count);
        var assetTypes = new Dictionary<uint, AssetKind>(container.Assets.Count);
        foreach (var record in container.Assets)
        {
            initialAssetBytes[record.AssetID] = record.Data;
            assetTypes[record.AssetID] = record.AssetKind;
        }

        int assetCount = container.Assets.Count;
        options.OnAssetCountKnown?.Invoke(assetCount);
        options.ProgressBar?.SetProgressBar(0, assetCount, 1);

        var context = new ArchiveLoadContext(container, path, options.Subscriptions, options.ProgressBar, options.Host);
        var archive = factory(context, out List<AssetError> errors);
        PreDecodedTextureBatch preDecodedTextures = !options.Subscriptions && options.PreDecodeTextures
            ? TextureConverter.PreDecodeTexturesForDisplay(archive.Assets.OfType<AssetRWTX>())
            : null;

        return new ArchiveOpenResult
        {
            Archive = archive,
            Errors = errors,
            VersionMismatchWarning = versionMismatch,
            InitialAssetBytes = initialAssetBytes,
            AssetTypes = assetTypes,
            PreDecodedTextures = preDecodedTextures
        };
    }

    public static bool IsSupportedArchiveImportExtension(string path)
    {
        var extension = Path.GetExtension(path);
        return string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<AssetManifestEntry> InspectManifest(string path)
    {
        var extension = Path.GetExtension(path);
        ArchiveContainer container;
        if (string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase))
            container = ArchiveContainerAdapter.Default.Load(path);
        else if (string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase))
            container = ArchiveContainerAdapter.Default.LoadFromIni(path);
        else
            throw new InvalidDataException("Invalid file: " + path);

        return container.Assets
            .Select(record => new AssetManifestEntry(record.AssetID, record.AssetKind))
            .ToList();
    }

    protected Archive(ArchiveLoadContext context, out List<AssetError> errors)
        : this(context.Container, context.FilePath, context.Subscriptions, out errors, context.ProgressBar, context.Host)
    {
    }

    // Open from container
    public Archive(
        ArchiveContainer container,
        string fileName,
        bool subscriptions,
        out List<AssetError> errors,
        IProgressBar progressBar = null,
        IArchiveHost host = null)
    {
        Host = host ?? (subscriptions ? ArchiveHostDefaults.Current : HeadlessArchiveHost.Instance);

        var game = container.Game
            ?? throw new InvalidDataException($"Unable to determine game for archive: {fileName}");
        var platform = container.Platform
            ?? throw new InvalidDataException($"Unable to determine platform for archive: {fileName}");
        session = new ArchiveSession(platform, game, container.Package, fileName, container.FormatProfile);
        layerRepository = new LayerRepository(container.Layers, i => container.Hipb?.GetLayerName(i));
        assetRepository = new AssetRepository(platform);

        if (container.EvilHopArchive != null)
            emptyAssetOffsets = container.Assets
                .Where(record => record.Data is { Length: 0 })
                .DistinctBy(record => record.AssetID)
                .ToDictionary(record => record.AssetID, record => unchecked((uint)record.FileOffset));

        bool startsInAutoLayers = (container.Hipb?.HasNoLayers ?? 0) != 0;
        InitializeLiveEvilHopArchive(
            retainedArchive: container.EvilHopArchive,
            hipbMetadata: container.Hipb,
            openSession: !startsInAutoLayers,
            populateLayersFromRepository: container.EvilHopArchive == null);

        RegisterSessionLifecycleHandlers();

        Subscriber = new ArchiveSubscriber(this, session, assetRepository, layerRepository, Host);
        Transformer = new ArchiveTransformer(session, assetRepository, layerRepository, Host);
        SoundManager = new SoundManager(session, assetRepository, layerRepository);
        TableManager = new TableAssetManager(session, assetRepository, layerRepository);

        if (subscriptions)
            Subscriber.RegisterPreAssetsSubscriptions();
       
        errors = [];

        var recordDictionary = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        foreach (var record in container.Assets)
            recordDictionary[record.AssetID] = record;

        var displaySink = subscriptions ? Host.Display : null;
        displaySink?.BeginTextureUpdates();
        try
        {
            var loadedAssetIds = new HashSet<uint>(container.Assets.Count);
            for (int i = 0; i < layerRepository.LayerCount; i++)
                foreach (var u in layerRepository.GetLayerAssetIDs(i))
                {
                    if (!loadedAssetIds.Add(u))
                        continue;

                    var record = recordDictionary[u];
                    if (record.Game != game || record.Platform != platform)
                        record = record with { Game = game, Platform = platform };

                    var assetHost = CreateAssetHostForStorage(record, testBuild: true, out AssetError error);
                    assetRepository.AddHost(assetHost);

                    if (error.reason != ErrorReason.NoError)
                        errors.Add(error);
                    progressBar?.PerformStep();
                }
        }
        finally
        {
            displaySink?.EndTextureUpdates();
        }

        // TODO: fix this bad code
        if (subscriptions)
        {
            foreach (var jspinfo in assetRepository.Assets.OfType<AssetJSP_INFO>())
                foreach (var (jspAssetID, nodeInfo) in jspinfo.SetJspAssets(GetJspAssets(jspinfo)))
                    Host.Display.AddToJspNodeInfos(jspAssetID, nodeInfo);
        }
        else
        {
            pendingJspInfos = [];
            foreach (var jspinfo in assetRepository.Assets.OfType<AssetJSP_INFO>())
                pendingJspInfos.Add((jspinfo, GetJspAssets(jspinfo)));
        }

        if ((container.Hipb?.HasNoLayers ?? 0) != 0)
        {
            layerRepository.AutoLayers = true;
            layerRepository.ClearLayers();
        }
    }

    public void AttachSubscriptionsAndDisplay(PreDecodedTextureBatch preDecodedTextures = null)
    {
        if (!Subscriber.AttachSubscriptionsAndDisplay(preDecodedTextures))
            return;

        if (pendingJspInfos != null)
        {
            foreach (var (jspinfo, jspAssets) in pendingJspInfos)
                foreach (var (jspAssetID, nodeInfo) in jspinfo.SetJspAssets(jspAssets))
                    Host.Display.AddToJspNodeInfos(jspAssetID, nodeInfo);
            pendingJspInfos = null;
        }
        else
        {
            foreach (var jspinfo in assetRepository.Assets.OfType<AssetJSP_INFO>())
                foreach (var (jspAssetID, nodeInfo) in jspinfo.SetJspAssets(GetJspAssets(jspinfo)))
                    Host.Display.AddToJspNodeInfos(jspAssetID, nodeInfo);
        }
    }

    public void Dispose()
    {
        disposed = true;
        pendingJspInfos = null;
        layerRepository.DisposeSession();
        assetRepository.Dispose();
    }

    public bool LegacySave = false;

    public ArchiveSaveSnapshot CaptureSaveSnapshot(string path = null, bool createBackup = false)
    {
        var container = BuildDetachedContainerSnapshot();
        var target = Path.GetFullPath(path ?? session.CurrentFilePath);
        return new ArchiveSaveSnapshot(container, target, createBackup, includeHipb: !LegacySave);
    }

    public static void WriteSaveSnapshot(ArchiveSaveSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var target = snapshot.TargetPath;
        var temp = Path.Combine(Path.GetDirectoryName(target), $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");

        try
        {
            ArchiveContainerAdapter.Default.Save(snapshot.Container, temp, includeHipb: snapshot.IncludeHipb);
            if (File.Exists(target))
            {
                File.Replace(temp, target, snapshot.CreateBackup ? target + ".bak" : null);
            }
            else
            {
                File.Move(temp, target);
            }
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    public void ApplySavedSnapshot(ArchiveSaveSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.Container.EvilHopArchive != null &&
            EvilHopContainerAdapter.IsArchiveCompatible(
                snapshot.Container.EvilHopArchive,
                session.Game,
                session.Platform,
                session.FormatProfile))
        {
            evilArchive = snapshot.Container.EvilHopArchive;
            if (!layerRepository.AutoLayers)
            {
                layerRepository.DisposeSession();
                ReopenLiveAssetSession(syncLayersFromRepository: true);
            }
        }

        session.CurrentFilePath = snapshot.TargetPath;
    }

    public ArchiveContainer CaptureIniExportSnapshot() => BuildDetachedContainerSnapshot();

    public static void ExportContainerToIni(
        ArchiveContainer container,
        string path,
        bool multiFolder = true,
        bool alphabetical = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArchiveContainerAdapter.Default.ExportToIni(container, path, multiFolder, alphabetical);
    }

    internal ArchiveContainer BuildDetachedContainerSnapshot()
    {
        var container = ArchiveService.BuildContainer(
            session,
            assetRepository.Hosts,
            layerRepository,
            evilHopArchive: null,
            assetSession: null,
            deferEvilHopSerialization: false);

        container.AssetHosts = null;
        container.AssetSession = null;
        container.EmptyAssetOffsets = emptyAssetOffsets;
        container.Package = ClonePackageMetadata(container.Package);
        if (container.Hipb != null)
        {
            container.Hipb = container.Hipb with
            {
                LayerNames = container.Hipb.LayerNames != null
                    ? new Dictionary<int, string>(container.Hipb.LayerNames)
                    : []
            };
        }

        if (container.Layers != null)
        {
            for (int i = 0; i < container.Layers.Count; i++)
            {
                var layer = container.Layers[i];
                if (layer != null)
                {
                    container.Layers[i] = layer with
                    {
                        AssetIds = layer.AssetIds != null ? [.. layer.AssetIds] : []
                    };
                }
            }
        }

        for (int i = 0; i < container.Assets.Count; i++)
        {
            var record = container.Assets[i];
            if (record.Data != null)
                container.Assets[i] = record with { Data = (byte[])record.Data.Clone() };
        }

        return container;
    }

    private static ArchivePackageMetadata ClonePackageMetadata(ArchivePackageMetadata package)
    {
        if (package == null)
            return new ArchivePackageMetadata();

        return package with
        {
            Platform = package.Platform != null ? package.Platform with { } : null
        };
    }

    public void Save(string path = null, bool createBackup = false)
    {
        var liveSession = layerRepository.AutoLayers ? null : layerRepository.AssetSession;
        var container = ArchiveService.BuildContainer(
            session,
            assetRepository.Hosts,
            layerRepository,
            evilArchive,
            liveSession,
            deferEvilHopSerialization: ArchiveContainerAdapter.Default is EvilHopContainerAdapter);

        var target = Path.GetFullPath(path ?? session.CurrentFilePath);
        var temp = Path.Combine(Path.GetDirectoryName(target), $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");

        try
        {
            ArchiveContainerAdapter.Default.Save(container, temp, includeHipb: !LegacySave);
            if (File.Exists(target))
            {
                File.Replace(temp, target, createBackup ? target + ".bak" : null);
            }
            else
            {
                File.Move(temp, target);
            }
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);

            if (container.EvilHopArchive != null)
                evilArchive = container.EvilHopArchive;

            if (liveSession != null && container.AssetSession == null)
            {
                layerRepository.DisposeSession();
                if (!layerRepository.AutoLayers)
                    ReopenLiveAssetSession();
            }
        }

        session.CurrentFilePath = target;
    }

    private void RegisterSessionLifecycleHandlers()
    {
        session.ArchiveHeaderSet += (platform, game, _, _) =>
        {
            layerRepository.DisposeSession();
            InitializeLiveEvilHopArchive(
                retainedArchive: null,
                hipbMetadata: new ArchiveHipbMetadata
                {
                    HasNoLayers = Convert.ToInt32(layerRepository.AutoLayers),
                    ScoobyPlatform = platform,
                    IncrediblesGame = game,
                    LayerNames = layerRepository.GetLayerNames()
                },
                openSession: !layerRepository.AutoLayers,
                populateLayersFromRepository: !layerRepository.AutoLayers);
        };

        layerRepository.AutoLayersChanged += isAutoLayers =>
        {
            if (!isAutoLayers && layerRepository.AssetSession == null)
                ReopenLiveAssetSession(syncLayersFromRepository: true);
        };
    }

    private void InitializeLiveEvilHopArchive(
        EvilHop.Archive retainedArchive,
        ArchiveHipbMetadata hipbMetadata,
        bool openSession,
        bool populateLayersFromRepository)
    {
        var activeProfile = session.FormatProfile;
        var serializer = Serializer.Create(activeProfile);
        bool reusedRetained = retainedArchive != null &&
            EvilHopContainerAdapter.IsArchiveCompatible(retainedArchive, session.Game, session.Platform, activeProfile);

        evilArchive = reusedRetained
            ? (retainedArchive.Serializer.Profile == activeProfile
                ? retainedArchive
                : new EvilHop.Archive(serializer, retainedArchive.Roots))
            : EvilHop.Archive.Create(serializer);

        if (!reusedRetained)
        {
            var packBlock = evilArchive.Roots.OfType<Package>().FirstOrDefault();
            if (packBlock != null)
                EvilHopContainerAdapter.ApplyPackageMetadata(evilArchive.Serializer, packBlock, session.Package, session.Game);
        }

        HIPB hipbBlock;
        (evilArchive, hipbBlock) = EvilHopContainerAdapter.EnsureHipbRoot(evilArchive, hipbMetadata);

        if (!openSession)
            return;

        var liveSession = EvilHopContainerAdapter.OpenAssets(evilArchive, session.Platform);
        if (populateLayersFromRepository || !reusedRetained)
            SyncRepositoryLayersToSession(liveSession, hipbBlock);

        layerRepository.AttachSession(liveSession, hipbBlock);
    }

    private void ReopenLiveAssetSession(bool syncLayersFromRepository = false)
    {
        if (evilArchive == null || !EvilHopContainerAdapter.IsArchiveCompatible(evilArchive, session.Game, session.Platform, session.FormatProfile))
        {
            InitializeLiveEvilHopArchive(
                retainedArchive: null,
                hipbMetadata: new ArchiveHipbMetadata
                {
                    HasNoLayers = 0,
                    ScoobyPlatform = session.Platform,
                    IncrediblesGame = session.Game,
                    LayerNames = layerRepository.GetLayerNames()
                },
                openSession: true,
                populateLayersFromRepository: true);
            return;
        }

        HIPB hipbBlock;
        (evilArchive, hipbBlock) = EvilHopContainerAdapter.EnsureHipbRoot(evilArchive, new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = session.Platform,
            IncrediblesGame = session.Game,
            LayerNames = layerRepository.GetLayerNames()
        });

        var liveSession = EvilHopContainerAdapter.OpenAssets(evilArchive, session.Platform);
        if (syncLayersFromRepository || liveSession.Layers.Count != layerRepository.LayerCount)
            SyncRepositoryLayersToSession(liveSession, hipbBlock);

        layerRepository.AttachSession(liveSession, hipbBlock);
    }

    private void SyncRepositoryLayersToSession(EvilHop.Assets.AssetSession liveSession, HIPB hipbBlock)
    {
        while (liveSession.Layers.Count > 0)
            liveSession.RemoveLayer(liveSession.Layers[liveSession.Layers.Count - 1]);

        hipbBlock?.LayerNames.Clear();

        var entries = layerRepository.ToLayerEntries().ToList();
        var names = layerRepository.GetLayerNames();
        for (int i = 0; i < entries.Count; i++)
        {
            var evilLayer = liveSession.InsertLayer(i, entries[i].Type);
            evilLayer.DebugValue = unchecked((uint)entries[i].DebugValue);
            if (hipbBlock != null && names.TryGetValue(i, out string name) && !string.IsNullOrWhiteSpace(name))
                hipbBlock.LayerNames[i] = name;
        }
    }

    public void ExportToIni(string path)
    {
        try
        {
            var container = ArchiveService.BuildContainer(session, assetRepository.Hosts, layerRepository);
            ArchiveContainerAdapter.Default.ExportToIni(container, path, true, true);
        }
        catch (Exception ex)
        {
            Host.Prompts.ShowMessage(ex.Message);
        }
    }

    public bool ContainsAsset(uint assetID) => assetRepository.Contains(assetID);

    public bool ContainsAsset(Asset asset) => assetRepository.Contains(asset);

    public bool ContainsAssetWithType(AssetType assetType) => assetRepository.ContainsType(assetType);

    public bool ContainsAssetWithType(AssetKind assetKind) => assetRepository.ContainsKind(assetKind);

    public Asset GetAsset(uint key) => assetRepository.Get(key);

    public T GetAsset<T>(uint key) where T : Asset => assetRepository.Get<T>(key);

    public bool TryGetAsset<T>(uint key, out T asset) where T : Asset => assetRepository.TryGet(key, out asset);

    public AssetHost GetHost(uint key) => assetRepository.GetHost(key);

    public bool TryGetHost(uint key, out AssetHost host) => assetRepository.TryGetHost(key, out host);

    public IEnumerable<Asset> Assets => assetRepository.Assets;

    public IEnumerable<AssetHost> Hosts => assetRepository.Hosts;

    public int AssetCount => assetRepository.Hosts.Count();

    public IEnumerable<AssetType> AssetTypes => assetRepository.AssetTypes;

    public List<Asset> FindWhoTargets(uint assetID) => assetRepository.FindWhoTargets(assetID);

    public List<AssetHost> FindWhoTargetsHosts(uint assetID) => assetRepository.FindWhoTargetsHosts(assetID);

    public bool HasWhoTargets(uint assetID) => assetRepository.HasWhoTargets(assetID);

    public Asset AddNewAsset(Asset asset, int layerIndex)
    {
        var host = CreateAssetHostForStorage(asset, session.Game, session.Platform, session.FormatProfile);
        AddNewAssetHost(host, layerIndex);
        return host.LegacyAsset ?? asset;
    }

    public AssetHost AddNewAssetHost(AssetHost host, int layerIndex)
    {
        ArgumentNullException.ThrowIfNull(host);
        layerRepository.AddAsset(layerIndex, host.AssetID);
        assetRepository.AddHost(host);
        return host;
    }

    public AssetHost AddNewAssetHost(AssetRecord record, int layerIndex)
    {
        var host = CreateAssetHostForStorage(record, testBuild: false, out _);
        return AddNewAssetHost(host, layerIndex);
    }

    public Asset AddNewAsset(AssetRecord record, int layerIndex)
    {
        var host = AddNewAssetHost(record, layerIndex);
        return host.LegacyAsset;
    }

    public List<Asset> ImportAssets(IEnumerable<AssetRecord> records, int layerIndex, bool overwrite)
    {
        var hosts = ImportAssetHosts(records, layerIndex, overwrite);
        return hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset).ToList();
    }

    public List<AssetHost> ImportAssetHosts(IEnumerable<AssetRecord> records, int layerIndex, bool overwrite)
    {
        var result = new List<AssetHost>();
        using var soundBatch = SoundManager.BeginSoundInfoBatch();

        foreach (AssetRecord record in records)
        {
            var current = record;
            bool reassignedId = false;
            try
            {
                if (ContainsAsset(current.AssetID))
                {
                    if (overwrite)
                    {
                        RemoveAsset(current.AssetID);
                    }
                    else
                    {
                        var assetName = AssetService.GetUniqueAssetName(current.AssetName, current.AssetID, false, false, ContainsAsset);
                        current = current with
                        {
                            AssetName = assetName,
                            AssetID = new AssetID(assetName)
                        };
                        reassignedId = true;
                    }
                }

                var host = AddNewAssetHost(current, layerIndex);
                if (reassignedId)
                    host.SyncEmbeddedSelfIds(force: true);

                if (host.LegacyAsset is AssetSound sound)
                    SoundManager.AddToSoundInfo(sound);

                result.Add(host);
            }
            catch (Exception ex)
            {
                Host.Prompts.ShowMessage($"Unable to import asset [{current.AssetID:X8}] {current.AssetName}: {ex.Message}");
            }
        }

        return result;
    }

    public List<Asset> AddMultipleAssets(IEnumerable<Asset> assets, int layerIndex, bool overwrite)
    {
        var hosts = AddMultipleAssetHosts(
            assets.Select(asset => AssetHost.FromLegacy(asset, session.Platform, asset.alignment, session.FormatProfile)),
            layerIndex,
            overwrite);
        return hosts.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset).ToList();
    }

    public List<AssetHost> AddMultipleAssetHosts(IEnumerable<AssetHost> hosts, int layerIndex, bool overwrite)
    {
        var result = new List<AssetHost>();
        using var soundBatch = SoundManager.BeginSoundInfoBatch();

        foreach (AssetHost host in hosts)
        {
            var current = host;
            try
            {
                if (ContainsAsset(current.AssetID))
                {
                    if (overwrite)
                    {
                        RemoveAsset(current.AssetID);
                    }
                    else
                    {
                        var assetName = AssetService.GetUniqueAssetName(current.AssetName, current.AssetID, false, false, ContainsAsset);
                        current.AssetName = assetName;
                        current.AssetID = new AssetID(assetName);
                    }
                }

                if (!current.IsEvilHopBacked && current.LegacyAsset != null &&
                    IsLegacyAssetEligibleForEvilHopPromotion(current.LegacyAsset))
                {
                    var record = current.ToAssetRecord(Game, Platform);
                    current = PromoteLegacyRecordToEvilHop(
                        record,
                        current.LegacyAsset,
                        Game,
                        Platform,
                        session.FormatProfile,
                        current.Alignment,
                        allowDefaultOnEmptyData: false);
                }

                AddNewAssetHost(current, layerIndex);

                if (current.LegacyAsset is AssetSound sound)
                    SoundManager.AddToSoundInfo(sound);

                result.Add(current);
            }
            catch (Exception ex)
            {
                Host.Prompts.ShowMessage($"Unable to add asset [{current.AssetID:X8}] {current.AssetName}: {ex.Message}");
            }
        }

        foreach (AssetHost host in result)
        {
            // process jsp info and set game later, to make sure any jsps are in archive already and we detect the game conversion
            if (host.LegacyAsset is AssetJSP_INFO jspInfo)
            {
                if ((jspInfo.game >= GameVersion.Incredibles && Game == GameVersion.BFBB) || (jspInfo.game == GameVersion.BFBB && Game >= GameVersion.Incredibles))
                {
                    if (Host.Prompts.Confirm("The JSPINFO asset you are about to paste might not be compatible with the destination game if using native data, but can be converted. Convert?",
                        $"JSPINFO: Convert to {(Game == GameVersion.BFBB ? "Legacy" : "Newer")} Format", ArchivePromptIcon.Question))
                    {
                        if (jspInfo.JSP_AssetIDs.Length != jspInfo.JSP_AssetIDs.Sum(u => ContainsAsset(u) ? 1 : 0))
                        {
                            Host.Prompts.ShowMessage("One or more of the JSP assets referenced by this JSPINFO asset is missing from the archive. " +
                                "In order to convert the JSPINFO asset, please make sure all of the specified JSP AssetIDs exists in the target archive.", "JSPINFO: Cannot find JSP assets",
                                ArchivePromptIcon.Warning);
                            host.SetArchiveTarget(Game, Platform, session.FormatProfile);
                            continue;
                        }

                        try
                        {
                            if (Game == GameVersion.BFBB)
                                JSPService.ConvertJSPINFOToLegacyFormat(jspInfo, GetAsset);
                            else
                                JSPService.ConvertJSPINFOToNewerFormat(jspInfo, GetAsset, Platform);
                        }
                        catch (Exception ex)
                        {
                            Host.Prompts.ShowMessage($"There was an error converting the JSPINFO asset [{jspInfo.assetID:X8}] {jspInfo.assetName}: {ex.Message}", "JSPINFO: Conversion Error", ArchivePromptIcon.Error);
                        }
                    }
                }
            }

            host.SetArchiveTarget(Game, Platform, session.FormatProfile);
        }

        return result;
    }

    public void RemoveAssets(IEnumerable<uint> assetIDs, bool removeSound = true)
    {
        using var soundBatch = SoundManager.BeginSoundInfoBatch();
        foreach (var u in assetIDs.ToList())
            RemoveAsset(u, removeSound);
    }

    public void RemoveAsset(uint assetID, bool removeSound = true)
    {
        layerRepository.RemoveAsset(assetID);
        RemoveAssetFromRepository(assetID, removeSound);
    }

    private void RemoveAssetFromRepository(uint assetID, bool removeSound)
    {
        if (removeSound && assetRepository.TryGetHost(assetID, out var host))
            SoundManager.RemoveFromSoundInfo(assetID, host.AssetType);

        assetRepository.Remove(assetID);
    }

    // note: this method removes the previous asset instance from the repository and replaces it with a new one
    public void SetAssetData(uint assetID, byte[] data, GameVersion game, Platform platform)
    {
        if (!assetRepository.TryGetHost(assetID, out var existingHost))
            return;

        var record = new AssetRecord
        {
            AssetID = existingHost.AssetID,
            AssetKind = existingHost.AssetKind,
            Flags = existingHost.Flags,
            AssetName = existingHost.AssetName,
            AssetFileName = existingHost.AssetFileName,
            Checksum = existingHost.Checksum,
            CustomAssetTypeCode = existingHost.CustomAssetTypeCode ?? (existingHost.AssetType.IsKnownAssetType() ? null : existingHost.AssetType.GetCode()),
            Data = data,
            Game = game,
            Platform = platform,
            Alignment = existingHost.Alignment
        };

        try
        {
            var newHost = CreateAssetHostForStorage(record, testBuild: false, out _);
            newHost.IsInvisible = existingHost.IsInvisible;
            assetRepository.AddHost(newHost);
        }
        catch (Exception e)
        {
            Host.Prompts.ShowMessage($"There was an error performing the asset property change operation: {e.Message}");
        }
    }

    private static FormatProfile ResolveFormatProfile(FormatProfile profile, GameVersion game, Platform platform) =>
        ArchiveSession.ResolveFormatProfile(profile, game, platform);

    private AssetHost CreateAssetHostForStorage(AssetRecord record, bool testBuild, out AssetError error) =>
        CreateAssetHostForStorage(record, session.Game, session.Platform, testBuild, out error, session.FormatProfile);

    private static bool IsLegacyAssetEligibleForEvilHopPromotion(Asset legacyAsset) =>
        EvilHopStoragePolicy.IsOptInKind(legacyAsset.AssetKind) ||
        (!legacyAsset.AssetKind.IsDynamic &&
         !legacyAsset.AssetKind.IsJspInfo &&
         EvilHopStoragePolicy.IsOptInPayloadAssetType(legacyAsset.assetType) &&
         legacyAsset.GetType() == typeof(AssetGeneric));

    private static AssetHost PromoteLegacyRecordToEvilHop(
        AssetRecord record,
        Asset legacyAsset,
        GameVersion game,
        Platform platform,
        FormatProfile resolvedProfile,
        int alignment,
        bool allowDefaultOnEmptyData)
    {
        if (!EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, game, platform))
            return AssetHost.FromLegacy(legacyAsset, platform, alignment, resolvedProfile);

        AssetHost host;
        if (allowDefaultOnEmptyData && (record.Data == null || record.Data.Length == 0))
        {
            host = CreateDefaultAssetHost(record, game, platform, out _, resolvedProfile);
        }
        else
        {
            var retailProfile = Serializer.Create(game, platform).Profile;
            host = CreateAssetHostForStorage(record, game, platform, testBuild: false, out _, retailProfile);
            if (host.IsEvilHopBacked)
                host.SetArchiveTarget(game, platform, resolvedProfile);
        }

        return host.IsEvilHopBacked
            ? host
            : AssetHost.FromLegacy(legacyAsset, platform, alignment, resolvedProfile);
    }

    internal static AssetHost CreateAssetHostForStorage(Asset legacyAsset, GameVersion game, Platform platform, FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(legacyAsset);

        var resolvedProfile = ResolveFormatProfile(formatProfile, game, platform);
        if (!IsLegacyAssetEligibleForEvilHopPromotion(legacyAsset))
            return AssetHost.FromLegacy(legacyAsset, platform, legacyAsset.alignment, resolvedProfile);

        legacyAsset.SetGame(game);
        var record = AssetService.BuildAssetRecord(legacyAsset, platform);
        return PromoteLegacyRecordToEvilHop(
            record,
            legacyAsset,
            game,
            platform,
            resolvedProfile,
            legacyAsset.alignment,
            allowDefaultOnEmptyData: false);
    }

    public AssetHost CreateDefaultAssetHost(AssetRecord record, out AssetError error) =>
        CreateDefaultAssetHost(record, session.Game, session.Platform, out error, session.FormatProfile);

    internal static AssetHost CreateDefaultAssetHost(Asset legacyAsset, GameVersion game, Platform platform, FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(legacyAsset);

        var resolvedProfile = ResolveFormatProfile(formatProfile, game, platform);
        if (!IsLegacyAssetEligibleForEvilHopPromotion(legacyAsset))
            return AssetHost.FromLegacy(legacyAsset, platform, legacyAsset.alignment, resolvedProfile);

        legacyAsset.SetGame(game);
        var record = AssetService.BuildAssetRecord(legacyAsset, platform);
        return PromoteLegacyRecordToEvilHop(
            record,
            legacyAsset,
            game,
            platform,
            resolvedProfile,
            legacyAsset.alignment,
            allowDefaultOnEmptyData: true);
    }

    public static AssetHost CreateDefaultAssetHost(
        AssetRecord record,
        GameVersion defaultGame,
        Platform defaultPlatform,
        out AssetError error,
        FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        var resolvedGame = record.Game ?? defaultGame;
        var resolvedPlatform = record.Platform ?? defaultPlatform;
        var resolvedProfile = ResolveFormatProfile(formatProfile, resolvedGame, resolvedPlatform);
        var normalized = record.Game == resolvedGame && record.Platform == resolvedPlatform
            ? record
            : record with { Game = resolvedGame, Platform = resolvedPlatform };

        if ((normalized.Data == null || normalized.Data.Length == 0)
            && EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(normalized, resolvedGame, resolvedPlatform, out var defaultRecord, resolvedProfile))
        {
            normalized = defaultRecord;
        }

        return CreateAssetHostForStorage(normalized, resolvedGame, resolvedPlatform, testBuild: false, out error, resolvedProfile);
    }

    internal static AssetHost CreateAssetHostForStorage(
        AssetRecord record,
        GameVersion defaultGame,
        Platform defaultPlatform,
        bool testBuild,
        out AssetError error,
        FormatProfile formatProfile = null)
    {
        var resolvedGame = record.Game ?? defaultGame;
        var resolvedPlatform = record.Platform ?? defaultPlatform;
        var resolvedProfile = ResolveFormatProfile(formatProfile, resolvedGame, resolvedPlatform);
        var normalized = record.Game == resolvedGame && record.Platform == resolvedPlatform
            ? record
            : record with { Game = resolvedGame, Platform = resolvedPlatform };

        if (EvilHopStoragePolicy.ShouldStoreAsEvilHop(normalized, resolvedGame, resolvedPlatform)
            && normalized.Data is { Length: > 0 })
        {
            AssetError fallbackError = new()
            {
                reason = ErrorReason.NoError,
                assetType = normalized.AssetKind,
                assetID = normalized.AssetID,
                assetName = normalized.AssetName
            };

            var host = AssetHost.FromRecord(
                normalized,
                preferEvilHop: true,
                legacyFallback: r => AssetService.ConvertRecordToAsset(r, testBuild, out fallbackError),
                formatProfile: resolvedProfile);

            error = host.IsEvilHopBacked
                ? new AssetError
                {
                    reason = ErrorReason.NoError,
                    assetType = normalized.AssetKind,
                    assetID = normalized.AssetID,
                    assetName = normalized.AssetName
                }
                : fallbackError;
            return host;
        }

        var legacy = AssetService.ConvertRecordToAsset(normalized, testBuild, out error);
        return AssetHost.FromLegacy(legacy, resolvedPlatform, normalized.Alignment, resolvedProfile);
    }

    public int LayerCount => layerRepository.LayerCount;

    public bool AutoLayers => layerRepository.AutoLayers;

    public int GetLayerType(int index) => LayerService.LayerTypeGenericToSpecific(GetLayerTypeGeneric(index), Game);

    public string GetLayerName(int index) => layerRepository.GetLayerName(index);

    public LayerType GetLayerTypeGeneric(int index) => layerRepository.GetLayerType(index);

    public void SetGameSpecificLayerType(int index, int type) => SetLayerType(index, LayerService.LayerTypeSpecificToGeneric(type, Game));

    public void SetLayerType(int index, LayerType type) => layerRepository.SetLayerType(index, type);

    public string LayerToString(int index) => layerRepository.LayerToString(index);

    public IEnumerable<uint> GetLayerAssetIDs(int layer) => layerRepository.AutoLayers ? assetRepository.Hosts.Select(h => h.AssetID) : layerRepository.GetLayerAssetIDs(layer);

    public int GetFirstActiveLayerIndex() => layerRepository.GetFirstActiveLayerIndex();

    public int AddLayer(LayerType layerType = LayerType.Default, int index = -1) => layerRepository.Add(layerType, index);

    public void RemoveLayer(int index)
    {
        var assetIDs = GetLayerAssetIDs(index).Reverse().ToList();
        using var soundBatch = SoundManager.BeginSoundInfoBatch();
        foreach (var assetID in assetIDs)
            RemoveAssetFromRepository(assetID, true);
        layerRepository.RemoveLayer(index);
    }

    public void RemoveLayerOfType(LayerType type) => layerRepository.RemoveLayersOfType(type);

    public bool MoveLayerUp(int index) => layerRepository.MoveLayerUp(index);

    public bool MoveLayerDown(int index) => layerRepository.MoveLayerDown(index);

    public int GetLayerFromAssetID(uint assetID) => layerRepository.GetLayerFromAssetID(assetID);

    public bool RenameLayer(int index, string name) => layerRepository.RenameLayer(index, name);

    public IEnumerable<AssetKind> AssetTypesOnLayer(int index) => layerRepository.AutoLayers ?
        assetRepository.Hosts.Select(h => h.AssetKind).Distinct() :
        layerRepository.GetLayerAssetIDs(index).Select(u => assetRepository.GetHost(u).AssetKind).Distinct();

    public int GetOrCreateLayerOfType(LayerType layerType) => layerRepository.GetOrCreateLayerOfType(layerType);

    public int CreateNewTextureLayer() => layerRepository.CreateNewTextureLayer();

    public byte[] GetSoundData(uint assetID, byte[] previousData) => SoundManager.GetCompleteSoundData(assetID, GetHost(assetID).AssetType, previousData);

    public List<AssetHost> ImportSoundHosts(IEnumerable<AssetSound> sounds, bool forceOverwrite)
    {
        var soundList = sounds as IList<AssetSound> ?? sounds.ToList();
        if (soundList.Count == 0)
            return [];

        var sramLayer = GetOrCreateLayerOfType(LayerType.SRAM);
        TableManager.GetSNDIHost(true);

        var hosts = new List<AssetHost>();
        using var soundBatch = SoundManager.BeginSoundInfoBatch();

        foreach (var asset in soundList)
        {
            if (ContainsAsset(asset.assetID))
            {
                bool shouldOverwrite = forceOverwrite ||
                    Host.Prompts.Confirm($"Asset [{asset.assetID:X8}] {asset.assetName} already present in archive. Do you wish to overwrite it?", "Warning", ArchivePromptIcon.Warning);

                if (shouldOverwrite)
                    RemoveAsset(asset.assetID, true);
                else
                    continue;
            }

            try
            {
                var host = CreateAssetHostForStorage(asset, session.Game, session.Platform, session.FormatProfile);
                AddNewAssetHost(host, sramLayer);
                if (host.LegacyAsset is AssetSound sound)
                    SoundManager.AddToSoundInfo(sound);
                hosts.Add(host);
            }
            catch (Exception ex)
            {
                Host.Prompts.ShowMessage(ex.Message, "Error", ArchivePromptIcon.Error);
            }
        }

        return hosts;
    }

    public IEnumerable<Asset> ImportSounds(IEnumerable<AssetSound> sounds, bool forceOverwrite) =>
        ImportSoundHosts(sounds, forceOverwrite)
            .Where(h => h.LegacyAsset != null)
            .Select(h => h.LegacyAsset)
            .ToList();

    public AssetJSP[] GetJspAssets(AssetJSP_INFO jspInfo)
    {
        var result = new List<AssetJSP>();

        if (jspInfo.JSP_AssetIDs != null && jspInfo.JSP_AssetIDs.Length > 0)
        {
            foreach (var u in jspInfo.JSP_AssetIDs)
                if (GetAsset(u) is AssetJSP jsp)
                    result.Add(jsp);
            return result.ToArray();
        }

        var layerIndex = GetLayerFromAssetID(jspInfo.assetID);
        for (int i = layerIndex - 3; i < layerIndex; i++)
            if (i > 0 && i < LayerCount)
            {
                if (GetLayerTypeGeneric(i) == LayerType.BSP)
                {
                    foreach (var u in GetLayerAssetIDs(i))
                        if (GetAsset(u) is AssetJSP jsp)
                            result.Add(jsp);
                }
                else if (GetLayerTypeGeneric(i) == LayerType.JSPInfo)
                    result.Clear();
            }
        return result.ToArray();
    }
}
