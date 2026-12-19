using IndustrialPark.Archives;
using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Text;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Assets
{
    public abstract class AssetRenderWareModel : AssetWithData
    {
        private bool _isNativeData;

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

        private static bool ExtractHasCollisionPLG(RWSection[] sections)
        {
            if (sections == null || sections.Length == 0)
                return false;

            foreach (RWSection rws in sections)
                if (HasCollPlg(rws))
                    return true;

            return false;
        }

        private static bool HasCollPlg(Clump_0010 clump)
        {
            if (clump.geometryList?.geometryList == null)
                return false;

            foreach (Geometry_000F geo in clump.geometryList.geometryList)
                if (geo?.geometryExtension?.extensionSectionList != null)
                    foreach (var ext in geo.geometryExtension.extensionSectionList)
                        if (ext != null && ext.sectionIdentifier == RenderWareFile.Section.CollisionPLG)
                            return true;
            return false;
        }
        private static bool HasCollPlg(AtomicSector_0009 atomic)
        {
            if (atomic.atomicSectorExtension?.extensionSectionList == null)
                return false;

            foreach (var ext in atomic.atomicSectorExtension.extensionSectionList)
                if (ext != null && ext.sectionIdentifier == RenderWareFile.Section.CollisionPLG)
                    return true;
            return false;
        }
        private static bool HasCollPlg(PlaneSector_000A plane)
        {
            return HasCollPlg(plane.leftSection) || HasCollPlg(plane.rightSection);
        }
        private static bool HasCollPlg(RWSection section)
        {
            if (section is Clump_0010 clump)
                return HasCollPlg(clump);
            if (section is AtomicSector_0009 atomic)
                return HasCollPlg(atomic);
            if (section is PlaneSector_000A plane)
                return HasCollPlg(plane);
            return false;
        }

        [Browsable(false)]
        public bool IsCollisionModel => GetCachedMetadata().IsCollisionModel;

        private static bool ExtractIsCollisionModel(RWSection[] sections)
        {
            if (sections == null || sections.Length == 0)
                return false;

            foreach (RWSection rws in sections)
                if (rws is Clump_0010 clump && clump.clumpExtension?.extensionSectionList != null)
                    foreach (RWSection section in clump.clumpExtension.extensionSectionList)
                        if (section != null &&
                            section.sectionIdentifier == RenderWareFile.Section.String &&
                            section is GenericSection genericSection &&
                            genericSection.data != null &&
                            genericSection.data.Length >= 4 &&
                            Encoding.ASCII.GetString(genericSection.data, 0, 4).Contains("COLL"))
                            return true;
            return false;
        }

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

        public static string[] ExtractTextureNames(RWSection[] sections)
        {
            if (sections == null || sections.Length == 0)
                return Array.Empty<string>();

            List<string> names = new List<string>();
            HashSet<string> seen = new HashSet<string>();

            foreach (RWSection rws in sections)
                if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                {
                    foreach (Geometry_000F geo in clump.geometryList.geometryList)
                        if (geo?.materialList?.materialList != null)
                            foreach (Material_0007 mat in geo.materialList.materialList)
                                if (mat?.texture?.diffuseTextureName != null)
                                {
                                    string textureName = mat.texture.diffuseTextureName.stringString;
                                    if (seen.Add(textureName))
                                        names.Add(textureName);
                                }
                }
                else if (rws is World_000B world)
                {
                    if (world.materialList?.materialList != null)
                        foreach (Material_0007 mat in world.materialList.materialList)
                            if (mat?.texture?.diffuseTextureName != null)
                            {
                                string textureName = mat.texture.diffuseTextureName.stringString;
                                if (seen.Add(textureName))
                                    names.Add(textureName);
                            }
                }

            return names.Count == 0 ? Array.Empty<string>() : names.ToArray();
        }

        private static uint[] BuildTextureHierarchyHashes(string[] textures)
        {
            if (textures == null || textures.Length == 0)
                return Array.Empty<uint>();

            int count = textures.Length;
            uint[] hashes = new uint[count * 2];
            for (int i = 0; i < count; i++)
            {
                string name = textures[i];
                hashes[i] = BKDRHash.Calculate(name + ".RW3");
                hashes[count + i] = BKDRHash.Calculate(name ?? "");
            }
            return hashes;
        }

        public static string[] ExtractTextureNames(byte[] data, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (data == null || data.Length == 0)
                return Array.Empty<string>();

            try
            {
                ReadFileMethods.treatStuffAsByteArray = false;
                RWSection[] sections = ReadFileMethods.ReadRenderWareFile(data);
                cancellationToken.ThrowIfCancellationRequested();
                return ExtractTextureNames(sections);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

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

        private RWVersion renderWareVersion;
        public RWVersion RenderWareVersion => renderWareVersion;

        public static (RWSection[] Sections, RWVersion RenderWareVersion) ReadValidatedRenderWareSections(
            byte[] data,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (data == null || data.Length == 0)
                throw new InvalidDataException("Model data is empty or contains no RenderWare sections.");

            RWSection[] sections;
            try
            {
                ReadFileMethods.treatStuffAsByteArray = false;
                sections = ReadFileMethods.ReadRenderWareFile(data);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException($"Failed to parse RenderWare model data: {ex.Message}", ex);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (sections == null || sections.Length == 0)
                throw new InvalidDataException("Model data does not contain any valid RenderWare sections.");

            return (sections, sections[0].renderWareVersion);
        }

        protected virtual RWSection[] ReadModelSections()
        {
            byte[] data = Data;
            if (data == null || data.Length == 0)
                return Array.Empty<RWSection>();

            try
            {
                ReadFileMethods.treatStuffAsByteArray = false;
                RWSection[] sections = ReadFileMethods.ReadRenderWareFile(data);
                if (sections != null && sections.Length > 0)
                    renderWareVersion = sections[0].renderWareVersion;
                return sections ?? Array.Empty<RWSection>();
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
                ReadFileMethods.treatStuffAsByteArray = false;
                Data = ReadFileMethods.ExportRenderWareFile(value, renderWareVersion);
            }
        }

        public Clump_0010 GetClump()
        {
            ReadFileMethods.treatStuffAsByteArray = false;
            RWSection[] sections = ReadFileMethods.ReadRenderWareFile(Data);
            return (Clump_0010)sections[0];
        }

        [Browsable(false)]
        public Material_0007[] Materials
        {
            get
            {
                var materials = new List<Material_0007>();

                foreach (RWSection rws in ModelAsRWSections)
                    if (rws is Clump_0010 clump)
                        foreach (Geometry_000F geo in clump.geometryList.geometryList)
                            materials.AddRange(geo.materialList.materialList);
                    else if (rws is World_000B world)
                        materials.AddRange(world.materialList.materialList);

                return materials.ToArray();
            }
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
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(materials);
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            int k = 0;
            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                {
                    for (int i = 0; i < clump.geometryList.geometryList.Length; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Extension_0003 atomicExtension = clump.atomicList != null && i < clump.atomicList.Length
                            ? clump.atomicList[i]?.atomicExtension
                            : null;
                        ApplyMaterials(clump.geometryList.geometryList[i].materialList, atomicExtension, materials, ref k);
                    }
                }
                else if (rws is World_000B world)
                {
                    ApplyMaterials(world.materialList, world.worldExtension, materials, ref k);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
        }

        private static void ApplyMaterials(MaterialList_0008 materialList, Extension_0003 extension, Material_0007[] value, ref int k)
        {
            if (materialList?.materialList == null)
                return;

            bool hasMaterialEffects = false;
            for (int j = 0; j < materialList.materialList.Length; j++)
            {
                if (k >= value.Length)
                    break;
                else
                    materialList.materialList[j] = value[k];

                if (value[k]?.materialExtension?.extensionSectionList != null)
                {
                    foreach (var rwss in value[k].materialExtension.extensionSectionList)
                        if (rwss is MaterialEffectsPLG_0120)
                            hasMaterialEffects = true;
                }
                k++;
            }

            if (extension == null)
                return;

            // giving the atomic the material effects
            if (hasMaterialEffects)
            {
                var plg = new MaterialEffectsPLG_0120() { value = MaterialEffectType.BumpMap, isAtomicExtension = true };

                bool newMatEffsFound = false;
                for (int j = 0; j < extension.extensionSectionList.Length; j++)
                    if (extension.extensionSectionList[j] is MaterialEffectsPLG_0120)
                    {
                        extension.extensionSectionList[j] = plg;
                        newMatEffsFound = true;
                        break;
                    }

                if (!newMatEffsFound)
                    extension.Add(plg);
            }
            else
            {
                extension.RemoveAll(s => s is MaterialEffectsPLG_0120 plg);
            }
        }

        private sealed record CachedRenderWareMetadata(
            byte[] Data,
            string[] Textures,
            uint[] TextureHierarchyHashes,
            bool HasCollisionPLG,
            bool IsCollisionModel,
            bool HasValidSections,
            RWVersion RenderWareVersion,
            AtomicFlags[] AtomicFlags);

        protected bool[] _dontDrawMeshNumber = new bool[0];
        internal bool[] DontDrawMeshNumber => _dontDrawMeshNumber;
        private CachedRenderWareMetadata _cachedMetadata;

        public static AtomicFlags[] ExtractAtomicFlags(RWSection[] sections)
        {
            if (sections == null || sections.Length == 0)
                return Array.Empty<AtomicFlags>();

            List<AtomicFlags> flags = new List<AtomicFlags>();
            foreach (RWSection rws in sections)
                if (rws is Clump_0010 clump && clump.atomicList != null)
                    foreach (var atomic in clump.atomicList)
                        flags.Add(atomic.atomicStruct.flags);

            return flags.ToArray();
        }

        public static bool[] BuildDontDrawMeshFlags(AtomicFlags[] flags, int meshCount)
        {
            if (meshCount < 0)
                meshCount = 0;

            int flagCount = flags?.Length ?? 0;
            int length = Math.Max(flagCount, meshCount);
            bool[] result = new bool[length];

            for (int j = 0; j < flagCount; j++)
                result[j] = (flags[j] & RenderWareFile.Sections.AtomicFlags.Render) == 0;

            return result;
        }

        private CachedRenderWareMetadata BuildCachedMetadata(byte[] dataSnapshot, RWSection[] sections)
        {
            bool hasValidSections = sections != null && sections.Length > 0;
            RWVersion rwVersion = hasValidSections ? sections[0].renderWareVersion : renderWareVersion;
            if (hasValidSections)
                renderWareVersion = rwVersion;

            string[] textures = ExtractTextureNames(sections);
            uint[] textureHierarchyHashes = BuildTextureHierarchyHashes(textures);
            bool hasCollisionPLG = ExtractHasCollisionPLG(sections);
            bool isCollisionModel = ExtractIsCollisionModel(sections);
            AtomicFlags[] atomicFlags = ExtractAtomicFlags(sections);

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
                : ReadModelSections();

            CachedRenderWareMetadata built = BuildCachedMetadata(currentData, sections);
            Volatile.Write(ref _cachedMetadata, built);
            return built;
        }

        private AtomicFlags[] GetCachedAtomicFlags() => GetCachedMetadata().AtomicFlags;

        internal int AtomicCount => GetCachedAtomicFlags().Length;

        [Category("Model Data")]
        public AtomicFlags[] AtomicFlags
        {
            get
            {
                AtomicFlags[] cached = GetCachedAtomicFlags();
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
            CancellationToken cancellationToken = default)
        {
            var (newData, newVersion, _) = ApplyAtomicFlagsCore(data, flags, cancellationToken);
            return (newData, newVersion);
        }

        private static (byte[] Data, RWVersion RenderWareVersion, RWSection[] Sections) ApplyAtomicFlagsCore(
            byte[] data,
            AtomicFlags[] flags,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(flags);
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            int i = 0;
            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump && clump.atomicList != null)
                {
                    foreach (var atomic in clump.atomicList)
                    {
                        if (i >= flags.Length)
                            continue;

                        atomic.atomicStruct.flags = flags[i];
                        i++;
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion, sections);
        }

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
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(getColor);
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                {
                    for (int i = 0; i < clump.geometryList.geometryList.Length; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (clump.geometryList.geometryList[i].geometryStruct.vertexColors != null)
                            ApplyVertexColors(clump.geometryList.geometryList[i], getColor);
                        else if (clump.geometryList.geometryList[i].geometryExtension?.extensionSectionList != null)
                            foreach (var ex in clump.geometryList.geometryList[i].geometryExtension.extensionSectionList)
                                if (ex is NativeDataPLG_0510 nativeData)
                                    if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                                        ApplyVertexColors(nativeData.nativeDataStruct.nativeData, getColor);
                                    else if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.PS2)
                                        ApplyVertexColors(nativeData.nativeDataStruct.nativeDataPs2, getColor);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
        }

        public void RemoveCollisionTree()
        {
            var (newData, newVersion) = RemoveCollisionTreeData(Data);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) RemoveCollisionTreeData(
            byte[] data,
            CancellationToken cancellationToken = default)
        {
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump && clump.geometryList?.geometryList != null)
                {
                    foreach (Geometry_000F geom in clump.geometryList.geometryList)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        geom.geometryExtension?.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
        }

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
            CancellationToken cancellationToken = default)
        {
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            if (ver == CollTreeVersion.NONE)
                ver = (renderWareVersion >= (3, 6, 0, 1)) ? CollTreeVersion.COLLTREE_36 : CollTreeVersion.COLLTREE_31;

            if (game <= GameVersion.BFBB && ver > CollTreeVersion.COLLTREE_31)
                throw new NotSupportedException("Scooby/BFBB only support version 3.1 collision plg's");

            if (isNativeData)
                throw new Exception("Native Data");

            foreach (RWSection rws in sections)
                if (rws is Clump_0010 clump)
                    if (clump.geometryList.geometryList.All(g => g.geometryStruct.triangles.Length == 0))
                        throw new Exception("No geometry faces");

            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump)
                    foreach (Geometry_000F geom in clump.geometryList.geometryList)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        geom.geometryExtension.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);

                        if (geom.geometryStruct.triangles.Length == 0)
                            continue;

                        if (ver == CollTreeVersion.COLLTREE_31)
                            geom.geometryExtension.Add(new Collis_31().RpCollisionGeometryBuildData(geom));
                        else
                            geom.geometryExtension.Add(new Collis_36().RpCollisionGeometryBuildData(geom, (ver == CollTreeVersion.COLLTREE_36) ? false : true));
                    }
                else if (rws is World_000B world)
                    BuildCollisionTree(ver, world.firstWorldChunk, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
        }

        private static void BuildCollisionTree(CollTreeVersion ver, RWSection firstWorldChunk, System.Threading.CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (firstWorldChunk is PlaneSector_000A plane)
            {
                BuildCollisionTree(ver, plane.leftSection, cancellationToken);
                BuildCollisionTree(ver, plane.rightSection, cancellationToken);
            }
            else if (firstWorldChunk is AtomicSector_0009 atomic)
            {
                atomic.atomicSectorExtension.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);

                if (atomic.atomicSectorStruct.triangleArray.Length == 0)
                    return;

                if (ver == CollTreeVersion.COLLTREE_31)
                    atomic.atomicSectorExtension.Add(new Collis_31().RpCollisionAtomicBuildData(atomic));
                else
                    atomic.atomicSectorExtension.Add(new Collis_36().RpCollisionAtomicBuildData(atomic, (ver == CollTreeVersion.COLLTREE_36) ? false : true));
            }
        }

        private static void ApplyVertexColors(NativeDataGC nativeData, Func<Vector4, Vector4> getColor)
        {
            for (int j = 0; j < nativeData.attr.Length; j++)
                if (nativeData.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                {
                    var vd = (VertexAttribute<RenderWareFile.Color>)nativeData.attr[j];
                    for (int k = 0; k < vd.entries.Count; k++)
                    {
                        var oldColor = vd.entries[k];

                        var newColor = getColor(
                            new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));

                        vd.entries[k] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                    }
                }
        }

        private static void ApplyVertexColors(NativeDataPS2 nativeData, Func<Vector4, Vector4> getColor)
        {
            foreach (var batch in nativeData.Batches)
                foreach (var cluster in batch.Clusters)
                    if (cluster is Cluster<RenderWareFile.Color> clusterColor)
                    {
                        for (int i = 0; i < clusterColor.entryList.Count; i++)
                        {
                            RenderWareFile.Color oldColor = clusterColor.entryList[i];
                            Vector4 newColor = getColor(new Vector4(oldColor.R / 255f, oldColor.G / 255f, oldColor.B / 255f, oldColor.A / 255f));
                            clusterColor.entryList[i] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
                        }
                    }
        }

        private static void ApplyVertexColors(Geometry_000F geometry, Func<Vector4, Vector4> getColor)
        {
            for (int i = 0; i < geometry.geometryStruct.vertexColors.Length; i++)
            {
                var oldColor = geometry.geometryStruct.vertexColors[i];
                var newColor = getColor(new Vector4(oldColor.R / 255.0f, oldColor.G / 255.0f, oldColor.B / 255.0f, oldColor.A / 255.0f));
                geometry.geometryStruct.vertexColors[i] = new RenderWareFile.Color(newColor.X, newColor.Y, newColor.Z, newColor.W);
            }
        }

        public virtual void ApplyScale(Vector3 factor)
        {
            var (newData, newVersion) = ApplyScaleData(Data, factor);
            renderWareVersion = newVersion;
            Data = newData;
        }

        public static (byte[] Data, RWVersion RenderWareVersion) ApplyScaleData(
            byte[] data,
            Vector3 factor,
            CancellationToken cancellationToken = default)
        {
            var matrix = Matrix.Scaling(factor);
            var transform = new Func<float, float, float, Vertex3>((float x, float y, float z) =>
            {
                var vector = Vector3.Transform(new Vector3(x, y, z), matrix);
                return new Vertex3(vector.X, vector.Y, vector.Z);
            });
            return ApplyTransformationData(data, transform, cancellationToken);
        }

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
            CancellationToken cancellationToken = default)
        {
            var matrix = Matrix.RotationYawPitchRoll(yaw, pitch, roll);
            var transform = new Func<float, float, float, Vertex3>((float x, float y, float z) =>
            {
                var vector = Vector3.Transform(new Vector3(x, y, z), matrix);
                return new Vertex3(vector.X, vector.Y, vector.Z);
            });
            return ApplyTransformationData(data, transform, cancellationToken);
        }

        private static (byte[] Data, RWVersion RenderWareVersion) ApplyTransformationData(
            byte[] data,
            Func<float, float, float, Vertex3> transform,
            CancellationToken cancellationToken = default)
        {
            var (sections, renderWareVersion) = ReadValidatedRenderWareSections(data, cancellationToken);

            foreach (RWSection rws in sections)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (rws is Clump_0010 clump)
                {
                    StripClump(clump);
                    if (clump.geometryList?.geometryList != null)
                        foreach (Geometry_000F geo in clump.geometryList.geometryList)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            ApplyTransformation(transform, geo);
                        }
                }
                else if (rws is World_000B world)
                {
                    if (world.firstWorldChunk is AtomicSector_0009 atomic)
                        ApplyTransformation(transform, atomic);
                    else if (world.firstWorldChunk is PlaneSector_000A plane)
                        ApplyTransformation(transform, plane);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (ReadFileMethods.ExportRenderWareFile(sections, renderWareVersion), renderWareVersion);
        }

        private static void StripClump(Clump_0010 clump)
        {
            if (clump.frameList?.extensions != null)
                foreach (var extension in clump.frameList.extensions)
                    extension.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.HAnimPLG);
            if (clump.geometryList?.geometryList != null)
                foreach (var geo in clump.geometryList.geometryList)
                    geo.geometryExtension?.RemoveAll(ex => ex.sectionIdentifier == RenderWareFile.Section.MorphPLG || ex.sectionIdentifier == RenderWareFile.Section.CollisionPLG);
        }

        private static void ApplyTransformation(Func<float, float, float, Vertex3> transform, Geometry_000F geo)
        {
            var allVertices = new List<Vector3>();

            if ((geo.geometryStruct.geometryFlags & GeometryFlags.rpGEOMETRYNATIVE) == 0)
            {
                ApplyTransformation(transform, geo.geometryStruct, ref allVertices);
            }
            else
            {
                foreach (var ex in geo.geometryExtension.extensionSectionList)
                    if (ex is NativeDataPLG_0510 nativeData)
                        if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                            ApplyTransformation(transform, nativeData, ref allVertices);
            }

            var boundingSphere = allVertices.Count > 0 ? BoundingSphere.FromPoints(allVertices.ToArray()) : new BoundingSphere();

            geo.geometryStruct.sphereCenterX = boundingSphere.Center.X;
            geo.geometryStruct.sphereCenterY = boundingSphere.Center.Y;
            geo.geometryStruct.sphereCenterZ = boundingSphere.Center.Z;
            geo.geometryStruct.sphereRadius = boundingSphere.Radius;
        }

        private static void ApplyTransformation(Func<float, float, float, Vertex3> transform, GeometryStruct_0001 geometryStruct, ref List<Vector3> allVertices)
        {
            for (int i = 0; i < geometryStruct.morphTargets.Length; i++)
            {
                BoundingSphere localBounds = new BoundingSphere();
                if (geometryStruct.morphTargets[i].hasVertices != 0)
                {
                    for (int j = 0; j < geometryStruct.morphTargets[i].vertices.Length; j++)
                        geometryStruct.morphTargets[i].vertices[j] = transform(geometryStruct.morphTargets[i].vertices[j].X, geometryStruct.morphTargets[i].vertices[j].Y, geometryStruct.morphTargets[i].vertices[j].Z);
                    var points = geometryStruct.morphTargets[i].vertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray();
                    localBounds = BoundingSphere.FromPoints(points);
                    allVertices.AddRange(points);
                }
                geometryStruct.morphTargets[i].sphereCenter = new Vertex3(localBounds.Center.X, localBounds.Center.Y, localBounds.Center.Z);
                geometryStruct.morphTargets[i].radius = localBounds.Radius;
            }
        }

        private static void ApplyTransformation(Func<float, float, float, Vertex3> transform, NativeDataPLG_0510 nativeData, ref List<Vector3> allVertices)
        {
            for (int i = 0; i < nativeData.nativeDataStruct.nativeData.attr.Length; i++)
                if (nativeData.nativeDataStruct.nativeData.attr[i].attr == rwGCNVertexAttribute.rwGCNVA_POS)
                {
                    var vd = (VertexAttribute<Vertex3>)nativeData.nativeDataStruct.nativeData.attr[i];
                    for (int j = 0; j < vd.entries.Count; j++)
                        vd.entries[j] = transform(vd.entries[j].X, vd.entries[j].Y, vd.entries[j].Z);

                    allVertices.AddRange(vd.entries.Select(v => new Vector3(v.X, v.Y, v.Z)));
                }
        }

        private static void ApplyTransformation(Func<float, float, float, Vertex3> transform, AtomicSector_0009 atomic)
        {
            BoundingBox boundingBox;

            if (atomic.atomicSectorStruct.isNativeData)
            {
                var allVertices = new List<Vector3>();

                foreach (var ex in atomic.atomicSectorExtension.extensionSectionList)
                    if (ex is NativeDataPLG_0510 nativeData)
                        if (nativeData.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                            ApplyTransformation(transform, nativeData, ref allVertices);

                boundingBox = BoundingBox.FromPoints(allVertices.ToArray());
            }
            else
            {
                for (int i = 0; i < atomic.atomicSectorStruct.vertexArray.Length; i++)
                    atomic.atomicSectorStruct.vertexArray[i] = transform(atomic.atomicSectorStruct.vertexArray[i].X, atomic.atomicSectorStruct.vertexArray[i].Y, atomic.atomicSectorStruct.vertexArray[i].Z);

                boundingBox = BoundingBox.FromPoints(atomic.atomicSectorStruct.vertexArray.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray());
            }

            atomic.atomicSectorStruct.boxMaximum = new Vertex3(boundingBox.Maximum.X, boundingBox.Maximum.Y, boundingBox.Maximum.Z);
            atomic.atomicSectorStruct.boxMinimum = new Vertex3(boundingBox.Minimum.X, boundingBox.Minimum.Y, boundingBox.Minimum.Z);
        }

        private static void ApplyTransformation(Func<float, float, float, Vertex3> transform, PlaneSector_000A plane)
        {
            if (plane.leftSection is AtomicSector_0009 atomicL)
                ApplyTransformation(transform, atomicL);
            else if (plane.leftSection is PlaneSector_000A planeL)
                ApplyTransformation(transform, planeL);
            if (plane.rightSection is AtomicSector_0009 atomicR)
                ApplyTransformation(transform, atomicR);
            else if (plane.rightSection is PlaneSector_000A planeR)
                ApplyTransformation(transform, planeR);
        }
    }
}