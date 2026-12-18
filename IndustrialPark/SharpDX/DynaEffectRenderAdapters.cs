using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class DynaEffectLightRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectLight light;

    public DynaEffectLightRenderAdapter(DynaEffectLight light, IArchiveContext archiveContext = null)
        : base(light, archiveContext)
    {
        this.light = light;
    }

    public override bool IsWidget => true;
    protected override float WidgetScale => 1f;
    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Scaling(light.Radius * 2f) * Matrix.Translation(light.PositionX, light.PositionY, light.PositionZ);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(world, light.isSelected, renderer.trigColor);
}

public sealed class DynaScreenWarpRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectScreenWarp screenWarp;
    private BoundingSphere boundingSphere;

    public DynaScreenWarpRenderAdapter(DynaEffectScreenWarp screenWarp, IArchiveContext archiveContext = null)
        : base(screenWarp, archiveContext)
    {
        this.screenWarp = screenWarp;
    }

    public override bool IsWidget => true;
    protected override float WidgetScale => 1f;
    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(screenWarp.PositionX, screenWarp.PositionY, screenWarp.PositionZ);
        world = Matrix.Scaling(screenWarp.Radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, screenWarp.Radius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(boundingSphere, screenWarp.isSelected, renderer.trigColor);
}

public sealed class DynaRumbleSphereRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectRumbleSphere rumble;
    private BoundingSphere boundingSphere;

    public DynaRumbleSphereRenderAdapter(DynaEffectRumbleSphere rumble, IArchiveContext archiveContext = null)
        : base(rumble, archiveContext)
    {
        this.rumble = rumble;
    }

    public override bool IsWidget => true;
    protected override float WidgetScale => 1f;
    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(rumble.PositionX, rumble.PositionY, rumble.PositionZ);
        world = Matrix.Scaling(rumble.Radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, rumble.Radius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(boundingSphere, rumble.isSelected, renderer.trigColor);
}

public sealed class DynaLightningRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectLightning lightning;
    private Matrix world2 = Matrix.Identity;

    public DynaLightningRenderAdapter(DynaEffectLightning lightning, IArchiveContext archiveContext = null)
        : base(lightning, archiveContext)
    {
        this.lightning = lightning;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) =>
        lightning.SimpleObject1 == 0 ? renderer?.cubeVertices : new List<Vector3>();

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) =>
        lightning.SimpleObject1 == 0 ? renderer?.cubeTriangles : new List<Triangle>();

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world2 = Matrix.Translation(lightning.PositionEndX, lightning.PositionEndY, lightning.PositionEndZ);
        base.CalculateTransformation(renderer);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        (lightning.SimpleObject1 == 0) && base.ShouldDraw(renderer);

    public override void Draw(SharpRenderer renderer)
    {
        if (lightning.SimpleObject1 == 0)
            renderer.DrawCube(world, lightning.isSelected);
        if (lightning.isSelected && lightning.SimpleObject2 == 0)
            renderer.DrawCube(world2, true);
    }
}
