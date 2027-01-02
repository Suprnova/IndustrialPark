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
        private readonly Dictionary<uint, string> _names = new();

        public int TryGetAssetCalls { get; private set; }

        public void AddAsset(Asset asset, string name = null)
        {
            _assets[asset.assetID] = asset;
            if (name != null)
                _names[asset.assetID] = name;
        }

        public bool AssetExists(uint assetId) => _assets.ContainsKey(assetId);

        public string GetAssetName(uint assetId) =>
            _names.TryGetValue(assetId, out var name) ? name : $"0x{assetId:X8}";

        public bool ContainsAssetInOpenArchives(uint assetId) => _assets.ContainsKey(assetId);

        public bool TryGetHost(uint assetId, out IndustrialPark.Archives.AssetHost host)
        {
            host = null;
            return false;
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
    public void EntityAssetAndDupc_DoNotImplementRenderableOrClickableInterfaces()
    {
        Assert.False(typeof(IRenderableAsset).IsAssignableFrom(typeof(EntityAsset)));
        Assert.False(typeof(IClickableAsset).IsAssignableFrom(typeof(EntityAsset)));
        Assert.True(typeof(IPositionableAsset).IsAssignableFrom(typeof(EntityAsset)));

        Assert.False(typeof(IRenderableAsset).IsAssignableFrom(typeof(AssetDUPC)));
        Assert.False(typeof(IClickableAsset).IsAssignableFrom(typeof(AssetDUPC)));
        Assert.True(typeof(IPositionableAsset).IsAssignableFrom(typeof(AssetDUPC)));
    }

    [Fact]
    public void AssetRenderer_RegistersEntityAndDupcViaSideTableAdapters_AndSupportsRayPicking()
    {
        var renderContext = new RecordingRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        var sr = CreateUninitializedSharpRenderer(assetRenderer);

        var plat = new AssetPLAT("TEST_PLAT", new Vector3(0f, 0f, 0f), AssetTemplate.Platform) { assetID = 0x1001u };
        var dupc = new AssetDUPC("TEST_DUPC", new Vector3(10f, 0f, 0f)) { assetID = 0x1002u };

        assetRenderer.AddAssetToRenderable(plat);
        assetRenderer.AddAssetToRenderable(dupc);

        Assert.True(assetRenderer.TryGetRenderAdapter(plat.assetID, out var platRender));
        Assert.IsType<PlatEntityRenderAdapter>(platRender);
        Assert.True(assetRenderer.TryGetPickAdapter(plat.assetID, out var platPick));
        Assert.Same(platRender, platPick);

        Assert.True(assetRenderer.TryGetRenderAdapter(dupc.assetID, out var dupcRender));
        Assert.IsType<DupcRenderAdapter>(dupcRender);
        Assert.True(assetRenderer.TryGetPickAdapter(dupc.assetID, out _));

        platRender.CalculateTransformation(sr);
        dupcRender.CalculateTransformation(sr);

        Assert.True(assetRenderer.TryGetBoundingBox(plat.assetID, out var platBounds));
        Assert.True(platBounds.Maximum.X > platBounds.Minimum.X);

        var rayAtPlat = new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ);
        var clicked = assetRenderer.GetClickedAsset(sr, rayAtPlat, selectionFilter: null);
        Assert.Same(plat, clicked);

        assetRenderer.RemoveAssetFromRenderable(plat);
        Assert.False(assetRenderer.TryGetRenderAdapter(plat.assetID, out _));
        Assert.False(assetRenderer.TryGetPickAdapter(plat.assetID, out _));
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
        var mvpt = new AssetMVPT("PATROL_MVPT", new Vector3(12f, 3f, 4f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = 0x2001u,
            ZoneRadius = 5f,
            Delay = 0f,
        };
        fakeContext.AddAsset(mvpt, "PATROL_MVPT");

        var motion = new Motion_MovePoint(GameVersion.BFBB, Vector3.Zero)
        {
            MovePoint = mvpt.assetID,
            Speed = 10f,
        };
        motion.Reset(fakeContext);
        var translated = motion.PlatLocalTranslation();
        Assert.Equal(12f, translated.M41, 3);
        Assert.Equal(3f, translated.M42, 3);
        Assert.Equal(4f, translated.M43, 3);

        var vil = new AssetVIL("TEST_VIL", Vector3.Zero, AssetTemplate.Fodder, mvpt.assetID) { assetID = 0x2002u };
        var renderer = new AssetRenderer(null, null, null, fakeContext);
        var vilAdapter = new VilEntityRenderAdapter(vil, renderer, fakeContext);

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
        var existing = new AssetFOG("EXISTING_CNTR") { assetID = 0x3001u };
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

        // AssetFOG.Verify with injected service checks link references cleanly
        var badCounter = new AssetFOG("BAD_CNTR")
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
        var plat = new AssetPLAT("META_PLAT", Vector3.Zero, AssetTemplate.Platform) { assetID = 0x4001u };
        var descriptor = DynamicTypeDescriptor.Create(plat);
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
        var flagsProp = props["PlatformFlags"];
        Assert.NotNull(flagsProp);
        var bitmask = Assert.IsType<FlagBitmask>(flagsProp.GetValue(plat));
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
        var plat = new AssetPLAT("LINK_PLAT", Vector3.Zero, AssetTemplate.Platform) { assetID = 0x5001u };
        var wrapped = DynamicTypeDescriptor.Create(plat);
        var newLinks = new[] { new Link(GameVersion.BFBB) };
        fakeLinkService.ReturnLinks = newLinks;

        var linkEditor = new LinkListEditor();
        var linkProp = TypeDescriptor.GetProperties(wrapped)["Links"];
        var resultLinks = linkEditor.EditValue(new SimpleTypeDescriptorContext(wrapped, linkProp), provider, plat.Links);

        Assert.Same(newLinks, resultLinks);
        Assert.Equal(LinkType.Normal, fakeLinkService.LastContext.LinkType);
        Assert.Equal(0x5001u, fakeLinkService.LastContext.OwnerAssetID);
        Assert.Equal(plat.game, fakeLinkService.LastContext.Game);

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
        var plat = new AssetPLAT("ATTACH_PLAT", new Vector3(12f, 24f, 36f), AssetTemplate.Platform)
        {
            assetID = 0x6001u,
        };
        var sfx = new AssetSFX("ATTACH_SFX", Vector3.Zero, GameVersion.BFBB, AssetTemplate.SFX_OnRadius)
        {
            assetID = 0x6002u,
            PlayIn3D = true,
            UseAttach = true,
            Attach = plat.assetID,
            InnerRadius = 2f,
            GetAttach = id => id == plat.assetID ? plat : null,
        };

        var sfxAdapter = new SfxRenderAdapter(sfx);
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
        var childMvpt = new AssetMVPT("CHILD_MVPT", new Vector3(10f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = 0x2102u,
            ZoneRadius = 5f,
            Delay = 0f,
        };
        var rootMvpt = new AssetMVPT("ROOT_MVPT", Vector3.Zero, GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = 0x2101u,
            ZoneRadius = -1f,
            NextMovePoints = [new AssetID(childMvpt.assetID)],
        };
        fakeContext.AddAsset(rootMvpt, "ROOT_MVPT");
        fakeContext.AddAsset(childMvpt, "CHILD_MVPT");

        var vil = new AssetVIL("CACHED_VIL", Vector3.Zero, AssetTemplate.Fodder, rootMvpt.assetID) { assetID = 0x2103u };
        var renderer = new AssetRenderer(null, null, null, fakeContext);
        var vilAdapter = new VilEntityRenderAdapter(vil, renderer, fakeContext);

        bool prevPreview = EntityRenderAdapter.MovementPreview;
        try
        {
            EntityRenderAdapter.MovementPreview = true;
            vilAdapter.ResetMovementPreview();
            int callsAfterReset = fakeContext.TryGetAssetCalls;
            Assert.True(callsAfterReset > 0);

            // Repeated frames must reuse cached MVPT parameters with zero IArchiveContext traversals.
            for (int frame = 0; frame < 10; frame++)
            {
                vilAdapter.UpdateMovementPreview(1.0);
                Matrix m = vilAdapter.LocalWorld(null);
                Assert.Equal(2f, m.M42, 3);
            }

            Assert.Equal(callsAfterReset, fakeContext.TryGetAssetCalls);

            // Updating MVPT and calling ResetMovementPreview refreshes the cache.
            childMvpt.ZoneRadius = 10f;
            vilAdapter.ResetMovementPreview();
            Assert.True(fakeContext.TryGetAssetCalls > callsAfterReset);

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
        var driverPlat = new AssetPLAT("DRIVER_PLAT", new Vector3(5f, 0f, 0f), AssetTemplate.Platform)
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
                    TargetAsset = driverPlat.assetID,
                }
            ],
        };
        fakeContext.AddAsset(driverPlat, "DRIVER_PLAT");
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
        var registeredDriverAdapter = new PlatEntityRenderAdapter(driverPlat, assetRenderer, fakeContext);
        assetRenderer.AddRenderAdapter(registeredDriverAdapter);

        var resolved2 = adapter.ResolveDriverForTest(null);
        Assert.Same(registeredDriverAdapter, resolved2);
        int lookupsAfterRegister = assetRenderer.RenderAdapterLookupCount;
        Assert.Equal(lookups0 + 2, lookupsAfterRegister);

        for (int i = 0; i < 5; i++)
            Assert.Same(registeredDriverAdapter, adapter.ResolveDriverForTest(null));
        Assert.Equal(lookupsAfterRegister, assetRenderer.RenderAdapterLookupCount);

        // 3. Remove driver adapter: version bumps, cache invalidates, falls back again without returning stale adapter.
        assetRenderer.RemoveRenderAdapter(driverPlat.assetID);
        var fallback3 = adapter.ResolveDriverForTest(null);
        Assert.NotNull(fallback3);
        Assert.NotSame(registeredDriverAdapter, fallback3);
        Assert.Equal(lookupsAfterRegister + 1, assetRenderer.RenderAdapterLookupCount);
    }
}
