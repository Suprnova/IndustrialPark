using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public sealed class HostFirstArchiveSessionTests
{
    private sealed class MinimalHostSession : IArchiveSession
    {
        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "/levels/test.hip";
        public string LevelName { get; set; } = "TEST";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.PlayStation2;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => SelectedHostList.Count > 0;
        public int SelectedLayerIndex { get; set; }

        public List<AssetHost> HostList { get; } = [];
        public List<AssetHost> SelectedHostList { get; } = [];
        public List<AssetHost> DependentHostsToReturn { get; } = [];
        public List<(IReadOnlyList<AssetHost> Hosts, bool Hard)> Commits { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }

        public IEnumerable<AssetHost> Hosts => HostList;
        public IEnumerable<AssetType> AssetTypes => HostList.Select(h => h.AssetType).Distinct();
        public IEnumerable<AssetHost> SelectedHosts => SelectedHostList;
        public IEnumerable<uint> SelectedAssetIDs => SelectedHostList.Select(h => h.AssetID);

        public bool ContainsAsset(uint assetID) => HostList.Any(h => h.AssetID == assetID);
        public bool IsSameArchive(Archive other) => false;
        public void BeginTransaction() => BeginTransactionCount++;
        public void EndTransaction() => EndTransactionCount++;
        public IDisposable BeginTransactionScope() => new NoOpDisposable();

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            if (hosts == null)
                return;

            Commits.Add((hosts.ToList(), hard));
            UnsavedChanges = true;
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            if (destination == null)
                return;

            foreach (var dep in DependentHostsToReturn)
                destination.Add(dep);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class NoOpDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class FakeRenderContext : IRenderContext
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

        public List<AssetHost> CalculatedHosts { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(AssetHost host)
        {
            if (host != null)
                CalculatedHosts.Add(host);
        }

        public void CalculateTransformation(LegacyAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
    }

    private static AssetHost CreateEvilHopMarkerHost(uint id, string name, Platform platform, float x = 0f, float y = 0f, float z = 0f)
    {
        var marker = new MarkerAsset
        {
            Id = new AssetId(id),
            Name = name,
            Position = new System.Numerics.Vector3(x, y, z)
        };
        return AssetHost.FromEvilHop(marker, GameVersion.BFBB, platform);
    }

    [Fact]
    public void IArchiveSession_CommitsEvilHopOnlyHosts_WithoutDroppingThem()
    {
        var ps2MarkerHost = CreateEvilHopMarkerHost(0xAA000001u, "EVIL_MRKR_PS2", Platform.PlayStation2, 1f, 2f, 3f);
        Assert.True(ps2MarkerHost.IsEvilHopBacked);
        Assert.Null(ps2MarkerHost.LegacyAsset);

        var session = new MinimalHostSession { Platform = Platform.PlayStation2 };
        session.HostList.Add(ps2MarkerHost);
        session.SelectedHostList.Add(ps2MarkerHost);

        IArchiveSession iface = session;
        iface.CommitAssetPropertyChanges([ps2MarkerHost], hard: true);

        Assert.Single(session.Commits);
        Assert.True(session.Commits[0].Hard);
        AssetHost committed = Assert.Single(session.Commits[0].Hosts);
        Assert.Same(ps2MarkerHost, committed);
        Assert.Equal(Platform.PlayStation2, committed.Platform);
        Assert.True(session.UnsavedChanges);
    }

    [Fact]
    public void IArchiveSession_LegacyDefaultProjections_ReturnOnlyLegacyBackedHosts_AndPreserveNativeHosts()
    {
        var evilHost = CreateEvilHopMarkerHost(0xBB000001u, "NATIVE_MRKR", Platform.Xbox);
        var legacyTrig = new AssetSIMP("LEGACY_XBOX_SIMP", Vector3.Zero, AssetTemplate.Simple_Object);
        var legacyHost = AssetHost.FromLegacy(legacyTrig, Platform.Xbox, legacyTrig.alignment);
        var untrackedLegacy = new AssetSIMP("UNTRACKED_SIMP", Vector3.Zero, AssetTemplate.Simple_Object);

        var evilDependent = CreateEvilHopMarkerHost(0xBB000002u, "NATIVE_DEP_MRKR", Platform.Xbox);
        var legacyDependent = new AssetSIMP("LEGACY_DEP_SIMP", Vector3.Zero, AssetTemplate.Simple_Object);
        var legacyDependentHost = AssetHost.FromLegacy(legacyDependent, Platform.Xbox, legacyDependent.alignment);

        var session = new MinimalHostSession { Platform = Platform.Xbox };
        session.HostList.AddRange([evilHost, legacyHost]);
        session.SelectedHostList.AddRange([evilHost, legacyHost]);
        session.DependentHostsToReturn.AddRange([evilDependent, legacyDependentHost]);

        IArchiveSession iface = session;

        // Assets and SelectedAssets project only legacy-backed hosts without mutating or dropping native hosts.
        Assert.Equal(2, iface.Hosts.Count());
        Assert.Single(iface.Assets, legacyTrig);
        Assert.Equal(2, iface.SelectedHosts.Count());
        Assert.Single(iface.SelectedAssets, legacyTrig);

        // ContainsAsset(Asset) delegates to ContainsAsset(uint).
        Assert.True(iface.ContainsAsset(legacyTrig));
        Assert.False(iface.ContainsAsset(untrackedLegacy));
        Assert.False(iface.ContainsAsset((LegacyAsset)null));

        // Legacy CommitAssetPropertyChanges resolves existing hosts from Hosts (preserving Platform.Xbox)
        // and does not fabricate Platform.GameCube wrappers for untracked legacy assets.
        iface.CommitAssetPropertyChanges([legacyTrig, untrackedLegacy], hard: false);
        Assert.Single(session.Commits);
        AssetHost committed = Assert.Single(session.Commits[0].Hosts);
        Assert.Same(legacyHost, committed);
        Assert.Equal(Platform.Xbox, committed.Platform);

        // CollectReferencedTransformAssets delegates to CollectReferencedTransformHosts and filters to LegacyAsset.
        var legacyDeps = new List<LegacyAsset>();
        iface.CollectReferencedTransformAssets(new HashSet<uint>(), new HashSet<uint>(), legacyDeps);
        Assert.Single(legacyDeps, legacyDependent);
        Assert.Equal(2, session.DependentHostsToReturn.Count);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.Xbox)]
    public void SelectionAndGizmoFlow_PreservesNonGameCubePlatformMetadata_ForEvilHopAndLegacyHosts(Platform platform)
    {
        var selectionManager = new AssetSelectionManager();
        var evilMarkerHost = CreateEvilHopMarkerHost(0xCC000001u, $"EVIL_MRKR_{platform}", platform, 0f, 0f, 0f);
        var legacyTrig = new AssetSIMP($"LEGACY_SIMP_{platform}", new Vector3(4f, 0f, 0f), AssetTemplate.Simple_Object);
        var legacyHost = AssetHost.FromLegacy(legacyTrig, platform, legacyTrig.alignment);

        selectionManager.SetSelected([evilMarkerHost, legacyHost]);

        Assert.Equal(2, selectionManager.SelectedAssetCount);
        Assert.Equal(2, selectionManager.SelectedHosts.Count);
        Assert.All(selectionManager.SelectedHosts, h => Assert.Equal(platform, h.Platform));
        Assert.Single(selectionManager.SelectedAssets, legacyTrig);

        var session = new MinimalHostSession { Platform = platform };
        session.HostList.AddRange([evilMarkerHost, legacyHost]);
        session.SelectedHostList.AddRange(selectionManager.SelectedHosts);

        var renderContext = new FakeRenderContext();
        var gizmoManager = new GizmoManager(
            getSelectedHosts: () => selectionManager.SelectedHosts,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session])
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = gizmoManager.UpdateActiveGizmos(new Vector3(2f, 0f, -12f), out _);
        Assert.NotNull(gizmos);

        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);
        gizmoManager.TrySelectGizmo(new Ray(xGizmo.Position - Vector3.UnitZ * 5f, Vector3.UnitZ));
        Assert.True(gizmoManager.IsMovingGizmo);

        gizmoManager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);
        gizmoManager.FinishGizmoMovement();

        Assert.False(gizmoManager.IsMovingGizmo);
        Assert.Equal(1, session.BeginTransactionCount);
        Assert.Equal(1, session.EndTransactionCount);
        Assert.Single(session.Commits);
        Assert.Equal(2, session.Commits[0].Hosts.Count);
        Assert.Contains(evilMarkerHost, session.Commits[0].Hosts);
        Assert.Contains(legacyHost, session.Commits[0].Hosts);
        Assert.All(session.Commits[0].Hosts, h => Assert.Equal(platform, h.Platform));
        Assert.All(renderContext.CalculatedHosts, h => Assert.Equal(platform, h.Platform));
    }

    [Fact]
    public void AssetSelectionManagerAndGizmoManager_HaveNoParallelLegacySetOrLegacyConstructor()
    {
        FieldInfo[] selectionFields = typeof(AssetSelectionManager)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.DoesNotContain(selectionFields, f => f.FieldType == typeof(HashSet<LegacyAsset>));

        MethodInfo[] selectionMethods = typeof(AssetSelectionManager)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public);
        Assert.DoesNotContain(selectionMethods, m =>
            (m.Name == nameof(AssetSelectionManager.SetSelected) || m.Name == nameof(AssetSelectionManager.Unselect)) &&
            m.GetParameters().Any(p => p.ParameterType == typeof(IEnumerable<LegacyAsset>)));

        ConstructorInfo[] gizmoCtors = typeof(GizmoManager).GetConstructors(BindingFlags.Instance | BindingFlags.Public);
        ConstructorInfo singleCtor = Assert.Single(gizmoCtors);
        Assert.Equal(typeof(Func<IEnumerable<AssetHost>>), singleCtor.GetParameters()[0].ParameterType);
    }
}
