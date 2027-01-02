using IndustrialPark.Archives;
using SharpDX;
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace IndustrialPark.Rendering;

internal struct EvilHopGeometryHasher
{
    public ulong Hash1;
    public ulong Hash2;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static EvilHopGeometryHasher Create() => new()
    {
        Hash1 = 14695981039346656037UL,
        Hash2 = 0x9E3779B97F4A7C15UL
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Mix(uint value)
    {
        unchecked
        {
            Hash1 ^= value;
            Hash1 *= 1099511628211UL;
            Hash2 = (Hash2 ^ (value + 0x9E3779B9u)) * 0xBF58476D1CE4E5B9UL;
            Hash2 ^= Hash2 >> 27;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MixSingle(float value) => Mix((uint)BitConverter.SingleToInt32Bits(value));
}

public abstract class EvilHopMeshRenderAdapterBase : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ITrackedGpuResourceOwner
{
    protected readonly record struct GeometrySignature(
        int PrimaryCount,
        int SecondaryCount,
        int TertiaryCount,
        ulong Hash1,
        ulong Hash2);

    protected readonly AssetHost host;
    protected GpuResourceRegistry gpuResources;
    protected SharpMesh registeredMesh;
    private bool hasBuiltGeometry;
    private GeometrySignature lastGeometrySignature;
    private bool lastBuiltWithDevice;

    private protected EvilHopMeshRenderAdapterBase(AssetHost host, GpuResourceRegistry gpuResources)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal void TrackCurrentMeshIfUnset(GpuResourceRegistry fallbackRegistry = null) =>
        MeshRenderAdapterHelpers.TrackCurrentMeshIfUnset(ref gpuResources, ref registeredMesh, host.AssetID, fallbackRegistry);

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentMeshIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseGpuResources();

    public void ReleaseGpuResources()
    {
        ClearGeometryCache();
        MeshRenderAdapterHelpers.ReleaseOwnedMesh(gpuResources, ref registeredMesh, host.AssetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        ClearGeometryCache();
        CalculateTransformation(renderer);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);

    public abstract float? GetIntersectionPosition(SharpRenderer renderer, Ray ray);

    protected void ClearGeometryCache()
    {
        hasBuiltGeometry = false;
        lastGeometrySignature = default;
        lastBuiltWithDevice = false;
    }

    protected bool CanReuseCachedGeometry(in GeometrySignature signature, bool hasValidGeometry, bool hasDevice)
    {
        if (!hasBuiltGeometry || signature != lastGeometrySignature)
            return false;

        if (!hasValidGeometry)
            return Volatile.Read(ref registeredMesh) == null;

        if (!hasDevice)
            return true;

        return lastBuiltWithDevice &&
            MeshRenderAdapterHelpers.IsOwnedMeshRegistered(gpuResources, ref registeredMesh, host.AssetID);
    }

    protected void RecordBuiltGeometry(in GeometrySignature signature, bool hasDevice)
    {
        hasBuiltGeometry = true;
        lastGeometrySignature = signature;
        lastBuiltWithDevice = hasDevice;
    }
}
