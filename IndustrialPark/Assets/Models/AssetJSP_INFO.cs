using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.Assets
{
    public class AssetJSP_INFO : Asset
    {
        private const string categoryName = "JSP Info";

        public int renderWareVersion;

        [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
        public AssetID[] JSP_AssetIDs { get; set; }

        [Category(categoryName)]
        public HI_Tags_BEEF01 Section1 { get; set; }
        [Category(categoryName)]
        public HI_Tags_BEEF02 Section2 { get; set; }
        [Category(categoryName)]
        public HI_Tags_BEEF03 Section3 { get; set; }
        [Category(categoryName)]
        public HI_Tags_BEEF04 Section4 { get; set; }

        public AssetJSP_INFO(AssetRecord record, EndianReader reader) : base(record)
        {
            using var leReader = reader.WithEndianness(Endianness.Little);
            Section1 = new HI_Tags_BEEF01(reader, game);

            renderWareVersion = Section1.RenderWareVersion;

            Section2 = new HI_Tags_BEEF02(reader, record.Platform.Endianness());

            if (!leReader.IsEndOfStream() && leReader.PeekUInt32() == (int)RenderWareFile.Section.HI_TAGS_BEEF03)
                Section3 = new HI_Tags_BEEF03(reader);

            if (!leReader.IsEndOfStream() && leReader.PeekUInt32() == (int)RenderWareFile.Section.HI_TAGS_BEEF04)
                Section4 = new HI_Tags_BEEF04(reader, record.Platform.Endianness());
        }

        public override Archives.AssetKind AssetKind => Archives.AssetKind.JspInfo;
        public override bool IsJspInfo => true;

        public AssetJSP_INFO(string assetName, GameVersion game, Platform platform) : base(assetName, AssetType.JSP)
        {
            _game = game;
            flags = Archives.AssetService.AssetFlagsFromAssetType(Archives.AssetKind.JspInfo, game, platform);
            Section1 = new HI_Tags_BEEF01(game);
            Section2 = new HI_Tags_BEEF02();

            if (game == GameVersion.BFBB && platform == Platform.GameCube)
                Section3 = new HI_Tags_BEEF03();

            if (game >= GameVersion.Incredibles)
                Section4 = new HI_Tags_BEEF04(platform);
        }

        public IEnumerable<(uint jspAssetID, xJSPNodeInfo[] nodeInfo)> SetJspAssets(AssetJSP[] jspAssets)
        {
            JSP_AssetIDs = [.. jspAssets.Select(j => (AssetID)j.assetID)];

            int[] atomicCounts = new int[jspAssets.Length];
            int totalAtomics = 0;
            for (int i = 0; i < jspAssets.Length; i++)
            {
                atomicCounts[i] = jspAssets[i].AtomicCount;
                totalAtomics += atomicCounts[i];
            }

            int done = 0;
            if (Section2?.jspNodeList != null && totalAtomics == Section2.jspNodeList.Length)
            {
                for (int j = jspAssets.Length - 1; j >= 0; j--)
                {
                    AssetJSP jsp = jspAssets[j];
                    xJSPNodeInfo[] entries = new xJSPNodeInfo[atomicCounts[j]];
                    for (int i = 0; i < entries.Length; i++)
                        entries[i] = Section2.jspNodeList[done + i];
                    done += entries.Length;
                    yield return (jsp.assetID, entries.Reverse().ToArray());
                }
            }
        }

        public override void SetDynamicProperties(DynamicTypeDescriptor dt)
        {
            if (Section3 == null)
                dt.RemoveProperty("Section3");
            if (Section4 == null)
                dt.RemoveProperty("Section4");
        }

        public override void Serialize(EndianWriter writer)
        {
            Section1.Serialize(writer);
            Section2.Serialize(writer);
            Section3?.Serialize(writer);
            Section4?.Serialize(writer);
        }

        public void ApplyScale(Vector3 factor)
        {
            if (Section1?.branchNodes != null)
            {
                for (int i = 0; i < Section1.branchNodes.Length; i++)
                {
                    switch (Section1.branchNodes[i].LeftAxis)
                    {
                        case ClumpAxis.X:
                            Section1.branchNodes[i].LeftValue *= factor.X;
                            Section1.branchNodes[i].RightValue *= factor.X;
                            break;
                        case ClumpAxis.Y:
                            Section1.branchNodes[i].LeftValue *= factor.Y;
                            Section1.branchNodes[i].RightValue *= factor.Y;
                            break;
                        default:
                            Section1.branchNodes[i].LeftValue *= factor.Z;
                            Section1.branchNodes[i].RightValue *= factor.Z;
                            break;
                    }
                }
            }

            if (Section2 != null && Section2.Version == 5)
            {
                if (Section2.branchNodes != null)
                {
                    for (int i = 0; i < Section2.branchNodes.Length; i++)
                    {
                        switch (Section2.branchNodes[i].coord)
                        {
                            case 0:
                                Section2.branchNodes[i].leftValue *= factor.X;
                                Section2.branchNodes[i].rightValue *= factor.X;
                                break;
                            case 4:
                                Section2.branchNodes[i].leftValue *= factor.Y;
                                Section2.branchNodes[i].rightValue *= factor.Y;
                                break;
                            case 8:
                                Section2.branchNodes[i].leftValue *= factor.Z;
                                Section2.branchNodes[i].rightValue *= factor.Z;
                                break;
                        }
                    }
                }

                if (Section2.leafNodes != null)
                {
                    for (int i = 0; i < Section2.leafNodes.Length; i++)
                    {
                        Vector3 scaledInf = Section2.leafNodes[i].inf * factor;
                        Vector3 scaledSup = Section2.leafNodes[i].sup * factor;
                        Section2.leafNodes[i].inf = Vector3.Min(scaledInf, scaledSup);
                        Section2.leafNodes[i].sup = Vector3.Max(scaledInf, scaledSup);
                    }
                }

                if (Section2.stripVecList != null)
                {
                    for (int i = 0; i < Section2.stripVecList.Length; i++)
                    {
                        Section2.stripVecList[i].X *= factor.X;
                        Section2.stripVecList[i].Y *= factor.Y;
                        Section2.stripVecList[i].Z *= factor.Z;
                    }
                }
            }

            if (Section3 != null && Section3.vertexList != null)
                for (int i = 0; i < Section3.vertexList.Length; i++)
                {
                    Section3.vertexList[i].X *= factor.X;
                    Section3.vertexList[i].Y *= factor.Y;
                    Section3.vertexList[i].Z *= factor.Z;
                }
        }

        public override bool HasReference(uint assetID)
        {
            return JSP_AssetIDs?.Contains(assetID) ?? false;
        }
    }
}