namespace IndustrialPark.Rendering;

public interface IViewportHost
{
    string ResourcesFolder { get; }
    void ProcessKeyboardInput();
    void RenderOverlays(SharpRenderer renderer);

    /// <summary>
    /// Returns true if <see cref="RenderOverlays"/> mutates Direct3D 11 pipeline state directly
    /// without going through <see cref="SharpDevice"/>'s tracked state methods, requiring a
    /// pipeline state cache invalidation after overlays render.
    /// </summary>
    bool OverlaysMutateUntrackedPipelineState => false;
}
