using IndustrialPark;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialParkTest;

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
}
