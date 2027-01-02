using SharpDX;
using SharpDX.Direct3D11;
using RenderWareFile.Sections;

namespace IndustrialPark.Rendering;

/// <summary>
/// Describe a mesh subset
/// </summary>
public class SharpSubSet
{
    /// <summary>
    /// Diffuse map name
    /// </summary>
    public string DiffuseMapName { get; set; }
    internal string AnimatedTextureName { get; set; }
    internal string LightmapName { get; set; }
    internal MaterialEffectDualTextures DualTextureEffect { get; set; }
    internal MaterialEffectDualTextures JspDualTextureEffect { get; set; }

    private static readonly SharpDevice.SamplerSettings DefaultSamplerSettings =
        new(SharpDX.Direct3D11.TextureAddressMode.Wrap, SharpDX.Direct3D11.TextureAddressMode.Wrap);

    private ShaderResourceView _diffuseMap;
    private ShaderResourceView _lightmap;
    private ShaderResourceView _dualTextureMap;
    private ShaderResourceView _jspDualTextureMap;

    internal SharpDevice.SamplerSettings DiffuseSamplerSettings { get; private set; } = DefaultSamplerSettings;
    internal SharpDevice.SamplerSettings LightmapSamplerSettings { get; private set; } = DefaultSamplerSettings;
    internal SharpDevice.SamplerSettings DualTextureSamplerSettings { get; private set; } = DefaultSamplerSettings;
    internal SharpDevice.SamplerSettings JspDualTextureSamplerSettings { get; private set; } = DefaultSamplerSettings;

    /// <summary>
    /// Diffuse map
    /// </summary>
    public ShaderResourceView DiffuseMap
    {
        get => _diffuseMap;
        set
        {
            _diffuseMap = value;
            DiffuseSamplerSettings = RenderWareModelFile.ResolveSamplerSettings(value);
        }
    }

    internal ShaderResourceView Lightmap
    {
        get => _lightmap;
        set
        {
            _lightmap = value;
            LightmapSamplerSettings = RenderWareModelFile.ResolveSamplerSettings(value);
        }
    }

    internal ShaderResourceView DualTextureMap
    {
        get => _dualTextureMap;
        set
        {
            _dualTextureMap = value;
            DualTextureSamplerSettings = RenderWareModelFile.ResolveSamplerSettings(value);
        }
    }

    internal ShaderResourceView JspDualTextureMap
    {
        get => _jspDualTextureMap;
        set
        {
            _jspDualTextureMap = value;
            JspDualTextureSamplerSettings = RenderWareModelFile.ResolveSamplerSettings(value);
        }
    }

    /// <summary>
    /// Diffuse Color (RGBA)
    /// </summary>
    public Vector4 DiffuseColor { get; set; }

    /// <summary>
    /// Diffuse color multiplier
    /// </summary>
    public float DiffuseMult { get; set; }

    /// <summary>
    /// Ambient color multiplier
    /// </summary>
    public float AmbientMult { get; set; }

    /// <summary>
    /// Has vertex color
    /// </summary>
    public bool EnablePrelight { get; set; }

    /// <summary>
    /// Should render light kits
    /// </summary>
    public bool EnableLights { get; set; }

    /// <summary>
    /// Index Start inside IndexBuffer
    /// </summary>
    public int StartIndex { get; set; }

    /// <summary>
    /// Number of indices to draw
    /// </summary>
    public int IndexCount { get; set; }

    public SharpSubSet(int StartIndex, int IndexCount, ShaderResourceView DiffuseMap, Vector4 DiffuseColor, string DiffuseMapName = "", float DiffuseMult = 1f, float AmbientMult = 1f,
        bool EnablePrelight = true, bool EnableLights = true)
    {
        this.StartIndex = StartIndex;
        this.IndexCount = IndexCount;
        this.DiffuseMap = DiffuseMap;
        this.DiffuseMapName = DiffuseMapName;
        this.DiffuseColor = DiffuseColor;
        this.DiffuseMult = DiffuseMult;
        this.AmbientMult = AmbientMult;
        this.EnablePrelight = EnablePrelight;
        this.EnableLights = EnableLights;
    }

    public SharpSubSet(int StartIndex, int IndexCount, ShaderResourceView DiffuseMap) : this(StartIndex, IndexCount, DiffuseMap, Vector4.One) { }
}
