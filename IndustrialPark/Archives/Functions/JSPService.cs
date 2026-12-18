using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Archives;

public sealed record JspInfoBuildResult(
    int RenderWareVersion,
    HI_Tags_BEEF01 Section1,
    HI_Tags_BEEF02 Section2,
    HI_Tags_BEEF03 Section3,
    HI_Tags_BEEF04 Section4)
{
    public void ApplyTo(AssetJSP_INFO jspInfo)
    {
        ArgumentNullException.ThrowIfNull(jspInfo);
        jspInfo.renderWareVersion = RenderWareVersion;
        jspInfo.Section1 = Section1;
        jspInfo.Section2 = Section2;
        jspInfo.Section3 = Section3;
        jspInfo.Section4 = Section4;
    }
}

public static class JSPService
{
    public static JspInfoBuildResult BuildJSPInfoData(GameVersion game, Platform platform, IEnumerable<AssetJSP> jsps)
    {
        if (!jsps?.Any() ?? true)
            return null;

        Clump_0010[] clumps = [.. jsps.Select(i => i.GetClump())];
        return BuildJSPInfoDataFromClumps(game, platform, clumps, CancellationToken.None);
    }

    public static JspInfoBuildResult BuildJSPInfoData(
        GameVersion game,
        Platform platform,
        IEnumerable<byte[]> jspData,
        CancellationToken cancellationToken = default)
    {
        if (jspData == null)
            return null;

        var dataList = jspData as IReadOnlyList<byte[]> ?? jspData.ToList();
        if (dataList.Count == 0)
            return null;

        cancellationToken.ThrowIfCancellationRequested();

        var clumps = new Clump_0010[dataList.Count];
        for (int i = 0; i < dataList.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadFileMethods.treatStuffAsByteArray = false;
            RWSection[] sections = ReadFileMethods.ReadRenderWareFile(dataList[i]);
            clumps[i] = (Clump_0010)sections[0];
        }

        return BuildJSPInfoDataFromClumps(game, platform, clumps, cancellationToken);
    }

    private static JspInfoBuildResult BuildJSPInfoDataFromClumps(
        GameVersion game,
        Platform platform,
        Clump_0010[] clumps,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HI_Tags_BEEF03 beef03 = new HI_Tags_BEEF03(clumps);

        cancellationToken.ThrowIfCancellationRequested();
        var section1 = new Collis_JSPINFO().HIJSPCollisionBuild(clumps);
        section1.SetGame(game);

        cancellationToken.ThrowIfCancellationRequested();
        var section2 = new HI_Tags_BEEF02(game, platform);
        section2.jspNodeList = Enumerable.Range(0, clumps.Sum(c => c.atomicList.Length)).Select(_ => new xJSPNodeInfo() { nodeFlags = 1, originalMatIndex = -1 }).ToArray();
        if (section2.Version == 5)
        {
            section2.xJSPNodeTreeBuild(clumps);
            section2.stripVecList = beef03.vertexList;
        }

        var section3 = game == GameVersion.BFBB && platform == Platform.GameCube ? beef03 : null;
        var section4 = game >= GameVersion.Incredibles ? new HI_Tags_BEEF04(platform) : null;

        return new JspInfoBuildResult(0x0014FFFF, section1, section2, section3, section4);
    }

    public static void GenerateJSPInfo(GameVersion game, Platform platform, AssetJSP_INFO jspInfo, IEnumerable<AssetJSP> jsps)
    {
        var result = BuildJSPInfoData(game, platform, jsps);
        result?.ApplyTo(jspInfo);
    }

    public static AssetID[] GetDefaultJspAssetIds(ArchiveContainer container, int jspInfoLayerIndex)
    {
        var result = new List<AssetID>();
        var assetsById = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        foreach (var record in container.Assets)
            assetsById[record.AssetID] = record;

        for (int j = jspInfoLayerIndex - 3; j < jspInfoLayerIndex; j++)
            if (j >= 0 && j < container.Layers.Count)
            {
                if (container.Layers[j].Type == LayerType.BSP)
                {
                    foreach (var u in container.Layers[j].AssetIds)
                        if (assetsById.TryGetValue(u, out var record) && record.AssetKind == AssetType.JSP)
                            result.Add(u);
                }
                else
                    result.Clear();
            }
        return [.. result];
    }

    /// <summary>
    /// Converts a BFBB JSPInfo to the newer version 5 (TSSM and beyond) format.
    /// </summary>
    /// <param name="jspInfo"></param>
    /// <param name="GetAsset"></param>
    /// <param name="platform"></param>
    public static void ConvertJSPINFOToNewerFormat(AssetJSP_INFO jspInfo, Func<uint, Asset> GetAsset, Platform platform)
    {
        if (jspInfo.Section2?.Version.Equals(5) ?? true)
            return;

        Clump_0010[] clumps = jspInfo.JSP_AssetIDs?.Select(i => ((AssetJSP)GetAsset(i)).GetClump()).ToArray();
        if (clumps == null || clumps.Length == 0)
            throw new NullReferenceException("No clumps found - JSPInfo has no useful JSP references");

        int clumpVertOffset = 0;
        int atomicOffset = clumps.Sum(c => c.atomicList.Length) - 1;
        foreach (var clump in clumps.Reverse())
        {
            Geometry_000F[] geometries = clump.geometryList.geometryList.ToArray();
            for (int geo = geometries.Length - 1; geo >= 0; geo--)
            {
                BinMeshPLG_050E binMeshPLG = geometries[geo].geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().FirstOrDefault();
                if (binMeshPLG == null)
                    throw new NullReferenceException("BinMesh PLG not present");

                for (int i = 0; i < jspInfo.Section1.triangles.Length; i++)
                {
                    ref xClumpCollBSPTriangle tri = ref jspInfo.Section1.triangles[i];

                    if ((tri.atomIndex & 0x8000) != 0)
                        continue;

                    if (tri.atomIndex == atomicOffset)
                    {
                        tri.rawIdx = clumpVertOffset + tri.meshVertIndex;
                        tri.atomIndex = 0x8000; // Mark triangle as processed
                    }
                }
                clumpVertOffset += binMeshPLG.totalIndexCount;
                atomicOffset--;
            }
        }

        jspInfo.Section2.Version = 5;
        jspInfo.Section2.xJSPNodeTreeBuild(clumps);
        jspInfo.Section2.stripVecList = jspInfo.Section3.vertexList;

        jspInfo.Section3 = null;
        jspInfo.Section4 = new HI_Tags_BEEF04(platform);
    }

    /// <summary>
    /// Converts a new version 5 JSPInfo (TSSM and beyond) to the legacy BFBB format.
    /// </summary>
    /// <param name="jspInfo"></param>
    /// <param name="GetFromAssetID"></param>
    public static void ConvertJSPINFOToLegacyFormat(AssetJSP_INFO jspInfo, Func<uint, Asset> GetFromAssetID)
    {
        if (jspInfo.Section2?.Version.Equals(3) ?? true)
            return;

        jspInfo.Section1?.RemoveTSSMFlags();
        Clump_0010[] clumps = jspInfo.JSP_AssetIDs.Select(i => ((AssetJSP)GetFromAssetID(i)).GetClump()).ToArray();

        int clumpVertOffset = 0;
        foreach (var clump in clumps.Reverse())
        {
            Geometry_000F[] geometries = clump.geometryList.geometryList.ToArray();
            for (int geo = geometries.Length - 1; geo >= 0; geo--)
            {
                BinMeshPLG_050E binMeshPLG = geometries[geo].geometryExtension.extensionSectionList.OfType<BinMeshPLG_050E>().FirstOrDefault();
                if (binMeshPLG == null)
                    throw new NullReferenceException("BinMesh PLG not present");

                for (int i = 0; i < jspInfo.Section1?.triangles.Length; i++)
                {
                    ref xClumpCollBSPTriangle tri = ref jspInfo.Section1.triangles[i];

                    if ((tri.atomIndex & 0x8000) != 0)
                        continue;

                    if (tri.meshVertIndex >= clumpVertOffset && tri.meshVertIndex < (binMeshPLG.totalIndexCount + clumpVertOffset))
                    {
                        tri.atomIndex = (ushort)(geo | 0x8000); // Mark triangle as processed, remove later
                        tri.meshVertIndex -= (ushort)clumpVertOffset;
                    }
                }
                clumpVertOffset += binMeshPLG.totalIndexCount;
            }
        }

        // Reset processed flag
        for (int i = 0; i < jspInfo.Section1.triangles.Length; i++)
        {
            ref xClumpCollBSPTriangle tri = ref jspInfo.Section1.triangles[i];
            unchecked { tri.atomIndex &= (ushort)~0x8000; }
        }

        jspInfo.Section2.Version = 3;
        jspInfo.Section3 = new HI_Tags_BEEF03();
        jspInfo.Section3.vertexList = jspInfo.Section2.stripVecList;
        jspInfo.Section4 = null;
    }
}
