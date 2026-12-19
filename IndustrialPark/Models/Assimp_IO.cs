using Assimp;
using Assimp.Configs;
using IndustrialPark.Archives;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace IndustrialPark.Models;

public static class Assimp_IO
{
    public static Vertex3 ToVertex3(this System.Numerics.Vector3 v) => new Vertex3(v.X, v.Y, v.Z);
    public static Vertex2 ToVertex2(this System.Numerics.Vector3 v) => new Vertex2(v.X, v.Y);

    public const int TRI_AND_VERTEX_LIMIT = 65535;

    public static string GetImportFilter()
    {
        using var importer = new AssimpContext();
        string[] formats = importer.GetSupportedImportFormats();

        string filter = "All supported types|";

        foreach (string s in formats)
            filter += "*" + s + ";";

        filter += "*.dff|DFF Files|*.dff";

        foreach (string s in formats)
            filter += "|" + s.Substring(1).ToUpper() + " files|*" + s;

        filter += "|All files|*.*";

        return filter;
    }

    private static Texture_0006 RWTextureFromAssimpMaterial(TextureSlot texture) =>
        new Texture_0006()
        {
            textureStruct = new TextureStruct_0001()
            {
                FilterMode = TextureFilterMode.FILTERLINEARMIPLINEAR,
                AddressModeU = RWTextureAddressModeFromAssimp(texture.WrapModeU),
                AddressModeV = RWTextureAddressModeFromAssimp(texture.WrapModeV),
                UseMipLevels = 1
            },
            diffuseTextureName = new String_0002(Path.GetFileNameWithoutExtension(texture.FilePath)),
            alphaTextureName = new String_0002(""),
            textureExtension = new Extension_0003()
        };

    // use wrap as default
    public static TextureAddressMode RWTextureAddressModeFromAssimp(TextureWrapMode mode) => mode switch
    {
        TextureWrapMode.Clamp => TextureAddressMode.TEXTUREADDRESSCLAMP,
        TextureWrapMode.Decal => TextureAddressMode.TEXTUREADDRESSBORDER,
        TextureWrapMode.Mirror => TextureAddressMode.TEXTUREADDRESSMIRROR,
        _ => TextureAddressMode.TEXTUREADDRESSWRAP,
    };

    /// <summary>
    /// Creates a bare minimum model used for collision only
    /// </summary>
    /// <param name="fileName"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    public static RWSection CreateCollDFFFromAssimp(string fileName)
    {
        PostProcessSteps pps =
            PostProcessSteps.Debone |
            PostProcessSteps.FindInstances |
            PostProcessSteps.FindInvalidData |
            PostProcessSteps.JoinIdenticalVertices |
            PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.PreTransformVertices |
            PostProcessSteps.RemoveComponent |
            PostProcessSteps.Triangulate;

        using AssimpContext importer = new AssimpContext();
        importer.SetConfig(new RemoveComponentConfig(ExcludeComponent.Normals | ExcludeComponent.Colors | ExcludeComponent.TexCoords));
        importer.SetConfig(new ColladaUseColladaNamesConfig(true));
        importer.SetConfig(new RootTransformationConfig(Matrix4x4.Identity));
        Scene scene = importer.ImportFile(fileName, pps);

        return BuildCollDFFFromScene(scene);
    }

    internal static RWSection BuildCollDFFFromScene(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        if (scene.Meshes.Sum(m => m.VertexCount) > TRI_AND_VERTEX_LIMIT || scene.Meshes.Sum(m => m.FaceCount) > TRI_AND_VERTEX_LIMIT)
            throw new ArgumentException("Model has too many vertices or triangles. Please import a simpler model.");

        List<Vertex3> Vertices = new();
        List<RenderWareFile.Triangle> Faces = new();
        foreach (var m in scene.Meshes)
        {
            int vertexCount = Vertices.Count;

            foreach (var v in m.Vertices)
                Vertices.Add(new Vertex3(v.X, v.Y, v.Z));

            foreach (var f in m.Faces)
            {
                if (f.IndexCount != 3)
                    continue;
                Faces.Add(new RenderWareFile.Triangle(0, (ushort)(f.Indices[0] + vertexCount), (ushort)(f.Indices[1] + vertexCount), (ushort)(f.Indices[2] + vertexCount)));
            }
        }

        SharpDX.BoundingSphere boundingSphere = Vertices.Count > 0
            ? SharpDX.BoundingSphere.FromPoints(Vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray())
            : default;

        Clump_0010 clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [new Extension_0003()]),
            geometryList: new GeometryList_001A([
                new Geometry_000F(
                    materialList: new MaterialList_0008([
                        new Material_0007(
                            materialStruct: new MaterialStruct_0001()
                            {
                                unusedFlags = 0,
                                color = new RenderWareFile.Color(255, 255, 255, 255),
                                unusedInt2 = 0,
                                isTextured = 0,
                                ambient = 1f,
                                specular = 1f,
                                diffuse = 1f
                            },
                            texture: null,
                            materialExtension: new Extension_0003())
                        ]),
                    geometryStruct: new GeometryStruct_0001()
                    {
                        geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                        numTriangles = Faces.Count,
                        numVertices = Vertices.Count,
                        numMorphTargets = 1,
                        ambient = 1f,
                        specular = 1f,
                        diffuse = 1f,
                        vertexColors = null,
                        textCoords = null,
                        triangles = Faces.ToArray(),
                        morphTargets = new MorphTarget[]
                        {
                            new MorphTarget()
                            {
                                hasNormals = 0,
                                hasVertices = 1,
                                sphereCenter = new Vertex3(
                                    boundingSphere.Center.X,
                                    boundingSphere.Center.Y,
                                    boundingSphere.Center.Z),
                                radius = boundingSphere.Radius,
                                vertices = Vertices.ToArray(),
                                normals = null,
                            }
                        }
                    },
                    geometryExtension: new Extension_0003()
                )]),
            atomicList: [new Atomic_0014()
            {
                atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.CollisionTest, 0),
                atomicExtension = new Extension_0003()
            }],
            clumpExtension: new Extension_0003([
                new String_0002("COLL") // Custom implementation used to check if model asset is a collision model
            ])
        );

        clump.geometryList.geometryList[0].geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(clump.geometryList.geometryList[0]));

        return clump;

    }

    internal static SharpDX.Matrix ComputeNormalTransformMatrix(SharpDX.Matrix transform)
    {
        var linear = new SharpDX.Matrix(
            transform.M11, transform.M12, transform.M13, 0f,
            transform.M21, transform.M22, transform.M23, 0f,
            transform.M31, transform.M32, transform.M33, 0f,
            0f, 0f, 0f, 1f);

        float det = linear.Determinant();
        if (!float.IsFinite(det) || MathF.Abs(det) <= 1e-12f)
            return SharpDX.Matrix.Identity;

        SharpDX.Matrix.Invert(ref linear, out SharpDX.Matrix inverse);
        SharpDX.Matrix.Transpose(ref inverse, out SharpDX.Matrix inverseTranspose);

        if (!float.IsFinite(inverseTranspose.M11) || !float.IsFinite(inverseTranspose.M12) || !float.IsFinite(inverseTranspose.M13) ||
            !float.IsFinite(inverseTranspose.M21) || !float.IsFinite(inverseTranspose.M22) || !float.IsFinite(inverseTranspose.M23) ||
            !float.IsFinite(inverseTranspose.M31) || !float.IsFinite(inverseTranspose.M32) || !float.IsFinite(inverseTranspose.M33))
            return SharpDX.Matrix.Identity;

        return inverseTranspose;
    }

    internal static SharpDX.Vector3 TransformNormal(SharpDX.Vector3 normal, SharpDX.Matrix transform)
    {
        SharpDX.Matrix normalMatrix = ComputeNormalTransformMatrix(transform);
        return TransformNormalWithMatrix(normal, normalMatrix);
    }

    private static SharpDX.Vector3 TransformNormalWithMatrix(SharpDX.Vector3 normal, SharpDX.Matrix normalMatrix)
    {
        SharpDX.Vector3 transformed = SharpDX.Vector3.TransformNormal(normal, normalMatrix);
        float lengthSquared = transformed.LengthSquared();
        if (lengthSquared > 0f && float.IsFinite(lengthSquared))
            return transformed / MathF.Sqrt(lengthSquared);

        float originalLengthSquared = normal.LengthSquared();
        if (originalLengthSquared > 0f && float.IsFinite(originalLengthSquared))
            return normal / MathF.Sqrt(originalLengthSquared);

        return SharpDX.Vector3.Zero;
    }

    /// <summary>
    /// Create a renderware model
    /// </summary>
    /// <param name="fileName">Filepath to model</param>
    /// <param name="tristrip">Import as triangle strips if set to true, triangle list otherwise (Only has an effect when importing a Bin Mesh PLG)</param>
    /// <param name="flipUVs">Should UV coords be flipped?</param>
    /// <param name="ignoreMeshColors">Ignore mesh color</param>
    /// <param name="vertexcolors">Set to true if model should include vertex color</param>
    /// <param name="texcoords">Set to true if model should include uv coords</param>
    /// <param name="normals">Set to true if model should include normals (will be auto-generated if your model doesn't have any)</param>
    /// <param name="geoTriangles">Set to true if model should create triangles in geometry struct. Required for collision and will be used for rendering too if no Bin Mesh PLG is present</param>
    /// <param name="multiAtomic">Create multiple atomics per sub-mesh. Breaks collision and is only really useful for JSP</param>
    /// <param name="nativeData">Model will be in native data format (GameCube only)</param>
    /// <param name="collTree">If set to true, will create a collision tree (pre 3.6 format), used for fast collision checking</param>
    /// <param name="binMesh">If set to true, will create an optimized model topology used to draw in-game. Can be in triangle list or strip format. Geometry triangles are used for collision only then</param>
    /// <returns>A renderware model file</returns>
    /// <exception cref="ArgumentException"></exception>
    public static RWSection CreateDFFFromAssimp(string fileName, ImportModelSettings settings = null)
    {
        bool flipUVs = false;
        bool vertexcolors = false;
        bool texcoords = true;
        bool normals = true;
        bool multiAtomic = false;
        if (settings != null)
        {
            flipUVs = settings.FlipUVs;
            vertexcolors = settings.VertexColors;
            texcoords = settings.TexCoords;
            normals = settings.Normals;
            multiAtomic = settings.MultiAtomic;
        }

        PostProcessSteps pps =
            PostProcessSteps.Debone |
            PostProcessSteps.FindInstances |
            PostProcessSteps.FindInvalidData |
            (normals ? PostProcessSteps.GenerateNormals : 0) |
            PostProcessSteps.JoinIdenticalVertices |
            PostProcessSteps.FindDegenerates |
            PostProcessSteps.ValidateDataStructure |
            PostProcessSteps.ImproveCacheLocality |
            PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.RemoveComponent |
            PostProcessSteps.RemoveRedundantMaterials |
            PostProcessSteps.SortByPrimitiveType |
            (multiAtomic ? 0 : PostProcessSteps.PreTransformVertices) |
            PostProcessSteps.Triangulate |
            (multiAtomic ? PostProcessSteps.SplitLargeMeshes : 0) |
            (flipUVs ? 0 : PostProcessSteps.FlipUVs);

        using AssimpContext importer = new AssimpContext();
        importer.SetConfig(new RemoveComponentConfig((normals ? 0 : ExcludeComponent.Normals) | (texcoords ? 0 : ExcludeComponent.TexCoords) | (vertexcolors ? 0 : ExcludeComponent.Colors)));
        importer.SetConfig(new ColladaUseColladaNamesConfig(true));
        importer.SetConfig(new RootTransformationConfig(System.Numerics.Matrix4x4.Identity));
        importer.SetConfig(new MeshVertexLimitConfig(300));
        importer.SetConfig(new SortByPrimitiveTypeConfig(PrimitiveType.Point | PrimitiveType.Line | PrimitiveType.Polygon));
        Scene scene = importer.ImportFile(fileName, pps);

        return BuildDFFFromScene(scene, settings);
    }

    internal delegate bool TryGenerateStripsDelegate(ushort[] indices, bool listsOnly, out int[] outputIndices);

    internal static RWSection BuildDFFFromScene(Scene scene, ImportModelSettings settings = null, TryGenerateStripsDelegate tryGenerateStrips = null)
    {
        ArgumentNullException.ThrowIfNull(scene);

        bool tristrip = false;
        bool ignoreMeshColors = true;
        bool vertexcolors = false;
        bool texcoords = true;
        bool geoTriangles = true;
        bool multiAtomic = false;
        bool collTree = false;
        bool binMesh = false;
        if (settings != null)
        {
            tristrip = settings.TriStrips;
            ignoreMeshColors = settings.IgnoreMeshColors;
            vertexcolors = settings.VertexColors;
            texcoords = settings.TexCoords;
            geoTriangles = settings.GeoTriangles;
            multiAtomic = settings.MultiAtomic;
            collTree = settings.CollTree;
            binMesh = settings.BinMesh;
        }

        List<(int MeshIndex, SharpDX.Matrix Transform)> meshInstances = new();
        void CollectMeshTransforms(Node node, SharpDX.Matrix parentTransform)
        {
            var nodeTransform = new SharpDX.Matrix(
                node.Transform.M11, node.Transform.M12, node.Transform.M13, node.Transform.M14,
                node.Transform.M21, node.Transform.M22, node.Transform.M23, node.Transform.M24,
                node.Transform.M31, node.Transform.M32, node.Transform.M33, node.Transform.M34,
                node.Transform.M41, node.Transform.M42, node.Transform.M43, node.Transform.M44);
            var globalTransform = nodeTransform * parentTransform;

            foreach (int meshIdx in node.MeshIndices)
            {
                if (meshIdx >= 0 && meshIdx < scene.MeshCount)
                    meshInstances.Add((meshIdx, globalTransform));
            }

            foreach (var child in node.Children)
            {
                CollectMeshTransforms(child, globalTransform);
            }
        }
        if (scene.RootNode != null)
            CollectMeshTransforms(scene.RootNode, SharpDX.Matrix.Identity);

        if (meshInstances.Count == 0)
        {
            for (int i = 0; i < scene.MeshCount; i++)
                meshInstances.Add((i, SharpDX.Matrix.Identity));
        }

        long totalSceneVertices = 0;
        long totalSceneFaces = 0;
        int maxMeshVertices = 0;
        int maxMeshFaces = 0;
        bool anyHasNormals = false;
        bool anyHasTexCoords1 = false;
        bool anyHasTexCoords2 = false;
        bool anyHasVertexColors = false;

        for (int i = 0; i < meshInstances.Count; i++)
        {
            var mesh = scene.Meshes[meshInstances[i].MeshIndex];
            int meshVertexCount = mesh.VertexCount;
            int meshFaceCount = mesh.FaceCount;

            if (multiAtomic && (meshVertexCount > TRI_AND_VERTEX_LIMIT || meshFaceCount > TRI_AND_VERTEX_LIMIT))
                throw new ArgumentException($"Model has too many vertices or triangles. The vertex and triangle count limit for this format is {TRI_AND_VERTEX_LIMIT}");

            totalSceneVertices += meshVertexCount;
            totalSceneFaces += meshFaceCount;
            if (meshVertexCount > maxMeshVertices)
                maxMeshVertices = meshVertexCount;
            if (meshFaceCount > maxMeshFaces)
                maxMeshFaces = meshFaceCount;

            anyHasNormals |= mesh.HasNormals;
            anyHasTexCoords1 |= mesh.HasTextureCoords(0);
            anyHasTexCoords2 |= mesh.HasTextureCoords(1);
            anyHasVertexColors |= mesh.HasVertexColors(0);
        }

        if (!multiAtomic && (totalSceneVertices > TRI_AND_VERTEX_LIMIT || totalSceneFaces > TRI_AND_VERTEX_LIMIT))
            throw new ArgumentException($"Model has too many vertices or triangles. The vertex and triangle count limit for this format is {TRI_AND_VERTEX_LIMIT}");

        if (geoTriangles && !binMesh) // Force trilist when bin mesh is disabled
            tristrip = false;

        bool requestedTristrip = tristrip;

        var materials = new List<Material_0007>();

        bool atomicNeedsMaterialEffects = false;

        foreach (var m in scene.Materials)
        {
            materials.Add(new Material_0007(
                materialStruct: new MaterialStruct_0001()
                {
                    unusedFlags = 0,
                    color = ignoreMeshColors ?
                    new RenderWareFile.Color(255, 255, 255, 255) :
                    new RenderWareFile.Color(m.ColorDiffuse.X, m.ColorDiffuse.Y, m.ColorDiffuse.Z, m.ColorDiffuse.W),
                    unusedInt2 = 0,
                    isTextured = m.HasTextureDiffuse ? 1 : 0,
                    ambient = ignoreMeshColors ? 1f : m.ColorAmbient.W,
                    specular = ignoreMeshColors ? 1f : m.ColorSpecular.W,
                    diffuse = ignoreMeshColors ? 1f : m.ColorDiffuse.W
                },
                texture: m.HasTextureDiffuse ? RWTextureFromAssimpMaterial(m.TextureDiffuse) : null,
                materialExtension: new Extension_0003(m.HasTextureReflection ?
                [
                    new MaterialEffectsPLG_0120()
                    {
                        isAtomicExtension = false,
                        value = MaterialEffectType.EnvironmentMap,
                        materialEffect1 = new MaterialEffectEnvironmentMap()
                        {
                            EnvironmentMapTexture = RWTextureFromAssimpMaterial(m.TextureReflection),
                            ReflectionCoefficient = m.Reflectivity,
                            UseFrameBufferAlphaChannel = false
                        }
                    }
                ] : [])
            ));

            atomicNeedsMaterialEffects |= m.HasTextureReflection;
        }

        List<Geometry_000F> geometries = new List<Geometry_000F>();

        int initialVertexCapacity = multiAtomic ? maxMeshVertices : (int)totalSceneVertices;
        int initialFaceCapacity = multiAtomic ? maxMeshFaces : (int)totalSceneFaces;

        List<Vertex3> vertices = new();
        List<Vertex3> Normals = new();
        List<Vertex2> textCoords = new();
        List<Vertex2> textCoords2 = new();
        List<RenderWareFile.Color> vertexColors = new();

        List<int> indices = new();
        List<RenderWareFile.Triangle> triangles = new();
        List<BinMesh> binMeshes = new();
        List<(int MaterialIndex, int[] Indices)> geometryListMeshes = new();

        vertices.EnsureCapacity(initialVertexCapacity);
        if (anyHasNormals)
            Normals.EnsureCapacity(initialVertexCapacity);
        if (texcoords || anyHasTexCoords1 || anyHasTexCoords2)
            textCoords.EnsureCapacity(initialVertexCapacity);
        if (anyHasTexCoords2)
            textCoords2.EnsureCapacity(initialVertexCapacity);
        if (vertexcolors || anyHasVertexColors)
            vertexColors.EnsureCapacity(initialVertexCapacity);
        if (binMesh)
            indices.EnsureCapacity(maxMeshFaces * 3);
        if (geoTriangles)
            triangles.EnsureCapacity(initialFaceCapacity);

        bool singleAtomicHasAnyNormals = !multiAtomic && anyHasNormals;
        bool singleAtomicHasAnyTexCoords1 = !multiAtomic && anyHasTexCoords1;
        bool singleAtomicHasAnyTexCoords2 = !multiAtomic && anyHasTexCoords2;
        bool singleAtomicHasAnyVertexColors = !multiAtomic && anyHasVertexColors;

        bool geometryTristrip = requestedTristrip;
        for (int instanceIndex = 0; instanceIndex < meshInstances.Count; instanceIndex++)
        {
            var (meshIndex, transform) = meshInstances[instanceIndex];
            var m = scene.Meshes[meshIndex];

            int totalVertices = vertices.Count;
            int materialIndex = multiAtomic ? 0 : m.MaterialIndex;

            bool geometryHasNormals = multiAtomic ? m.HasNormals : singleAtomicHasAnyNormals;
            bool geometryHasTexCoords2 = multiAtomic ? m.HasTextureCoords(1) : singleAtomicHasAnyTexCoords2;
            bool geometryHasTexCoords1 = texcoords || geometryHasTexCoords2 || (multiAtomic ? m.HasTextureCoords(0) : singleAtomicHasAnyTexCoords1);
            bool geometryHasVertexColors = vertexcolors || (multiAtomic ? m.HasVertexColors(0) : singleAtomicHasAnyVertexColors);

            var normalMatrix = ComputeNormalTransformMatrix(transform);

            var meshVertices = m.Vertices;
            for (int i = 0; i < meshVertices.Count; i++)
            {
                var v = meshVertices[i];
                var tv = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), transform);
                vertices.Add(new Vertex3(tv.X, tv.Y, tv.Z));
            }

            if (m.HasNormals)
            {
                var meshNormals = m.Normals;
                for (int i = 0; i < meshNormals.Count; i++)
                {
                    var n = meshNormals[i];
                    var nt = TransformNormalWithMatrix(new SharpDX.Vector3(n.X, n.Y, n.Z), normalMatrix);
                    Normals.Add(new Vertex3(nt.X, nt.Y, nt.Z));
                }
            }
            else if (geometryHasNormals)
            {
                for (int i = 0; i < m.VertexCount; i++)
                    Normals.Add(new Vertex3(0f, 0f, 1f));
            }

            if (m.HasTextureCoords(0))
            {
                var uv0 = m.TextureCoordinateChannels[0];
                for (int i = 0; i < uv0.Count; i++)
                {
                    var t = uv0[i];
                    textCoords.Add(new Vertex2(t.X, t.Y));
                }
            }
            else if (geometryHasTexCoords1)
                for (int i = 0; i < m.VertexCount; i++)
                    textCoords.Add(new Vertex2(1f, 1f));

            if (m.HasTextureCoords(1))
            {
                var uv1 = m.TextureCoordinateChannels[1];
                for (int i = 0; i < uv1.Count; i++)
                {
                    var t = uv1[i];
                    textCoords2.Add(new Vertex2(t.X, t.Y));
                }
            }
            else if (geometryHasTexCoords2)
                for (int i = 0; i < m.VertexCount; i++)
                    textCoords2.Add(new Vertex2(0f, 0f));

            if (m.HasVertexColors(0))
            {
                var colors0 = m.VertexColorChannels[0];
                for (int i = 0; i < colors0.Count; i++)
                {
                    var c = colors0[i];
                    vertexColors.Add(new RenderWareFile.Color(c.X, c.Y, c.Z, c.W));
                }
            }
            else if (geometryHasVertexColors)
                for (int i = 0; i < m.VertexCount; i++)
                    vertexColors.Add(new RenderWareFile.Color(1f, 1f, 1f, 1f));

            if (binMesh)
            {
                var faces = m.Faces;
                for (int i = 0; i < faces.Count; i++)
                {
                    var t = faces[i];
                    if (t.IndexCount != 3)
                        continue;
                    var faceIndices = t.Indices;
                    indices.Add(faceIndices[0] + totalVertices);
                    indices.Add(faceIndices[1] + totalVertices);
                    indices.Add(faceIndices[2] + totalVertices);
                }

                int[] listIndices = indices.ToArray();
                geometryListMeshes.Add((materialIndex, listIndices));

                ushort[] inputIndices = new ushort[indices.Count];
                for (int i = 0; i < indices.Count; i++)
                    inputIndices[i] = (ushort)indices[i];

                bool stripified;
                int[] stripifiedIndices;
                if (tryGenerateStrips != null)
                {
                    stripified = tryGenerateStrips(inputIndices, !geometryTristrip, out stripifiedIndices);
                }
                else
                {
                    var stripifier = new NvTriStripDotNet.NvStripifier()
                    {
                        StitchStrips = true,
                        CacheSize = 16,
                        ListsOnly = !geometryTristrip,
                        UseRestart = false,
                    };

                    if (stripifier.GenerateStrips(inputIndices, out NvTriStripDotNet.PrimitiveGroup[] primitives, true))
                    {
                        stripified = true;
                        int totalStripIndices = 0;
                        for (int p = 0; p < primitives.Length; p++)
                            totalStripIndices += primitives[p].Indices.Length;

                        stripifiedIndices = new int[totalStripIndices];
                        int writePos = 0;
                        for (int p = 0; p < primitives.Length; p++)
                        {
                            var groupIndices = primitives[p].Indices;
                            for (int j = 0; j < groupIndices.Length; j++)
                                stripifiedIndices[writePos++] = groupIndices[j];
                        }
                    }
                    else
                    {
                        stripified = false;
                        stripifiedIndices = [];
                    }
                }

                if (stripified)
                {
                    binMeshes.Add(new BinMesh()
                    {
                        materialIndex = materialIndex,
                        indexCount = stripifiedIndices.Length,
                        vertexIndices = stripifiedIndices,
                    });
                }
                else
                {
                    if (geometryTristrip)
                    {
                        geometryTristrip = false;
                        binMeshes.Clear();
                        foreach (var listMesh in geometryListMeshes)
                        {
                            binMeshes.Add(new BinMesh()
                            {
                                materialIndex = listMesh.MaterialIndex,
                                indexCount = listMesh.Indices.Length,
                                vertexIndices = listMesh.Indices,
                            });
                        }
                    }
                    else
                    {
                        binMeshes.Add(new BinMesh()
                        {
                            materialIndex = materialIndex,
                            indexCount = listIndices.Length,
                            vertexIndices = listIndices,
                        });
                    }
                }

                if (geoTriangles)
                {
                    var filteredTriangles = geometryTristrip
                        ? RenderWareModelFile.FilterTriangleStrip(binMeshes[^1].vertexIndices, materialIndex)
                        : RenderWareModelFile.FilterTriangleList(binMeshes[^1].vertexIndices, materialIndex);
                    foreach (PickingTriangle tri in filteredTriangles)
                        if (tri.TryToRenderWareTriangle(out RenderWareFile.Triangle rwTri))
                            triangles.Add(rwTri);
                }

                indices.Clear();
            }
            else if (geoTriangles && (uint)materialIndex <= ushort.MaxValue)
            {
                ushort rwMaterialIndex = (ushort)materialIndex;
                var faces = m.Faces;
                for (int i = 0; i < faces.Count; i++)
                {
                    var t = faces[i];
                    if (t.IndexCount != 3)
                        continue;
                    var faceIndices = t.Indices;
                    int v1 = faceIndices[0] + totalVertices;
                    int v2 = faceIndices[1] + totalVertices;
                    int v3 = faceIndices[2] + totalVertices;
                    if ((uint)v1 > ushort.MaxValue ||
                        (uint)v2 > ushort.MaxValue ||
                        (uint)v3 > ushort.MaxValue)
                        continue;
                    triangles.Add(new RenderWareFile.Triangle(rwMaterialIndex, (ushort)v1, (ushort)v2, (ushort)v3));
                }
            }

            if (!multiAtomic && instanceIndex < (meshInstances.Count - 1))
                continue;

            var geometry = ToGeometry(multiAtomic ? [materials[m.MaterialIndex]] : materials.ToArray(),
                vertices.ToArray(), Normals.ToArray(), textCoords.ToArray(), textCoords2.ToArray(), vertexColors.ToArray(),
                triangles.ToArray(), binMeshes.ToArray(), geometryTristrip, ignoreMeshColors, collTree);

            if (geoTriangles && collTree)
                geometry.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geometry));
            geometries.Add(geometry);

            triangles.Clear();
            vertices.Clear();
            textCoords.Clear();
            textCoords2.Clear();
            vertexColors.Clear();
            Normals.Clear();
            binMeshes.Clear();
            geometryListMeshes.Clear();
            geometryTristrip = requestedTristrip;
        }

        return ToClump(geometries, atomicNeedsMaterialEffects);
    }

    /// <summary>
    /// Creates a RenderWare BSP world containing one atomic sector from an imported model.
    /// </summary>
    /// <param name="fileName">Filepath to model</param>
    /// <param name="settings">Import settings. Multi-atomic and native-data options are ignored for BSPs.</param>
    /// <returns>A RenderWare BSP world</returns>
    public static RWSection CreateBSPFromAssimp(string fileName, ImportModelSettings settings = null)
    {
        // Reuse the DFF importer for Assimp processing, material creation, transforms,
        // triangle generation, and bin mesh generation. A BSP has one atomic sector,
        // so force the options that are required by the sector representation.
        ImportModelSettings bspSettings = settings == null ? new ImportModelSettings
        {
            IgnoreMeshColors = true,
            TexCoords = true,
            Normals = true,
        } : new ImportModelSettings
        {
            TriStrips = settings.TriStrips,
            FlipUVs = settings.FlipUVs,
            IgnoreMeshColors = settings.IgnoreMeshColors,
            VertexColors = settings.VertexColors,
            TexCoords = settings.TexCoords,
            Normals = settings.Normals,
            CollTree = settings.CollTree,
        };

        bspSettings.GeoTriangles = true;
        bspSettings.MultiAtomic = false;
        bspSettings.NativeData = false;
        bspSettings.BinMesh = true;

        Clump_0010 clump = (Clump_0010)CreateDFFFromAssimp(fileName, bspSettings);
        Geometry_000F geometry = clump.geometryList.geometryList.Single();
        GeometryStruct_0001 geometryStruct = geometry.geometryStruct;
        MorphTarget morphTarget = geometryStruct.morphTargets[0];

        Vertex3[] vertices = morphTarget.vertices;
        SharpDX.BoundingBox bounds = SharpDX.BoundingBox.FromPoints(
            vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray());

        WorldFlags worldFlags = (WorldFlags)0x00010000 | WorldFlags.UseLighting | WorldFlags.WorldSectorsOverlap;
        if (geometryStruct.GeometryTristrip)
            worldFlags |= WorldFlags.UseTriangleStrips;
        if (geometryStruct.textCoords?.Length > 0)
            worldFlags |= WorldFlags.HasOneSetOfTextCoords;
        if (geometryStruct.vertexColors?.Length > 0)
            worldFlags |= WorldFlags.HasVertexColors;
        if (geometryStruct.GeometryNormals)
            worldFlags |= WorldFlags.HasNormals;
        if (geometryStruct.GeometryModulateMaterialColor)
            worldFlags |= WorldFlags.ModulateMaterialColors;

        BinMeshPLG_050E[] binMeshes = geometry.geometryExtension.extensionSectionList
            .OfType<BinMeshPLG_050E>()
            .ToArray();

        return new World_000B()
        {
            worldStruct = new WorldStruct_0001()
            {
                rootIsWorldSector = 1,
                inverseOrigin = new Vertex3(-0f, -0f, -0f),
                numTriangles = (uint)geometryStruct.triangles.Length,
                numVertices = (uint)vertices.Length,
                numPlaneSectors = 0,
                numAtomicSectors = 1,
                colSectorSize = 0,
                worldFlags = worldFlags,
                boxMaximum = new Vertex3(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z),
                boxMinimum = new Vertex3(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z),
            },
            materialList = geometry.materialList,
            firstWorldChunk = new AtomicSector_0009()
            {
                atomicSectorStruct = new AtomicSectorStruct_0001()
                {
                    matListWindowBase = 0,
                    numTriangles = geometryStruct.triangles.Length,
                    numVertices = vertices.Length,
                    boxMaximum = new Vertex3(bounds.Maximum.X, bounds.Maximum.Y, bounds.Maximum.Z),
                    boxMinimum = new Vertex3(bounds.Minimum.X, bounds.Minimum.Y, bounds.Minimum.Z),
                    collSectorPresent = 0,
                    unused = 0,
                    vertexArray = vertices,
                    colorArray = geometryStruct.vertexColors ?? [],
                    uvArray = geometryStruct.textCoords ?? [],
                    triangleArray = geometryStruct.triangles,
                },
                atomicSectorExtension = new Extension_0003(binMeshes),
            },
            worldExtension = new Extension_0003(),
        };
    }

    private static Geometry_000F ToGeometry(Material_0007[] materials,
        Vertex3[] vertices, Vertex3[] normals, Vertex2[] textCoords, Vertex2[] textCoords2, RenderWareFile.Color[] vertexColors,
        RenderWareFile.Triangle[] triangles, BinMesh[] binMeshes, bool isTristrip, bool ignoreMeshColor, bool collTree)
    {
        SharpDX.BoundingSphere boundingSphere = SharpDX.BoundingSphere.FromPoints(vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray());

        return new Geometry_000F(            
            materialList: new MaterialList_0008(materials),
            geometryStruct: new GeometryStruct_0001()
            {
                geometryFlags =
                            GeometryFlags.rpGEOMETRYLIGHTS |
                            (textCoords2.Any() ? GeometryFlags.rpGEOMETRYTEXTURED2 : (textCoords.Any() ? GeometryFlags.rpGEOMETRYTEXTURED : 0)) |
                            (vertexColors.Any() ? GeometryFlags.rpGEOMETRYPRELIT : 0) |
                            GeometryFlags.rpGEOMETRYPOSITIONS |
                            (isTristrip ? GeometryFlags.rpGEOMETRYTRISTRIP : 0) |
                            (normals.Any() ? GeometryFlags.rpGEOMETRYNORMALS : 0) |
                            (ignoreMeshColor ? 0 : GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR),
                numTriangles = triangles.Length,
                numVertices = vertices.Length,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f,
                vertexColors = vertexColors,
                textCoords = textCoords,
                textCoords2 = textCoords2,
                triangles = triangles,
                morphTargets = new MorphTarget[]
                {
                    new MorphTarget()
                    {
                        hasNormals = Convert.ToInt32(normals.Any()),
                        hasVertices = 1,
                        sphereCenter = new Vertex3(
                            boundingSphere.Center.X,
                            boundingSphere.Center.Y,
                            boundingSphere.Center.Z),
                        radius = boundingSphere.Radius,
                        vertices = vertices,
                        normals = normals,
                    }
                }
            },
            geometryExtension: new Extension_0003(binMeshes.Any() ? [
                new BinMeshPLG_050E()
                {
                        binMeshHeaderFlags = isTristrip ? BinMeshHeaderFlags.TriangleStrip : BinMeshHeaderFlags.TriangleList,
                        numMeshes = binMeshes.Length,
                        totalIndexCount = binMeshes.Sum(b => b.indexCount),
                        binMeshList = binMeshes
                }] : [])
            );
    }

    private static RWSection ToClump(List<Geometry_000F> geometries, bool atomicNeedsMaterialEffects)
    {
        Clump_0010 clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame()], [..Enumerable.Range(0, 1).Select(_ => new Extension_0003())]),
            geometryList: new GeometryList_001A(geometries.ToArray()),
            atomicList: [.. Enumerable.Range(0, geometries.Count).Select(i => new Atomic_0014()
            {
                atomicStruct = new AtomicStruct_0001(0, i, AtomicFlags.CollisionTestAndRender),
                atomicExtension = new Extension_0003(atomicNeedsMaterialEffects ?
                    new MaterialEffectsPLG_0120[] {
                        new MaterialEffectsPLG_0120()
                        {
                            isAtomicExtension = true,
                            value = (MaterialEffectType)1
                        }
                    }
                    : new MaterialEffectsPLG_0120[0]
                )
            })],
            clumpExtension: new Extension_0003()
        );

        return clump;
    }

    public static void ExportAssimp(string fileName, RWSection[] bspFile, bool flipUVs, ExportFormatDescription format, string textureExtension, SharpDX.Matrix worldTransform)
    {
        using var context = new AssimpContext();
        ExportAssimp(context, fileName, bspFile, flipUVs, format, textureExtension, worldTransform);
    }

    public static void ExportAssimp(AssimpContext context, string fileName, RWSection[] bspFile, bool flipUVs, ExportFormatDescription format, string textureExtension, SharpDX.Matrix worldTransform)
    {
        ArgumentNullException.ThrowIfNull(context);

        Scene scene = BuildExportScene(bspFile, textureExtension, worldTransform);

        context.ExportFile(scene, fileName, format.FormatId,
            PostProcessSteps.Debone |
            PostProcessSteps.FindInstances |
            //PostProcessSteps.GenerateNormals |
            PostProcessSteps.JoinIdenticalVertices |
            PostProcessSteps.OptimizeGraph |
            PostProcessSteps.OptimizeMeshes |
            PostProcessSteps.PreTransformVertices |
            PostProcessSteps.RemoveRedundantMaterials |
            PostProcessSteps.Triangulate |
            PostProcessSteps.ValidateDataStructure |
            (flipUVs ? PostProcessSteps.FlipUVs : 0));
    }

    internal static Scene BuildExportScene(RWSection[] bspFile, string textureExtension, SharpDX.Matrix worldTransform)
    {
        ArgumentNullException.ThrowIfNull(bspFile);

        Scene scene = new Scene();

        foreach (RWSection rw in bspFile)
            if (rw is World_000B w)
                WorldToScene(scene, w, textureExtension, worldTransform);
            else if (rw is Clump_0010 c)
                ClumpToScene(scene, c, textureExtension, worldTransform);

        scene.RootNode = new Node("root");

        for (int i = 0; i < scene.MeshCount; i++)
        {
            Node child = new Node(scene.Meshes[i].Name);
            child.MeshIndices.Add(i);
            scene.RootNode.Children.Add(child);
        }

        return scene;
    }

    private static void WorldToScene(Scene scene, World_000B world, string textureExtension, SharpDX.Matrix worldTransform)
    {
        int materialOffset = scene.Materials.Count;
        var matList = world.materialList?.materialList ?? [];
        Mesh[] meshes = new Mesh[matList.Length];
        string[] meshNames = new string[matList.Length];

        for (int i = 0; i < matList.Length; i++)
        {
            var mat = matList[i];

            var matdest = new Material()
            {
                ColorDiffuse = new System.Numerics.Vector4(
                    mat.materialStruct.color.R / 255f,
                    mat.materialStruct.color.G / 255f,
                    mat.materialStruct.color.B / 255f,
                    mat.materialStruct.color.A / 255f),
            };

            if (mat.materialStruct.isTextured != 0)
                matdest.TextureDiffuse = new TextureSlot()
                {
                    FilePath = mat.texture.diffuseTextureName.stringString + textureExtension,
                    TextureType = TextureType.Diffuse
                };

            matdest.Name = "mat_";

            if (mat.materialStruct.isTextured != 0)
                matdest.Name += mat.texture.diffuseTextureName.stringString;
            else
                matdest.Name += i.ToString();

            scene.Materials.Add(matdest);

            meshNames[i] = "mesh_" +
                (mat.materialStruct.isTextured != 0 ? mat.texture.diffuseTextureName.stringString : ("default_" + i.ToString()));
        }

        if (world.firstWorldChunk is AtomicSector_0009 atomicChunk)
            AtomicToScene(scene, atomicChunk, meshes, meshNames, materialOffset, worldTransform);
        else if (world.firstWorldChunk is PlaneSector_000A planeChunk)
            PlaneToScene(scene, planeChunk, meshes, meshNames, materialOffset, worldTransform);

        for (int i = 0; i < meshes.Length; i++)
        {
            if (meshes[i] != null && meshes[i].FaceCount > 0)
                scene.Meshes.Add(meshes[i]);
        }
    }

    private static void PlaneToScene(Scene scene, PlaneSector_000A planeSection, Mesh[] meshes, string[] meshNames, int materialOffset, SharpDX.Matrix worldTransform)
    {
        if (planeSection.leftSection is AtomicSector_0009 a1)
        {
            AtomicToScene(scene, a1, meshes, meshNames, materialOffset, worldTransform);
        }
        else if (planeSection.leftSection is PlaneSector_000A p1)
        {
            PlaneToScene(scene, p1, meshes, meshNames, materialOffset, worldTransform);
        }

        if (planeSection.rightSection is AtomicSector_0009 a2)
        {
            AtomicToScene(scene, a2, meshes, meshNames, materialOffset, worldTransform);
        }
        else if (planeSection.rightSection is PlaneSector_000A p2)
        {
            PlaneToScene(scene, p2, meshes, meshNames, materialOffset, worldTransform);
        }
    }

    private static void AtomicToScene(Scene scene, AtomicSector_0009 atomic, Mesh[] meshes, string[] meshNames, int materialOffset, SharpDX.Matrix worldTransform)
    {
        if (atomic?.atomicSectorStruct == null)
            return;

        if (atomic.atomicSectorStruct.isNativeData)
        {
            NativeDataGC n = null;

            foreach (RWSection rws in atomic.atomicSectorExtension.extensionSectionList)
                if (rws is NativeDataPLG_0510 native)
                    n = native.nativeDataStruct.nativeData;

            if (n == null)
                throw new Exception("Unable to find native data section");

            GetNativeTriangleList(scene, n, materialOffset, worldTransform);
            return;
        }

        var sector = atomic.atomicSectorStruct;
        if (sector.triangleArray == null || sector.triangleArray.Length == 0)
            return;

        var vertexMaps = new Dictionary<int, Dictionary<int, int>>();
        Vertex3[] sectorVertices = sector.vertexArray ?? [];
        Vertex2[] sectorUvs = sector.uvArray ?? [];
        RenderWareFile.Color[] sectorColors = sector.colorArray ?? [];

        int RemapVertex(Mesh mesh, Dictionary<int, int> vertexMap, int sectorVertexIndex)
        {
            if (vertexMap.TryGetValue(sectorVertexIndex, out int mappedIndex))
                return mappedIndex;

            mappedIndex = mesh.VertexCount;
            vertexMap[sectorVertexIndex] = mappedIndex;

            Vertex3 v = sectorVertices[sectorVertexIndex];
            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), worldTransform);
            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));

            if (sectorVertexIndex < sectorUvs.Length)
            {
                Vertex2 uv = sectorUvs[sectorVertexIndex];
                mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
            }

            if (sectorVertexIndex < sectorColors.Length)
            {
                RenderWareFile.Color c = sectorColors[sectorVertexIndex];
                mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                    c.R / 255f,
                    c.G / 255f,
                    c.B / 255f,
                    c.A / 255f));
            }

            return mappedIndex;
        }

        foreach (RenderWareFile.Triangle t in sector.triangleArray)
        {
            if ((uint)t.materialIndex >= (uint)meshes.Length)
                continue;
            if ((uint)t.vertex1 >= (uint)sectorVertices.Length || (uint)t.vertex2 >= (uint)sectorVertices.Length || (uint)t.vertex3 >= (uint)sectorVertices.Length)
                continue;

            Mesh mesh = meshes[t.materialIndex];
            if (mesh == null)
            {
                mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = materialOffset + t.materialIndex,
                    Name = meshNames[t.materialIndex]
                };
                meshes[t.materialIndex] = mesh;
            }

            if (!vertexMaps.TryGetValue(t.materialIndex, out Dictionary<int, int> vertexMap))
            {
                vertexMap = new Dictionary<int, int>();
                vertexMaps[t.materialIndex] = vertexMap;
            }

            int v1 = RemapVertex(mesh, vertexMap, t.vertex1);
            int v2 = RemapVertex(mesh, vertexMap, t.vertex2);
            int v3 = RemapVertex(mesh, vertexMap, t.vertex3);

            mesh.Faces.Add(new Face(new int[] { v1, v2, v3 }));
        }
    }

    private static void GetNativeTriangleList(Scene scene, NativeDataGC n, int totalMaterials = 0, SharpDX.Matrix? transform = null)
    {
        SharpDX.Matrix effectiveTransform = transform ?? SharpDX.Matrix.Identity;
        SharpDX.Matrix normalTransform = ComputeNormalTransformMatrix(effectiveTransform);

        List<Vertex3> vertexList_init = new List<Vertex3>();
        List<Vertex3> normalList_init = new List<Vertex3>();
        List<RenderWareFile.Color> colorList_init = new List<RenderWareFile.Color>();
        List<Vertex2> textCoordList_init = new List<Vertex2>();

        foreach (VertexAttribute d in n.attr)
        {
            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    vertexList_init.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    normalList_init.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
            {
                var dec = (VertexAttribute<RenderWareFile.Color>)d;
                foreach (var c in dec.entries)
                    colorList_init.Add(c);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    textCoordList_init.Add(v);
            }
        }

        foreach (TriangleDeclaration td in n.displayList)
        {
            Mesh mesh = new Mesh(PrimitiveType.Triangle)
            {
                MaterialIndex = td.MaterialIndex + totalMaterials,
                Name = scene.Materials[td.MaterialIndex + totalMaterials].Name.Replace("mat_", "mesh_") + "_" + (scene.MeshCount + 1).ToString()
            };

            foreach (TriangleStrip tl in td.strips)
            {
                int totalVertexIndices = mesh.VertexCount;
                int vcount = 0;

                foreach (ushort[] objectList in tl.indices)
                {
                    for (int j = 0; j < objectList.Count(); j++)
                    {
                        if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_POS)
                        {
                            var v = vertexList_init[objectList[j]];
                            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), effectiveTransform);
                            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));
                            vcount++;
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_NRM)
                        {
                            var v = normalList_init[objectList[j]];
                            var nt = TransformNormalWithMatrix(new SharpDX.Vector3(v.X, v.Y, v.Z), normalTransform);
                            mesh.Normals.Add(new System.Numerics.Vector3(nt.X, nt.Y, nt.Z));
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                        {
                            var c = colorList_init[objectList[j]];
                            mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                                    c.R / 255f,
                                    c.G / 255f,
                                    c.B / 255f,
                                    c.A / 255f));
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
                        {
                            var v = textCoordList_init[objectList[j]];
                            mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(v.X, v.Y, 0f));
                        }
                    }
                }

                bool control = true;
                for (int i = 2; i < vcount; i++)
                {
                    if (control)
                    {
                        mesh.Faces.Add(new Face(new int[] {
                            i - 2 + totalVertexIndices,
                            i - 1 + totalVertexIndices,
                            i + totalVertexIndices
                        }));

                        control = false;
                    }
                    else
                    {
                        mesh.Faces.Add(new Face(new int[] {
                            i - 2 + totalVertexIndices,
                            i + totalVertexIndices,
                            i - 1 + totalVertexIndices
                        }));

                        control = true;
                    }
                }
            }

            if (mesh.FaceCount > 0)
                scene.Meshes.Add(mesh);
        }
    }

    internal static void ClumpToScene(Scene scene, Clump_0010 clump, string textureExtension, SharpDX.Matrix worldTransform)
    {
        Geometry_000F[] geometries = clump?.geometryList?.geometryList;
        if (geometries == null || geometries.Length == 0)
            return;

        Atomic_0014[] atomics = clump.atomicList;
        if (atomics != null && atomics.Length > 0)
        {
            foreach (Atomic_0014 atomic in atomics)
            {
                if (atomic?.atomicStruct == null)
                    continue;

                int geometryIndex = atomic.atomicStruct.geometryIndex;
                if (geometryIndex < 0 || geometryIndex >= geometries.Length)
                    continue;

                SharpDX.Matrix transformMatrix = RenderWareModelFile.CreateMatrix(clump.frameList, atomic.atomicStruct.frameIndex);
                ClumpGeometryToScene(scene, geometries[geometryIndex], textureExtension, transformMatrix, worldTransform);
            }
        }
        else
        {
            for (int i = 0; i < geometries.Length; i++)
                ClumpGeometryToScene(scene, geometries[i], textureExtension, SharpDX.Matrix.Identity, worldTransform);
        }
    }

    private static void ClumpGeometryToScene(Scene scene, Geometry_000F geometry, string textureExtension, SharpDX.Matrix transformMatrix, SharpDX.Matrix worldTransform)
    {
        if (geometry?.geometryStruct == null)
            return;

        int totalMaterials = scene.Materials.Count;
        SharpDX.Matrix combinedTransform = transformMatrix * worldTransform;
        SharpDX.Matrix normalTransform = ComputeNormalTransformMatrix(combinedTransform);

        var geo = geometry.geometryStruct;
        var ext = geometry.geometryExtension;
        var matList = geometry.materialList?.materialList ?? [];

        for (int j = 0; j < matList.Length; j++)
        {
            var mat = matList[j];

            Material material = new Material()
            {
                ColorDiffuse = new System.Numerics.Vector4(
                    mat.materialStruct.color.R / 255f,
                    mat.materialStruct.color.G / 255f,
                    mat.materialStruct.color.B / 255f,
                    mat.materialStruct.color.A / 255f),
                Name = "default"
            };

            if (mat.materialStruct.isTextured != 0)
            {
                material.TextureDiffuse = new TextureSlot()
                {
                    FilePath = mat.texture.diffuseTextureName.stringString + textureExtension,
                    TextureType = TextureType.Diffuse
                };
                material.Name = "mat_" + mat.texture.diffuseTextureName.stringString;
            }

            scene.Materials.Add(material);
        }

        if ((geo.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) != 0)
        {
            if (ext?.extensionSectionList != null)
            {
                foreach (RWSection rws in ext.extensionSectionList)
                    if (rws is NativeDataPLG_0510 native)
                        if (native.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                            GetNativeTriangleList(scene, native.nativeDataStruct.nativeData, totalMaterials, combinedTransform);
                        else
                            throw new Exception("Unable to find native data section");
            }
            return;
        }

        if (matList.Length == 0)
            return;

        Vertex3[] vertices = geo.morphTargets != null && geo.morphTargets.Length > 0
            ? geo.morphTargets[0].vertices ?? []
            : [];
        bool hasNormals = (geo.geometryFlags & GeometryFlags.rpGEOMETRYNORMALS) != 0
            && geo.morphTargets != null
            && geo.morphTargets.Length > 0
            && geo.morphTargets[0].normals != null;
        Vertex3[] normals = hasNormals ? geo.morphTargets[0].normals : [];
        bool hasTexCoords1 = (geo.geometryFlags & (GeometryFlags.rpGEOMETRYTEXTURED | GeometryFlags.rpGEOMETRYTEXTURED2)) != 0
            && geo.textCoords != null;
        Vertex2[] texCoords1 = hasTexCoords1 ? geo.textCoords : [];
        bool hasTexCoords2 = (geo.geometryFlags & GeometryFlags.rpGEOMETRYTEXTURED2) != 0
            && geo.textCoords2 != null;
        Vertex2[] texCoords2 = hasTexCoords2 ? geo.textCoords2 : [];
        bool hasVertexColors = (geo.geometryFlags & GeometryFlags.rpGEOMETRYPRELIT) != 0
            && geo.vertexColors != null;
        RenderWareFile.Color[] vertexColors = hasVertexColors ? geo.vertexColors : [];

        Mesh[] meshes = new Mesh[matList.Length];
        Dictionary<int, int>[] vertexMaps = new Dictionary<int, int>[matList.Length];

        int RemapVertex(Mesh mesh, Dictionary<int, int> vertexMap, int geoVertexIndex)
        {
            if (vertexMap.TryGetValue(geoVertexIndex, out int mappedIndex))
                return mappedIndex;

            mappedIndex = mesh.VertexCount;
            vertexMap[geoVertexIndex] = mappedIndex;

            Vertex3 v = vertices[geoVertexIndex];
            var vt = SharpDX.Vector3.Transform(new SharpDX.Vector3(v.X, v.Y, v.Z), combinedTransform);
            mesh.Vertices.Add(new System.Numerics.Vector3(vt.X, vt.Y, vt.Z));

            if (hasNormals && geoVertexIndex < normals.Length)
            {
                Vertex3 n = normals[geoVertexIndex];
                var nt = TransformNormalWithMatrix(new SharpDX.Vector3(n.X, n.Y, n.Z), normalTransform);
                mesh.Normals.Add(new System.Numerics.Vector3(nt.X, nt.Y, nt.Z));
            }

            if (hasTexCoords1 && geoVertexIndex < texCoords1.Length)
            {
                Vertex2 uv = texCoords1[geoVertexIndex];
                mesh.TextureCoordinateChannels[0].Add(new System.Numerics.Vector3(uv.X, uv.Y, 0f));
            }

            if (hasTexCoords2 && geoVertexIndex < texCoords2.Length)
            {
                Vertex2 uv2 = texCoords2[geoVertexIndex];
                mesh.TextureCoordinateChannels[1].Add(new System.Numerics.Vector3(uv2.X, uv2.Y, 0f));
            }

            if (hasVertexColors && geoVertexIndex < vertexColors.Length)
            {
                RenderWareFile.Color color = vertexColors[geoVertexIndex];
                mesh.VertexColorChannels[0].Add(new System.Numerics.Vector4(
                    color.R / 255f,
                    color.G / 255f,
                    color.B / 255f,
                    color.A / 255f));
            }

            return mappedIndex;
        }

        void AddTriangle(int materialIndex, int v1, int v2, int v3)
        {
            if ((uint)materialIndex >= (uint)matList.Length)
                return;
            if ((uint)v1 >= (uint)vertices.Length || (uint)v2 >= (uint)vertices.Length || (uint)v3 >= (uint)vertices.Length)
                return;

            Mesh mesh = meshes[materialIndex];
            Dictionary<int, int> vertexMap = vertexMaps[materialIndex];
            if (mesh == null)
            {
                Material material = scene.Materials[materialIndex + totalMaterials];
                mesh = new Mesh(PrimitiveType.Triangle)
                {
                    MaterialIndex = materialIndex + totalMaterials,
                    Name = "mesh_" + material.Name.Replace("mat_", "")
                };
                vertexMap = new Dictionary<int, int>();
                meshes[materialIndex] = mesh;
                vertexMaps[materialIndex] = vertexMap;
            }

            int mapped1 = RemapVertex(mesh, vertexMap, v1);
            int mapped2 = RemapVertex(mesh, vertexMap, v2);
            int mapped3 = RemapVertex(mesh, vertexMap, v3);

            mesh.Faces.Add(new Face([mapped1, mapped2, mapped3]));
        }

        if (geo.triangles != null && geo.triangles.Length > 0)
        {
            foreach (RenderWareFile.Triangle t in geo.triangles)
                AddTriangle(t.materialIndex, t.vertex1, t.vertex2, t.vertex3);
        }
        else if (ext?.extensionSectionList != null)
        {
            foreach (RWSection ex in ext.extensionSectionList)
            {
                if (ex is not BinMeshPLG_050E binmesh)
                    continue;

                BinMeshHeaderFlags primitiveFlags = binmesh.binMeshHeaderFlags & BinMeshHeaderFlags.PrimitiveMask;
                if (primitiveFlags == BinMeshHeaderFlags.TriangleStrip)
                {
                    if (binmesh.binMeshList == null)
                        continue;

                    foreach (BinMesh bin in binmesh.binMeshList)
                        foreach (PickingTriangle tri in RenderWareModelFile.FilterTriangleStrip(bin.vertexIndices))
                            AddTriangle(bin.materialIndex, tri.Vertex1, tri.Vertex2, tri.Vertex3);
                }
                else if (primitiveFlags == BinMeshHeaderFlags.TriangleList)
                {
                    if (binmesh.binMeshList == null)
                        continue;

                    foreach (BinMesh bin in binmesh.binMeshList)
                        foreach (PickingTriangle tri in RenderWareModelFile.FilterTriangleList(bin.vertexIndices))
                            AddTriangle(bin.materialIndex, tri.Vertex1, tri.Vertex2, tri.Vertex3);
                }
                else
                {
                    throw new Exception($"Unsupported BinMeshHeaderFlags");
                }
            }
        }

        for (int j = 0; j < meshes.Length; j++)
        {
            if (meshes[j] != null && meshes[j].FaceCount > 0)
                scene.Meshes.Add(meshes[j]);
        }
    }
}
