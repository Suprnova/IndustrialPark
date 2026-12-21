using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using static IndustrialPark.Randomizer.RandomizerEvilHopHelpers;

namespace IndustrialPark.Randomizer
{
    /// <summary>
    /// Handles texture shuffling, RenderWare level model invisibility,
    /// material/vertex color shuffling, and Scooby monster token extraction.
    /// Uses <see cref="RenderWareModelSectionUtility"/> exclusively for RenderWare section I/O.
    /// Strictly free of SharpDX and System.Windows.Forms dependencies.
    /// </summary>
    public sealed class TextureAndModelRandomizerPass
    {
        private readonly IRandomizerArchiveContext context;

        public TextureAndModelRandomizerPass(IRandomizerArchiveContext context)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public bool RandomizeTextures(bool hud)
        {
            var hosts = context.GetHostsWhere(
                host => host.AssetType == AssetType.Texture &&
                        (!hud || host.AssetName.ToLowerInvariant().Contains("rw3")));

            var validHosts = new List<AssetHost>(hosts.Count);
            var datas = new List<byte[]>(hosts.Count);
            foreach (var host in hosts)
            {
                if (!context.TryGetPayloadData(host, out var data))
                    continue;
                validHosts.Add(host);
                datas.Add(data);
            }

            if (validHosts.Count < 2)
                return false;

            var dataPool = new IndexedRemovalPool<byte[]>(datas);
            foreach (var host in validHosts)
            {
                int index = context.Random.Next(0, dataPool.RemainingCount);
                context.SetPayloadData(host, dataPool.TakeAt(index));
            }

            context.CommitAssetHosts(validHosts);
            return true;
        }

        public bool MakeLevelInvisible()
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    RWSection[] sections = RenderWareModelSectionUtility.ReadSections(data, out int renderWareVersion, treatStuffAsByteArray: true);
                    if (sections.Length == 0)
                        continue;

                    foreach (var rws in sections)
                        if (rws is Clump_0010 clump)
                            foreach (var atomic in clump.atomicList)
                                atomic.atomicStruct.flags = AtomicFlags.None;

                    context.SetPayloadData(host, RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true));
                    modifiedHosts.Add(host);
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return hosts.Count != 0;
        }

        public bool ShuffleLevelModelColors(bool brightColors, bool strongColors, bool vertexColors) =>
            vertexColors
                ? ShuffleLevelModelVertexColors(brightColors, strongColors)
                : ShuffleLevelModelMaterialColors(brightColors, strongColors);

        public bool ShuffleLevelModelMaterialColors(bool brightColors, bool strongColors)
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();
            Func<Vector3> nextColorVector = () => GetRandomColorVector(context.Random, brightColors, strongColors);

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    if (!TryApplyMaterialColorsToRwModel(data, nextColorVector, out var updated))
                        continue;

                    context.SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return colored;
        }

        public static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            out byte[] updatedData)
            => RenderWareModelSectionUtility.TryApplyMaterialColors(data, nextColorVector, out updatedData);

        public static bool TryApplyMaterialColorsToRwModel(
            byte[] data,
            Func<Vector3> nextColorVector,
            Func<byte[], (RWSection[] Sections, int RenderWareVersion)> parseModel,
            out byte[] updatedData)
            => RenderWareModelSectionUtility.TryApplyMaterialColors(data, nextColorVector, parseModel, out updatedData);

        public bool ShuffleLevelModelVertexColors(bool brightColors, bool strongColors)
        {
            var hosts = context.GetHostsWhere(host => host.AssetType == AssetType.JSP && !host.AssetKind.IsJspInfo);
            bool colored = false;
            var modifiedHosts = new List<AssetHost>();

            foreach (var host in hosts)
            {
                try
                {
                    if (!context.TryGetPayloadData(host, out var data))
                        continue;

                    var (updated, _) = RenderWareModelSectionUtility.ApplyVertexColors(data, oldColor =>
                    {
                        var c = GetRandomColorVector(context.Random, brightColors, strongColors);
                        return new Vector4(c.X, c.Y, c.Z, oldColor.W);
                    });

                    context.SetPayloadData(host, updated);
                    modifiedHosts.Add(host);
                    colored = true;
                }
                catch { }
            }

            context.CommitAssetHosts(modifiedHosts);
            return colored;
        }

        public void GetMonsterTokens(Dictionary<uint, List<AssetHost>> tokens)
        {
            if (tokens == null || context.LevelName == "h003")
                return;

            var modelHosts = context.GetHostsByType(AssetType.Model);
            List<AssetHost> textureHosts = null;
            foreach (var modelHost in modelHosts)
            {
                if (!modelHost.AssetName.Contains("token", StringComparison.Ordinal))
                    continue;

                if (!tokens.TryGetValue(modelHost.AssetID, out var list))
                {
                    list = new List<AssetHost>();
                    tokens[modelHost.AssetID] = list;
                }

                list.Add(modelHost);

                var textureNames = context.TryGetPayloadData(modelHost, out var data)
                    ? RenderWareModelSectionUtility.ExtractTextureNames(data)
                    : Array.Empty<string>();

                if (textureNames.Length > 0)
                {
                    textureHosts ??= context.GetHostsByType(AssetType.Texture);
                    if (textureHosts.Count > 0)
                    {
                        var searchValues = SearchValues.Create(textureNames, StringComparison.Ordinal);
                        foreach (var textureHost in textureHosts)
                        {
                            if (textureHost.AssetName.AsSpan().ContainsAny(searchValues))
                                list.Add(textureHost);
                        }
                    }
                }
            }
        }
    }
}
