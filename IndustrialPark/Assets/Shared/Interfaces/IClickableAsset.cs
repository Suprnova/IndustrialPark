using SharpDX;

namespace IndustrialPark.Assets
{
    public interface IClickableAsset : IPositionableAsset
    {
        float? GetIntersectionPosition(SharpRenderer renderer, Ray ray);

        BoundingBox GetBoundingBox();
    }
}