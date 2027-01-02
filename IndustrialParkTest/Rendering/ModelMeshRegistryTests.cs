using IndustrialPark;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Rendering;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest.Rendering;

public class ModelMeshRegistryTests
{
    private static readonly FieldInfo VertexBufferField =
        typeof(SharpMesh).GetField("VertexBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private sealed class TrackingFakeBuffer : Buffer
    {
        private readonly Action _onDispose;
        private int _disposeCount;

        public TrackingFakeBuffer(int id, Action onDispose = null) : base(new IntPtr(id))
        {
            _onDispose = onDispose;
            GC.SuppressFinalize(this);
        }

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        protected override void Dispose(bool disposing)
        {
            Interlocked.Increment(ref _disposeCount);
            NativePointer = IntPtr.Zero;
            _onDispose?.Invoke();
        }
    }

    private static (SharpMesh Mesh, TrackingFakeBuffer Buffer) CreateTrackedTestMesh(int id, Action onDispose = null)
    {
        var mesh = (SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh));
        var buffer = new TrackingFakeBuffer(id, onDispose);
        VertexBufferField.SetValue(mesh, buffer);
        return (mesh, buffer);
    }

    [Fact]
    public void ModelMeshRegistry_GetEnumerator_ReturnsSnapshotSafeAgainstMutation()
    {
        using var registry = new ModelMeshRegistry();
        var (mesh1, buf1) = CreateTrackedTestMesh(1);
        var (mesh2, buf2) = CreateTrackedTestMesh(2);
        var (mesh3, buf3) = CreateTrackedTestMesh(3);

        registry.Track(mesh1);
        registry.Track(mesh2);

        var enumerated = new List<SharpMesh>();
        foreach (SharpMesh mesh in registry)
        {
            enumerated.Add(mesh);
            registry.Track(mesh3);
            registry.Untrack(mesh1);
        }

        Assert.Equal(2, enumerated.Count);
        Assert.Contains(mesh1, enumerated);
        Assert.Contains(mesh2, enumerated);
        Assert.DoesNotContain(mesh3, enumerated);

        Assert.DoesNotContain(mesh1, registry);
        Assert.Contains(mesh2, registry);
        Assert.Contains(mesh3, registry);

        mesh1.Dispose();
        registry.DisposeAll();
        Assert.Equal(1, buf1.DisposeCount);
        Assert.Equal(1, buf2.DisposeCount);
        Assert.Equal(1, buf3.DisposeCount);
    }

    [Fact]
    public void ModelMeshRegistry_DisposeAll_DisposesOutsideLockPreventingCrossThreadDeadlock()
    {
        using var registry = new ModelMeshRegistry();
        var (replacementMesh, replacementBuffer) = CreateTrackedTestMesh(200);
        bool crossThreadOpsCompleted = false;
        SharpMesh targetMesh = null;

        var (mesh, buffer) = CreateTrackedTestMesh(100, onDispose: () =>
        {
            // Execute Untrack and Track from a different thread while DisposeAll is disposing.
            // If DisposeAll held the lock while calling mesh.Dispose(), this would deadlock.
            var worker = Task.Run(() =>
            {
                registry.Untrack(targetMesh);
                registry.Track(replacementMesh);
            });
            crossThreadOpsCompleted = worker.Wait(TimeSpan.FromSeconds(5));
        });
        targetMesh = mesh;

        registry.Track(mesh);
        registry.DisposeAll();

        Assert.True(crossThreadOpsCompleted, "Cross-thread Untrack/Track during DisposeAll timed out (possible deadlock).");
        Assert.Equal(1, buffer.DisposeCount);
        Assert.Equal(0, replacementBuffer.DisposeCount);
        Assert.Contains(replacementMesh, registry);

        registry.DisposeAll();
        Assert.Equal(1, replacementBuffer.DisposeCount);
        Assert.Empty(registry);
    }

    [Fact]
    public async Task ModelMeshRegistry_ConcurrentTrackDisposeAllAndEnumerate_ThrowsNoExceptionsAndDisposesEveryMesh()
    {
        using var registry = new ModelMeshRegistry();
        var allBuffers = new ConcurrentBag<TrackingFakeBuffer>();
        var exceptions = new ConcurrentQueue<Exception>();
        int nextId = 1;
        CancellationToken ct = TestContext.Current.CancellationToken;

        const int trackerThreads = 4;
        const int meshesPerTracker = 150;
        using var trackingDone = new ManualResetEventSlim(false);

        var trackerTasks = new Task[trackerThreads];
        for (int t = 0; t < trackerThreads; t++)
        {
            trackerTasks[t] = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < meshesPerTracker; i++)
                    {
                        int id = Interlocked.Increment(ref nextId);
                        var (mesh, buffer) = CreateTrackedTestMesh(id);
                        allBuffers.Add(buffer);
                        registry.Track(mesh);
                        if ((i & 7) == 0)
                            Thread.Yield();
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }, ct);
        }

        Task disposerTask = Task.Run(() =>
        {
            try
            {
                while (!trackingDone.IsSet)
                {
                    registry.DisposeAll();
                    Thread.Yield();
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        Task enumeratorTask = Task.Run(() =>
        {
            try
            {
                while (!trackingDone.IsSet)
                {
                    int seen = 0;
                    foreach (SharpMesh mesh in registry)
                    {
                        if (mesh != null)
                            seen++;
                    }
                    _ = registry.Count;
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        await Task.WhenAll(trackerTasks);
        trackingDone.Set();
        await Task.WhenAll(disposerTask, enumeratorTask);

        // Final cleanup disposes any meshes tracked after the last background DisposeAll.
        registry.DisposeAll();

        Assert.Empty(exceptions);
        Assert.Empty(registry);
        Assert.Equal(trackerThreads * meshesPerTracker, allBuffers.Count);
        foreach (TrackingFakeBuffer buffer in allBuffers)
            Assert.True(buffer.DisposeCount >= 1, "Every tracked mesh must be disposed.");
    }

    [Fact]
    public async Task ModelMeshRegistry_ConcurrentTrackUntrackDisposeAllAndEnumerate_HasZeroExceptionsAndDisposesAllTrackedMeshes()
    {
        using var registry = new ModelMeshRegistry();
        var trackedBuffers = new ConcurrentBag<TrackingFakeBuffer>();
        var untrackedMeshes = new ConcurrentBag<(SharpMesh Mesh, TrackingFakeBuffer Buffer)>();
        var exceptions = new ConcurrentQueue<Exception>();
        int nextId = 10000;
        CancellationToken ct = TestContext.Current.CancellationToken;

        const int workerCount = 4;
        const int iterationsPerWorker = 150;
        using var workersDone = new ManualResetEventSlim(false);

        var workerTasks = new Task[workerCount];
        for (int w = 0; w < workerCount; w++)
        {
            workerTasks[w] = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < iterationsPerWorker; i++)
                    {
                        int id = Interlocked.Increment(ref nextId);
                        var (mesh, buffer) = CreateTrackedTestMesh(id);
                        registry.Track(mesh);

                        if ((i & 1) == 0)
                        {
                            // If we win the race to Untrack before DisposeAll grabs it, we own disposal.
                            if (registry.Untrack(mesh))
                                untrackedMeshes.Add((mesh, buffer));
                            else
                                trackedBuffers.Add(buffer);
                        }
                        else
                        {
                            trackedBuffers.Add(buffer);
                        }
                    }
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }, ct);
        }

        Task disposerTask = Task.Run(() =>
        {
            try
            {
                while (!workersDone.IsSet)
                {
                    registry.DisposeAll();
                    Thread.Yield();
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        Task enumeratorTask = Task.Run(() =>
        {
            try
            {
                while (!workersDone.IsSet)
                {
                    foreach (SharpMesh mesh in registry)
                        _ = registry.Contains(mesh);
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        await Task.WhenAll(workerTasks);
        workersDone.Set();
        await Task.WhenAll(disposerTask, enumeratorTask);

        registry.DisposeAll();

        Assert.Empty(exceptions);
        Assert.Empty(registry);
        foreach (TrackingFakeBuffer buffer in trackedBuffers)
            Assert.True(buffer.DisposeCount >= 1, "Every mesh left in registry must be disposed.");

        foreach (var (mesh, buffer) in untrackedMeshes)
        {
            Assert.Equal(0, buffer.DisposeCount);
            mesh.Dispose();
            Assert.Equal(1, buffer.DisposeCount);
        }
    }

    [Fact]
    public void ModelMeshRegistry_NoOpMutations_PreserveEnumeratedCount()
    {
        using var registry = new ModelMeshRegistry();
        const int meshCount = 1000;
        var meshes = new SharpMesh[meshCount];
        for (int i = 0; i < meshCount; i++)
        {
            var (mesh, _) = CreateTrackedTestMesh(20000 + i);
            meshes[i] = mesh;
            registry.Track(mesh);
        }

        int initialCount = 0;
        foreach (SharpMesh _ in registry)
            initialCount++;
        Assert.Equal(meshCount, initialCount);

        // No-op mutations must not alter tracked entries.
        Assert.False(registry.Track(meshes[0]));
        var (untrackedMesh, _) = CreateTrackedTestMesh(30000);
        Assert.False(registry.Untrack(untrackedMesh));
        registry.ExceptWith([untrackedMesh]);
        registry.IntersectWith(meshes);
        registry.UnionWith([meshes[0]]);

        int afterCount = 0;
        foreach (SharpMesh _ in registry)
            afterCount++;
        Assert.Equal(meshCount, afterCount);

        untrackedMesh.Dispose();
        registry.DisposeAll();
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ModelMeshRegistry_RepeatedEnumerations_ReuseCachedSnapshotWithoutPerEnumerationArrayAllocations()
    {
        using var registry = new ModelMeshRegistry();
        const int meshCount = 1000;
        var meshes = new SharpMesh[meshCount];
        for (int i = 0; i < meshCount; i++)
        {
            var (mesh, _) = CreateTrackedTestMesh(20000 + i);
            meshes[i] = mesh;
            registry.Track(mesh);
        }

        // Prime the cached snapshot and JIT/tiering before measuring allocations.
        int warmupCount = 0;
        foreach (SharpMesh _ in registry)
            warmupCount++;
        Assert.Equal(meshCount, warmupCount);

        // No-op mutations must not invalidate the cached snapshot.
        Assert.False(registry.Track(meshes[0]));
        var (untrackedMesh, _) = CreateTrackedTestMesh(30000);
        Assert.False(registry.Untrack(untrackedMesh));
        registry.ExceptWith([untrackedMesh]);
        registry.IntersectWith(meshes);
        registry.UnionWith([meshes[0]]);

        const int iterations = 50;
        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        int totalSeen = 0;
        for (int iter = 0; iter < iterations; iter++)
        {
            foreach (SharpMesh _ in registry)
                totalSeen++;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

        Assert.Equal(meshCount * iterations, totalSeen);
        // Uncached enumeration of 1,000 references allocates ~8,024 B per call (>400 KB across 50 calls).
        // With a cached snapshot, only the lightweight array enumerator is allocated (~32 B per call).
        Assert.True(allocated < 8000, $"Expected cached snapshot reuse (<8,000 B across {iterations} enumerations), but allocated {allocated:N0} B.");

        untrackedMesh.Dispose();
        registry.DisposeAll();
    }

    [Fact]
    public void ModelMeshRegistry_AllMutatingSetOperations_InvalidateCachedSnapshotWhilePreservingInFlightEnumerators()
    {
        using var registry = new ModelMeshRegistry();
        var (m1, _) = CreateTrackedTestMesh(40001);
        var (m2, _) = CreateTrackedTestMesh(40002);
        var (m3, _) = CreateTrackedTestMesh(40003);
        var (m4, _) = CreateTrackedTestMesh(40004);

        static HashSet<SharpMesh> EnumerateToSet(ModelMeshRegistry r)
        {
            var set = new HashSet<SharpMesh>();
            foreach (SharpMesh m in r)
                set.Add(m);
            return set;
        }

        // Initial empty snapshot.
        Assert.Empty(EnumerateToSet(registry));

        // Track invalidates empty snapshot.
        Assert.True(registry.Track(m1));
        Assert.Equal([m1], EnumerateToSet(registry));

        // Hold an in-flight enumerator across Track; it must keep seeing only {m1}.
        using (var inFlight = registry.GetEnumerator())
        {
            Assert.True(registry.Track(m2));
            var seen = new HashSet<SharpMesh>();
            while (inFlight.MoveNext())
                seen.Add(inFlight.Current);
            Assert.Equal([m1], seen);
        }
        Assert.Equal([m1, m2], EnumerateToSet(registry));

        // Untrack invalidates snapshot.
        Assert.True(registry.Untrack(m1));
        Assert.Equal([m2], EnumerateToSet(registry));

        // UnionWith invalidates snapshot.
        registry.UnionWith([m2, m3, m4]);
        Assert.Equal([m2, m3, m4], EnumerateToSet(registry));

        // ExceptWith invalidates snapshot.
        registry.ExceptWith([m4]);
        Assert.Equal([m2, m3], EnumerateToSet(registry));

        // IntersectWith invalidates snapshot.
        registry.IntersectWith([m3, m4]);
        Assert.Equal([m3], EnumerateToSet(registry));

        // SymmetricExceptWith with same-count element swap ({m3} ^ {m3, m1} = {m1}) must invalidate snapshot.
        registry.SymmetricExceptWith([m3, m1]);
        Assert.Equal([m1], EnumerateToSet(registry));

        // Clear invalidates snapshot.
        registry.Clear();
        Assert.Empty(EnumerateToSet(registry));

        // DisposeAll invalidates snapshot and disposes remaining meshes.
        registry.Track(m2);
        Assert.Equal([m2], EnumerateToSet(registry));
        registry.DisposeAll();
        Assert.Empty(EnumerateToSet(registry));

        m1.Dispose();
        m3.Dispose();
        m4.Dispose();
    }

    [Fact]
    public async Task ModelMeshRegistry_ConcurrentSetMutationsAndEnumeration_ThrowsNoExceptions()
    {
        using var registry = new ModelMeshRegistry();
        var exceptions = new ConcurrentQueue<Exception>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var pool = new SharpMesh[64];
        for (int i = 0; i < pool.Length; i++)
            pool[i] = CreateTrackedTestMesh(50000 + i).Mesh;

        using var done = new ManualResetEventSlim(false);

        Task mutator = Task.Run(() =>
        {
            try
            {
                for (int round = 0; round < 100; round++)
                {
                    registry.UnionWith(pool[..32]);
                    registry.SymmetricExceptWith(pool[16..48]);
                    registry.ExceptWith(pool[..16]);
                    registry.IntersectWith(pool[24..64]);
                    registry.Clear();
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        Task enumerator = Task.Run(() =>
        {
            try
            {
                while (!done.IsSet)
                {
                    foreach (SharpMesh mesh in registry)
                        Assert.NotNull(mesh);
                }
            }
            catch (Exception ex)
            {
                exceptions.Enqueue(ex);
            }
        }, ct);

        await mutator;
        done.Set();
        await enumerator;

        Assert.Empty(exceptions);
        registry.Clear();
        foreach (SharpMesh mesh in pool)
            mesh.Dispose();
    }

    [Fact]
    public void ModelMeshRegistry_Version_IncrementsOnAllMutationsAndStaysStableOnNoOps()
    {
        using var registry = new ModelMeshRegistry();
        var (m1, _) = CreateTrackedTestMesh(60001);
        var (m2, _) = CreateTrackedTestMesh(60002);
        var (m3, _) = CreateTrackedTestMesh(60003);
        var (m4, _) = CreateTrackedTestMesh(60004);

        long v = registry.Version;
        Assert.Equal(0, v);

        // No-op Clear / DisposeAll / Untrack on empty registry do not increment Version.
        registry.Clear();
        registry.DisposeAll();
        Assert.False(registry.Untrack(m1));
        Assert.Equal(v, registry.Version);

        // Track increments Version; duplicate Track does not.
        Assert.True(registry.Track(m1));
        Assert.Equal(++v, registry.Version);
        Assert.False(registry.Track(m1));
        Assert.Equal(v, registry.Version);

        // Untrack increments Version; missing Untrack does not.
        Assert.True(registry.Untrack(m1));
        Assert.Equal(++v, registry.Version);
        Assert.False(registry.Untrack(m1));
        Assert.Equal(v, registry.Version);

        // UnionWith increments Version only when elements are added.
        registry.UnionWith([m1, m2]);
        Assert.Equal(++v, registry.Version);
        registry.UnionWith([m1, m2]);
        Assert.Equal(v, registry.Version);

        // ExceptWith increments Version only when elements are removed.
        registry.ExceptWith([m3]);
        Assert.Equal(v, registry.Version);
        registry.ExceptWith([m2]);
        Assert.Equal(++v, registry.Version);

        // IntersectWith increments Version only when elements are removed.
        registry.UnionWith([m2, m3]);
        Assert.Equal(++v, registry.Version);
        registry.IntersectWith([m1, m2, m3, m4]);
        Assert.Equal(v, registry.Version);
        registry.IntersectWith([m1, m2]);
        Assert.Equal(++v, registry.Version);

        // SymmetricExceptWith increments Version even on same-count swap.
        registry.SymmetricExceptWith([m2, m3]);
        Assert.Equal(++v, registry.Version);

        // Clear increments Version when non-empty, not when already empty.
        registry.Clear();
        Assert.Equal(++v, registry.Version);
        registry.Clear();
        Assert.Equal(v, registry.Version);

        // DisposeAll increments Version when non-empty.
        registry.Track(m4);
        Assert.Equal(++v, registry.Version);
        registry.DisposeAll();
        Assert.Equal(++v, registry.Version);

        m1.Dispose();
        m2.Dispose();
        m3.Dispose();
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ModelMeshRegistry_GetSnapshot_ReusesCachedArrayWithZeroAllocation()
    {
        using var registry = new ModelMeshRegistry();
        var (m1, _) = CreateTrackedTestMesh(61001);
        var (m2, _) = CreateTrackedTestMesh(61002);
        registry.Track(m1);
        registry.Track(m2);

        // Prime cached snapshot.
        SharpMesh[] first = registry.GetSnapshot();
        Assert.Equal(2, first.Length);

        long bytesBefore = GC.GetAllocatedBytesForCurrentThread();
        SharpMesh[] second = registry.GetSnapshot();
        SharpMesh[] third = registry.GetSnapshot();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;

        Assert.Same(first, second);
        Assert.Same(first, third);
        Assert.Equal(0, allocated);

        registry.DisposeAll();
    }
}
