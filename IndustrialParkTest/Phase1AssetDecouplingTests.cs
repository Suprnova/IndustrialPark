using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest;

[Collection("MovementPreviewTests")]
public class Phase1AssetDecouplingTests
{
    private sealed class RecordingRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public SceneFogState? ActiveFogState { get; set; }

        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }

        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }

        public List<IAssetRenderAdapter> CalculatedAdapters { get; } = new();
        public List<Action<SharpRenderer>> SetupActions { get; } = new();

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }

        public void CalculateTransformation(IAssetRenderAdapter adapter) => CalculatedAdapters.Add(adapter);
        public void SetupAsset(Action<SharpRenderer> setupAction) => SetupActions.Add(setupAction);
    }

    private sealed class FakeArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, Asset> _assets = new();
        private readonly Dictionary<uint, AssetHost> _hosts = new();
        private readonly Dictionary<uint, string> _names = new();

        public int TryGetAssetCalls { get; private set; }
        public int TryGetHostCalls { get; private set; }

        public void AddAsset(Asset asset, string name = null)
        {
            _assets[asset.assetID] = asset;
            if (name != null)
                _names[asset.assetID] = name;
        }

        public void AddHost(AssetHost host, string name = null)
        {
            _hosts[host.AssetID] = host;
            if (name != null)
                _names[host.AssetID] = name;
        }

        public bool AssetExists(uint assetId) => _hosts.ContainsKey(assetId) || _assets.ContainsKey(assetId);

        public string GetAssetName(uint assetId) =>
            _names.TryGetValue(assetId, out var name) ? name : $"0x{assetId:X8}";

        public bool ContainsAssetInOpenArchives(uint assetId) => AssetExists(assetId);

        public bool TryGetHost(uint assetId, out IndustrialPark.Archives.AssetHost host)
        {
            TryGetHostCalls++;
            return _hosts.TryGetValue(assetId, out host);
        }

        public bool TryGetAsset(uint assetId, out Asset asset)
        {
            TryGetAssetCalls++;
            return _assets.TryGetValue(assetId, out asset);
        }

        public bool TryGetAsset<T>(uint assetId, out T asset) where T : Asset
        {
            TryGetAssetCalls++;
            if (_assets.TryGetValue(assetId, out var raw) && raw is T typed)
            {
                asset = typed;
                return true;
            }

            asset = null;
            return false;
        }
    }

    private sealed class FakeEditorService : IAssetEditorService
    {
        public List<uint> OpenedAssetIds { get; } = new();

        public void OpenAssetEditor(uint assetId)
        {
            OpenedAssetIds.Add(assetId);
        }
    }

    private sealed class FakeLinkEditorService : ILinkEditorService
    {
        public LinkEditContext LastContext { get; private set; }
        public Link[] ReturnLinks { get; set; }

        public Link[] EditLinks(GameVersion game, Link[] currentLinks, LinkType linkType, uint ownerAssetID)
        {
            LastContext = new LinkEditContext(game, linkType, ownerAssetID);
            return ReturnLinks ?? currentLinks;
        }
    }

    private sealed class DictionaryServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services = new();

        public DictionaryServiceProvider Register<T>(T service)
        {
            _services[typeof(T)] = service;
            return this;
        }

        public object GetService(Type serviceType) =>
            _services.TryGetValue(serviceType, out var service) ? service : null;
    }

    private sealed class SimpleTypeDescriptorContext : ITypeDescriptorContext
    {
        public SimpleTypeDescriptorContext(object instance, PropertyDescriptor propertyDescriptor = null)
        {
            Instance = instance;
            PropertyDescriptor = propertyDescriptor;
        }

        public IContainer Container => null;
        public object Instance { get; }
        public PropertyDescriptor PropertyDescriptor { get; }
        public object GetService(Type serviceType) => null;
        public bool OnComponentChanging() => true;
        public void OnComponentChanged() { }
    }

    private static SharpRenderer CreateUninitializedSharpRenderer(AssetRenderer assetRenderer)
    {
        var sr = new SharpRenderer(assetRenderer);
        sr.Camera = new SharpCamera();
        sr.Camera.Reset();
        sr.cubeVertices = new List<Vector3>
        {
            new(-0.5f, -0.5f, -0.5f),
            new(0.5f, -0.5f, -0.5f),
            new(0.5f, 0.5f, -0.5f),
            new(-0.5f, 0.5f, -0.5f),
            new(-0.5f, -0.5f, 0.5f),
            new(0.5f, -0.5f, 0.5f),
            new(0.5f, 0.5f, 0.5f),
            new(-0.5f, 0.5f, 0.5f),
        };
        sr.cubeTriangles = new List<Triangle>
        {
            new() { vertex1 = 0, vertex2 = 1, vertex3 = 2 },
            new() { vertex1 = 0, vertex2 = 2, vertex3 = 3 },
            new() { vertex1 = 4, vertex2 = 6, vertex3 = 5 },
            new() { vertex1 = 4, vertex2 = 7, vertex3 = 6 },
            new() { vertex1 = 0, vertex2 = 4, vertex3 = 5 },
            new() { vertex1 = 0, vertex2 = 5, vertex3 = 1 },
            new() { vertex1 = 2, vertex2 = 6, vertex3 = 7 },
            new() { vertex1 = 2, vertex2 = 7, vertex3 = 3 },
            new() { vertex1 = 0, vertex2 = 3, vertex3 = 7 },
            new() { vertex1 = 0, vertex2 = 7, vertex3 = 4 },
            new() { vertex1 = 1, vertex2 = 5, vertex3 = 6 },
            new() { vertex1 = 1, vertex2 = 6, vertex3 = 2 },
        };
        sr.pyramidVertices = sr.cubeVertices;
        sr.pyramidTriangles = sr.cubeTriangles;
        sr.planeVertices = sr.cubeVertices;
        sr.planeTriangles = sr.cubeTriangles;
        sr.sphereVertices = sr.cubeVertices;
        sr.sphereTriangles = sr.cubeTriangles;
        sr.cylinderVertices = sr.cubeVertices;
        sr.cylinderTriangles = sr.cubeTriangles;
        sr.frustum = new BoundingFrustum(Matrix.LookAtRH(new Vector3(0, 0, -10), Vector3.Zero, Vector3.Up) *
            Matrix.PerspectiveFovRH(MathUtil.Pi / 3f, 1f, 0.1f, 1000f));
        return sr;
    }

    [Fact]
    public void EntityAsset_DoesNotImplementRenderableOrClickableInterfaces()
    {
        Assert.False(typeof(IRenderableAsset).IsAssignableFrom(typeof(EntityAsset)));
        Assert.False(typeof(IClickableAsset).IsAssignableFrom(typeof(EntityAsset)));
        Assert.True(typeof(IPositionableAsset).IsAssignableFrom(typeof(EntityAsset)));
    }

    [Fact]
    public void AssetRenderer_RegistersEntityAndDupcViaSideTableAdapters_AndSupportsRayPicking()
    {
        var renderContext = new RecordingRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        var sr = CreateUninitializedSharpRenderer(assetRenderer);

        var simp = new AssetSIMP("TEST_SIMP", new Vector3(0f, 0f, 0f), AssetTemplate.Simple_Object) { assetID = 0x1001u };
        var dupcAsset = new EvilHop.Assets.DuplicatorAsset
        {
            Id = new AssetId(0x1002u),
            Name = "TEST_DUPC",
        };
        dupcAsset.Template.Position = new System.Numerics.Vector3(10f, 0f, 0f);
        dupcAsset.Template.Scale = System.Numerics.Vector3.One;
        var dupcHost = AssetHost.FromEvilHop(dupcAsset, GameVersion.BFBB, Platform.GameCube);

        assetRenderer.AddAssetToRenderable(simp);
        assetRenderer.AddHostToRenderable(dupcHost);

        Assert.True(assetRenderer.TryGetRenderAdapter(simp.assetID, out var simpRender));
        Assert.IsType<EntityRenderAdapter>(simpRender);
        Assert.True(assetRenderer.TryGetPickAdapter(simp.assetID, out var simpPick));
        Assert.Same(simpRender, simpPick);

        Assert.True(assetRenderer.TryGetRenderAdapter(dupcHost.AssetID, out var dupcRender));
        Assert.IsType<EvilHopDupcRenderAdapter>(dupcRender);
        Assert.True(assetRenderer.TryGetPickAdapter(dupcHost.AssetID, out _));

        simpRender.CalculateTransformation(sr);
        dupcRender.CalculateTransformation(sr);

        Assert.True(assetRenderer.TryGetBoundingBox(simp.assetID, out var simpBounds));
        Assert.True(simpBounds.Maximum.X > simpBounds.Minimum.X);

        var rayAtSimp = new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ);
        var clicked = assetRenderer.GetClickedAsset(sr, rayAtSimp, selectionFilter: null);
        Assert.Same(simp, clicked);

        assetRenderer.RemoveAssetFromRenderable(simp);
        Assert.False(assetRenderer.TryGetRenderAdapter(simp.assetID, out _));
        Assert.False(assetRenderer.TryGetPickAdapter(simp.assetID, out _));
    }

    [Fact]
    public void RenderGeometryMath_ComputesBoundingBoxAndTriangleIntersection()
    {
        var vertices = new List<Vector3>
        {
            new(-1f, -1f, 0f),
            new(1f, -1f, 0f),
            new(0f, 1f, 0f),
        };
        var triangles = new List<Triangle>
        {
            new() { vertex1 = 0, vertex2 = 1, vertex3 = 2 },
        };

        var world = Matrix.Translation(5f, 0f, 0f);
        var box = RenderGeometryMath.CreateBoundingBox(vertices, world);

        Assert.Equal(4f, box.Minimum.X, 4);
        Assert.Equal(6f, box.Maximum.X, 4);
        Assert.Equal(-1f, box.Minimum.Y, 4);
        Assert.Equal(1f, box.Maximum.Y, 4);

        var hitRay = new Ray(new Vector3(5f, 0f, -5f), Vector3.UnitZ);
        var distance = RenderGeometryMath.TriangleIntersection(hitRay, triangles, vertices, world);
        Assert.NotNull(distance);
        Assert.Equal(5f, distance.Value, 3);

        var missRay = new Ray(new Vector3(20f, 0f, -5f), Vector3.UnitZ);
        Assert.Null(RenderGeometryMath.TriangleIntersection(missRay, triangles, vertices, world));
    }

    [Fact]
    public void MovementPreview_UsesInjectedArchiveContextWithoutProgramGlobals()
    {
        var fakeContext = new FakeArchiveContext();
        var mvptHost = WaveCTestFixtures.CreateMovePointHost("PATROL_MVPT", new Vector3(12f, 3f, 4f), zoneRadius: 5f, delay: 0f, id: 0x2001u);
        fakeContext.AddHost(mvptHost, "PATROL_MVPT");

        var motion = new Motion_MovePoint(GameVersion.BFBB, Vector3.Zero)
        {
            MovePoint = mvptHost.AssetID,
            Speed = 10f,
        };
        motion.Reset(fakeContext);
        var translated = motion.PlatLocalTranslation();
        Assert.Equal(12f, translated.M41, 3);
        Assert.Equal(3f, translated.M42, 3);
        Assert.Equal(4f, translated.M43, 3);

        var vil = new EvilHop.Assets.VillainAsset
        {
            Id = new AssetId(0x2002u),
            Name = "TEST_VIL",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One,
            MovePointId = new AssetId(mvptHost.AssetID),
        };
        var vilHost = AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube);
        var renderer = new AssetRenderer(null, null, null, fakeContext);
        var vilAdapter = EvilHopEntityRenderAdapter.Create(vilHost, vil, renderer, fakeContext);

        bool prevPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            vilAdapter.ResetMovementPreview();
            vilAdapter.UpdateMovementPreview(1.0);
            Matrix world = vilAdapter.LocalWorld(null);
            // At angle ~1 degree, X should be near mvpt.X + ZoneRadius (17), Y == mvpt.Y (3)
            Assert.True(world.M41 > 16.5f);
            Assert.Equal(3f, world.M42, 3);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prevPreview;
        }
    }

    [Fact]
    public void VerificationService_VerifiesAssetsWithoutProgramGlobals()
    {
        var fakeContext = new FakeArchiveContext();
        var existing = new AssetSIMP("EXISTING_CNTR", Vector3.Zero, AssetTemplate.Null) { assetID = 0x3001u };
        fakeContext.AddAsset(existing, "EXISTING_CNTR");

        var verificationService = new DefaultAssetVerificationService(fakeContext);

        // Missing reference reported through injected service
        var missingResults = new List<string>();
        verificationService.VerifyAssetReference(0xDEADBEEFu, "Model", validReferenceRequired: true, missingResults);
        Assert.Single(missingResults);
        Assert.Contains("0xDEADBEEF", missingResults[0]);

        // Existing reference produces no error
        var okResults = new List<string>();
        verificationService.VerifyAssetReference(existing.assetID, "Counter", validReferenceRequired: true, okResults);
        Assert.Empty(okResults);

        // AssetSIMP.Verify with injected service checks link references cleanly
        var badCounter = new AssetSIMP("BAD_CNTR", Vector3.Zero, AssetTemplate.Null)
        {
            assetID = 0x3002u,
            Links = [new Link(GameVersion.BFBB) { TargetAsset = 0xCAFE1234u }]
        };
        var counterResults = new List<string>();
        badCounter.Verify(verificationService, counterResults);
        Assert.Contains(counterResults, r => r.Contains("0xCAFE1234"));
    }

    [Fact]
    public void ExternalMetadataProvider_SuppliesConverterEditorAndPropertyDescriptors()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // AssetID.cs no longer has WinForms attributes directly on the struct
        Assert.Empty(typeof(AssetID).GetCustomAttributes(typeof(TypeConverterAttribute), inherit: false));
        Assert.Empty(typeof(AssetID).GetCustomAttributes(typeof(EditorAttribute), inherit: false));

        // Both AssetID and EvilHop.Common.AssetId resolve HexUIntTypeConverter & AssetIDEditor via TypeDescriptor
        Assert.IsType<HexUIntTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetID)));
        Assert.IsType<AssetIDEditor>(TypeDescriptor.GetEditor(typeof(AssetID), typeof(UITypeEditor)));

        Assert.IsAssignableFrom<HexUIntTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetId)));
        Assert.IsType<AssetIdHexUIntTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetId)));
        Assert.IsType<AssetIDEditor>(TypeDescriptor.GetEditor(typeof(AssetId), typeof(UITypeEditor)));

        // HexUIntTypeConverter converts both AssetID and EvilHop.Common.AssetId
        var converter = TypeDescriptor.GetConverter(typeof(AssetId));
        var converted = converter.ConvertFrom("0x1234ABCD");
        Assert.Equal(new AssetId(0x1234ABCDu), converted);

        // BaseAsset & EntityAsset externalized metadata flows through DynamicTypeDescriptor
        var simp = new AssetSIMP("META_SIMP", Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x4001u };
        var descriptor = DynamicTypeDescriptor.Create(simp);
        var props = TypeDescriptor.GetProperties(descriptor);

        var linksProp = props["Links"];
        Assert.NotNull(linksProp);
        Assert.IsType<LinkListEditor>(linksProp.GetEditor(typeof(UITypeEditor)));

        Assert.Null(props["assetID"]);
        var assetIdProp = descriptor.OriginalProperties["assetID"];
        Assert.NotNull(assetIdProp);
        Assert.False(assetIdProp.IsBrowsable);

        var posXProp = props["PositionX"];
        Assert.NotNull(posXProp);
        Assert.Equal("\t\tEntity Placement", posXProp.Category);

        // FlagBitmask still works through DynamicTypeDescriptor
        var flagsProp = props["VisibilityFlags"];
        Assert.NotNull(flagsProp);
        var bitmask = Assert.IsType<FlagBitmask>(flagsProp.GetValue(simp));
        var flagSubProps = TypeDescriptor.GetProperties(bitmask);
        Assert.True(flagSubProps.Count > 0);
    }

    [Fact]
    public void Editors_ResolveServicesFromIServiceProviderWithoutStaticState()
    {
        var fakeEditorService = new FakeEditorService();
        var fakeLinkService = new FakeLinkEditorService();
        var provider = new DictionaryServiceProvider()
            .Register<IAssetEditorService>(fakeEditorService)
            .Register<ILinkEditorService>(fakeLinkService);

        // AssetIDEditor with AssetID
        var idEditor = new AssetIDEditor();
        var assetIdValue = new AssetID(0xCAFEBABEu);
        var editedId = idEditor.EditValue(new SimpleTypeDescriptorContext(null), provider, assetIdValue);
        Assert.Equal(assetIdValue, editedId);
        Assert.Contains(0xCAFEBABEu, fakeEditorService.OpenedAssetIds);

        // AssetIDEditor with EvilHop.Common.AssetId
        var commonIdValue = new AssetId(0xFEEDFACEu);
        var editedCommonId = idEditor.EditValue(new SimpleTypeDescriptorContext(null), provider, commonIdValue);
        Assert.Equal(commonIdValue, editedCommonId);
        Assert.Contains(0xFEEDFACEu, fakeEditorService.OpenedAssetIds);

        // LinkListEditor with DynamicTypeDescriptor-wrapped BaseAsset (no static fields!)
        var simp = new AssetSIMP("LINK_SIMP", Vector3.Zero, AssetTemplate.Simple_Object) { assetID = 0x5001u };
        var wrapped = DynamicTypeDescriptor.Create(simp);
        var newLinks = new[] { new Link(GameVersion.BFBB) };
        fakeLinkService.ReturnLinks = newLinks;

        var linkEditor = new LinkListEditor();
        var linkProp = TypeDescriptor.GetProperties(wrapped)["Links"];
        var resultLinks = linkEditor.EditValue(new SimpleTypeDescriptorContext(wrapped, linkProp), provider, simp.Links);

        Assert.Same(newLinks, resultLinks);
        Assert.Equal(LinkType.Normal, fakeLinkService.LastContext.LinkType);
        Assert.Equal(0x5001u, fakeLinkService.LastContext.OwnerAssetID);
        Assert.Equal(simp.game, fakeLinkService.LastContext.Game);

        // LinkListEditor with ScriptAsset resolves LinkType.Timed via EvilHop metadata
        var evilScrp = new EvilHop.Assets.ScriptAsset { Id = new AssetId(0x5002u), Name = "LINK_SCRP" };
        var scrpHost = AssetHost.FromEvilHop(evilScrp, GameVersion.BFBB, Platform.GameCube);
        var providerWithHost = new DictionaryServiceProvider()
            .Register<IAssetEditorService>(fakeEditorService)
            .Register<ILinkEditorService>(fakeLinkService)
            .Register<ILinkContextProvider>(new IndustrialPark.ArchiveEditors.HostLinkContextProvider(scrpHost));
        var timedProp = TypeDescriptor.GetProperties(evilScrp)["Events"];
        linkEditor.EditValue(new SimpleTypeDescriptorContext(evilScrp, timedProp), providerWithHost, evilScrp.Events);
        Assert.Equal(LinkType.Timed, fakeLinkService.LastContext.LinkType);
        Assert.Equal(0x5002u, fakeLinkService.LastContext.OwnerAssetID);
    }

    [Fact]
    public void AssetReferencePropertyGrid_ExposesInjectedServicesViaSite()
    {
        RunOnSta(() =>
        {
            var fakeEditorService = new FakeEditorService();
            var fakeLinkService = new FakeLinkEditorService();
            var fakeArchiveContext = new FakeArchiveContext();

            using var grid = new AssetReferencePropertyGrid
            {
                AssetEditorService = fakeEditorService,
                LinkEditorService = fakeLinkService,
                ArchiveContext = fakeArchiveContext,
            };

            Assert.NotNull(grid.Site);
            Assert.Same(fakeEditorService, grid.Site.GetService(typeof(IAssetEditorService)));
            Assert.Same(fakeLinkService, grid.Site.GetService(typeof(ILinkEditorService)));
            Assert.Same(fakeArchiveContext, grid.Site.GetService(typeof(IArchiveContext)));
        });
    }

    [Fact]
    public void AssetSFX_AttachUsesIPositionableAssetForEntityAssets()
    {
        var simp = new AssetSIMP("ATTACH_SIMP", new Vector3(12f, 24f, 36f), AssetTemplate.Simple_Object)
        {
            assetID = 0x6001u,
        };
        var simpHost = AssetHost.FromLegacy(simp, Platform.GameCube);
        var sfx = new EvilHop.Assets.SoundFXAsset
        {
            Id = new AssetId(0x6002u),
            Name = "ATTACH_SFX",
            Position = System.Numerics.Vector3.Zero,
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(simp.assetID),
            InnerRadius = 2f,
        };
        var sfxHost = AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
        EvilHopHostLookups.SetAttachPositionLookup(sfxHost, id =>
            id == simp.assetID && EvilHopHostLookups.TryExtractWorldPosition(simpHost, out var pos) ? pos : null);

        var sfxAdapter = new EvilHopSfxRenderAdapter(sfxHost, sfx);
        sfxAdapter.CalculateTransformation(null);
        var box = sfxAdapter.GetBoundingBox();
        Assert.Equal(new Vector3(12f, 24f, 36f), box.Center);
    }

    private sealed class CustomSampleConverter : TypeConverter { }
    private sealed class CustomSampleEditor : UITypeEditor { }
    private sealed class OverrideSampleConverter : TypeConverter { }
    private sealed class OverrideSampleEditor : UITypeEditor { }

    private sealed class PrecedenceSampleComponent
    {
        public AssetID DefaultId { get; set; }

        [TypeConverter(typeof(CustomSampleConverter))]
        [Editor(typeof(CustomSampleEditor), typeof(UITypeEditor))]
        public AssetID PropertyAttributedId { get; set; }

        [TypeConverter(typeof(CustomSampleConverter))]
        [Editor(typeof(CustomSampleEditor), typeof(UITypeEditor))]
        public AssetID RegistryOverriddenId { get; set; }
    }

    [Fact]
    public void MetadataOverlayPropertyDescriptor_RespectsPropertyDeclaredAttributePrecedence()
    {
        var registry = new AssetMetadataRegistry();
        registry.RegisterType(typeof(AssetID), typeof(HexUIntTypeConverter), typeof(AssetIDEditor), typeof(UITypeEditor));
        registry.RegisterProperty(
            typeof(PrecedenceSampleComponent),
            nameof(PrecedenceSampleComponent.RegistryOverriddenId),
            new PropertyMetadataOverride
            {
                TypeConverterType = typeof(OverrideSampleConverter),
                EditorType = typeof(OverrideSampleEditor),
                EditorBaseType = typeof(UITypeEditor),
            });

        var provider = new AssetTypeDescriptionProvider(
            TypeDescriptor.GetProvider(typeof(PrecedenceSampleComponent)),
            registry);
        var props = provider.GetTypeDescriptor(typeof(PrecedenceSampleComponent)).GetProperties();

        var defaultProp = props[nameof(PrecedenceSampleComponent.DefaultId)];
        Assert.IsType<HexUIntTypeConverter>(defaultProp.Converter);
        Assert.IsType<AssetIDEditor>(defaultProp.GetEditor(typeof(UITypeEditor)));

        var declaredProp = props[nameof(PrecedenceSampleComponent.PropertyAttributedId)];
        Assert.IsType<CustomSampleConverter>(declaredProp.Converter);
        Assert.IsType<CustomSampleEditor>(declaredProp.GetEditor(typeof(UITypeEditor)));

        var overriddenProp = props[nameof(PrecedenceSampleComponent.RegistryOverriddenId)];
        Assert.IsType<OverrideSampleConverter>(overriddenProp.Converter);
        Assert.IsType<OverrideSampleEditor>(overriddenProp.GetEditor(typeof(UITypeEditor)));
    }

    private static void RunOnSta(Action action)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class InspectableEntityRenderAdapter : EntityRenderAdapter
    {
        public InspectableEntityRenderAdapter(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
            : base(entity, assetRenderer, archiveContext)
        {
        }

        public EntityRenderAdapter ResolveDriverForTest(SharpRenderer renderer) => ResolveDriverAdapter(renderer);
    }

    [Fact]
    public void VilEntityRenderAdapter_CachesMovePointParametersAcrossFramesWithoutContextChurn()
    {
        var fakeContext = new FakeArchiveContext();
        var childMvpt = new EvilHop.Assets.MovePointAsset
        {
            Id = new AssetId(0x2102u),
            Name = "CHILD_MVPT",
            Position = new System.Numerics.Vector3(10f, 2f, 3f),
            ZoneRadius = 5f,
            Delay = 0f,
        };
        var rootMvpt = new EvilHop.Assets.MovePointAsset
        {
            Id = new AssetId(0x2101u),
            Name = "ROOT_MVPT",
            Position = System.Numerics.Vector3.Zero,
            ZoneRadius = -1f,
        };
        rootMvpt.SiblingIds.Add(childMvpt.Id);
        fakeContext.AddHost(AssetHost.FromEvilHop(rootMvpt, GameVersion.BFBB, Platform.GameCube), "ROOT_MVPT");
        fakeContext.AddHost(AssetHost.FromEvilHop(childMvpt, GameVersion.BFBB, Platform.GameCube), "CHILD_MVPT");

        var vil = new EvilHop.Assets.VillainAsset
        {
            Id = new AssetId(0x2103u),
            Name = "CACHED_VIL",
            Position = System.Numerics.Vector3.Zero,
            Scale = System.Numerics.Vector3.One,
            MovePointId = rootMvpt.Id,
        };
        var vilHost = AssetHost.FromEvilHop(vil, GameVersion.BFBB, Platform.GameCube);
        var renderer = new AssetRenderer(null, null, null, fakeContext);
        var vilAdapter = EvilHopEntityRenderAdapter.Create(vilHost, vil, renderer, fakeContext);

        bool prevPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            vilAdapter.ResetMovementPreview();
            int callsAfterReset = fakeContext.TryGetHostCalls;
            Assert.True(callsAfterReset > 0);

            // Repeated frames must reuse cached MVPT parameters with zero IArchiveContext traversals.
            for (int frame = 0; frame < 10; frame++)
            {
                vilAdapter.UpdateMovementPreview(1.0);
                Matrix m = vilAdapter.LocalWorld(null);
                Assert.Equal(2f, m.M42, 3);
            }

            Assert.Equal(callsAfterReset, fakeContext.TryGetHostCalls);

            // Updating MVPT and calling ResetMovementPreview refreshes the cache.
            childMvpt.ZoneRadius = 10f;
            vilAdapter.ResetMovementPreview();
            Assert.True(fakeContext.TryGetHostCalls > callsAfterReset);

            vilAdapter.UpdateMovementPreview(1.0);
            Matrix updated = vilAdapter.LocalWorld(null);
            // At angle 0 degrees (localFrameCounter == 0): X == 10 + 10 == 20.
            Assert.Equal(20f, updated.M41, 2);
        }
        finally
        {
            EntityRenderAdapter.MovementPreview = prevPreview;
        }
    }

    [Fact]
    public void EntityRenderAdapter_ResolveDriverAdapter_CachesRegisteredAndFallbackAndInvalidatesOnRegistryChange()
    {
        var fakeContext = new FakeArchiveContext();
        var driverSimp = new AssetSIMP("DRIVER_SIMP", new Vector3(5f, 0f, 0f), AssetTemplate.Simple_Object)
        {
            assetID = 0x2201u,
        };
        var drivenSimp = new AssetSIMP("DRIVEN_SIMP", new Vector3(7f, 0f, 0f), AssetTemplate.Null)
        {
            assetID = 0x2202u,
            Links =
            [
                new Link(GameVersion.BFBB)
                {
                    EventSendBFBB = BFBBEvent.Drivenby,
                    TargetAsset = driverSimp.assetID,
                }
            ],
        };
        fakeContext.AddAsset(driverSimp, "DRIVER_SIMP");
        fakeContext.AddAsset(drivenSimp, "DRIVEN_SIMP");

        var assetRenderer = new AssetRenderer(null, null, null, fakeContext) { PauseMatrixRecalculation = true };
        var adapter = new InspectableEntityRenderAdapter(drivenSimp, assetRenderer, fakeContext);
        adapter.ResetMovementPreview();

        // 1. Driver not registered: fallback adapter is created once and reused across frames without extra lookups.
        int lookups0 = assetRenderer.RenderAdapterLookupCount;
        var fallback1 = adapter.ResolveDriverForTest(null);
        Assert.NotNull(fallback1);
        Assert.Equal(lookups0 + 1, assetRenderer.RenderAdapterLookupCount);

        for (int i = 0; i < 5; i++)
            Assert.Same(fallback1, adapter.ResolveDriverForTest(null));
        Assert.Equal(lookups0 + 1, assetRenderer.RenderAdapterLookupCount);

        // 2. Register driver adapter: version bumps, cache invalidates, registered adapter is returned and cached.
        var registeredDriverAdapter = new EntityRenderAdapter(driverSimp, assetRenderer, fakeContext);
        assetRenderer.AddRenderAdapter(registeredDriverAdapter);

        var resolved2 = adapter.ResolveDriverForTest(null);
        Assert.Same(registeredDriverAdapter, resolved2);
        int lookupsAfterRegister = assetRenderer.RenderAdapterLookupCount;
        Assert.Equal(lookups0 + 2, lookupsAfterRegister);

        for (int i = 0; i < 5; i++)
            Assert.Same(registeredDriverAdapter, adapter.ResolveDriverForTest(null));
        Assert.Equal(lookupsAfterRegister, assetRenderer.RenderAdapterLookupCount);

        // 3. Remove driver adapter: version bumps, cache invalidates, falls back again without returning stale adapter.
        assetRenderer.RemoveRenderAdapter(driverSimp.assetID);
        var fallback3 = adapter.ResolveDriverForTest(null);
        Assert.NotNull(fallback3);
        Assert.NotSame(registeredDriverAdapter, fallback3);
        Assert.Equal(lookupsAfterRegister + 1, assetRenderer.RenderAdapterLookupCount);
    }
}
