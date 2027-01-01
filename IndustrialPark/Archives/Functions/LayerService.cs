using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IndustrialPark.Archives;

public static class LayerService
{
    public static Layer FromLayerEntry(ArchiveLayerEntry entry, string layerName)
    {
        var layer = new Layer(entry.Type, entry.AssetIds.Count, layerName);
        foreach (var u in entry.AssetIds)
            layer.AssetIDs.Add(u);
        return layer;
    }

    public static int LayerTypeGenericToSpecific(LayerType layerType, GameVersion game)
    {
        if (game >= GameVersion.Incredibles || layerType < LayerType.BSP)
            return (int)layerType;
        return (int)layerType - 1;
    }

    public static LayerType LayerTypeSpecificToGeneric(int layerType, GameVersion game)
    {
        if (game >= GameVersion.Incredibles || layerType < 2)
            return (LayerType)layerType;
        return (LayerType)(layerType + 1);
    }

    public static List<Layer> BuildLayers(IEnumerable<Asset> assets, GameVersion game, bool singleLayerOfEachType = false) =>
        BuildLayers(assets.Select(a => AssetHost.FromLegacy(a, Platform.GameCube, a.alignment)), game, singleLayerOfEachType);

    public static List<Layer> BuildLayers(IEnumerable<AssetHost> assets, GameVersion game, bool singleLayerOfEachType = false)
    {
        var hostList = assets as IList<AssetHost> ?? assets.ToList();

        Layer textureLayer0 = new Layer(LayerType.Texture);
        Layer textureLayer1 = new Layer(LayerType.Texture);
        Layer textureLayer2 = new Layer(LayerType.Texture);
        Layer textureStrmLayer = new Layer(LayerType.TextureStream);
        Layer bspLayer = new Layer(LayerType.BSP);
        var jspInfoLayers = new List<(Layer Layer, AssetHost Host)>();
        Layer modelLayer0 = new Layer(LayerType.Model);
        Layer modelLayer1 = new Layer(LayerType.Model);
        Layer modelLayer2 = new Layer(LayerType.Model);
        Layer animationLayer = new Layer(LayerType.Animation);
        Layer defaultLayer = new Layer(LayerType.Default);
        Layer cutsceneLayer = new Layer(LayerType.Cutscene);
        Layer sramLayer = new Layer(LayerType.SRAM);
        Layer sndtocLayer = new Layer(LayerType.SoundTable);
        Layer cutscenetocLayer = new Layer(LayerType.CutsceneTable);

        int textureIndex = 0;
        int modelIndex = 0;

        HashSet<uint> doneJsps = null;
        List<AssetHost> unplacedBspOrJsp = null;
        bool? hasJspInfo = null;

        bool HasJspInfo()
        {
            if (hasJspInfo.HasValue)
                return hasJspInfo.Value;

            bool found = false;
            foreach (AssetHost x in hostList)
            {
                if (x.AssetKind.IsJspInfo)
                {
                    found = true;
                    break;
                }
            }

            hasJspInfo = found;
            return found;
        }

        foreach (AssetHost a in hostList)
        {
            switch (a.AssetType)
            {
                case AssetType.Texture:
                    {
                        switch (textureIndex)
                        {
                            case 0:
                                textureLayer0.AssetIDs.Add(a.AssetID);
                                break;
                            case 1:
                                textureLayer1.AssetIDs.Add(a.AssetID);
                                break;
                            case 2:
                                textureLayer2.AssetIDs.Add(a.AssetID);
                                break;
                        }
                        if (game != GameVersion.N100F && !singleLayerOfEachType)
                            textureIndex = (textureIndex + 1) % 3;
                        break;
                    }
                case AssetType.BinkVideo:
                case AssetType.StreamingTexture:
                case AssetType.Wireframe:
                    {
                        textureStrmLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.BSP:
                case AssetType.JSP when !a.AssetKind.IsJspInfo:
                    {
                        if (game == GameVersion.N100F || !HasJspInfo())
                        {
                            bspLayer.AssetIDs.Add(a.AssetID);
                        }
                        else
                        {
                            (unplacedBspOrJsp ??= new List<AssetHost>()).Add(a);
                        }
                        break;
                    }
                case AssetType.JSP when a.AssetKind.IsJspInfo:
                    {
                        hasJspInfo = true;
                        jspInfoLayers.Add((new Layer(LayerType.JSPInfo) { AssetIDs = new List<uint>(1) { a.AssetID } }, a));
                        break;
                    }
                case AssetType.Model:
                    {
                        switch (modelIndex)
                        {
                            case 0:
                                modelLayer0.AssetIDs.Add(a.AssetID);
                                break;
                            case 1:
                                modelLayer1.AssetIDs.Add(a.AssetID);
                                break;
                            case 2:
                                modelLayer2.AssetIDs.Add(a.AssetID);
                                break;
                        }
                        if (game != GameVersion.N100F && !singleLayerOfEachType)
                            modelIndex = (modelIndex + 1) % 3;
                        break;
                    }
                case AssetType.Animation when game == GameVersion.BFBB:
                    {
                        animationLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.Animation:
                    {
                        defaultLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.Cutscene:
                case AssetType.CutsceneStreamingSound:
                    {
                        cutsceneLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.Sound:
                case AssetType.StreamingSound:
                    {
                        sramLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.SoundInfo:
                    {
                        sndtocLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.CutsceneTable when game >= GameVersion.Incredibles:
                    {
                        cutscenetocLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                case AssetType.CutsceneTable:
                    {
                        sndtocLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
                default:
                    {
                        defaultLayer.AssetIDs.Add(a.AssetID);
                        break;
                    }
            }
        }

        var list = new List<Layer>();
        void AddIfNotEmpty(Layer l)
        {
            if (l.AssetIDs.Count > 0)
                list.Add(l);
        }

        AddIfNotEmpty(textureLayer0);
        AddIfNotEmpty(textureLayer1);
        AddIfNotEmpty(textureLayer2);
        AddIfNotEmpty(textureStrmLayer);
        AddIfNotEmpty(bspLayer);
        if (unplacedBspOrJsp != null && jspInfoLayers.Count > 0)
            doneJsps = new HashSet<uint>(unplacedBspOrJsp.Count);

        foreach (var (layer, host) in jspInfoLayers)
        {
            if (host.LegacyAsset is AssetJSP_INFO jspInfo)
            {
                if (singleLayerOfEachType)
                {
                    var assetIDs = new List<uint>(jspInfo.JSP_AssetIDs.Length);
                    foreach (var assetId in jspInfo.JSP_AssetIDs)
                    {
                        assetIDs.Add(assetId);
                        doneJsps?.Add(assetId);
                    }
                    list.Add(new Layer(LayerType.BSP) { AssetIDs = assetIDs });
                }
                else
                {
                    for (int i = 0; i < 3; i++)
                    {
                        var assetIDs = new List<uint>(1);
                        if (i < jspInfo.JSP_AssetIDs.Length)
                        {
                            assetIDs.Add(jspInfo.JSP_AssetIDs[i]);
                            doneJsps?.Add(jspInfo.JSP_AssetIDs[i]);
                        }
                        list.Add(new Layer(LayerType.BSP) { AssetIDs = assetIDs });
                    }
                }
            }
            list.Add(layer);
        }
        AddIfNotEmpty(modelLayer0);
        AddIfNotEmpty(modelLayer1);
        AddIfNotEmpty(modelLayer2);
        AddIfNotEmpty(animationLayer);
        AddIfNotEmpty(defaultLayer);
        AddIfNotEmpty(cutsceneLayer);
        AddIfNotEmpty(sramLayer);
        AddIfNotEmpty(sndtocLayer);
        AddIfNotEmpty(cutscenetocLayer);

        if (unplacedBspOrJsp != null)
        {
            StringBuilder message = null;
            foreach (AssetHost a in unplacedBspOrJsp)
            {
                if (doneJsps == null || !doneJsps.Contains(a.AssetID))
                {
                    if (message == null)
                        message = new StringBuilder("Unable to create a layer setup for your archive. The following BSP/JSP assets are not referenced in a JSPINFO asset:\n");
                    else
                        message.Append('\n');
                    message.Append($"[{a.AssetID:X8}] {a.AssetName}");
                }
            }

            if (message != null)
                throw new Exception(message.ToString());
        }

        return list;
    }
}
