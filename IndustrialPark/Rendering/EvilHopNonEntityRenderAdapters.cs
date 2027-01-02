using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Threading;
using Buffer = SharpDX.Direct3D11.Buffer;
using Color = SharpDX.Color;

namespace IndustrialPark.Rendering;

public sealed class EvilHopCamRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly CameraAsset cam;

    public EvilHopCamRenderAdapter(AssetHost host, CameraAsset cam)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.cam = cam ?? throw new ArgumentNullException(nameof(cam));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeCameraWidgetWorld(
            new Vector3(cam.Left.X, cam.Left.Y, cam.Left.Z),
            new Vector3(cam.Up.X, cam.Up.Y, cam.Up.Z),
            new Vector3(cam.Forward.X, cam.Forward.Y, cam.Forward.Z),
            new Vector3(cam.Position.X, cam.Position.Y, cam.Position.Z));

        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawCameraWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox,
            (renderer?.SceneState ?? SceneStateService.Default).CameraWidgetDrawMinDistance);

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawPyramid(world, host.IsSelected, 1f, renderer.colors.camColor);
        var camBuffer = renderer.GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
        if (camBuffer != null)
            renderer.DrawSpline(camBuffer, 2, world, host.IsSelected ? Vector4.One : renderer.colors.camColor, true);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, new Vector3(cam.Position.X, cam.Position.Y, cam.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

public sealed class EvilHopWireRenderAdapter : AssetRenderAdapterBase, IGpuResourceOwner, ISetupableAdapter, ITrackedGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly WireframeAsset wire;
    private GpuResourceRegistry gpuResources;
    private Buffer registeredBuffer;

    public EvilHopWireRenderAdapter(AssetHost host, WireframeAsset wire, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.wire = wire ?? throw new ArgumentNullException(nameof(wire));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal static int BuildLineVertices(WireframeAsset wire, out Vector3[] lineVertices)
    {
        var lines = wire?.Lines;
        var vertices = wire?.Vertices;
        if (lines == null || vertices == null || lines.Count == 0 || vertices.Count == 0)
        {
            lineVertices = Array.Empty<Vector3>();
            return 0;
        }

        int vertexCount = vertices.Count;
        var buffer = new Vector3[checked(lines.Count * 2)];
        int writeIndex = 0;

        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if ((uint)line.Start < (uint)vertexCount && (uint)line.End < (uint)vertexCount)
            {
                var v0 = vertices[line.Start];
                var v1 = vertices[line.End];
                buffer[writeIndex++] = new Vector3(v0.X, v0.Y, v0.Z);
                buffer[writeIndex++] = new Vector3(v1.X, v1.Y, v1.Z);
            }
        }

        if (writeIndex == 0)
        {
            lineVertices = Array.Empty<Vector3>();
            return 0;
        }

        if (writeIndex != buffer.Length)
            Array.Resize(ref buffer, writeIndex);

        lineVertices = buffer;
        return writeIndex;
    }

    public void Setup(SharpRenderer renderer)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        int vertexCount = BuildLineVertices(wire, out var lineVertices);
        if (vertexCount == 0)
        {
            ReleaseOwnedGpuResources();
            return;
        }

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, lineVertices);
        renderer.GpuResources.SetVertexBuffer(host.AssetID, buffer, vertexCount);
        Volatile.Write(ref registeredBuffer, buffer);
    }

    internal void TrackCurrentVertexBufferIfUnset(GpuResourceRegistry fallbackRegistry = null)
    {
        gpuResources ??= fallbackRegistry;
        if (Volatile.Read(ref registeredBuffer) == null)
            Volatile.Write(ref registeredBuffer, gpuResources?.PeekVertexBuffer(host.AssetID));
    }

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentVertexBufferIfUnset(fallbackRegistry);

    internal void ReleaseOwnedGpuResources()
    {
        var ownedBuffer = Interlocked.Exchange(ref registeredBuffer, null);
        if (ownedBuffer != null)
            gpuResources?.ReleaseVertexBufferIfMatches(host.AssetID, ownedBuffer);
    }

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseOwnedGpuResources();

    public void ReleaseGpuResources()
    {
        var ownedBuffer = Interlocked.Exchange(ref registeredBuffer, null);
        if (ownedBuffer != null)
            gpuResources?.ReleaseVertexBufferIfMatches(host.AssetID, ownedBuffer);
        else
            gpuResources?.ReleaseVertexBuffer(host.AssetID);
    }
    public void RebuildGpuResources(SharpRenderer renderer) => Setup(renderer);
    public override void CalculateTransformation(SharpRenderer renderer) { }
    public override bool ShouldDraw(SharpRenderer renderer) => host.IsSelected;

    public override void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(host.AssetID, out var vertexBuffer, out int vertexCount))
        {
            renderer.DrawSpline(vertexBuffer, vertexCount, Matrix.Identity, Color.YellowGreen.ToVector4(), true);
        }
    }

    public override float GetDistanceFrom(Vector3 position) => position.Length();
    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => GetDistanceFrom(cameraPosition);
}

public sealed class EvilHopSplnRenderAdapter : AssetRenderAdapterBase, IGpuResourceOwner, ISetupableAdapter, ITrackedGpuResourceOwner
{
    private readonly AssetHost host;
    private readonly SplineAsset spln;
    private GpuResourceRegistry gpuResources;
    private Buffer registeredBuffer;

    public EvilHopSplnRenderAdapter(AssetHost host, SplineAsset spln, GpuResourceRegistry gpuResources = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.spln = spln ?? throw new ArgumentNullException(nameof(spln));
        this.gpuResources = gpuResources;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer?.device == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        var points = spln.ControlPoints;
        if (points == null || points.Count == 0)
        {
            ReleaseOwnedGpuResources();
            return;
        }

        var vertices = new Vector3[points.Count];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vector3(points[i].X, points[i].Y, points[i].Z);

        var buffer = Buffer.Create(renderer.device.Device, BindFlags.VertexBuffer, vertices);
        renderer.GpuResources.SetVertexBuffer(host.AssetID, buffer, points.Count);
        Volatile.Write(ref registeredBuffer, buffer);
    }

    internal void TrackCurrentVertexBufferIfUnset(GpuResourceRegistry fallbackRegistry = null)
    {
        gpuResources ??= fallbackRegistry;
        if (Volatile.Read(ref registeredBuffer) == null)
            Volatile.Write(ref registeredBuffer, gpuResources?.PeekVertexBuffer(host.AssetID));
    }

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentVertexBufferIfUnset(fallbackRegistry);

    internal void ReleaseOwnedGpuResources()
    {
        var ownedBuffer = Interlocked.Exchange(ref registeredBuffer, null);
        if (ownedBuffer != null)
            gpuResources?.ReleaseVertexBufferIfMatches(host.AssetID, ownedBuffer);
    }

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseOwnedGpuResources();

    public void ReleaseGpuResources()
    {
        var ownedBuffer = Interlocked.Exchange(ref registeredBuffer, null);
        if (ownedBuffer != null)
            gpuResources?.ReleaseVertexBufferIfMatches(host.AssetID, ownedBuffer);
        else
            gpuResources?.ReleaseVertexBuffer(host.AssetID);
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
        CalculateTransformation(renderer);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var points = spln.ControlPoints;
        if (points == null || points.Count == 0)
        {
            boundingBox = new BoundingBox();
            return;
        }

        var first = new Vector3(points[0].X, points[0].Y, points[0].Z);
        boundingBox = new BoundingBox(first, first);
        foreach (var v in points)
        {
            if (v.X > boundingBox.Maximum.X) boundingBox.Maximum.X = v.X;
            if (v.Y > boundingBox.Maximum.Y) boundingBox.Maximum.Y = v.Y;
            if (v.Z > boundingBox.Maximum.Z) boundingBox.Maximum.Z = v.Z;
            if (v.X < boundingBox.Minimum.X) boundingBox.Minimum.X = v.X;
            if (v.Y < boundingBox.Minimum.Y) boundingBox.Minimum.Y = v.Y;
            if (v.Z < boundingBox.Minimum.Z) boundingBox.Minimum.Z = v.Z;
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (renderer.GpuResources != null &&
            renderer.GpuResources.TryGetVertexBuffer(host.AssetID, out var vertexBuffer, out int vertexCount))
        {
            renderer.DrawSpline(vertexBuffer, vertexCount, Matrix.Identity,
                host.IsSelected ? renderer.selectedObjectColor : Color.YellowGreen.ToVector4(), false);
        }
    }

    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, boundingBox.Center);
    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => GetDistanceFrom(cameraPosition);
}
