using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;

namespace IndustrialPark.ArchiveEditors;

internal sealed class MultiAssetEditorSession
{
    private readonly AssetHost[] hosts;
    private readonly Archive[] ownerArchives;
    private readonly Dictionary<AssetHost, Archive> ownerByHost;
    private readonly Action onExternalHostChanged;
    private bool isSubscribed;
    private int suppressionDepth;

    public MultiAssetEditorSession(
        AssetHost[] hosts,
        Archive ownerArchive,
        Action onExternalHostChanged = null)
        : this(
            hosts,
            ResolveOwnerArchives(hosts, ownerArchive, resolveArchive: null),
            onExternalHostChanged)
    {
    }

    public MultiAssetEditorSession(
        AssetHost[] hosts,
        Func<AssetHost, Archive> resolveArchive,
        Action onExternalHostChanged = null)
        : this(
            hosts,
            ResolveOwnerArchives(hosts, explicitArchive: null, resolveArchive),
            onExternalHostChanged)
    {
    }

    public MultiAssetEditorSession(
        AssetHost[] hosts,
        Archive[] ownerArchives,
        Action onExternalHostChanged = null)
    {
        this.hosts = hosts ?? throw new ArgumentNullException(nameof(hosts));
        if (ownerArchives == null)
        {
            this.ownerArchives = new Archive[this.hosts.Length];
        }
        else if (ownerArchives.Length != this.hosts.Length)
        {
            throw new ArgumentException(
                $"Owner archive count ({ownerArchives.Length}) must match host count ({this.hosts.Length}).",
                nameof(ownerArchives));
        }
        else
        {
            this.ownerArchives = (Archive[])ownerArchives.Clone();
        }

        this.ownerByHost = new Dictionary<AssetHost, Archive>(this.hosts.Length, ReferenceEqualityComparer.Instance);
        RebuildOwnerIndex();
        this.onExternalHostChanged = onExternalHostChanged;
        AttachAll();
    }

    public AssetHost[] AssetHosts => hosts;
    public int SlotCount => hosts.Length;
    public bool IsSubscribed => isSubscribed;
    public bool IsSuppressingNotifications => suppressionDepth > 0;

    public Archive GetOwnerArchive(int index) => ownerArchives[index];

    public bool TryGetOwnerArchive(AssetHost host, out Archive archive)
    {
        if (host != null)
        {
            if (ownerByHost.TryGetValue(host, out archive))
                return archive != null;

            for (int i = 0; i < hosts.Length; i++)
            {
                if (HostMatches(hosts[i], host))
                {
                    archive = ownerArchives[i];
                    return archive != null;
                }
            }
        }

        archive = null;
        return false;
    }

    public static Archive[] ResolveOwnerArchives(
        IReadOnlyList<AssetHost> hosts,
        Archive explicitArchive,
        Func<AssetHost, Archive> resolveArchive)
    {
        if (hosts == null)
            return Array.Empty<Archive>();

        var result = new Archive[hosts.Count];
        for (int i = 0; i < hosts.Count; i++)
        {
            if (explicitArchive != null)
                result[i] = explicitArchive;
            else if (hosts[i] != null)
                result[i] = resolveArchive?.Invoke(hosts[i]);
        }

        return result;
    }

    public static bool HostMatches(AssetHost slotHost, AssetHost targetHost)
    {
        if (slotHost == null || targetHost == null)
            return false;
        if (ReferenceEquals(slotHost, targetHost))
            return true;
        if (targetHost.LegacyAsset != null && ReferenceEquals(slotHost.LegacyAsset, targetHost.LegacyAsset))
            return true;
        if (targetHost.EvilHopAsset != null && ReferenceEquals(slotHost.EvilHopAsset, targetHost.EvilHopAsset))
            return true;
        return false;
    }

    public static bool HostMatches(AssetHost slotHost, Asset targetAsset) =>
        slotHost != null && targetAsset != null && ReferenceEquals(slotHost.LegacyAsset, targetAsset);

    public bool ContainsHost(AssetHost host)
    {
        if (host == null)
            return false;

        for (int i = 0; i < hosts.Length; i++)
        {
            if (HostMatches(hosts[i], host))
                return true;
        }

        return false;
    }

    public bool ContainsAsset(Asset asset)
    {
        if (asset == null)
            return false;

        for (int i = 0; i < hosts.Length; i++)
        {
            if (HostMatches(hosts[i], asset))
                return true;
        }

        return false;
    }

    public static bool ReplaceMatchingHosts(
        AssetHost[] hosts,
        Archive[] ownerArchives,
        Archive targetArchive,
        AssetHost newHost)
    {
        if (hosts == null || newHost == null || ownerArchives == null || ownerArchives.Length != hosts.Length)
            return false;

        bool replaced = false;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (MatchesRebindSlot(hosts[i], ownerArchives[i], targetArchive, newHost))
            {
                hosts[i] = newHost;
                replaced = true;
            }
        }

        return replaced;
    }

    public bool TryRebind(Archive targetArchive, AssetHost newHost)
    {
        if (newHost == null)
            return false;

        bool replaced = false;
        for (int i = 0; i < hosts.Length; i++)
        {
            if (!MatchesRebindSlot(hosts[i], ownerArchives[i], targetArchive, newHost))
                continue;

            if (isSubscribed)
                UnsubscribeHost(hosts[i]);

            hosts[i] = newHost;

            if (isSubscribed)
                SubscribeHost(newHost);

            replaced = true;
        }

        if (replaced)
            RebuildOwnerIndex();

        return replaced;
    }

    private void RebuildOwnerIndex()
    {
        ownerByHost.Clear();
        for (int i = 0; i < hosts.Length; i++)
        {
            if (hosts[i] != null)
                ownerByHost.TryAdd(hosts[i], ownerArchives[i]);
        }
    }

    public IDisposable SuppressNotifications()
    {
        suppressionDepth++;
        return new SuppressionScope(this);
    }

    public void DetachAll()
    {
        if (!isSubscribed)
            return;

        for (int i = 0; i < hosts.Length; i++)
            UnsubscribeHost(hosts[i]);

        isSubscribed = false;
    }

    private void AttachAll()
    {
        if (isSubscribed)
            return;

        for (int i = 0; i < hosts.Length; i++)
            SubscribeHost(hosts[i]);

        isSubscribed = true;
    }

    private void SubscribeHost(AssetHost host)
    {
        if (host == null)
            return;

        if (host.LegacyAsset != null)
            host.LegacyAsset.PropertyChanged += OnHostChanged;
        else
            host.AssetPropertyChanged += OnHostChanged;
    }

    private void UnsubscribeHost(AssetHost host)
    {
        if (host == null)
            return;

        if (host.LegacyAsset != null)
            host.LegacyAsset.PropertyChanged -= OnHostChanged;
        else
            host.AssetPropertyChanged -= OnHostChanged;
    }

    private void OnHostChanged(bool hard)
    {
        if (!isSubscribed || suppressionDepth > 0)
            return;

        onExternalHostChanged?.Invoke();
    }

    private static bool MatchesRebindSlot(
        AssetHost slotHost,
        Archive slotArchive,
        Archive targetArchive,
        AssetHost newHost) =>
        slotHost != null &&
        ReferenceEquals(slotArchive, targetArchive) &&
        slotHost.AssetID == newHost.AssetID &&
        slotHost.AssetType == newHost.AssetType;

    private sealed class SuppressionScope(MultiAssetEditorSession session) : IDisposable
    {
        private MultiAssetEditorSession session = session;

        public void Dispose()
        {
            var current = session;
            if (current == null)
                return;

            session = null;
            if (current.suppressionDepth > 0)
                current.suppressionDepth--;
        }
    }
}
