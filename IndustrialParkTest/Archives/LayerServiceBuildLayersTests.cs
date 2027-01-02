using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest.Archives;

public sealed class LayerServiceBuildLayersTests
{
    private static AssetHost MakeHost(
        uint id,
        string name,
        AssetType type,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        AssetKind? kindOverride = null)
    {
        var record = new AssetRecord
        {
            AssetID = id,
            AssetName = name,
            AssetFileName = "",
            AssetKind = kindOverride ?? new AssetKind(type),
            Flags = AssetFlags.SourceVirtual,
            Data = new byte[16],
            Game = game,
            Platform = platform
        };
        return AssetHost.FromLegacy(new AssetGeneric(record), platform, -1);
    }

    private static AssetHost MakeJspInfoHost(
        uint id,
        string name,
        uint[] referencedIds,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var jspInfo = new AssetJSP_INFO(name, game, platform)
        {
            assetID = id,
            JSP_AssetIDs = referencedIds.Select(x => (AssetID)x).ToArray()
        };
        return AssetHost.FromLegacy(jspInfo, platform, -1);
    }

    [Fact]
    public void BuildLayers_BFBB_PreservesExactLayerOrderingAcrossAllLayerTypes()
    {
        var hosts = new List<AssetHost>
        {
            MakeHost(0x14, "CSNM", AssetType.CutsceneTable),
            MakeHost(0x13, "SNDI", AssetType.SoundInfo),
            MakeHost(0x12, "SNDS", AssetType.StreamingSound),
            MakeHost(0x11, "SND", AssetType.Sound),
            MakeHost(0x10, "CSSS", AssetType.CutsceneStreamingSound),
            MakeHost(0x0F, "CSN", AssetType.Cutscene),
            MakeHost(0x0E, "SIMP", AssetType.SimpleObject),
            MakeHost(0x0D, "ANIM", AssetType.Animation),
            MakeHost(0x0C, "MODL3", AssetType.Model),
            MakeHost(0x0B, "MODL2", AssetType.Model),
            MakeHost(0x0A, "MODL1", AssetType.Model),
            MakeHost(0x09, "MODL0", AssetType.Model),
            MakeHost(0x08, "JSP1", AssetType.JSP),
            MakeHost(0x07, "JSP0", AssetType.JSP),
            MakeJspInfoHost(0x06, "JSPINFO0", [0x07, 0x08]),
            MakeHost(0x05, "WIRE", AssetType.Wireframe),
            MakeHost(0x04, "TEXS", AssetType.StreamingTexture),
            MakeHost(0x03, "BINK", AssetType.BinkVideo),
            MakeHost(0x02, "TEX3", AssetType.Texture),
            MakeHost(0x01, "TEX2", AssetType.Texture),
            MakeHost(0x21, "TEX1", AssetType.Texture),
            MakeHost(0x20, "TEX0", AssetType.Texture),
        };

        var layers = LayerService.BuildLayers(hosts, GameVersion.BFBB, singleLayerOfEachType: false);

        Assert.Collection(
            layers,
            l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x02u, 0x20u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x01u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x21u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.TextureStream, l.Type); Assert.Equal([0x05u, 0x04u, 0x03u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x07u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x08u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Empty(l.AssetIDs); },
            l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x06u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x0Cu, 0x09u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x0Bu], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x0Au], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Animation, l.Type); Assert.Equal([0x0Du], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Default, l.Type); Assert.Equal([0x0Eu], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Cutscene, l.Type); Assert.Equal([0x10u, 0x0Fu], l.AssetIDs); },
            l => { Assert.Equal(LayerType.SRAM, l.Type); Assert.Equal([0x12u, 0x11u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.SoundTable, l.Type); Assert.Equal([0x14u, 0x13u], l.AssetIDs); });
    }

    [Fact]
    public void BuildLayers_Incredibles_RoutesAnimationToDefaultAndCutsceneTableToCutsceneTable()
    {
        var hosts = new List<AssetHost>
        {
            MakeHost(0x01, "TEX", AssetType.Texture, GameVersion.Incredibles),
            MakeHost(0x02, "BSP0", AssetType.BSP, GameVersion.Incredibles),
            MakeHost(0x03, "ANIM", AssetType.Animation, GameVersion.Incredibles),
            MakeHost(0x04, "SIMP", AssetType.SimpleObject, GameVersion.Incredibles),
            MakeHost(0x05, "SNDI", AssetType.SoundInfo, GameVersion.Incredibles),
            MakeHost(0x06, "CSNM", AssetType.CutsceneTable, GameVersion.Incredibles),
        };

        var layers = LayerService.BuildLayers(hosts, GameVersion.Incredibles, singleLayerOfEachType: true);

        Assert.Collection(
            layers,
            l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x01u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x02u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Default, l.Type); Assert.Equal([0x03u, 0x04u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.SoundTable, l.Type); Assert.Equal([0x05u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.CutsceneTable, l.Type); Assert.Equal([0x06u], l.AssetIDs); });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildLayers_SingleLayerOfEachType_ControlsTextureModelAndJspInfoBspLayerSplitting(bool singleLayerOfEachType)
    {
        var hosts = new List<AssetHost>
        {
            MakeHost(0x01, "T0", AssetType.Texture),
            MakeHost(0x02, "T1", AssetType.Texture),
            MakeHost(0x03, "T2", AssetType.Texture),
            MakeHost(0x04, "T3", AssetType.Texture),
            MakeHost(0x10, "J0", AssetType.JSP),
            MakeHost(0x11, "J1", AssetType.JSP),
            MakeJspInfoHost(0x20, "JI0", [0x10, 0x11]),
            MakeHost(0x30, "M0", AssetType.Model),
            MakeHost(0x31, "M1", AssetType.Model),
            MakeHost(0x32, "M2", AssetType.Model),
            MakeHost(0x33, "M3", AssetType.Model),
        };

        var layers = LayerService.BuildLayers(hosts, GameVersion.BFBB, singleLayerOfEachType);

        if (singleLayerOfEachType)
        {
            Assert.Collection(
                layers,
                l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x01u, 0x02u, 0x03u, 0x04u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x10u, 0x11u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x20u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x30u, 0x31u, 0x32u, 0x33u], l.AssetIDs); });
        }
        else
        {
            Assert.Collection(
                layers,
                l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x01u, 0x04u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x02u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x03u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x10u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x11u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Empty(l.AssetIDs); },
                l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x20u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x30u, 0x33u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x31u], l.AssetIDs); },
                l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x32u], l.AssetIDs); });
        }
    }

    [Fact]
    public void BuildLayers_NonLegacyJspInfoHost_EmitsJspInfoLayerWithoutBspLayers()
    {
        var evilHopJspInfo = AssetHost.FromEvilHop(
            new CounterAsset { Id = new AssetId(0x51), Name = "EVIL_JSPINFO" },
            GameVersion.BFBB,
            Platform.GameCube,
            assetKindOverride: AssetKind.JspInfo);

        Assert.Null(evilHopJspInfo.LegacyAsset);
        Assert.Equal(AssetType.JSP, evilHopJspInfo.AssetType);
        Assert.True(evilHopJspInfo.AssetKind.IsJspInfo);

        var layers = LayerService.BuildLayers([evilHopJspInfo], GameVersion.BFBB, singleLayerOfEachType: false);

        Assert.Collection(
            layers,
            l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x51u], l.AssetIDs); });

        // Because a JSPInfo host exists, an unreferenced BSP must still throw.
        var orphanBsp = MakeHost(0x52, "ORPHAN_BSP", AssetType.BSP);
        var ex = Assert.Throws<Exception>(() =>
            LayerService.BuildLayers([evilHopJspInfo, orphanBsp], GameVersion.BFBB, singleLayerOfEachType: false));
        Assert.Contains("[00000052] ORPHAN_BSP", ex.Message);
    }

    [Fact]
    public void BuildLayers_GameVersionN100F_PlacesBspAndJspInBspLayerEvenWhenJspInfoExists()
    {
        var hosts = new List<AssetHost>
        {
            MakeHost(0x01, "TEX0", AssetType.Texture, GameVersion.N100F),
            MakeHost(0x02, "TEX1", AssetType.Texture, GameVersion.N100F),
            MakeHost(0x10, "BSP0", AssetType.BSP, GameVersion.N100F),
            MakeHost(0x11, "JSP0", AssetType.JSP, GameVersion.N100F),
            MakeJspInfoHost(0x20, "JI0", [], GameVersion.N100F),
            MakeHost(0x30, "MODL0", AssetType.Model, GameVersion.N100F),
            MakeHost(0x31, "MODL1", AssetType.Model, GameVersion.N100F),
        };

        var layers = LayerService.BuildLayers(hosts, GameVersion.N100F, singleLayerOfEachType: false);

        Assert.Collection(
            layers,
            l => { Assert.Equal(LayerType.Texture, l.Type); Assert.Equal([0x01u, 0x02u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x10u, 0x11u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Empty(l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Empty(l.AssetIDs); },
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Empty(l.AssetIDs); },
            l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x20u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.Model, l.Type); Assert.Equal([0x30u, 0x31u], l.AssetIDs); });
    }

    [Fact]
    public void BuildLayers_UnreferencedBspAndJsp_ThrowsExactExceptionMessageInHostListOrder()
    {
        var hosts = new List<AssetHost>
        {
            MakeHost(0x000000AA, "FIRST_ORPHAN_BSP", AssetType.BSP),
            MakeHost(0x000000BB, "REFERENCED_JSP", AssetType.JSP),
            MakeHost(0x000000CC, "MIDDLE_TEXTURE", AssetType.Texture),
            MakeHost(0x000000DD, "SECOND_ORPHAN_JSP", AssetType.JSP),
            MakeJspInfoHost(0x000000EE, "JSPINFO_MAIN", [0x000000BB]),
            MakeHost(0xDEADBEEF, "THIRD_ORPHAN_BSP", AssetType.BSP),
        };

        var ex = Assert.Throws<Exception>(() => LayerService.BuildLayers(hosts, GameVersion.BFBB, singleLayerOfEachType: false));

        const string expected =
            "Unable to create a layer setup for your archive. The following BSP/JSP assets are not referenced in a JSPINFO asset:\n" +
            "[000000AA] FIRST_ORPHAN_BSP\n" +
            "[000000DD] SECOND_ORPHAN_JSP\n" +
            "[DEADBEEF] THIRD_ORPHAN_BSP";

        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public void BuildLayers_LegacyAssetOverload_ProducesIdenticalLayers()
    {
        var jsp = new AssetGeneric(new AssetRecord
        {
            AssetID = 0x10,
            AssetName = "JSP0",
            AssetFileName = "",
            AssetKind = new AssetKind(AssetType.JSP),
            Flags = AssetFlags.SourceVirtual,
            Data = new byte[16],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        });
        var jspInfo = new AssetJSP_INFO("JI0", GameVersion.BFBB, Platform.GameCube)
        {
            assetID = 0x20,
            JSP_AssetIDs = [(AssetID)0x10]
        };

        var layers = LayerService.BuildLayers(new IndustrialPark.Assets.Asset[] { jsp, jspInfo }, GameVersion.BFBB, singleLayerOfEachType: true);

        Assert.Collection(
            layers,
            l => { Assert.Equal(LayerType.BSP, l.Type); Assert.Equal([0x10u], l.AssetIDs); },
            l => { Assert.Equal(LayerType.JSPInfo, l.Type); Assert.Equal([0x20u], l.AssetIDs); });
    }

    [Fact]
    public void BuildLayers_HostVisitCountScalesLinearlyWithoutQuadraticScans()
    {
        static List<AssetHost> BuildWithoutJspInfo(int n)
        {
            var list = new List<AssetHost>(n);
            int jspCount = n / 5;
            for (int i = 0; i < n; i++)
            {
                uint id = (uint)(0x10000000 + i);
                AssetType type = i < jspCount
                    ? (i % 2 == 0 ? AssetType.JSP : AssetType.BSP)
                    : (i % 3 == 0 ? AssetType.Texture : (i % 3 == 1 ? AssetType.Model : AssetType.SimpleObject));
                list.Add(MakeHost(id, $"A_{i}", type));
            }
            return list;
        }

        static List<AssetHost> BuildWithJspInfoAtEnd(int n)
        {
            var list = new List<AssetHost>(n);
            int jspCount = (n / 5 / 3) * 3;
            int groupCount = jspCount / 3;
            int regularCount = n - jspCount - groupCount;

            for (int i = 0; i < regularCount; i++)
                list.Add(MakeHost((uint)(0x20000000 + i), $"R_{i}", i % 2 == 0 ? AssetType.Texture : AssetType.SimpleObject));

            var jspInfos = new List<AssetHost>(groupCount);
            for (int g = 0; g < groupCount; g++)
            {
                uint[] ids = new uint[3];
                for (int k = 0; k < 3; k++)
                {
                    uint jspId = (uint)(0x30000000 + g * 3 + k);
                    ids[k] = jspId;
                    list.Add(MakeHost(jspId, $"J_{g}_{k}", AssetType.JSP));
                }
                jspInfos.Add(MakeJspInfoHost((uint)(0x40000000 + g), $"JI_{g}", ids));
            }
            list.AddRange(jspInfos);
            return list;
        }

        // Scenario A: no JSPInfo (worst case: HasJspInfo scans once + main loop scans once => 2 * N)
        var smallNoInfo = new CountingAssetHostList(BuildWithoutJspInfo(200));
        LayerService.BuildLayers(smallNoInfo, GameVersion.BFBB, singleLayerOfEachType: false);
        Assert.True(smallNoInfo.ElementVisits <= 2 * 200, $"Expected <= 400 visits, got {smallNoInfo.ElementVisits}");

        var largeNoInfo = new CountingAssetHostList(BuildWithoutJspInfo(2000));
        LayerService.BuildLayers(largeNoInfo, GameVersion.BFBB, singleLayerOfEachType: false);
        Assert.True(largeNoInfo.ElementVisits <= 2 * 2000, $"Expected <= 4000 visits, got {largeNoInfo.ElementVisits}");
        Assert.True(largeNoInfo.ElementVisits <= smallNoInfo.ElementVisits * 12,
            $"Expected linear scaling (~10x), got {largeNoInfo.ElementVisits} vs {smallNoInfo.ElementVisits}");

        // Scenario B: with JSPInfo placed at end (worst case for HasJspInfo => <= 2 * N)
        var smallWithInfo = new CountingAssetHostList(BuildWithJspInfoAtEnd(200));
        LayerService.BuildLayers(smallWithInfo, GameVersion.BFBB, singleLayerOfEachType: false);
        Assert.True(smallWithInfo.ElementVisits <= 2 * 200, $"Expected <= 400 visits, got {smallWithInfo.ElementVisits}");

        var largeWithInfo = new CountingAssetHostList(BuildWithJspInfoAtEnd(2000));
        LayerService.BuildLayers(largeWithInfo, GameVersion.BFBB, singleLayerOfEachType: false);
        Assert.True(largeWithInfo.ElementVisits <= 2 * 2000, $"Expected <= 4000 visits, got {largeWithInfo.ElementVisits}");
        Assert.True(largeWithInfo.ElementVisits <= smallWithInfo.ElementVisits * 12,
            $"Expected linear scaling (~10x), got {largeWithInfo.ElementVisits} vs {smallWithInfo.ElementVisits}");

        // N100F skips HasJspInfo completely => exactly N visits
        var n100fList = new CountingAssetHostList(BuildWithoutJspInfo(500));
        LayerService.BuildLayers(n100fList, GameVersion.N100F, singleLayerOfEachType: false);
        Assert.Equal(500, n100fList.ElementVisits);

        // When JSPInfo appears before any BSP/JSP, HasJspInfo is already cached => exactly N visits
        var jspInfoFirst = new CountingAssetHostList([
            MakeJspInfoHost(0x9000, "JI_FIRST", [0x9001, 0x9002]),
            MakeHost(0x9001, "JSP_A", AssetType.JSP),
            MakeHost(0x9002, "JSP_B", AssetType.JSP),
            MakeHost(0x9003, "TEX_A", AssetType.Texture),
        ]);
        LayerService.BuildLayers(jspInfoFirst, GameVersion.BFBB, singleLayerOfEachType: false);
        Assert.Equal(4, jspInfoFirst.ElementVisits);
    }

    private sealed class CountingAssetHostList(IList<AssetHost> inner) : IList<AssetHost>
    {
        public int ElementVisits { get; private set; }

        public AssetHost this[int index]
        {
            get
            {
                ElementVisits++;
                return inner[index];
            }
            set => inner[index] = value;
        }

        public int Count => inner.Count;
        public bool IsReadOnly => true;
        public void Add(AssetHost item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(AssetHost item) => inner.Contains(item);
        public void CopyTo(AssetHost[] array, int arrayIndex) => inner.CopyTo(array, arrayIndex);
        public int IndexOf(AssetHost item) => inner.IndexOf(item);
        public void Insert(int index, AssetHost item) => throw new NotSupportedException();
        public bool Remove(AssetHost item) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();

        public IEnumerator<AssetHost> GetEnumerator()
        {
            for (int i = 0; i < inner.Count; i++)
            {
                ElementVisits++;
                yield return inner[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
