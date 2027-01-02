using RenderWareFile;

namespace IndustrialPark.Rendering;

/// <summary>
/// Represents a 32-bit indexed triangle used for CPU raycasting and picking against model geometry.
/// </summary>
public readonly record struct PickingTriangle(int MaterialIndex, int Vertex1, int Vertex2, int Vertex3)
{
    public bool TryToRenderWareTriangle(out Triangle triangle)
    {
        if ((uint)MaterialIndex > ushort.MaxValue ||
            (uint)Vertex1 > ushort.MaxValue ||
            (uint)Vertex2 > ushort.MaxValue ||
            (uint)Vertex3 > ushort.MaxValue)
        {
            triangle = default;
            return false;
        }

        triangle = new Triangle(
            (ushort)MaterialIndex,
            (ushort)Vertex1,
            (ushort)Vertex2,
            (ushort)Vertex3);
        return true;
    }
}
