using Assimp;
using HipHopFile;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Models;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace IndustrialPark;

public class AssetRenderer
{
    private readonly IRenderContext renderContext;
    private readonly Func<uint, IEnumerable<Asset>> findWhoTargets;
    private readonly ConcurrentDictionary<uint, IAssetWithModel> renderingDictionary;
    private readonly HashSet<IRenderableAsset> renderableAssets;
    private readonly LinkedList<AssetJSP> renderableJSPs;
    private readonly Dictionary<AssetJSP, LinkedListNode<AssetJSP>> renderableJspNodes;
    private volatile IRenderableAsset[] renderableAssetsSnapshot;
    private volatile AssetJSP[] renderableJSPsSnapshot;
    private volatile bool renderableAssetsDirty;
    private volatile bool renderableJSPsDirty;
    private readonly HashSet<AssetLKIT> renderableLightKits;
    private readonly HashSet<AssetFOG> renderableFOGs;
    private readonly ConcurrentDictionary<uint, xJSPNodeInfo[]> jspInfoNodeInfo;

    internal int RenderableAssetsSnapshotRebuilds { get; private set; }
    internal int RenderableJSPsSnapshotRebuilds { get; private set; }

    public AssetRenderer(IRenderContext renderContext = null)
        : this(renderContext, null)
    {
    }

    internal AssetRenderer(IRenderContext renderContext, Func<uint, IEnumerable<Asset>> findWhoTargets)
    {
        this.renderContext = renderContext;
        this.findWhoTargets = findWhoTargets ?? (static id => AssetService.FindWhoTargets(id));
        renderingDictionary = new ConcurrentDictionary<uint, IAssetWithModel>();
        renderableAssets = new HashSet<IRenderableAsset>();
        renderableJSPs = new LinkedList<AssetJSP>();
        renderableJspNodes = new Dictionary<AssetJSP, LinkedListNode<AssetJSP>>();
        renderableAssetsSnapshot = Array.Empty<IRenderableAsset>();
        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
        renderableLightKits = new HashSet<AssetLKIT>();
        renderableFOGs = new HashSet<AssetFOG>();
        jspInfoNodeInfo = new ConcurrentDictionary<uint, xJSPNodeInfo[]>();
    }

    public void AddToRenderableAssets(IRenderableAsset renderable)
    {
        if (!PauseMatrixRecalculation)
            renderContext?.CalculateTransformation(renderable);

        if (renderable is AssetJSP jsp)
            lock (renderableJSPs)
            {
                if (renderableJspNodes.TryGetValue(jsp, out LinkedListNode<AssetJSP> existingNode))
                    renderableJSPs.Remove(existingNode);
                renderableJspNodes[jsp] = renderableJSPs.AddFirst(jsp);
                renderableJSPsDirty = true;
            }
        else
            lock (renderableAssets)
            {
                renderableAssets.Remove(renderable);
                renderableAssets.Add(renderable);
                renderableAssetsDirty = true;
            }
    }

    public void RemoveFromRenderableAssets(IRenderableAsset ra)
    {
        if (ra is AssetJSP jsp)
            lock (renderableJSPs)
            {
                if (renderableJspNodes.Remove(jsp, out LinkedListNode<AssetJSP> existingNode))
                {
                    renderableJSPs.Remove(existingNode);
                    renderableJSPsDirty = true;
                }
            }
        else
            lock (renderableAssets)
                if (renderableAssets.Remove(ra))
                    renderableAssetsDirty = true;
    }

    private IRenderableAsset[] GetRenderableAssetsArray()
    {
        if (renderableAssetsDirty)
        {
            lock (renderableAssets)
            {
                if (renderableAssetsDirty)
                {
                    renderableAssetsSnapshot = renderableAssets.Count == 0
                        ? Array.Empty<IRenderableAsset>()
                        : renderableAssets.ToArray();
                    renderableAssetsDirty = false;
                    RenderableAssetsSnapshotRebuilds++;
                }
            }
        }
        return renderableAssetsSnapshot;
    }

    private AssetJSP[] GetRenderableJSPsArray()
    {
        if (renderableJSPsDirty)
        {
            lock (renderableJSPs)
            {
                if (renderableJSPsDirty)
                {
                    if (renderableJSPs.Count == 0)
                        renderableJSPsSnapshot = Array.Empty<AssetJSP>();
                    else
                    {
                        var snapshot = new AssetJSP[renderableJSPs.Count];
                        renderableJSPs.CopyTo(snapshot, 0);
                        renderableJSPsSnapshot = snapshot;
                    }
                    renderableJSPsDirty = false;
                    RenderableJSPsSnapshotRebuilds++;
                }
            }
        }
        return renderableJSPsSnapshot;
    }

    public ImmutableArray<IRenderableAsset> GetRenderableAssetsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableAssetsArray());

    public ImmutableArray<AssetJSP> GetRenderableJSPsSnapshot() =>
        ImmutableCollectionsMarshal.AsImmutableArray(GetRenderableJSPsArray());

    public List<IRenderableAsset> GetRenderableAssets() =>
        new List<IRenderableAsset>(GetRenderableAssetsArray());

    public List<AssetJSP> GetRenderableJSPs() =>
        new List<AssetJSP>(GetRenderableJSPsArray());

    public bool PauseMatrixRecalculation = false;

    public void RecalculateAllMatrices(SharpRenderer renderer)
    {
        if (PauseMatrixRecalculation)
            return;

        foreach (var ra in GetRenderableAssetsSnapshot())
            ra.CalculateTransformation(renderer);
        foreach (var jsp in GetRenderableJSPsSnapshot())
            jsp.CalculateTransformation(renderer);
    }

    public void AddToRenderingDictionary(IAssetWithModel withModel)
    {
        renderingDictionary[withModel.assetID] = withModel;
        if (withModel is Asset asset && asset.game >= GameVersion.Incredibles)
            renderingDictionary[new AssetID(withModel.fileNameWithoutExtension)] = withModel;

        // recalculate matrices of assets which use me
        if (!PauseMatrixRecalculation)
            foreach (var user in findWhoTargets(withModel.assetID).OfType<IRenderableAsset>())
                renderContext?.CalculateTransformation(user);
    }

    public void RemoveFromRenderingDictionary(IAssetWithModel withModel)
    {
        renderingDictionary.TryRemove(withModel.assetID, out _);
        if (withModel.fileNameWithoutExtension != null)
            renderingDictionary.TryRemove(new AssetID(withModel.fileNameWithoutExtension), out _);
    }

    public IAssetWithModel GetFromRenderingDictionary(uint assetID) =>
        renderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ? value : null;

    public RenderWareModelFile GetModelFromRenderingDictionary(uint assetID) =>
        renderingDictionary.TryGetValue(assetID, out IAssetWithModel value) ? value.GetRenderWareModelFile(this) : null;

    public void AddToRenderableLightKits(AssetLKIT lkit)
    {
        foreach (var light in lkit.Lights)
        {
            if (light.ColorRed > 1f || light.ColorGreen > 1f || light.ColorBlue > 1f)
            {
                float s = Math.Max(light.ColorRed, Math.Max(light.ColorGreen, light.ColorBlue));
                s = Math.Max(s, 0.00001f);
                s = 1f / s;

                light.ColorRed *= s;
                light.ColorGreen *= s;
                light.ColorBlue *= s;

                // warning: I shouldn't be modifying the asset
            }
        }
        lock (renderableLightKits)
            renderableLightKits.Add(lkit);
        AssetLKIT.SceneLightKit = lkit;
    }

    public void RemoveFromRenderableLightKits(AssetLKIT lkit)
    {
        lock (renderableLightKits)
        {
            renderableLightKits.Remove(lkit);
            AssetLKIT.SceneLightKit = renderableLightKits.LastOrDefault();
        }
    }

    public void AddToRenderableFOGs(AssetFOG fog)
    {
        lock (renderableFOGs)
            renderableFOGs.Add(fog);
        if (renderContext != null)
            renderContext.Fog = fog;
    }

    public void RemoveFromRenderableFOGs(AssetFOG fog)
    {
        lock (renderableFOGs)
        {
            renderableFOGs.Remove(fog);
            if (renderContext != null)
                renderContext.Fog = renderableFOGs.LastOrDefault();
        }
    }

    public void AddToJspNodeInfos(uint id, xJSPNodeInfo[] info) =>
        jspInfoNodeInfo[id] = info;

    public void RemoveFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryRemove(id, out _);

    public xJSPNodeInfo[] GetFromJspNodeInfos(uint id) =>
        jspInfoNodeInfo.TryGetValue(id, out xJSPNodeInfo[] info) ? info : null;

    private void PipeInfoUpdate(AssetPIPT PIPT, bool isDisposing)
    {
        if (isDisposing)
            ResetModelBlendModes(PIPT.Entries.Select(e => (uint)e.Model));
        else
            UpdateModelBlendModes(PIPT.GetEntryDictionary());
    }

    private void UpdateModelBlendModes(Dictionary<uint, List<PipeInfo>> blendModes)
    {
        foreach (var k in blendModes.Keys)
            if (GetFromRenderingDictionary(k) is AssetMODL MODL)
                MODL.SetPipeline(blendModes[k]);
    }

    private void ResetModelBlendModes(IEnumerable<uint> assetIDs)
    {
        var models = assetIDs.Select(GetFromRenderingDictionary).OfType<AssetMODL>().ToList();
        foreach (var MODL in models)
            MODL.ResetPipeline();
    }

    private void LightKitUpdate(Archive archive, uint lkitID)
    {
        AssetLKIT.SceneLightKit = null;
        if (archive.TryGetAsset(lkitID, out AssetLKIT lkit))
            AddToRenderableLightKits(lkit);
    }

    public void SetupAsset(ISetupableAsset setupable)
    {
        try
        {
            renderContext?.SetupAsset(setupable);
            if (setupable is IRenderableAsset renderable)
                AddToRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                AddToRenderingDictionary(withModel);
        }
        catch
        {
            if (setupable is IRenderableAsset renderable)
                RemoveFromRenderableAssets(renderable);
            if (setupable is IAssetWithModel withModel)
                RemoveFromRenderingDictionary(withModel);
        }
    }

    public void RegisterSubscriptions(Archive archive)
    {
        archive.Subscriber.SubscribeToAssetAdded((asset) =>
        {
            if (asset is IRenderableAsset renderable0)
                asset.PropertyChanged += _ => renderContext?.CalculateTransformation(renderable0);

            switch (asset)
            {
                case ISetupableAsset setupable: // BSP, JSP, MODL, SPLN, WIRE
                    asset.PropertyChanged += _ => SetupAsset(setupable);
                    SetupAsset(setupable);
                    break;
                case IAssetWithModel withModel: // MINF
                    AddToRenderingDictionary(withModel);
                    break;
                case IRenderableAsset renderable1:
                    AddToRenderableAssets(renderable1);
                    break;
                case AssetPIPT PIPT:
                    PIPT.PipeInfoUpdate += isDisposing => PipeInfoUpdate(PIPT, isDisposing);
                    PipeInfoUpdate(PIPT, false);
                    break;
                case AssetENV ENV:
                    ENV.UpdateLightKit += lkitID => LightKitUpdate(archive, lkitID);
                    LightKitUpdate(archive, ENV.Object_LightKit);
                    break;
                case AssetFOG FOG:
                    if (FOG.Links.Any(l => l.EventSendBFBB == EventBFBB.On))
                        AddToRenderableFOGs(FOG);
                    break;
                case AssetLKIT LKIT:
                    AddToRenderableLightKits(LKIT);
                    break;
            }
        });

        archive.Subscriber.SubscribeToAssetRemoved((asset, isDisposing) =>
        {
            switch (asset)
            {
                case IRenderableAsset ra:
                    RemoveFromRenderableAssets(ra);
                    break;
                case IAssetWithModel iawm:
                    RemoveFromRenderingDictionary(iawm);
                    break;
                case AssetJSP_INFO jspinfo:
                    RemoveFromJspNodeInfos(jspinfo.assetID);
                    break;
                case AssetFOG fog:
                    RemoveFromRenderableFOGs(fog);
                    break;
                case AssetLKIT lkit:
                    RemoveFromRenderableLightKits(lkit);
                    break;
            }
        });
    }

    public Vector3 GetRayIntersectionPosition(SharpRenderer renderer, SharpDX.Ray ray, uint assetIdSkip = 0)
    {
        float? smallestDistance = null;

        foreach (IRenderableAsset ra in GetRenderableAssetsSnapshot())
            CheckRayIntersection(ra, renderer, ray, assetIdSkip, ref smallestDistance);

        foreach (AssetJSP jsp in GetRenderableJSPsSnapshot())
            CheckRayIntersection(jsp, renderer, ray, assetIdSkip, ref smallestDistance);

        return ray.Position + Vector3.Normalize(ray.Direction) * (smallestDistance ?? 3f);
    }

    private static void CheckRayIntersection(IRenderableAsset ra, SharpRenderer renderer, SharpDX.Ray ray, uint assetIdSkip, ref float? smallestDistance)
    {
        if (ra.assetID == assetIdSkip)
            return;

        try
        {
            float? distance = ra.GetIntersectionPosition(renderer, ray);
            if (distance != null && (smallestDistance == null || distance < smallestDistance))
                smallestDistance = distance;
        }
        catch { }
    }

    public IClickableAsset GetClickedAsset(SharpRenderer renderer, SharpDX.Ray ray, bool? selectionFilter)
    {
        bool isDrawingUI = renderer.isDrawingUI;
        float smallestDistance = renderer.Camera.FarPlane + 1f;
        IClickableAsset resultAsset = null;

        foreach (IRenderableAsset renderable in GetRenderableAssetsSnapshot())
        {
            if (renderable is not IClickableAsset asset)
                continue;
            if (isDrawingUI && (asset is not Asset typedAsset || typedAsset.assetType is not (AssetType.UI or AssetType.UIFont)))
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != asset.isSelected)
                continue;

            if (asset.GetIntersectionPosition(renderer, ray) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                resultAsset = asset;
            }
        }

        return resultAsset;
    }

    internal bool TryResolveExportableModel(IRenderableAsset v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName)
    {
        modl = null;
        assetName = null;
        world = Matrix.Identity;
        skippedAssetName = null;

        Asset modelAsset;

        if (v is EntityAsset entity)
        {
            if (entity.isInvisible || entity.DontRender || entity is AssetTRIG)
                return false;

            if (entity is AssetPKUP pkup)
            {
                if (AssetPICK.pickEntries.ContainsKey(pkup.PickReferenceID))
                    modelAsset = (Asset)GetFromRenderingDictionary(pkup.PickReferenceID);
                else
                    return false;
            }
            else
                modelAsset = (Asset)GetFromRenderingDictionary(entity.Model);

            assetName = entity.assetName;
            world = entity.world;
        }
        else if (v is DynaGObjectRing ring)
        {
            if (ring.isInvisible || DynaGObjectRing.dontRender)
                return false;

            modelAsset = (Asset)GetFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
            world = ring.world;
            assetName = ring.assetName;
        }
        else if (v is DynaEnemy enemySb)
        {
            if (enemySb.isInvisible || enemySb.DontRender)
                return false;

            modelAsset = (Asset)GetFromRenderingDictionary(enemySb.Model);
            world = enemySb.world;
            assetName = enemySb.assetName;
        }
        else
            return false;

        if (modelAsset == null)
        {
            skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
            return false;
        }

        if (modelAsset is AssetMINF minf)
        {
            if (minf.References == null || minf.References.Length == 0)
            {
                skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
                return false;
            }

            modelAsset = (Asset)GetFromRenderingDictionary(minf.References[0].Model);
            if (modelAsset == null)
            {
                skippedAssetName = string.IsNullOrEmpty(assetName) ? v.ToString() : assetName;
                return false;
            }
        }

        if (modelAsset is AssetMODL resolvedModel)
        {
            modl = resolvedModel;
            return true;
        }

        return false;
    }

    public void ExportScene(string folderName, ExportFormatDescription format, string textureExtension, out string[] textureNames)
    {
        List<string> textureNamesList = new List<string>();
        List<string> skippedAssets = new List<string>();

        foreach (var v in GetRenderableJSPsSnapshot())
            try
            {
                textureNamesList.AddRange(v.Textures);
                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, v.assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(v.Data), true, format, textureExtension, Matrix.Identity);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Unable to export asset {v}: {e.Message}");
            }

        foreach (var v in GetRenderableAssetsSnapshot())
            try
            {
                if (!TryResolveExportableModel(v, out AssetMODL modl, out string assetName, out Matrix world, out string skippedAssetName))
                {
                    if (skippedAssetName != null)
                        skippedAssets.Add(skippedAssetName);
                    continue;
                }

                textureNamesList.AddRange(modl.Textures);

                Assimp_IO.ExportAssimp(
                    Path.Combine(folderName, assetName + "." + format.FileExtension),
                    ReadFileMethods.ReadRenderWareFile(modl.Data), true, format, textureExtension, world);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Unable to export asset {v}: {e.Message}");
            }

        if (skippedAssets.Count > 0)
            MessageBox.Show("Unable to export the following assets due to missing models:\n" + string.Join("\n", skippedAssets));

        textureNames = textureNamesList.ToArray();
    }

    internal IEnumerable<IRenderableAsset> GetSelectedJSPs()
    {
        foreach (var jsp in GetRenderableJSPsSnapshot())
            if (jsp.isSelected)
                yield return jsp;
    }
}