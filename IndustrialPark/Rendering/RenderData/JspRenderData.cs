using SharpDX;
using System;
using System.Runtime.InteropServices;

namespace IndustrialPark.Rendering.RenderData;

[StructLayout(LayoutKind.Explicit, Size = 0x90)]
public struct JspRenderData
{
    [FieldOffset(0)]
    public Matrix worldViewProjection;

    [FieldOffset(0x40)]
    public Vector4 MaterialColor;

    [FieldOffset(0x50)]
    public Vector4 FogColor;

    [FieldOffset(0x60)]
    public float FogStart;

    [FieldOffset(0x64)]
    public float FogEnd;

    [FieldOffset(0x68)]
    private int _fogEnable;

    public bool FogEnable
    {
        readonly get => _fogEnable != 0;
        set => _fogEnable = value ? 1 : 0;
    }

    [FieldOffset(0x6C)]
    private int _vertexColorEnable;

    public bool VertexColorEnable
    {
        readonly get => _vertexColorEnable != 0;
        set => _vertexColorEnable = value ? 1 : 0;
    }

    [FieldOffset(0x70)]
    public Vector4 SelectedObjectColor;

    [FieldOffset(0x80)]
    public float AlphaDiscard;

    [FieldOffset(0x84)]
    private int _lightmapEnable;

    public bool LightmapEnable
    {
        readonly get => _lightmapEnable != 0;
        set => _lightmapEnable = value ? 1 : 0;
    }
}

[StructLayout(LayoutKind.Explicit, Size = 0x40)]
public struct JspObjectRenderData : IEquatable<JspObjectRenderData>
{
    [FieldOffset(0x00)]
    public Matrix worldViewProjection;

    public readonly bool Equals(JspObjectRenderData other) =>
        worldViewProjection == other.worldViewProjection;

    public override readonly bool Equals(object obj) => obj is JspObjectRenderData other && Equals(other);

    public override readonly int GetHashCode() => worldViewProjection.GetHashCode();
}

[StructLayout(LayoutKind.Explicit, Size = 0x30)]
public struct JspSubsetRenderData : IEquatable<JspSubsetRenderData>
{
    [FieldOffset(0x00)]
    public Vector4 MaterialColor;

    [FieldOffset(0x10)]
    public Vector4 SelectedObjectColor;

    [FieldOffset(0x20)]
    public float AlphaDiscard;

    [FieldOffset(0x24)]
    private int _vertexColorEnable;

    public bool VertexColorEnable
    {
        readonly get => _vertexColorEnable != 0;
        set => _vertexColorEnable = value ? 1 : 0;
    }

    [FieldOffset(0x28)]
    private int _lightmapEnable;

    public bool LightmapEnable
    {
        readonly get => _lightmapEnable != 0;
        set => _lightmapEnable = value ? 1 : 0;
    }

    public readonly bool Equals(JspSubsetRenderData other) =>
        MaterialColor == other.MaterialColor &&
        SelectedObjectColor == other.SelectedObjectColor &&
        AlphaDiscard == other.AlphaDiscard &&
        _vertexColorEnable == other._vertexColorEnable &&
        _lightmapEnable == other._lightmapEnable;

    public override readonly bool Equals(object obj) => obj is JspSubsetRenderData other && Equals(other);

    public override readonly int GetHashCode() => HashCode.Combine(
        MaterialColor,
        SelectedObjectColor,
        AlphaDiscard,
        _vertexColorEnable,
        _lightmapEnable);
}
