using System;
using System.Collections.Generic;
using System.Threading;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark.Rendering;

internal interface ITrackedGpuResourceOwner
{
    void TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry = null);
    void ReleaseOwnedGpuResources();
}

public sealed class GpuResourceRegistry : IDisposable
{
    public const string CameraLineBufferKey = "CameraLine";

    public readonly record struct VertexBufferEntry(Buffer Buffer, int VertexCount);

    private readonly object syncLock = new();
    private readonly SynchronizedGpuStore<uint, RenderWareModelFile> models;
    private readonly SynchronizedGpuStore<uint, VertexBufferEntry> vertexBuffers;
    private readonly SynchronizedGpuStore<uint, SharpMesh> meshes;
    private readonly SynchronizedGpuStore<uint, IDisposable> customResources;
    private readonly SynchronizedGpuStore<string, Buffer> sharedBuffers;
    private readonly SynchronizedGpuStore<string, IDisposable> sharedResources;
    private int modelVersion;
    private int modelLookupCount;
    private bool disposed;

    public GpuResourceRegistry()
    {
        Func<bool> isDisposed = () => disposed;
        models = new SynchronizedGpuStore<uint, RenderWareModelFile>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static m => m,
            onMutated: () => Interlocked.Increment(ref modelVersion));
        vertexBuffers = new SynchronizedGpuStore<uint, VertexBufferEntry>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static entry => entry.Buffer);
        meshes = new SynchronizedGpuStore<uint, SharpMesh>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static mesh => mesh);
        customResources = new SynchronizedGpuStore<uint, IDisposable>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static resource => resource);
        sharedBuffers = new SynchronizedGpuStore<string, Buffer>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static buffer => buffer,
            StringComparer.Ordinal);
        sharedResources = new SynchronizedGpuStore<string, IDisposable>(
            syncLock,
            isDisposed,
            nameof(GpuResourceRegistry),
            static resource => resource,
            StringComparer.Ordinal);
    }

    public int ModelVersion => Volatile.Read(ref modelVersion);
    internal int ModelLookupCount => Volatile.Read(ref modelLookupCount);

    public bool IsDisposed
    {
        get
        {
            lock (syncLock)
                return disposed;
        }
    }

    public int TrackedAssetResourceCount
    {
        get
        {
            lock (syncLock)
                return models.Count + vertexBuffers.Count + meshes.Count + customResources.Count;
        }
    }

    public int TrackedSharedResourceCount
    {
        get
        {
            lock (syncLock)
                return sharedBuffers.Count + sharedResources.Count;
        }
    }

    public void SetModel(uint assetId, RenderWareModelFile model) =>
        models.Set(assetId, model);

    public RenderWareModelFile GetModel(uint assetId)
    {
        Interlocked.Increment(ref modelLookupCount);
        return models.TryGetValue(assetId, out var model) ? model : null;
    }

    public bool TryGetModel(uint assetId, out RenderWareModelFile model)
    {
        Interlocked.Increment(ref modelLookupCount);
        return models.TryGetValue(assetId, out model);
    }

    internal RenderWareModelFile PeekModel(uint assetId) =>
        models.TryGetValue(assetId, out var model) ? model : null;

    public void ReleaseModel(uint assetId) =>
        models.Release(assetId);

    public bool ReleaseModelIfMatches(uint assetId, RenderWareModelFile expectedModel) =>
        models.ReleaseIfMatches(assetId, expectedModel);

    public void SetVertexBuffer(uint assetId, Buffer buffer, int vertexCount) =>
        vertexBuffers.Set(assetId, new VertexBufferEntry(buffer, vertexCount), updateInPlaceWhenSameResource: true);

    public bool TryGetVertexBuffer(uint assetId, out Buffer buffer, out int vertexCount)
    {
        if (vertexBuffers.TryGetValue(assetId, out var entry))
        {
            buffer = entry.Buffer;
            vertexCount = entry.VertexCount;
            return buffer != null;
        }

        buffer = null;
        vertexCount = 0;
        return false;
    }

    internal Buffer PeekVertexBuffer(uint assetId) =>
        vertexBuffers.TryGetValue(assetId, out var entry) ? entry.Buffer : null;

    public void ReleaseVertexBuffer(uint assetId) =>
        vertexBuffers.Release(assetId);

    public bool ReleaseVertexBufferIfMatches(uint assetId, Buffer expectedBuffer) =>
        vertexBuffers.ReleaseIfMatches(assetId, expectedBuffer);

    public void SetMesh(uint assetId, SharpMesh mesh) =>
        meshes.Set(assetId, mesh);

    public SharpMesh GetMesh(uint assetId) =>
        meshes.TryGetValue(assetId, out var mesh) ? mesh : null;

    public bool TryGetMesh(uint assetId, out SharpMesh mesh) =>
        meshes.TryGetValue(assetId, out mesh);

    internal SharpMesh PeekMesh(uint assetId) =>
        meshes.TryGetValue(assetId, out var mesh) ? mesh : null;

    public void ReleaseMesh(uint assetId) =>
        meshes.Release(assetId);

    public bool ReleaseMeshIfMatches(uint assetId, SharpMesh expectedMesh) =>
        meshes.ReleaseIfMatches(assetId, expectedMesh);

    public void SetResource(uint assetId, IDisposable resource) =>
        customResources.Set(assetId, resource);

    public T GetResource<T>(uint assetId) where T : class, IDisposable =>
        customResources.TryGetValue(assetId, out var resource) ? resource as T : null;

    public void SetSharedBuffer(string key, Buffer buffer)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        sharedBuffers.Set(key, buffer);
    }

    public Buffer GetSharedBuffer(string key)
    {
        if (string.IsNullOrEmpty(key))
            return null;

        return sharedBuffers.TryGetValue(key, out var buffer) ? buffer : null;
    }

    public void ReleaseSharedBuffer(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;

        sharedBuffers.Release(key);
    }

    public void SetSharedResource(string key, IDisposable resource)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        sharedResources.Set(key, resource);
    }

    public T GetSharedResource<T>(string key) where T : class, IDisposable
    {
        if (string.IsNullOrEmpty(key))
            return null;

        return sharedResources.TryGetValue(key, out var resource) ? resource as T : null;
    }

    public void ReleaseSharedResource(string key)
    {
        if (string.IsNullOrEmpty(key))
            return;

        sharedResources.Release(key);
    }

    public void ReleaseAsset(uint assetId)
    {
        IDisposable removedModel;
        IDisposable removedVb;
        IDisposable removedMesh;
        IDisposable removedCustom;

        lock (syncLock)
        {
            removedModel = models.TryRemoveLocked(assetId);
            removedVb = vertexBuffers.TryRemoveLocked(assetId);
            removedMesh = meshes.TryRemoveLocked(assetId);
            removedCustom = customResources.TryRemoveLocked(assetId);
        }

        removedModel?.Dispose();
        removedVb?.Dispose();
        removedMesh?.Dispose();
        removedCustom?.Dispose();
    }

    public void DisposeAll()
    {
        List<IDisposable> toDispose = new();
        lock (syncLock)
        {
            models.CollectAndClearLocked(toDispose);
            vertexBuffers.CollectAndClearLocked(toDispose);
            meshes.CollectAndClearLocked(toDispose);
            customResources.CollectAndClearLocked(toDispose);
            sharedBuffers.CollectAndClearLocked(toDispose);
            sharedResources.CollectAndClearLocked(toDispose);
        }

        for (int i = 0; i < toDispose.Count; i++)
            toDispose[i].Dispose();
    }

    public void Dispose()
    {
        lock (syncLock)
        {
            if (disposed)
                return;
            disposed = true;
        }

        DisposeAll();
    }
}
