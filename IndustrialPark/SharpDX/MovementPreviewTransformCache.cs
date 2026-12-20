using SharpDX;

namespace IndustrialPark;

/// <summary>
/// Value-type cache for the static scale * rotation matrix (<c>Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, pitch, roll)</c>).
/// Precomputed in <c>CalculateTransformation</c> and guarded by a cheap input equality check so direct property edits never return stale matrices.
/// </summary>
internal struct ScaleRotationMatrixCache
{
    private bool hasValue;
    private Vector3 scale;
    private float yaw;
    private float pitch;
    private float roll;
    private Matrix value;

    public Matrix GetOrCompute(Vector3 scale, float yaw, float pitch, float roll)
    {
        if (hasValue &&
            this.scale == scale &&
            this.yaw == yaw &&
            this.pitch == pitch &&
            this.roll == roll)
        {
            return value;
        }

        this.scale = scale;
        this.yaw = yaw;
        this.pitch = pitch;
        this.roll = roll;
        value = Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, pitch, roll);
        hasValue = true;
        return value;
    }

    public void Precompute(Vector3 scale, float yaw, float pitch, float roll)
    {
        this.scale = scale;
        this.yaw = yaw;
        this.pitch = pitch;
        this.roll = roll;
        value = Matrix.Scaling(scale) * Matrix.RotationYawPitchRoll(yaw, pitch, roll);
        hasValue = true;
    }
}

/// <summary>
/// Lightweight generation-stamped value-type cache for a single <see cref="Matrix"/> (e.g. <c>PlatLocalRotation</c>).
/// </summary>
internal struct GenerationMatrixCache
{
    private bool hasValue;
    private int generation;
    private Matrix value;

    public bool TryGet(int generation, out Matrix matrix)
    {
        if (hasValue && this.generation == generation)
        {
            matrix = value;
            return true;
        }

        matrix = default;
        return false;
    }

    public void Store(int generation, in Matrix matrix)
    {
        this.generation = generation;
        value = matrix;
        hasValue = true;
    }

    public void Invalidate() => hasValue = false;
}

/// <summary>
/// Lightweight value-type generation-stamped cache for <c>LocalWorld</c> shared by legacy and EvilHop render adapters.
/// Stamped with local preview generation, active <see cref="AssetRenderer"/>, <c>RenderAdaptersVersion</c>,
/// and (for driven adapters) resolved driver adapter reference and driver <c>TransformGeneration</c>.
/// </summary>
internal struct LocalWorldTransformCache
{
    private bool hasValue;
    private int generation;
    private AssetRenderer assetRenderer;
    private int renderAdaptersVersion;
    private IDriverEntityRenderAdapter driverAdapter;
    private int driverGeneration;
    private Matrix value;

    public bool HasValue => hasValue;

    public bool TryGet(
        int generation,
        AssetRenderer assetRenderer,
        int renderAdaptersVersion,
        IDriverEntityRenderAdapter driverAdapter,
        int driverGeneration,
        out Matrix matrix)
    {
        if (hasValue &&
            this.generation == generation &&
            ReferenceEquals(this.assetRenderer, assetRenderer) &&
            this.renderAdaptersVersion == renderAdaptersVersion &&
            ReferenceEquals(this.driverAdapter, driverAdapter) &&
            this.driverGeneration == driverGeneration)
        {
            matrix = value;
            return true;
        }

        matrix = default;
        return false;
    }

    public bool Matches(
        int generation,
        AssetRenderer assetRenderer,
        int renderAdaptersVersion,
        IDriverEntityRenderAdapter driverAdapter,
        int driverGeneration) =>
        hasValue &&
        this.generation == generation &&
        ReferenceEquals(this.assetRenderer, assetRenderer) &&
        this.renderAdaptersVersion == renderAdaptersVersion &&
        ReferenceEquals(this.driverAdapter, driverAdapter) &&
        this.driverGeneration == driverGeneration;

    public void Store(
        int generation,
        AssetRenderer assetRenderer,
        int renderAdaptersVersion,
        IDriverEntityRenderAdapter driverAdapter,
        int driverGeneration,
        in Matrix matrix)
    {
        this.generation = generation;
        this.assetRenderer = assetRenderer;
        this.renderAdaptersVersion = renderAdaptersVersion;
        this.driverAdapter = driverAdapter;
        this.driverGeneration = driverGeneration;
        value = matrix;
        hasValue = true;
    }

    public void Invalidate()
    {
        hasValue = false;
        assetRenderer = null;
        driverAdapter = null;
    }
}
