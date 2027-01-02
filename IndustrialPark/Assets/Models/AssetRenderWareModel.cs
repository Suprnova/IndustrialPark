using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using IndustrialPark.Models.CollisionTree;

namespace IndustrialPark.Assets
{
    public abstract class AssetRenderWareModel : AssetWithData
    {
        private bool _isNativeData;
        private RWVersion renderWareVersion;
        protected bool[] _dontDrawMeshNumber = new bool[0];
        internal bool[] DontDrawMeshNumber => _dontDrawMeshNumber;
        private CachedRenderWareMetadata _cachedMetadata;

        private sealed record CachedRenderWareMetadata(
            byte[] Data,
            string[] Textures,
            uint[] TextureHierarchyHashes,
            bool HasCollisionPLG,
            bool IsCollisionModel,
            bool HasValidSections,
            RWVersion RenderWareVersion,
            AtomicFlags[] AtomicFlags);

        public override string AssetInfo => $"{renderWareVersion} {(IsNativeData ? "native" : "")} {base.AssetInfo}";

        protected AssetRenderWareModel(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType, data)
        {
        }

        protected AssetRenderWareModel(AssetRecord record) : base(record)
        {
        }

        internal void SetNativeDataFlag(bool isNativeData) => _isNativeData = isNativeData;

        [Browsable(false)]
        public bool IsNativeData => _isNativeData;

        [Browsable(false)]
        public bool HasCollisionPLG => GetCachedMetadata().HasCollisionPLG;

        [Browsable(false)]
        public bool IsCollisionModel => GetCachedMetadata().IsCollisionModel;

        [Browsable(false)]
        public string[] Textures
        {
            get
            {
                string[] cached = GetCachedMetadata().Textures;
                return cached.Length == 0 ? Array.Empty<string>() : (string[])cached.Clone();
            }
        }

        internal (bool HasValidSections, string[] Textures) CaptureVerificationMetadata()
        {
            CachedRenderWareMetadata metadata = GetCachedMetadata();
            string[] textures = metadata.Textures.Length == 0
                ? Array.Empty<string>()
                : (string[])metadata.Textures.Clone();
            return (metadata.HasValidSections, textures);
        }

        public static string[] ExtractTextureNames(RWSection[] sections) =>
            RenderWareSectionMetadataService.ExtractTextureNames(sections);

        public static string[] ExtractTextureNames(byte[] data, CancellationToken cancellationToken = default) =>
            RenderWareSectionMetadataService.ExtractTextureNames(data, cancellationToken);

        public override bool HasReference(uint assetID) =>
            Array.IndexOf(GetCachedMetadata().TextureHierarchyHashes, assetID) >= 0 ||
            base.HasReference(assetID);

        public override void Verify(IAssetVerificationService verificationService, List<string> result)
        {
            base.Verify(verificationService, result);

            CachedRenderWareMetadata metadata = GetCachedMetadata();
            if (!metadata.HasValidSections)
                result.Add("Library failed to read model asset.");

            var service = verificationService ?? AssetServices.VerificationService;
            foreach (string s in metadata.Textures)
                if (!(service.AssetExists(new AssetID(s)) || service.AssetExists(new AssetID(s + ".RW3"))))
                    result.Add($"Texture {s} referenced by model was not found.");

            if (!service.HasReferencesTo(assetID))
                result.Add("Model appears unused; no references found.");
        }

        public override List<uint> GetHierarchy()
        {
            var result = base.GetHierarchy();
            uint[] hashes = GetCachedMetadata().TextureHierarchyHashes;
            if (hashes.Length > 0)
                result.AddRange(hashes);
            return result;
        }

        public RWVersion RenderWareVersion => renderWareVersion;

        public static (RWSection[] Sections, RWVersion RenderWareVersion) ReadValidatedRenderWareSections(
            byte[] data,
            CancellationToken cancellationToken = default) =>
            RenderWareSectionMetadataService.ReadValidatedRenderWareSections(data, cancellationToken);

        protected virtual RWSection[] ReadModelSections() => ReadModelSections(treatStuffAsByteArray: false);

        protected virtual RWSection[] ReadModelSections(bool treatStuffAsByteArray)
        {
            byte[] data = Data;
            if (data == null || data.Length == 0)
                return Array.Empty<RWSection>();

            try
            {
                RWSection[] sections = RenderWareModelSectionUtility.ReadSections(data, out RWVersion rwVersion, treatStuffAsByteArray);
                if (sections.Length > 0)
                    renderWareVersion = rwVersion;
                return sections;
            }
            catch
            {
                return Array.Empty<RWSection>();
            }
        }

        public RWSection[] ModelAsRWSections
        {
            get => ReadModelSections();
            set
            {
                Data = RenderWareModelSectionUtility.ExportSections(value, renderWareVersion, treatStuffAsByteArray: false);
            }
        }

        public Clump_0010 GetClump()
        {
            var (sections, rwVersion) = ReadValidatedRenderWareSections(Data);
            renderWareVersion = rwVersion;
            if (sections[0] is Clump_0010 clump)
                return clump;

            throw new InvalidDataException($"Expected RenderWare Clump_0010 section, but found {sections[0]?.GetType().Name ?? "null"}.");
        }

        [Browsable(false)]
        public Material_0007[] Materials
        {
            get => RenderWareMaterialService.ExtractMaterials(ReadModelSections(treatStuffAsByteArray: true));
            set
            {
                var (newData, newVersion) = ApplyMaterialsData(Data, value);
                renderWareVersion = newVersion;
                Data = newData;
            }
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyMaterialsData(
            byte[] data,
            Material_0007[] materials,
            CancellationToken cancellationToken = default) =>
            RenderWareMaterialService.ApplyMaterialsData(data, materials, cancellationToken);

        internal static void ApplyMaterials(MaterialList_0008 materialList, Extension_0003 extension, Material_0007[] value, ref int k) =>
            RenderWareMaterialService.ApplyMaterials(materialList, extension, value, ref k);

        public static AtomicFlags[] ExtractAtomicFlags(RWSection[] sections) =>
            RenderWareSectionMetadataService.ExtractAtomicFlags(sections);

        public static bool[] BuildDontDrawMeshFlags(AtomicFlags[] flags, int meshCount) =>
            RenderWareSectionMetadataService.BuildDontDrawMeshFlags(flags, meshCount);

        private CachedRenderWareMetadata BuildCachedMetadata(byte[] dataSnapshot, RWSection[] sections)
        {
            bool hasValidSections = sections != null && sections.Length > 0;
            RWVersion rwVersion = hasValidSections ? sections[0].renderWareVersion : renderWareVersion;
            if (hasValidSections)
                renderWareVersion = rwVersion;

            string[] textures = RenderWareSectionMetadataService.ExtractTextureNames(sections);
            uint[] textureHierarchyHashes = RenderWareSectionMetadataService.BuildTextureHierarchyHashes(textures);
            bool hasCollisionPLG = RenderWareSectionMetadataService.ExtractHasCollisionPLG(sections);
            bool isCollisionModel = RenderWareSectionMetadataService.ExtractIsCollisionModel(sections);
            AtomicFlags[] atomicFlags = RenderWareSectionMetadataService.ExtractAtomicFlags(sections);

            return new CachedRenderWareMetadata(
                dataSnapshot,
                textures,
                textureHierarchyHashes,
                hasCollisionPLG,
                isCollisionModel,
                hasValidSections,
                rwVersion,
                atomicFlags);
        }

        private CachedRenderWareMetadata GetCachedMetadata()
        {
            byte[] currentData = Data;
            CachedRenderWareMetadata cached = Volatile.Read(ref _cachedMetadata);
            if (cached != null && ReferenceEquals(cached.Data, currentData))
                return cached;

            RWSection[] sections = currentData == null || currentData.Length == 0
                ? Array.Empty<RWSection>()
                : ReadModelSections(treatStuffAsByteArray: true);

            CachedRenderWareMetadata built = BuildCachedMetadata(currentData, sections);
            Volatile.Write(ref _cachedMetadata, built);
            return built;
        }

        internal int AtomicCount => GetCachedMetadata().AtomicFlags.Length;

        [Category("Model Data")]
        public AtomicFlags[] AtomicFlags
        {
            get
            {
                AtomicFlags[] cached = GetCachedMetadata().AtomicFlags;
                return cached.Length == 0 ? Array.Empty<AtomicFlags>() : (AtomicFlags[])cached.Clone();
            }
            set
            {
                var (newData, newVersion, sections) = ApplyAtomicFlagsCore(Data, value, CancellationToken.None);
                renderWareVersion = newVersion;
                Data = newData;
                SetupAtomicFlagsForRender(sections, Data);
            }
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyAtomicFlagsData(
            byte[] data,
            AtomicFlags[] flags,
            CancellationToken cancellationToken = default) =>
            RenderWareSectionMetadataService.ApplyAtomicFlagsData(data, flags, cancellationToken);

        internal static (byte[] Data, RWVersion RenderWareVersion, RWSection[] Sections) ApplyAtomicFlagsCore(
            byte[] data,
            AtomicFlags[] flags,
            CancellationToken cancellationToken) =>
            RenderWareSectionMetadataService.ApplyAtomicFlagsCore(data, flags, cancellationToken);

        internal static void ApplyAtomicFlagsToSections(
            RWSection[] sections,
            AtomicFlags[] flags,
            CancellationToken cancellationToken = default) =>
            RenderWareSectionMetadataService.ApplyAtomicFlagsToSections(sections, flags, cancellationToken);

        internal void SetupAtomicFlagsForRender(RWSection[] sections, byte[] dataSnapshot, int meshCount = 0)
        {
            CachedRenderWareMetadata metadata = BuildCachedMetadata(dataSnapshot, sections);
            Volatile.Write(ref _cachedMetadata, metadata);
            _dontDrawMeshNumber = BuildDontDrawMeshFlags(metadata.AtomicFlags, meshCount);
        }

        public void ApplyVertexColors(Func<Vector4, Vector4> getColor)
        {
            var (newData, newVersion) = ApplyVertexColorsData(Data, getColor);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyVertexColorsData(
            byte[] data,
            Func<Vector4, Vector4> getColor,
            CancellationToken cancellationToken = default) =>
            RenderWareVertexColorService.ApplyVertexColorsData(data, getColor, cancellationToken);

        internal static void ApplyVertexColors(NativeDataGC nativeData, Func<Vector4, Vector4> getColor) =>
            RenderWareVertexColorService.ApplyVertexColors(nativeData, getColor);

        internal static void ApplyVertexColors(NativeDataPS2 nativeData, Func<Vector4, Vector4> getColor) =>
            RenderWareVertexColorService.ApplyVertexColors(nativeData, getColor);

        internal static void ApplyVertexColors(Geometry_000F geometry, Func<Vector4, Vector4> getColor) =>
            RenderWareVertexColorService.ApplyVertexColors(geometry, getColor);

        public void RemoveCollisionTree()
        {
            var (newData, newVersion) = RemoveCollisionTreeData(Data);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) RemoveCollisionTreeData(
            byte[] data,
            CancellationToken cancellationToken = default) =>
            RenderWareCollisionTreeService.RemoveCollisionTreeData(data, cancellationToken);

        public void BuildCollisionTree(CollTreeVersion ver = CollTreeVersion.NONE)
        {
            var (newData, newVersion) = BuildCollisionTreeData(Data, game, IsNativeData, ver);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) BuildCollisionTreeData(
            byte[] data,
            GameVersion game,
            bool isNativeData,
            CollTreeVersion ver = CollTreeVersion.NONE,
            CancellationToken cancellationToken = default) =>
            RenderWareCollisionTreeService.BuildCollisionTreeData(data, game, isNativeData, ver, cancellationToken);

        internal static void BuildCollisionTree(CollTreeVersion ver, RWSection firstWorldChunk, CancellationToken cancellationToken) =>
            RenderWareCollisionTreeService.BuildCollisionTree(ver, firstWorldChunk, cancellationToken);

        public virtual void ApplyScale(Vector3 factor)
        {
            var (newData, newVersion) = ApplyScaleData(Data, factor);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyScaleData(
            byte[] data,
            Vector3 factor,
            CancellationToken cancellationToken = default) =>
            RenderWareGeometryTransformService.ApplyScaleData(data, factor, cancellationToken);

        public virtual void ApplyRotation(float yaw, float pitch, float roll)
        {
            var (newData, newVersion) = ApplyRotationData(Data, yaw, pitch, roll);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyRotationData(
            byte[] data,
            float yaw,
            float pitch,
            float roll,
            CancellationToken cancellationToken = default) =>
            RenderWareGeometryTransformService.ApplyRotationData(data, yaw, pitch, roll, cancellationToken);

        internal static void StripClump(Clump_0010 clump) =>
            RenderWareGeometryTransformService.StripClump(clump);

        internal static void ApplyTransformation(Func<float, float, float, Vertex3> transform, Geometry_000F geo) =>
            RenderWareGeometryTransformService.ApplyTransformation(transform, geo);

        internal static void ApplyTransformation(Func<float, float, float, Vertex3> transform, GeometryStruct_0001 geometryStruct, ref List<Vector3> allVertices) =>
            RenderWareGeometryTransformService.ApplyTransformation(transform, geometryStruct, ref allVertices);

        internal static void ApplyTransformation(Func<float, float, float, Vertex3> transform, NativeDataPLG_0510 nativeData, ref List<Vector3> allVertices) =>
            RenderWareGeometryTransformService.ApplyTransformation(transform, nativeData, ref allVertices);

        internal static void ApplyTransformation(Func<float, float, float, Vertex3> transform, AtomicSector_0009 atomic) =>
            RenderWareGeometryTransformService.ApplyTransformation(transform, atomic);

        internal static void ApplyTransformation(Func<float, float, float, Vertex3> transform, PlaneSector_000A plane) =>
            RenderWareGeometryTransformService.ApplyTransformation(transform, plane);
    }
}
