using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Threading;

namespace IndustrialPark.Archives;

public sealed class OpenArchiveReferenceIndex
{
    private readonly HashSet<uint> referencedIds;
    private readonly List<AssetHost> fallbackHosts;

    private OpenArchiveReferenceIndex(HashSet<uint> referencedIds, List<AssetHost> fallbackHosts)
    {
        this.referencedIds = referencedIds;
        this.fallbackHosts = fallbackHosts;
    }

    internal static AssetHost[] CaptureWorkspaceHosts(IArchiveWorkspaceHost workspace)
    {
        var effectiveWorkspace = workspace ?? ArchiveHostDefaults.Current.Workspace;
        if (effectiveWorkspace?.OpenArchives == null)
            return Array.Empty<AssetHost>();

        var openArchives = new List<Archive>(4);
        int totalCount = 0;
        foreach (var openArchive in effectiveWorkspace.OpenArchives)
        {
            if (openArchive == null)
                continue;
            openArchives.Add(openArchive);
            totalCount += openArchive.AssetCount;
        }

        if (totalCount == 0)
            return Array.Empty<AssetHost>();

        var hosts = new AssetHost[totalCount];
        int index = 0;
        for (int a = 0; a < openArchives.Count; a++)
        {
            foreach (var openHost in openArchives[a].Hosts)
            {
                if (openHost == null)
                    continue;

                if (index == hosts.Length)
                    Array.Resize(ref hosts, hosts.Length * 2);
                hosts[index++] = openHost;
            }
        }

        if (index == 0)
            return Array.Empty<AssetHost>();
        if (index != hosts.Length)
            Array.Resize(ref hosts, index);
        return hosts;
    }

    public static OpenArchiveReferenceIndex Build(IArchiveWorkspaceHost workspace)
    {
        var effectiveWorkspace = workspace ?? ArchiveHostDefaults.Current.Workspace;
        var referencedIds = new HashSet<uint>();
        List<AssetHost> fallbackHosts = null;

        if (effectiveWorkspace?.OpenArchives != null)
        {
            foreach (var openArchive in effectiveWorkspace.OpenArchives)
            {
                if (openArchive == null)
                    continue;

                foreach (var openHost in openArchive.Hosts)
                {
                    if (openHost == null)
                        continue;

                    if (openHost.AssetType == AssetType.Animation)
                        continue;

                    if (openHost.LegacyAsset is AssetCSN or AssetJSP_INFO)
                    {
                        fallbackHosts ??= new List<AssetHost>();
                        fallbackHosts.Add(openHost);
                        continue;
                    }

                    openHost.CollectHierarchy(referencedIds);
                }
            }
        }

        return new OpenArchiveReferenceIndex(referencedIds, fallbackHosts);
    }

    public static OpenArchiveReferenceIndex Build(
        IReadOnlyList<AssetHost> workspaceHosts,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var referencedIds = new HashSet<uint>();
        List<AssetHost> fallbackHosts = null;

        if (workspaceHosts != null)
        {
            for (int i = 0; i < workspaceHosts.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                AssetHost openHost = workspaceHosts[i];
                if (openHost == null)
                    continue;

                if (openHost.AssetType == AssetType.Animation)
                    continue;

                if (openHost.LegacyAsset is AssetCSN or AssetJSP_INFO)
                {
                    fallbackHosts ??= new List<AssetHost>();
                    fallbackHosts.Add(openHost);
                    continue;
                }

                openHost.CollectHierarchy(referencedIds);
            }
        }

        return new OpenArchiveReferenceIndex(referencedIds, fallbackHosts);
    }

    public bool HasReference(uint assetId)
    {
        if (referencedIds.Contains(assetId))
            return true;

        if (fallbackHosts != null)
        {
            for (int i = 0; i < fallbackHosts.Count; i++)
            {
                if (fallbackHosts[i].HasReference(assetId))
                    return true;
            }
        }

        return false;
    }
}
