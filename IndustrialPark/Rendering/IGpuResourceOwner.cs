namespace IndustrialPark.Rendering;

/// <summary>
/// Renderer-boundary lifecycle interface for components and assets that own Direct3D 11 GPU resources
/// and must release and rebuild them across in-place device recreation.
/// </summary>
public interface IGpuResourceOwner
{
    void ReleaseGpuResources();
    void RebuildGpuResources(SharpRenderer renderer);
}
