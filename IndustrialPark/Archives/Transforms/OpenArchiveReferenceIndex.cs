using IndustrialPark.Assets;
using System.Collections.Generic;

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

                    if (openHost.LegacyAsset is AssetANIM_V1)
                        continue;

                    if (openHost.LegacyAsset is AssetCRDT or AssetCSN or AssetJSP_INFO or AssetDSCO)
                    {
                        fallbackHosts ??= new List<AssetHost>();
                        fallbackHosts.Add(openHost);
                        continue;
                    }

                    foreach (uint referencedId in openHost.GetHierarchy())
                        referencedIds.Add(referencedId);
                }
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
