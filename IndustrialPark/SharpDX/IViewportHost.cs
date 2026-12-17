namespace IndustrialPark;

public interface IViewportHost
{
    string ResourcesFolder { get; }
    void ProcessKeyboardInput();
    void RenderOverlays(SharpRenderer renderer);
}
