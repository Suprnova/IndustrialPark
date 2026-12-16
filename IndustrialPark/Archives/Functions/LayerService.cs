using HipHopFile;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public static class LayerService
{
    public static Layer LHDRToLayer(Section_LHDR LHDR, GameVersion game, string layerName)
    {
        var layer = new Layer(LayerTypeSpecificToGeneric(LHDR.layerType, game), LHDR.assetIDlist.Count, layerName);
        foreach (var u in LHDR.assetIDlist)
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

    public static List<Layer> BuildLayers(IEnumerable<Asset> assets, GameVersion game, bool singleLayerOfEachType = false)
    {
        Layer textureLayer0 = new Layer(LayerType.Texture);
        Layer textureLayer1 = new Layer(LayerType.Texture);
        Layer textureLayer2 = new Layer(LayerType.Texture);
        Layer textureStrmLayer = new Layer(LayerType.TextureStream);
        Layer bspLayer = new Layer(LayerType.BSP);
        List<Layer> jspInfoLayers = new List<Layer>();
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

        var doneJsps = new List<uint>();

        foreach (Asset a in assets)
        {
            switch (a.assetType)
            {
                case AssetType.Texture:
                    {
                        switch (textureIndex)
                        {
                            case 0:
                                textureLayer0.AssetIDs.Add(a.assetID);
                                break;
                            case 1:
                                textureLayer1.AssetIDs.Add(a.assetID);
                                break;
                            case 2:
                                textureLayer2.AssetIDs.Add(a.assetID);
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
                        textureStrmLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.BSP:
                case AssetType.JSP when !a.IsJspInfo:
                    {
                        if (game == GameVersion.N100F || !assets.Any(x => x.IsJspInfo))
                        {
                            bspLayer.AssetIDs.Add(a.assetID);
                            doneJsps.Add(a.assetID);
                        }
                        break;
                    }
                case AssetType.JSP when a.IsJspInfo:
                    {
                        jspInfoLayers.Add(new Layer(LayerType.JSPInfo) { AssetIDs = new List<uint>() { a.assetID } });
                        break;
                    }
                case AssetType.Model:
                    {
                        switch (modelIndex)
                        {
                            case 0:
                                modelLayer0.AssetIDs.Add(a.assetID);
                                break;
                            case 1:
                                modelLayer1.AssetIDs.Add(a.assetID);
                                break;
                            case 2:
                                modelLayer2.AssetIDs.Add(a.assetID);
                                break;
                        }
                        if (game != GameVersion.N100F && !singleLayerOfEachType)
                            modelIndex = (modelIndex + 1) % 3;
                        break;
                    }
                case AssetType.Animation when game == GameVersion.BFBB:
                    {
                        animationLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.Animation:
                    {
                        defaultLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.Cutscene:
                case AssetType.CutsceneStreamingSound:
                    {
                        cutsceneLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.Sound:
                case AssetType.StreamingSound:
                    {
                        sramLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.SoundInfo:
                    {
                        sndtocLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.CutsceneTable when game >= GameVersion.Incredibles:
                    {
                        cutscenetocLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                case AssetType.CutsceneTable:
                    {
                        sndtocLayer.AssetIDs.Add(a.assetID);
                        break;
                    }
                default:
                    {
                        defaultLayer.AssetIDs.Add(a.assetID);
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
        foreach (var l in jspInfoLayers)
        {
            if (assets.FirstOrDefault(a => a.assetID == l.AssetIDs[0]) is AssetJSP_INFO jspInfo)
            {
                if (singleLayerOfEachType)
                {
                    var assetIDs = new List<uint>(1);
                    foreach (var assetId in jspInfo.JSP_AssetIDs)
                    {
                        assetIDs.Add(assetId);
                        doneJsps.Add(assetId);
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
                            doneJsps.Add(jspInfo.JSP_AssetIDs[i]);
                        }
                        list.Add(new Layer(LayerType.BSP) { AssetIDs = assetIDs });
                    }
                }
            }
            list.Add(l);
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

        var unusedJsps = assets.Where(a => ((a.assetType == AssetType.JSP && !a.IsJspInfo) || a.assetType == AssetType.BSP) && !doneJsps.Contains(a.assetID));
        if (unusedJsps.Any())
        {
            var message = "Unable to create a layer setup for your archive. The following BSP/JSP assets are not referenced in a JSPINFO asset:\n" +
                string.Join("\n", unusedJsps.Select(a => $"[{a.assetID:X8}] {a.assetName}"));
            throw new Exception(message);
        }

        return list;
    }
}
