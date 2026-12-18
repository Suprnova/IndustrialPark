using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Buffer = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark;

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
    private readonly ConcurrentDictionary<uint, RenderWareModelFile> models = new();
    private readonly ConcurrentDictionary<uint, VertexBufferEntry> vertexBuffers = new();
    private readonly ConcurrentDictionary<uint, SharpMesh> meshes = new();
    private readonly ConcurrentDictionary<uint, IDisposable> customResources = new();
    private readonly ConcurrentDictionary<string, Buffer> sharedBuffers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IDisposable> sharedResources = new(StringComparer.Ordinal);
    private int modelVersion;
    private int modelLookupCount;
    private bool disposed;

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

    public void SetModel(uint assetId, RenderWareModelFile model)
    {
        RenderWareModelFile previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (models.TryGetValue(assetId, out previous) && ReferenceEquals(previous, model))
                    return;

                if (model != null)
                    models[assetId] = model;
                else
                    models.TryRemove(assetId, out _);
                Interlocked.Increment(ref modelVersion);
            }
        }

        if (isDisposed)
        {
            model?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
    }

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

    public void ReleaseModel(uint assetId)
    {
        RenderWareModelFile removed = null;
        lock (syncLock)
        {
            if (models.TryRemove(assetId, out removed))
                Interlocked.Increment(ref modelVersion);
        }
        removed?.Dispose();
    }

    public bool ReleaseModelIfMatches(uint assetId, RenderWareModelFile expectedModel)
    {
        if (expectedModel == null)
            return false;

        RenderWareModelFile removed = null;
        lock (syncLock)
        {
            if (models.TryGetValue(assetId, out var current) && ReferenceEquals(current, expectedModel))
            {
                if (models.TryRemove(assetId, out removed))
                    Interlocked.Increment(ref modelVersion);
            }
        }

        if (removed == null)
            return false;

        removed.Dispose();
        return true;
    }

    public void SetVertexBuffer(uint assetId, Buffer buffer, int vertexCount)
    {
        Buffer previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (vertexBuffers.TryGetValue(assetId, out var existing))
                {
                    if (ReferenceEquals(existing.Buffer, buffer))
                    {
                        vertexBuffers[assetId] = new VertexBufferEntry(buffer, vertexCount);
                        return;
                    }
                    previous = existing.Buffer;
                }

                if (buffer != null)
                    vertexBuffers[assetId] = new VertexBufferEntry(buffer, vertexCount);
                else
                    vertexBuffers.TryRemove(assetId, out _);
            }
        }

        if (isDisposed)
        {
            buffer?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
    }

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

    public void ReleaseVertexBuffer(uint assetId)
    {
        VertexBufferEntry removed = default;
        bool found;
        lock (syncLock)
            found = vertexBuffers.TryRemove(assetId, out removed);
        if (found)
            removed.Buffer?.Dispose();
    }

    public bool ReleaseVertexBufferIfMatches(uint assetId, Buffer expectedBuffer)
    {
        if (expectedBuffer == null)
            return false;

        VertexBufferEntry removed = default;
        bool found = false;
        lock (syncLock)
        {
            if (vertexBuffers.TryGetValue(assetId, out var current) && ReferenceEquals(current.Buffer, expectedBuffer))
                found = vertexBuffers.TryRemove(assetId, out removed);
        }

        if (!found)
            return false;

        removed.Buffer?.Dispose();
        return true;
    }

    public void SetMesh(uint assetId, SharpMesh mesh)
    {
        SharpMesh previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (meshes.TryGetValue(assetId, out previous) && ReferenceEquals(previous, mesh))
                    return;

                if (mesh != null)
                    meshes[assetId] = mesh;
                else
                    meshes.TryRemove(assetId, out _);
            }
        }

        if (isDisposed)
        {
            mesh?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
    }

    public SharpMesh GetMesh(uint assetId) =>
        meshes.TryGetValue(assetId, out var mesh) ? mesh : null;

    public bool TryGetMesh(uint assetId, out SharpMesh mesh) =>
        meshes.TryGetValue(assetId, out mesh);

    internal SharpMesh PeekMesh(uint assetId) =>
        meshes.TryGetValue(assetId, out var mesh) ? mesh : null;

    public void ReleaseMesh(uint assetId)
    {
        SharpMesh removed = null;
        lock (syncLock)
            meshes.TryRemove(assetId, out removed);
        removed?.Dispose();
    }

    public bool ReleaseMeshIfMatches(uint assetId, SharpMesh expectedMesh)
    {
        if (expectedMesh == null)
            return false;

        SharpMesh removed = null;
        lock (syncLock)
        {
            if (meshes.TryGetValue(assetId, out var current) && ReferenceEquals(current, expectedMesh))
                meshes.TryRemove(assetId, out removed);
        }

        if (removed == null)
            return false;

        removed.Dispose();
        return true;
    }

    public void SetResource(uint assetId, IDisposable resource)
    {
        IDisposable previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (customResources.TryGetValue(assetId, out previous) && ReferenceEquals(previous, resource))
                    return;

                if (resource != null)
                    customResources[assetId] = resource;
                else
                    customResources.TryRemove(assetId, out _);
            }
        }

        if (isDisposed)
        {
            resource?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
    }

    public T GetResource<T>(uint assetId) where T : class, IDisposable =>
        customResources.TryGetValue(assetId, out var resource) ? resource as T : null;

    public void SetSharedBuffer(string key, Buffer buffer)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        Buffer previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (sharedBuffers.TryGetValue(key, out previous) && ReferenceEquals(previous, buffer))
                    return;

                if (buffer != null)
                    sharedBuffers[key] = buffer;
                else
                    sharedBuffers.TryRemove(key, out _);
            }
        }

        if (isDisposed)
        {
            buffer?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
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

        Buffer removed = null;
        lock (syncLock)
            sharedBuffers.TryRemove(key, out removed);
        removed?.Dispose();
    }

    public void SetSharedResource(string key, IDisposable resource)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        IDisposable previous = null;
        bool isDisposed = false;
        lock (syncLock)
        {
            if (disposed)
            {
                isDisposed = true;
            }
            else
            {
                if (sharedResources.TryGetValue(key, out previous) && ReferenceEquals(previous, resource))
                    return;

                if (resource != null)
                    sharedResources[key] = resource;
                else
                    sharedResources.TryRemove(key, out _);
            }
        }

        if (isDisposed)
        {
            resource?.Dispose();
            throw new ObjectDisposedException(nameof(GpuResourceRegistry));
        }

        previous?.Dispose();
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

        IDisposable removed = null;
        lock (syncLock)
            sharedResources.TryRemove(key, out removed);
        removed?.Dispose();
    }

    public void ReleaseAsset(uint assetId)
    {
        RenderWareModelFile removedModel = null;
        VertexBufferEntry removedVb = default;
        bool hadVb;
        SharpMesh removedMesh = null;
        IDisposable removedCustom = null;

        lock (syncLock)
        {
            if (models.TryRemove(assetId, out removedModel))
                Interlocked.Increment(ref modelVersion);
            hadVb = vertexBuffers.TryRemove(assetId, out removedVb);
            meshes.TryRemove(assetId, out removedMesh);
            customResources.TryRemove(assetId, out removedCustom);
        }

        removedModel?.Dispose();
        if (hadVb)
            removedVb.Buffer?.Dispose();
        removedMesh?.Dispose();
        removedCustom?.Dispose();
    }

    public void DisposeAll()
    {
        List<IDisposable> toDispose = new();
        lock (syncLock)
        {
            foreach (var model in models.Values)
                if (model != null) toDispose.Add(model);
            foreach (var vb in vertexBuffers.Values)
                if (vb.Buffer != null) toDispose.Add(vb.Buffer);
            foreach (var mesh in meshes.Values)
                if (mesh != null) toDispose.Add(mesh);
            foreach (var custom in customResources.Values)
                if (custom != null) toDispose.Add(custom);
            foreach (var shared in sharedBuffers.Values)
                if (shared != null) toDispose.Add(shared);
            foreach (var sharedRes in sharedResources.Values)
                if (sharedRes != null) toDispose.Add(sharedRes);

            if (models.Count > 0)
                Interlocked.Increment(ref modelVersion);
            models.Clear();
            vertexBuffers.Clear();
            meshes.Clear();
            customResources.Clear();
            sharedBuffers.Clear();
            sharedResources.Clear();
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
