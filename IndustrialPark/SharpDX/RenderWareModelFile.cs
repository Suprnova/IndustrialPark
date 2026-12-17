using IndustrialPark.Assets.Colors;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using BlendFactorType = IndustrialPark.Assets.BlendFactorType;

namespace IndustrialPark;

public class RenderWareModelFile : IDisposable
{
    private const string DefaultTexture = "default";
    public bool isNativeData = false;

    public static bool dontDrawInvisible = false;

    public readonly record struct AtomicBounds(BoundingBox BoundingBox, int TriangleStart, int TriangleCount, bool HasGeometry);

    public List<SharpMesh> meshList;
    public List<AtomicBounds> atomicBounds;
    internal void AddToMeshList(SharpMesh mesh, AtomicBounds bounds = default)
    {
        meshList.Add(mesh);
        atomicBounds.Add(bounds);
        if (mesh != null)
            completeMeshList.Add(mesh);
    }

    public static AtomicBounds ComputeAtomicBounds(
        IReadOnlyList<Vector3> vertices,
        int vertexStart,
        int vertexCount,
        int triangleStart,
        int triangleCount)
    {
        BoundingBox box = BoundingBoxMath.ComputeBoundingBox(vertices, vertexStart, vertexCount, out bool hasGeometry);
        return new AtomicBounds(box, triangleStart, triangleCount, hasGeometry);
    }

    public BoundingBox ComputeBoundingBox() => BoundingBoxMath.ComputeBoundingBox(vertexListG);
    public static HashSet<SharpMesh> completeMeshList = new HashSet<SharpMesh>();

    public uint vertexAmount;
    public uint triangleAmount;

    public List<Vector3> vertexListG;
    public List<Triangle> triangleList;
    private int triangleListOffset;

    private readonly ITextureProvider textureProvider;
    public FogLightRenderData renderData;
    public JspRenderData jspRenderData;
    public int highlightAtomic = -1;

    public RenderWareModelFile(SharpDevice device, RWSection[] rwSectionArray, ITextureProvider textureProvider = null)
    {
        this.textureProvider = textureProvider ?? device?.TextureProvider;
        meshList = new List<SharpMesh>();
        atomicBounds = new List<AtomicBounds>();

        vertexListG = new List<Vector3>();
        triangleList = new List<Triangle>();
        triangleListOffset = 0;
        List<Material_0007> materialList = new();

        foreach (RWSection rwSection in rwSectionArray)
        {
            if (rwSection is World_000B w)
            {
                vertexAmount = w.worldStruct.numVertices;
                triangleAmount = w.worldStruct.numTriangles;

                foreach (var material in w.materialList.materialList)
                    materialList.Add(material.texture != null || GetDualTextureEffects(material).Model != null ? material : null);
                if (w.firstWorldChunk is AtomicSector_0009 a)
                {
                    AddAtomic(device, a, materialList, w);
                }
                else if (w.firstWorldChunk is PlaneSector_000A p)
                {
                    AddPlane(device, p, materialList, w);
                }
            }
            else if (rwSection is Clump_0010 c)
            {
                for (int g = 0; g < c.geometryList.geometryList.Length; g++)
                {
                    AddGeometry(device, c.geometryList.geometryList[g], CreateMatrix(c.frameList, c.atomicList[g].atomicStruct.frameIndex));
                }
            }
        }
    }

    public static Matrix CreateMatrix(FrameList_000E frameList, int frameIndex)
    {
        Matrix transform = Matrix.Identity;

        Frame[] frames = frameList?.frameListStruct?.frames;
        if (frames == null || frameIndex < 0 || frameIndex >= frames.Length)
            return transform;

        Frame cf = frames[frameIndex];

        transform.M11 = cf.rotationMatrix.M11;
        transform.M12 = cf.rotationMatrix.M12;
        transform.M13 = cf.rotationMatrix.M13;
        transform.M21 = cf.rotationMatrix.M21;
        transform.M22 = cf.rotationMatrix.M22;
        transform.M23 = cf.rotationMatrix.M23;
        transform.M31 = cf.rotationMatrix.M31;
        transform.M32 = cf.rotationMatrix.M32;
        transform.M33 = cf.rotationMatrix.M33;

        transform *= Matrix.Translation(cf.position.X, cf.position.Y, cf.position.Z);

        return transform;
    }

    private void AddPlane(SharpDevice device, PlaneSector_000A planeSection, List<Material_0007> materialList, World_000B w)
    {
        if (planeSection.leftSection is AtomicSector_0009 al)
        {
            AddAtomic(device, al, materialList, w);
        }
        else if (planeSection.leftSection is PlaneSector_000A pl)
        {
            AddPlane(device, pl, materialList, w);
        }
        else
            throw new Exception();

        if (planeSection.rightSection is AtomicSector_0009 ar)
        {
            AddAtomic(device, ar, materialList, w);
        }
        else if (planeSection.rightSection is PlaneSector_000A pr)
        {
            AddPlane(device, pr, materialList, w);
        }
        else
            throw new Exception();
    }

    private void AddAtomic(SharpDevice device, AtomicSector_0009 AtomicSector, List<Material_0007> MaterialList, World_000B world)
    {
        if (AtomicSector.atomicSectorStruct.isNativeData)
        {
            AddNativeData(device, AtomicSector.atomicSectorExtension, MaterialList, Matrix.Identity, world);
            return;
        }

        int vertexStart = vertexListG.Count;
        int triangleStart = triangleList.Count;

        List<VertexColoredTextured> vertexList = new List<VertexColoredTextured>();

        foreach (Vertex3 v in AtomicSector.atomicSectorStruct.vertexArray)
        {
            vertexList.Add(new VertexColoredTextured(new Vector3(v.X, v.Y, v.Z), new Vector2(), new SharpDX.Color()));
            vertexListG.Add(new Vector3(v.X, v.Y, v.Z));
        }

        for (int i = 0; i < vertexList.Count; i++)
        {
            RenderWareFile.Color c = AtomicSector.atomicSectorStruct.colorArray[i];

            VertexColoredTextured v = vertexList[i];
            v.Color = new SharpDX.Color(c.R, c.G, c.B, c.A);
            vertexList[i] = v;
        }

        for (int i = 0; i < vertexList.Count; i++)
        {
            Vertex2 tc = AtomicSector.atomicSectorStruct.uvArray[i];

            VertexColoredTextured v = vertexList[i];
            v.TextureCoordinate = new Vector2(tc.X, tc.Y);
            vertexList[i] = v;
        }

        List<SharpSubSet> SubsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;
        List<Triangle>[] trianglesByMaterial = GroupTrianglesByMaterial(AtomicSector.atomicSectorStruct.triangleArray, MaterialList.Count);

        for (int i = 0; i < MaterialList.Count; i++)
        {
            List<Triangle> materialTriangles = trianglesByMaterial[i];
            if (materialTriangles != null)
            {
                for (int j = 0; j < materialTriangles.Count; j++)
                {
                    Triangle t = materialTriangles[j];
                    indexList.Add(t.vertex1);
                    indexList.Add(t.vertex2);
                    indexList.Add(t.vertex3);

                    triangleList.Add(new Triangle(t.materialIndex, (ushort)(t.vertex1 + triangleListOffset), (ushort)(t.vertex2 + triangleListOffset), (ushort)(t.vertex3 + triangleListOffset)));
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(MaterialList[i]);
                SubsetList.Add(new SharpSubSet(previousIndexCount, indexList.Count - previousIndexCount,
                    textureProvider?.GetTextureFromDictionary(MaterialList[i]), MaterialList[i]?.texture != null ? ((AssetColor)MaterialList[i].materialStruct.color).ToVector4() : Vector4.One,
                    MaterialList[i]?.texture?.DiffuseTextureName ?? DefaultTexture,
                    EnablePrelight: (world.worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0, EnableLights: (world.worldStruct.worldFlags & WorldFlags.UseLighting) != 0)
                {
                    DualTextureEffect = dualTexture,
                    JspDualTextureEffect = jspDualTexture,
                    DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                    JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
                });
            }

            previousIndexCount = indexList.Count;
        }

        triangleListOffset += AtomicSector.atomicSectorStruct.vertexArray.Length;

        AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);

        if (SubsetList.Count > 0)
            AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), indexList.ToArray(), SubsetList), bounds);
        else
            AddToMeshList(null, bounds);
    }

    private void AddGeometry(SharpDevice device, Geometry_000F g, Matrix transformMatrix)
    {
        List<Material_0007> materialList = g.materialList.materialList.ToList();

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            AddNativeData(device, g.geometryExtension, materialList, transformMatrix, g);
            return;
        }

        int vertexStart = vertexListG.Count;
        int triangleStart = triangleList.Count;

        vertexAmount += (uint)g.geometryStruct.numVertices;
        triangleAmount += (uint)g.geometryStruct.numTriangles;

        List<Vector3> vertexList1 = new List<Vector3>();
        List<Vector3> normalList = new List<Vector3>();
        List<Vector2> textCoordList = new List<Vector2>();
        List<Vector2> textCoordList2 = new List<Vector2>();
        List<SharpDX.Color> colorList = new List<SharpDX.Color>();

        if (g.geometryStruct.morphTargets != null && g.geometryStruct.morphTargets.Length > 0)
        {
            MorphTarget m = g.geometryStruct.morphTargets[0];
            if (m.hasVertices != 0)
                foreach (Vertex3 v in m.vertices)
                {
                    Vector3 pos = Vector3.TransformCoordinate(new Vector3(v.X, v.Y, v.Z), transformMatrix);
                    vertexList1.Add(pos);
                    vertexListG.Add(pos);
                }
        }

        if (g.geometryStruct.morphTargets != null && g.geometryStruct.morphTargets.Length > 0 && g.geometryStruct.morphTargets[0].hasNormals != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
                normalList.Add(new Vector3(g.geometryStruct.morphTargets[0].normals[i].X, g.geometryStruct.morphTargets[0].normals[i].Y, g.geometryStruct.morphTargets[0].normals[i].Z));
        }
        else
            for (int i = 0; i < vertexList1.Count; i++)
                normalList.Add(new Vector3(0f, 0f, 0f));

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                RenderWareFile.Color c = g.geometryStruct.vertexColors[i];
                colorList.Add(new SharpDX.Color(c.R, c.G, c.B, c.A));
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                colorList.Add(new SharpDX.Color(1f, 1f, 1f, 1f));
        }

        if ((g.geometryStruct.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vertex2 tc = g.geometryStruct.textCoords[i];
                textCoordList.Add(new Vector2(tc.X, tc.Y));
            }
        }
        else
        {
            for (int i = 0; i < vertexList1.Count; i++)
                textCoordList.Add(new Vector2());
        }

        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vertex2 tc = g.geometryStruct.textCoords2[i];
                textCoordList2.Add(new Vector2(tc.X, tc.Y));
            }
        }
        else
        {
            textCoordList2 = textCoordList;
        }

        bool hasLightmapCoordinates = g.geometryStruct.textCoords2 != null && g.geometryStruct.textCoords2.Length == vertexList1.Count;
        List<SharpSubSet> SubsetList = new List<SharpSubSet>();
        List<int> indexList = new List<int>();
        int previousIndexCount = 0;

        BinMesh[] binmeshes = g.geometryExtension.extensionSectionList.Where(b => b.sectionIdentifier == Section.BinMeshPLG)
            .OfType<BinMeshPLG_050E>()
            .SelectMany(b => b.binMeshList)
            .ToArray();

        bool hasBinMeshes = binmeshes.Length > 0;
        List<BinMesh>[] binMeshesByMaterial = hasBinMeshes
            ? GroupBinMeshesByMaterial(binmeshes, materialList.Count)
            : null;
        List<Triangle>[] trianglesByMaterial = !hasBinMeshes
            ? GroupTrianglesByMaterial(g.geometryStruct.triangles, materialList.Count)
            : null;

        for (int i = 0; i < materialList.Count; i++)
        {
            if (hasBinMeshes)
            {
                List<BinMesh> materialBinMeshes = binMeshesByMaterial[i];
                if (materialBinMeshes != null)
                {
                    for (int j = 0; j < materialBinMeshes.Count; j++)
                    {
                        if (materialBinMeshes[j].vertexIndices != null)
                            indexList.AddRange(materialBinMeshes[j].vertexIndices);
                    }
                }
            }
            else
            {
                List<Triangle> materialTriangles = trianglesByMaterial[i];
                if (materialTriangles != null)
                {
                    for (int j = 0; j < materialTriangles.Count; j++)
                    {
                        Triangle t = materialTriangles[j];
                        indexList.Add(t.vertex1);
                        indexList.Add(t.vertex2);
                        indexList.Add(t.vertex3);
                    }
                }
            }

            if (indexList.Count - previousIndexCount > 0)
            {
                var (dualTexture, jspDualTexture) = GetDualTextureEffects(materialList[i]);
                string lightmapName = GetJspLightmapName(materialList[i], hasLightmapCoordinates);
                SubsetList.Add(new SharpSubSet(previousIndexCount, indexList.Count - previousIndexCount,
                    textureProvider?.GetTextureFromDictionary(materialList[i]), 
                    materialList[i] != null && (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0 ? ((AssetColor)materialList[i]?.materialStruct.color).ToVector4() : Vector4.One,
                    materialList[i]?.texture?.DiffuseTextureName ?? DefaultTexture, materialList[i]?.materialStruct.diffuse ?? 1f, materialList[i]?.materialStruct.ambient ?? 1f,
                    (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0, (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0)
                {
                    LightmapName = lightmapName,
                    Lightmap = lightmapName != null ? textureProvider?.GetTextureFromDictionary(lightmapName) : null,
                    DualTextureEffect = dualTexture,
                    JspDualTextureEffect = jspDualTexture,
                    DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                    JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
                });
            }

            previousIndexCount = indexList.Count;
        }

        int[] indices = indexList.ToArray();
        if ((g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0 && hasBinMeshes)
            triangleList.AddRange(FilterTriangleStrip(indices, offset: triangleListOffset));
        else
            triangleList.AddRange(FilterTriangleList(indices, offset: triangleListOffset));

        triangleListOffset += vertexList1.Count;

        AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);

        if (SubsetList.Count > 0)
        {
            VertexColoredTexturedNormalized[] vertices = new VertexColoredTexturedNormalized[vertexList1.Count];
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = new VertexColoredTexturedNormalized(vertexList1[i], textCoordList[i], colorList[i], normalList[i], textCoordList2[i]);
            AddToMeshList(SharpMesh.Create(device,
                vertices,
                indices,
                SubsetList,
                (g.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYTRISTRIP) != 0 ? SharpDX.Direct3D.PrimitiveTopology.TriangleStrip : SharpDX.Direct3D.PrimitiveTopology.TriangleList), bounds);
        }
        else
            AddToMeshList(null, bounds);
    }

    private void AddNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> MaterialStream, Matrix transformMatrix, RWSection geo)
    {
        isNativeData = true;
        NativeDataGC n = null;
        NativeDataPS2 nativeps2 = null;

        foreach (RWSection rw in extension.extensionSectionList)
        {
            if (rw is BinMeshPLG_050E binmesh)
            {
                if (binmesh.numMeshes == 0)
                    return;
            }
            if (rw is NativeDataPLG_0510 native)
            {
                if (native.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                    n = native.nativeDataStruct.nativeData;
                else if (native.nativeDataStruct.nativeDataType == NativeDataType.PS2)
                    nativeps2 = native.nativeDataStruct.nativeDataPs2;
                break;
            }
        }

        if (n != null)
            AddGameCubeNativeData(device, extension, MaterialStream, transformMatrix, n, geo);
        else if (nativeps2 != null)
            AddPS2NativeData(device, extension, MaterialStream, transformMatrix, nativeps2, geo);
        else
            throw new Exception();
    }

    public void AddPS2NativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> MaterialStream, Matrix transformMatrix, NativeDataPS2 nativeps2, RWSection geo)
    {
        int vertexStart = vertexListG.Count;
        int triangleStart = triangleList.Count;

        List<Vertex3> vertexList1 = nativeps2.GetLinearVerticesList();
        List<Vertex3> normalList = nativeps2.GetLinearNormalsList();
        List<RenderWareFile.Color> colorList = nativeps2.GetLinearColorList();
        List<Vertex2> textCoordList = nativeps2.GetLinearTexCoordsList();
        List<Vertex4> vec4vertices = nativeps2.GetLinearVerticesFlagList();

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        List<VertexColoredTexturedNormalized> vertexList = new List<VertexColoredTexturedNormalized>();
        int previousAmount = 0;
        List<SharpSubSet> subSetList = new List<SharpSubSet>();


        if (vec4vertices.Count == 0)
        {
            for (int i = 0; i < vertexList1.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vertexList1[i].X, vertexList1[i].Y, vertexList1[i].Z), transformMatrix);
                SharpDX.Color color = new SharpDX.Color(colorList[i].R, colorList[i].G, colorList[i].B, colorList[i].A);
                Vector2 texcoord = new Vector2(textCoordList[i].X, textCoordList[i].Y);
                Vector3 normal = i < normalList.Count ? new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z) : Vector3.Zero;

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
                vertexListG.Add(position);
            }
        }
        else
        {
            for (int i = 0; i < vec4vertices.Count; i++)
            {
                Vector3 position = Vector3.TransformCoordinate(new Vector3(vec4vertices[i].X, vec4vertices[i].Y, vec4vertices[i].Z), transformMatrix);
                SharpDX.Color color = (colorList.Count != 0) ? new SharpDX.Color(colorList[i].R * 2, colorList[i].G * 2, colorList[i].B * 2, colorList[i].A * 2) : new SharpDX.Color(255, 255, 255, 255);
                Vector2 texcoord = new Vector2(textCoordList[i].X, textCoordList[i].Y);
                Vector3 normal = i < normalList.Count ? new Vector3(normalList[i].X, normalList[i].Y, normalList[i].Z) : Vector3.Zero;

                if ((vec4vertices[i].W & 0xffff) == 0x8000 && vertexList.Count != 0)
                {
                    vertexList.Add(vertexList.Last());
                    vertexList.Add(vertexList.Last());
                }

                vertexList.Add(new VertexColoredTexturedNormalized(position, texcoord, color, normal, texcoord));
                vertexListG.Add(position);
            }
        }

        var (dualTexture, jspDualTexture) = GetDualTextureEffects(MaterialStream[0]);
        subSetList.Add(new SharpSubSet(previousAmount, vertexList.Count - previousAmount, textureProvider?.GetTextureFromDictionary(MaterialStream[0]),
            modulateMaterialColor && MaterialStream[0] != null && (geo is not World_000B || MaterialStream[0].texture != null) ? ((AssetColor)MaterialStream[0].materialStruct.color).ToVector4() : Vector4.One,
            MaterialStream[0]?.texture?.DiffuseTextureName ?? DefaultTexture,
            MaterialStream[0]?.materialStruct.diffuse ?? 1f, MaterialStream[0]?.materialStruct.ambient ?? 1f, usePrelight, useLights)
        {
            DualTextureEffect = dualTexture,
            JspDualTextureEffect = jspDualTexture,
            DualTextureMap = TryResolveSecondaryTexture(dualTexture),
            JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
        });
        previousAmount = vertexList.Count;

        if (vertexList.Count > 0)
        {
            for (int i = 2; i < vertexList.Count; i++)
                triangleList.Add(new Triangle(0, (ushort)(i + triangleListOffset - 2), (ushort)(i + triangleListOffset - 1), (ushort)(i + triangleListOffset)));

            triangleListOffset += vertexList.Count;

            AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);
            AddToMeshList(SharpMesh.Create(device, vertexList.ToArray(), subSetList), bounds);
        }
        else
        {
            AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);
            AddToMeshList(null, bounds);
        }

    }

    public void AddGameCubeNativeData(SharpDevice device, Extension_0003 extension, List<Material_0007> MaterialStream, Matrix transformMatrix, NativeDataGC n, RWSection geo)
    {
        int vertexStart = vertexListG.Count;
        int triangleStart = triangleList.Count;

        List<Vertex3> vertexList1 = new List<Vertex3>();
        List<Vertex3> normalList = new List<Vertex3>();
        List<RenderWareFile.Color> colorList = new List<RenderWareFile.Color>();
        List<Vertex2> textCoordList = new List<Vertex2>();
        List<Vertex2> lightmapCoordList = new List<Vertex2>();

        bool useLights = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.UseLighting) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYLIGHTS) != 0;
        bool usePrelight = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.HasVertexColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0;
        bool modulateMaterialColor = geo is World_000B ? (((World_000B)geo).worldStruct.worldFlags & WorldFlags.ModulateMaterialColors) != 0 : (((Geometry_000F)geo).geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR) != 0;

        foreach (VertexAttribute d in n.attr)
        {
            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    vertexList1.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    normalList.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
            {
                var dec = (VertexAttribute<RenderWareFile.Color>)d;
                foreach (var c in dec.entries)
                    colorList.Add(c);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    textCoordList.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX1)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    lightmapCoordList.Add(v);
            }
        }

        List<VertexColoredTexturedNormalized> vertexList = new();
        List<SharpSubSet> subSetList = new List<SharpSubSet>();

        var stripsByMaterial = new Dictionary<int, List<TriangleStrip>>();
        var materialOrder = new List<int>();
        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td.strips == null || td.strips.Count == 0)
                continue;

            if (!stripsByMaterial.TryGetValue(td.MaterialIndex, out List<TriangleStrip> materialStrips))
            {
                materialStrips = new List<TriangleStrip>();
                stripsByMaterial[td.MaterialIndex] = materialStrips;
                materialOrder.Add(td.MaterialIndex);
            }
            materialStrips.AddRange(td.strips);
        }

        List<VertexColoredTexturedNormalized> stripVertices = new();
        bool hasLightmapCoords = lightmapCoordList.Count > 0;
        int triangleIndexOffset = triangleListOffset - vertexStart;

        foreach (int materialIndex in materialOrder)
        {
            int subsetStartIndex = vertexList.Count;
            List<TriangleStrip> materialStrips = stripsByMaterial[materialIndex];

            for (int s = 0; s < materialStrips.Count; s++)
            {
                TriangleStrip tl = materialStrips[s];
                stripVertices.Clear();

                foreach (ushort[] objectList in tl.indices)
                {
                    Vector3 position = new Vector3();
                    SharpDX.Color color = new SharpDX.Color(255, 255, 255, 255);
                    Vector2 textureCoordinate = new Vector2();
                    Vector2 lightmapCoordinate = new Vector2();
                    Vector3 normal = new Vector3();

                    for (int j = 0; j < objectList.Length; j++)
                    {
                        switch (n.attr[j].attr)
                        {
                            case rwGCNVertexAttribute.rwGCNVA_POS:
                                position = Vector3.TransformCoordinate(
                                    new Vector3(
                                        vertexList1[objectList[j]].X,
                                        vertexList1[objectList[j]].Y,
                                        vertexList1[objectList[j]].Z),
                                    transformMatrix);
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_CLR0:
                                color = new SharpDX.Color(colorList[objectList[j]].R, colorList[objectList[j]].G, colorList[objectList[j]].B, colorList[objectList[j]].A);
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_TEX0:
                                textureCoordinate.X = textCoordList[objectList[j]].X;
                                textureCoordinate.Y = textCoordList[objectList[j]].Y;
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_TEX1:
                                lightmapCoordinate.X = lightmapCoordList[objectList[j]].X;
                                lightmapCoordinate.Y = lightmapCoordList[objectList[j]].Y;
                                break;
                            case rwGCNVertexAttribute.rwGCNVA_NRM:
                                normal = new Vector3(
                                    normalList[objectList[j]].X,
                                    normalList[objectList[j]].Y,
                                    normalList[objectList[j]].Z);
                                break;
                        }
                    }

                    if (!hasLightmapCoords)
                        lightmapCoordinate = textureCoordinate;

                    stripVertices.Add(new VertexColoredTexturedNormalized(position, textureCoordinate, color, normal, lightmapCoordinate));
                }

                AppendGameCubeTriangleStrip(vertexList, subsetStartIndex, stripVertices);
            }

            int subsetVertexCount = vertexList.Count - subsetStartIndex;
            if (subsetVertexCount == 0)
                continue;

            for (int v = subsetStartIndex; v < vertexList.Count; v++)
                vertexListG.Add((Vector3)vertexList[v].Position);

            AppendNonDegenerateStripTriangles(
                triangleList,
                vertexListG,
                vertexStart + subsetStartIndex,
                subsetVertexCount,
                triangleIndexOffset);

            Material_0007 material = MaterialStream[materialIndex];
            var (dualTexture, jspDualTexture) = GetDualTextureEffects(material);
            string lightmapName = GetJspLightmapName(material, hasLightmapCoords);
            subSetList.Add(new SharpSubSet(subsetStartIndex, subsetVertexCount,
                textureProvider?.GetTextureFromDictionary(material),
                material != null && (geo is not World_000B || material.texture != null) && modulateMaterialColor ? ((AssetColor)material.materialStruct.color).ToVector4() : Vector4.One,
                material?.texture?.DiffuseTextureName ?? DefaultTexture,
                material?.materialStruct.diffuse ?? 1f, material?.materialStruct.ambient ?? 1f,
                usePrelight, useLights)
            {
                LightmapName = lightmapName,
                Lightmap = lightmapName != null ? textureProvider?.GetTextureFromDictionary(lightmapName) : null,
                DualTextureEffect = dualTexture,
                JspDualTextureEffect = jspDualTexture,
                DualTextureMap = TryResolveSecondaryTexture(dualTexture),
                JspDualTextureMap = TryResolveSecondaryTexture(jspDualTexture)
            });
        }

        if (vertexList.Count > 0)
        {
            triangleListOffset += vertexList.Count;

            AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);
            VertexColoredTexturedNormalized[] vertices = vertexList.ToArray();
            AddToMeshList(SharpMesh.Create(device, vertices, subSetList), bounds);
        }
        else
        {
            AtomicBounds bounds = ComputeAtomicBounds(vertexListG, vertexStart, vertexListG.Count - vertexStart, triangleStart, triangleList.Count - triangleStart);
            AddToMeshList(null, bounds);
        }
    }

    internal static void AppendGameCubeTriangleStrip<TVertex>(List<TVertex> target, int subsetStartIndex, IReadOnlyList<TVertex> strip)
    {
        if (strip == null || strip.Count == 0)
            return;

        if (target.Count > subsetStartIndex)
        {
            int localCount = target.Count - subsetStartIndex;
            TVertex last = target[^1];
            target.Add(last);
            if ((localCount & 1) != 0)
                target.Add(last);
            target.Add(strip[0]);
        }

        for (int i = 0; i < strip.Count; i++)
            target.Add(strip[i]);
    }

    internal static void AppendNonDegenerateStripTriangles(
        List<Triangle> target,
        IReadOnlyList<Vector3> positions,
        int startIndex,
        int vertexCount,
        int indexOffset = 0,
        ushort materialIndex = 0)
    {
        for (int localIndex = 2; localIndex < vertexCount; localIndex++)
        {
            int i0 = startIndex + localIndex - 2;
            int i1 = startIndex + localIndex - 1;
            int i2 = startIndex + localIndex;

            Vector3 p0 = positions[i0];
            Vector3 p1 = positions[i1];
            Vector3 p2 = positions[i2];

            if (p0 == p1 || p1 == p2 || p0 == p2)
                continue;

            if ((localIndex & 1) == 0)
                target.Add(new Triangle(materialIndex, (ushort)(i0 + indexOffset), (ushort)(i1 + indexOffset), (ushort)(i2 + indexOffset)));
            else
                target.Add(new Triangle(materialIndex, (ushort)(i1 + indexOffset), (ushort)(i0 + indexOffset), (ushort)(i2 + indexOffset)));
        }
    }

    private ShaderResourceView TryResolveSecondaryTexture(MaterialEffectDualTextures dual)
    {
        string textureName = dual?.Texture?.DiffuseTextureName;
        if (string.IsNullOrEmpty(textureName))
            return null;

        return textureProvider != null && textureProvider.TryGetTexture(textureName, out ShaderResourceView texture)
            ? texture
            : null;
    }

    internal static string GetJspLightmapName(Material_0007 material, bool hasLightmapCoordinates)
    {
        if (!hasLightmapCoordinates || material?.materialExtension?.extensionSectionList == null)
            return null;

        foreach (var effect in material.materialExtension.extensionSectionList.OfType<MaterialEffectsPLG_0120>())
        {
            if (effect.value != MaterialEffectType.DualTextures)
                continue;
            var dual = effect.materialEffect1 as MaterialEffectDualTextures ?? effect.materialEffect2 as MaterialEffectDualTextures;
            string name = dual?.Texture?.DiffuseTextureName;
            if (!string.IsNullOrEmpty(name))
                return name;
        }
        return null;
    }

    internal static (MaterialEffectDualTextures Model, MaterialEffectDualTextures Jsp) GetDualTextureEffects(Material_0007 material)
    {
        if (material?.materialExtension?.extensionSectionList == null)
            return (null, null);

        MaterialEffectDualTextures model = null;
        MaterialEffectDualTextures jsp = null;
        foreach (var effect in material.materialExtension.extensionSectionList.OfType<MaterialEffectsPLG_0120>())
        {
            if (effect.value != MaterialEffectType.DualTextures && effect.value != MaterialEffectType.DualTexturesUvTransformation)
                continue;
            if (model != null && effect.value == MaterialEffectType.DualTextures)
                continue;
            var dual = effect.materialEffect1 as MaterialEffectDualTextures ?? effect.materialEffect2 as MaterialEffectDualTextures;
            if (dual == null || string.IsNullOrEmpty(dual.Texture?.DiffuseTextureName))
                continue;
            if ((int)dual.SourceBlendMode < 1 || (int)dual.SourceBlendMode > 11 ||
                (int)dual.DestBlendMode < 1 || (int)dual.DestBlendMode > 10)
            {
                System.Diagnostics.Trace.TraceWarning($"Unsupported dual-texture blend modes: {dual.SourceBlendMode}, {dual.DestBlendMode}.");
                continue;
            }
            model ??= dual;
            if (effect.value == MaterialEffectType.DualTexturesUvTransformation)
                jsp = dual;
            if (model != null && jsp != null)
                break;
        }
        return (model, jsp);
    }

    private static void DrawDualTexturePass(SharpRenderer renderer, SharpMesh mesh, int subsetIndex, SharpShader dualShader, SharpShader baseShader, bool isJsp = false)
    {
        var subset = mesh.SubSets[subsetIndex];
        var dual = isJsp ? subset.JspDualTextureEffect : subset.DualTextureEffect;
        var texture = isJsp ? subset.JspDualTextureMap : subset.DualTextureMap;
        if (!renderer.device.RenderTextures || renderer.device.SelectionMaskMode || dual == null || texture == null || texture.IsDisposed)
            return;

        renderer.device.SetPixelShaderResource(1, texture);
        var sampler = texture.Tag is SharpDevice.SamplerSettings settings
            ? settings
            : new SharpDevice.SamplerSettings(SharpDX.Direct3D11.TextureAddressMode.Wrap, SharpDX.Direct3D11.TextureAddressMode.Wrap);
        renderer.device.SetSamplerState(1, sampler);
        dualShader.Apply();
        try
        {
            // PIPT and MatFX serialize the same RenderWare blend-function values.
            var source = PipeInfo.GetSharpBlendMode((BlendFactorType)(int)dual.SourceBlendMode, true);
            var destination = PipeInfo.GetSharpBlendMode((BlendFactorType)(int)dual.DestBlendMode, false);
            renderer.device.DrawDualPass(source, destination, mesh, subsetIndex);
        }
        finally
        {
            renderer.device.SetPixelShaderResource(1, null);
            baseShader.Apply();
        }
    }

    public void Render(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.fogLightObjectBuffer.UpdateValue(in objectData);

        renderer.device.SetBlendStateAlphaBlend();
        renderer.device.SetCullModeNone();
        renderer.device.SetDefaultDepthState();
        renderer.device.ApplyRasterState();

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.fogLightObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.fogLightShader.Apply();
#if DEBUG
        SharpRenderer.TotalObjectsDrawn++;
#endif

        for (int i = meshList.Count - 1; i >= 0; i--)
        {
            if (meshList[i] == null || (dontDrawInvisible && atomicFlags[i]))
                continue;

            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                var subsetData = new FogLightSubsetRenderData
                {
                    MaterialColor = ApplyMaterialTint(subset.DiffuseColor, color),
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    DiffuseMult = subset.DiffuseMult,
                    AmbientMult = subset.AmbientMult,
                    AlphaDiscard = 0f,
                    VertexColorEnable = false,
                    LightingEnable = renderer.frameLighting.LightingAllowed && subset.EnableLights,
                    IgnoreFog = false
                };

                renderer.UpdateFogLightSubsetBuffer(in subsetData);

                if (subset.DiffuseMap.Tag is SharpDevice.SamplerSettings sdss)
                    renderer.device.SetSamplerState(sdss);
                renderer.device.UpdateAllStates();

                meshList[i].Draw(renderer.device, j);
                if (subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.fogLightDualShader, renderer.fogLightShader);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
        }
        renderer.device.SetPixelShaderResource(1, null);
    }

    public void RenderJsp(SharpRenderer renderer, Matrix world, bool isSelected, bool[] atomicFlags, xJSPNodeInfo[] nodeinfos,
        int? atomicIndex = null)
    {
        var objectData = new JspObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection
        };
        renderer.jspObjectBuffer.UpdateValue(in objectData);

        renderer.device.SetBlendStateAlphaBlend();

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.jspObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.jspSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.jspSubsetBuffer.Buffer);
        renderer.jspShader.Apply();

#if DEBUG
        if (atomicIndex == null)
            SharpRenderer.TotalObjectsDrawn++;
#endif

        for (int i = atomicIndex ?? meshList.Count - 1; i >= (atomicIndex ?? 0); i--)
        {
            if (meshList[i] == null || (dontDrawInvisible && atomicFlags[i]))
                continue;
            if (atomicIndex == null && !SharpRenderer.ShouldDrawAtomic(ref renderer.frustum, atomicBounds, i, isSelected))
                continue;

            renderer.device.SetDefaultDepthState();
            renderer.device.SetCullModeDefault();
            float alphaDiscard = 0f;

            if (nodeinfos != null && nodeinfos.Length == meshList.Count)
            {
                if (nodeinfos[i].DisableZBufferWrite)
                    renderer.device.DisableDepthBufferWrite();
                if (nodeinfos[i].DisableBackFaceCulling)
                    renderer.device.SetCullModeNone();
                alphaDiscard = nodeinfos[i].AlphaDiscard / 255f;
            }
            renderer.device.ApplyRasterState();

            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                bool lightmapEnable = renderer.RenderVertexColors && renderer.device.RenderTextures && subset.LightmapName != null;
                var subsetData = new JspSubsetRenderData
                {
                    MaterialColor = subset.DiffuseColor,
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    AlphaDiscard = alphaDiscard,
                    VertexColorEnable = renderer.RenderVertexColors && subset.EnablePrelight && (subset.LightmapName == null || renderer.device.RenderTextures),
                    LightmapEnable = lightmapEnable
                };

                renderer.UpdateJspSubsetBuffer(in subsetData);
                if (subset.DiffuseMap.Tag is SharpDevice.SamplerSettings sdss)
                    renderer.device.SetSamplerState(sdss);
                if (lightmapEnable)
                {
                    var lightmap = subset.Lightmap ?? renderer.whiteDefault;
                    renderer.device.SetPixelShaderResource(1, lightmap);
                    var sampler = lightmap != null && lightmap.Tag is SharpDevice.SamplerSettings lightmapSampler
                        ? lightmapSampler
                        : new SharpDevice.SamplerSettings(SharpDX.Direct3D11.TextureAddressMode.Wrap, SharpDX.Direct3D11.TextureAddressMode.Wrap);
                    renderer.device.SetSamplerState(1, sampler);
                }
                renderer.device.UpdateAllStates();

                meshList[i].Draw(renderer.device, j);
                if (!lightmapEnable && subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.jspDualShader, renderer.jspShader, isJsp: true);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
        }
        renderer.device.SetPixelShaderResource(1, null);
    }

    public void RenderPipt(SharpRenderer renderer, Matrix world, Vector4 color, Vector3 uvAnimOffset, bool isSelected, bool[] atomicFlags, Dictionary<uint, PipeInfo> pipeEntries)
    {
        var objectData = new FogLightObjectRenderData
        {
            worldViewProjection = world * renderer.viewProjection,
            world = world,
            UvAnimOffset = (Vector4)uvAnimOffset
        };
        renderer.fogLightObjectBuffer.UpdateValue(in objectData);

        renderer.device.SetVertexShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(0, renderer.frameBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(1, renderer.fogLightObjectBuffer.Buffer);
        renderer.device.SetVertexShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.device.SetPixelShaderConstantBuffer(2, renderer.fogLightSubsetBuffer.Buffer);
        renderer.fogLightShader.Apply();

#if DEBUG
        SharpRenderer.TotalObjectsDrawn++;
#endif

        for (int i = meshList.Count - 1; i >= 0; i--)
        {
            if (meshList[i] == null || (dontDrawInvisible && atomicFlags[i]))
                continue;

            float alphaDiscard = 0f;
            bool ignoreFog = false;
            renderer.device.SetDefaultDepthState();
            renderer.device.SetCullModeNone();

            bool drawTwice = false;
            if (pipeEntries.TryGetValue((uint)i, out PipeInfo pipe) || pipeEntries.TryGetValue(uint.MaxValue, out pipe))
            {
                alphaDiscard = pipe.AlphaDiscard / 255f;

                if (pipe.SourceBlend == BlendFactorType.None && pipe.DestinationBlend == BlendFactorType.None)
                {
                    renderer.device.SetDefaultBlendState();
                }
                else
                {
                    renderer.device.SetBlend(BlendOperation.Add, pipe.GetSharpBlendMode(true), pipe.GetSharpBlendMode(false));
                }

                if (pipe.ZWriteMode != ZWriteMode.Enabled)
                {
                    renderer.device.DisableDepthBufferWrite();
                    if (pipe.ZWriteMode == ZWriteMode.ZFirst)
                        drawTwice = true;
                }
                if (pipe.IgnoreFog)
                    ignoreFog = true;
                if (pipe.CullMode >= PiptCullMode.Back)
                {
                    renderer.device.SetCullModeNormal();
                    if (pipe.CullMode == PiptCullMode.BackThenFront)
                        drawTwice = true;
                }
            }
            else
            {
                renderer.device.SetDefaultBlendState();
            }
            renderer.device.ApplyRasterState();

        Draw:
            meshList[i].Begin(renderer.device);
            for (int j = 0; j < meshList[i].SubSets.Count; j++)
            {
                var subset = meshList[i].SubSets[j];
                var subsetData = new FogLightSubsetRenderData
                {
                    MaterialColor = ApplyMaterialTint(subset.DiffuseColor, color),
                    SelectedObjectColor = (isSelected || highlightAtomic == i || (renderer.TextureProvider?.IsSelected(subset.DiffuseMapName) ?? false)) ? renderer.selectedObjectColor : Vector4.Zero,
                    DiffuseMult = subset.DiffuseMult,
                    AmbientMult = subset.AmbientMult,
                    AlphaDiscard = alphaDiscard,
                    VertexColorEnable = renderer.RenderVertexColors &&
                        subset.EnablePrelight &&
                        ((pipe?.LightingMode == LightingMode.Prelight || pipe?.LightingMode == LightingMode.Both) ||
                        (pipe?.LightingMode == LightingMode.LightKit && !renderer.frameLighting.HasSceneLightKit)),
                    LightingEnable = renderer.frameLighting.LightingAllowed && subset.EnableLights && pipe?.LightingMode != LightingMode.Prelight,
                    IgnoreFog = ignoreFog
                };

                renderer.UpdateFogLightSubsetBuffer(in subsetData);

                if (subset.DiffuseMap.Tag is SharpDevice.SamplerSettings sdss)
                    renderer.device.SetSamplerState(sdss);

                renderer.device.UpdateAllStates();

                meshList[i].Draw(renderer.device, j);
                if (subsetData.SelectedObjectColor == Vector4.Zero)
                    DrawDualTexturePass(renderer, meshList[i], j, renderer.fogLightDualShader, renderer.fogLightShader);
            }
#if DEBUG
            SharpRenderer.TotalVerticesDrawn += meshList[i].VerticesAmount;
            SharpRenderer.TotalAtomicsDrawn++;
#endif
            if (drawTwice)
            {
                if (pipe.CullMode == PiptCullMode.BackThenFront)
                    renderer.device.SetCullModeReverse();
                if (pipe.ZWriteMode == ZWriteMode.ZFirst)
                    renderer.device.SetDefaultDepthState();
                renderer.device.ApplyRasterState();
                drawTwice = false;
                goto Draw;
            }
        }
        renderer.device.SetPixelShaderResource(1, null);
    }

    public void Dispose()
    {
        if (meshList == null)
            return;

        foreach (SharpMesh m in meshList)
        {
            if (m != null)
            {
                completeMeshList.Remove(m);
                m.Dispose();
            }
        }
        meshList.Clear();
        atomicBounds?.Clear();
    }

    public static Vector4 ApplyMaterialTint(Vector4 diffuseColor, Vector4 tintColor) =>
        new Vector4(
            diffuseColor.X * tintColor.X,
            diffuseColor.Y * tintColor.Y,
            diffuseColor.Z * tintColor.Z,
            tintColor.W);

    public static bool IsDegenerate(int i1, int i2, int i3)
    {
        return i1 == i2 || i2 == i3 || i1 == i3;
    }

    /// <summary>
    /// Create a list of RenderWareFile.Triangles from a raw triangle list indices array (like used in BinMesh PLG).
    /// </summary>
    /// <param name="indices">Raw indices array</param>
    /// <param name="materialIndex">Material index, default is 0</param>
    /// <param name="offset">Offset to apply to every index</param>
    /// <returns></returns>
    public static List<Triangle> FilterTriangleList(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<Triangle> triangles = new();

        for (int i = 0; i < indices.Length; i += 3)
        {
            int i1 = indices[i] + offset;
            int i2 = indices[i + 1] + offset;
            int i3 = indices[i + 2] + offset;

            triangles.Add(new Triangle((ushort)materialIndex, (ushort)i1, (ushort)i2, (ushort)i3));
        }

        return triangles;
    }

    /// <summary>
    /// Create a list of RenderWareFile.Triangles from a raw triangle strip indices array (like used in BinMesh PLG).
    /// </summary>
    /// <param name="indices">Raw indices array</param>
    /// <param name="materialIndex">Material index, default is 0</param>
    /// <param name="offset">Offset to apply to every index</param>
    /// <returns>List of RenderWareFile.Triangles excluding degenerated triangles</returns>
    public static List<Triangle> FilterTriangleStrip(int[] indices, int materialIndex = 0, int offset = 0)
    {
        List<Triangle> triangles = new();

        for (int i = 2; i < indices.Length; i++)
        {
            if (IsDegenerate(indices[i - 2], indices[i - 1], indices[i]))
                continue;

            if (i % 2 == 0)
                triangles.Add(new Triangle((ushort)materialIndex, (ushort)(indices[i - 2] + offset), (ushort)(indices[i - 1] + offset), (ushort)(indices[i] + offset)));
            else
                triangles.Add(new Triangle((ushort)materialIndex, (ushort)(indices[i - 1] + offset), (ushort)(indices[i - 2] + offset), (ushort)(indices[i] + offset)));
        }

        return triangles;
    }

    internal static List<Triangle>[] GroupTrianglesByMaterial(Triangle[] triangles, int materialCount)
    {
        if (materialCount <= 0)
            return Array.Empty<List<Triangle>>();

        List<Triangle>[] trianglesByMaterial = new List<Triangle>[materialCount];
        if (triangles == null)
            return trianglesByMaterial;

        for (int i = 0; i < triangles.Length; i++)
        {
            Triangle t = triangles[i];
            int materialIndex = t.materialIndex;
            if (materialIndex < 0 || materialIndex >= materialCount)
                continue;

            trianglesByMaterial[materialIndex] ??= new List<Triangle>();
            trianglesByMaterial[materialIndex].Add(t);
        }

        return trianglesByMaterial;
    }

    internal static List<BinMesh>[] GroupBinMeshesByMaterial(BinMesh[] binmeshes, int materialCount)
    {
        if (materialCount <= 0)
            return Array.Empty<List<BinMesh>>();

        List<BinMesh>[] binMeshesByMaterial = new List<BinMesh>[materialCount];
        if (binmeshes == null)
            return binMeshesByMaterial;

        for (int i = 0; i < binmeshes.Length; i++)
        {
            BinMesh binMesh = binmeshes[i];
            int materialIndex = binMesh.materialIndex;
            if (materialIndex < 0 || materialIndex >= materialCount)
                continue;

            binMeshesByMaterial[materialIndex] ??= new List<BinMesh>();
            binMeshesByMaterial[materialIndex].Add(binMesh);
        }

        return binMeshesByMaterial;
    }

    public static int[] GetIndicesFromTriangles(List<Triangle> triangles)
    {
        if (triangles == null || triangles.Count == 0)
            return Array.Empty<int>();

        int[] indices = new int[triangles.Count * 3];
        for (int i = 0; i < triangles.Count; i++)
        {
            Triangle tri = triangles[i];
            int baseIndex = i * 3;
            indices[baseIndex] = tri.vertex1;
            indices[baseIndex + 1] = tri.vertex2;
            indices[baseIndex + 2] = tri.vertex3;
        }

        return indices;
    }
}
