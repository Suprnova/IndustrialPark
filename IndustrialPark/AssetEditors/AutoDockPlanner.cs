using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

public static class AutoDockPlanner
{
    public static IReadOnlyList<AssetHost> PlanAutoDockedHosts(
        IEnumerable<AssetHost> hosts,
        int maxDockedEditors = MainForm.MaxDockedEditors)
    {
        if (hosts == null || maxDockedEditors <= 0)
            return Array.Empty<AssetHost>();

        var hostList = hosts as IReadOnlyList<AssetHost> ?? hosts.ToList();
        if (hostList.Count == 0)
            return Array.Empty<AssetHost>();

        var selected = new List<AssetHost>(Math.Min(hostList.Count, maxDockedEditors));
        var seenHosts = new HashSet<AssetHost>(ReferenceEqualityComparer.Instance);
        HashSet<Asset> seenLegacy = null;
        HashSet<EvilHop.Assets.Asset> seenEvilHop = null;

        for (int i = hostList.Count - 1; i >= 0 && selected.Count < maxDockedEditors; i--)
        {
            var host = hostList[i];
            if (!InternalEditorActionHelper.CanDockAssetEditor(host))
                continue;

            if (!seenHosts.Add(host))
                continue;

            if (host.LegacyAsset != null)
            {
                seenLegacy ??= new HashSet<Asset>(ReferenceEqualityComparer.Instance);
                if (!seenLegacy.Add(host.LegacyAsset))
                    continue;
            }

            if (host.EvilHopAsset != null)
            {
                seenEvilHop ??= new HashSet<EvilHop.Assets.Asset>(ReferenceEqualityComparer.Instance);
                if (!seenEvilHop.Add(host.EvilHopAsset))
                    continue;
            }

            selected.Add(host);
        }

        selected.Reverse();
        return selected;
    }
}
