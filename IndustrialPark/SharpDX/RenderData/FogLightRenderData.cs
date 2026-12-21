using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IndustrialPark.RenderData;

[StructLayout(LayoutKind.Explicit, Size = 0x210)]
public struct FogLightRenderData
{
    [FieldOffset(0)]
    public Matrix worldViewProjection;

    [FieldOffset(0x40)]
    public Matrix world;

    [FieldOffset(0x80)]
    public Vector4 ColorMultiplier;

    [FieldOffset(0x90)]
    public Vector4 MaterialColor;

    [FieldOffset(0xA0)]
    public Vector4 UvAnimOffset;

    [FieldOffset(0xB0)]
    public Vector4 FogColor;

    [FieldOffset(0xC0)]
    public float FogStart;

    [FieldOffset(0xC4)]
    public float FogEnd;

    [FieldOffset(0xC8)]
    private int _fogEnable;

    public bool FogEnable
    {
        readonly get => _fogEnable != 0;
        set => _fogEnable = value ? 1 : 0;
    }

    [FieldOffset(0xCC)]
    private int _vertexColorEnable;

    public bool VertexColorEnable
    {
        readonly get => _vertexColorEnable != 0;
        set => _vertexColorEnable = value ? 1 : 0;
    }

    [FieldOffset(0xD0)]
    public DirectionalLightArray DirectionalLights;

    [FieldOffset(0x1D0)]
    public Vector4 AmbientColor;

    [FieldOffset(0x1E0)]
    private int _lightingEnable;

    public bool LightingEnable
    {
        readonly get => _lightingEnable != 0;
        set => _lightingEnable = value ? 1 : 0;
    }

    [FieldOffset(0x1E4)]
    public float DiffuseMult;

    [FieldOffset(0x1E8)]
    public float AmbientMult;

    [FieldOffset(0x1EC)]
    public int DirectionalLightCount;

    [FieldOffset(0x1F0)]
    public Vector4 SelectedObjectColor;

    [FieldOffset(0x200)]
    public float AlphaDiscard;
}

[InlineArray(AssetLKIT.MAX_DIRECTIONAL_LIGHTS)]
public struct DirectionalLightArray
{
    private DirectionalLight _element0;
}

[StructLayout(LayoutKind.Sequential, Size = 0x20)]
public struct DirectionalLight
{
    public Vector4 Direction;
    public Vector4 Color;
}

public struct FrameLightingData
{
    public Vector4 FogColor;
    public float FogStart;
    public float FogEnd;
    public bool FogEnable;
    public DirectionalLightArray DirectionalLights;
    public int DirectionalLightCount;
    public Vector4 AmbientColor;
    public bool HasSceneLightKit;
    public bool LightingAllowed;

    public static (float R, float G, float B) NormalizeLightColor(float r, float g, float b)
    {
        if (r > 1f || g > 1f || b > 1f)
        {
            float s = Math.Max(r, Math.Max(g, b));
            s = Math.Max(s, 0.00001f);
            s = 1f / s;
            return (r * s, g * s, b * s);
        }

        return (r, g, b);
    }

    public static FrameLightingData Create(AssetFOG fog, bool fogDontRender, AssetLKIT sceneLightKit, bool lightKitDontRender) =>
        Create(
            fog != null ? SceneFogState.FromLegacy(fog) : null,
            fogDontRender,
            sceneLightKit != null ? SceneLightKitState.FromLegacy(sceneLightKit) : null,
            lightKitDontRender);

    public static FrameLightingData Create(SceneFogState? fog, bool fogDontRender, SceneLightKitState sceneLightKit, bool lightKitDontRender)
    {
        float fogStart = fog?.StartDistance ?? 0f;
        float fogEnd = fog?.EndDistance ?? 0f;
        float fogSpan = fogEnd - fogStart;
        bool fogValid = fog.HasValue
            && !fogDontRender
            && float.IsFinite(fogStart)
            && float.IsFinite(fogEnd)
            && float.IsFinite(fogSpan)
            && fogSpan > 0f;

        var snapshot = new FrameLightingData
        {
            FogColor = fog?.FogColor ?? Vector4.Zero,
            FogStart = fogValid ? fogStart : 0f,
            FogEnd = fogValid ? fogEnd : 0f,
            FogEnable = fogValid,
            AmbientColor = new Vector4(0f, 0f, 0f, 1f),
            HasSceneLightKit = sceneLightKit != null,
            LightingAllowed = !lightKitDontRender && sceneLightKit != null
        };

        int directionalLightCount = 0;
        if (sceneLightKit?.Lights != null)
        {
            foreach (var light in sceneLightKit.Lights)
            {
                var (r, g, b) = NormalizeLightColor(light.ColorRed, light.ColorGreen, light.ColorBlue);

                if (light.Type == 2)
                {
                    if (directionalLightCount < AssetLKIT.MAX_DIRECTIONAL_LIGHTS)
                    {
                        Vector3 dir = light.Direction;
                        float lengthSquared = dir.LengthSquared();
                        if (lengthSquared > 0f && float.IsFinite(lengthSquared))
                        {
                            dir /= MathF.Sqrt(lengthSquared);
                            snapshot.DirectionalLights[directionalLightCount] = new DirectionalLight
                            {
                                Direction = new Vector4(dir, 0f),
                                Color = IndustrialPark.Assets.Colors.AssetColor.FromVector4(r, g, b, light.ColorAlpha).ToVector4()
                            };
                            directionalLightCount++;
                        }
                    }
                }
                else
                {
                    snapshot.AmbientColor.X += r * light.ColorAlpha;
                    snapshot.AmbientColor.Y += g * light.ColorAlpha;
                    snapshot.AmbientColor.Z += b * light.ColorAlpha;
                }
            }
        }

        snapshot.DirectionalLightCount = directionalLightCount;
        return snapshot;
    }

    public readonly void ApplyTo(ref FogLightRenderData renderData)
    {
        renderData.FogColor = FogColor;
        renderData.FogStart = FogStart;
        renderData.FogEnd = FogEnd;
        renderData.FogEnable = FogEnable;
        renderData.DirectionalLights = DirectionalLights;
        renderData.DirectionalLightCount = DirectionalLightCount;
        renderData.AmbientColor = AmbientColor;
    }

    public readonly FrameRenderData ToFrameRenderData() => new()
    {
        FogColor = FogColor,
        FogStart = FogStart,
        FogEnd = FogEnd,
        FogEnable = FogEnable,
        DirectionalLightCount = DirectionalLightCount,
        DirectionalLights = DirectionalLights,
        AmbientColor = AmbientColor,
    };
}

[StructLayout(LayoutKind.Explicit, Size = 0x130)]
public struct FrameRenderData
{
    [FieldOffset(0x00)]
    public Vector4 FogColor;

    [FieldOffset(0x10)]
    public float FogStart;

    [FieldOffset(0x14)]
    public float FogEnd;

    [FieldOffset(0x18)]
    private int _fogEnable;

    public bool FogEnable
    {
        readonly get => _fogEnable != 0;
        set => _fogEnable = value ? 1 : 0;
    }

    [FieldOffset(0x1C)]
    public int DirectionalLightCount;

    [FieldOffset(0x20)]
    public DirectionalLightArray DirectionalLights;

    [FieldOffset(0x120)]
    public Vector4 AmbientColor;
}

[StructLayout(LayoutKind.Explicit, Size = 0x90)]
public struct FogLightObjectRenderData
{
    [FieldOffset(0x00)]
    public Matrix worldViewProjection;

    [FieldOffset(0x40)]
    public Matrix world;

    [FieldOffset(0x80)]
    public Vector4 UvAnimOffset;
}

[StructLayout(LayoutKind.Explicit, Size = 0x40)]
public struct FogLightSubsetRenderData : IEquatable<FogLightSubsetRenderData>
{
    [FieldOffset(0x00)]
    public Vector4 MaterialColor;

    [FieldOffset(0x10)]
    public Vector4 SelectedObjectColor;

    [FieldOffset(0x20)]
    public float DiffuseMult;

    [FieldOffset(0x24)]
    public float AmbientMult;

    [FieldOffset(0x28)]
    public float AlphaDiscard;

    [FieldOffset(0x2C)]
    private int _vertexColorEnable;

    public bool VertexColorEnable
    {
        readonly get => _vertexColorEnable != 0;
        set => _vertexColorEnable = value ? 1 : 0;
    }

    [FieldOffset(0x30)]
    private int _lightingEnable;

    public bool LightingEnable
    {
        readonly get => _lightingEnable != 0;
        set => _lightingEnable = value ? 1 : 0;
    }

    [FieldOffset(0x34)]
    private int _ignoreFog;

    public bool IgnoreFog
    {
        readonly get => _ignoreFog != 0;
        set => _ignoreFog = value ? 1 : 0;
    }

    public readonly bool Equals(FogLightSubsetRenderData other) =>
        MaterialColor == other.MaterialColor &&
        SelectedObjectColor == other.SelectedObjectColor &&
        DiffuseMult == other.DiffuseMult &&
        AmbientMult == other.AmbientMult &&
        AlphaDiscard == other.AlphaDiscard &&
        _vertexColorEnable == other._vertexColorEnable &&
        _lightingEnable == other._lightingEnable &&
        _ignoreFog == other._ignoreFog;

    public override readonly bool Equals(object obj) => obj is FogLightSubsetRenderData other && Equals(other);

    public override readonly int GetHashCode() => HashCode.Combine(
        MaterialColor,
        SelectedObjectColor,
        DiffuseMult,
        AmbientMult,
        AlphaDiscard,
        _vertexColorEnable,
        _lightingEnable,
        _ignoreFog);
}
