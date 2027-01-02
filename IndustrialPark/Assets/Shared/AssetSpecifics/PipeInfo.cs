using SharpDX.Direct3D11;
using System;
using System.ComponentModel;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;

namespace IndustrialPark.Assets;

public abstract class PipeInfo : GenericAssetDataContainer
{
    protected const string categoryName = "Pipe Info";
    protected const string categoryNameFlags = "Pipe Info Flags";

    [Category(categoryName), ValidReferenceRequired]
    public AssetID Model { get; set; }
    [Category(categoryName), Description("Atomic mask, from the last atomic in bit 0 to the first atomic in the highest used bit. 0xFFFFFFFF applies to all atomics.")]
    public FlagBitmask SubObjectBits { get; set; } = IntFlagsDescriptor();
    [Category(categoryName)]
    public uint PipeFlags { get; set; }
    [Category(categoryName)]
    public PiptPreset PipeFlags_Preset
    {
        get
        {
            foreach (PiptPreset v in Enum.GetValues(typeof(PiptPreset)))
                if ((uint)v == PipeFlags)
                    return v;
            return PiptPreset.None;
        }
        set
        {
            PipeFlags = (uint)value;
        }
    }

    [Category(categoryNameFlags)]
    public abstract bool IgnoreFog { get; set; }

    [Category(categoryNameFlags)]
    public BlendFactorType DestinationBlend
    {
        get => (BlendFactorType)GetFlagField(12, 4);
        set => SetFlagField((uint)value, 12, 4, nameof(DestinationBlend));
    }

    [Category(categoryNameFlags)]
    public BlendFactorType SourceBlend
    {
        get => (BlendFactorType)GetFlagField(8, 4);
        set => SetFlagField((uint)value, 8, 4, nameof(SourceBlend));
    }

    [Category(categoryNameFlags)]
    public LightingMode LightingMode
    {
        get => (LightingMode)GetFlagField(6, 2);
        set => SetFlagField((uint)value, 6, 2, nameof(LightingMode));
    }

    [Category(categoryNameFlags)]
    public PiptCullMode CullMode
    {
        get => (PiptCullMode)GetFlagField(4, 2);
        set => SetFlagField((uint)value, 4, 2, nameof(CullMode));
    }

    [Category(categoryNameFlags)]
    public abstract ZWriteMode ZWriteMode { get; set; }

    public abstract byte AlphaDiscard { get; set; }

    /// <summary>The <see cref="DrawPasses"/> pass that the model parts using this entry are drawn in.</summary>
    internal int DrawPass => SourceBlend == BlendFactorType.None && DestinationBlend == BlendFactorType.None
        ? DrawPasses.Opaque
        : DrawPasses.ForLayer(DrawLayer, IsSortDisabled);

    private protected abstract int DrawLayer { get; }

    private protected virtual bool IsSortDisabled => false;

    protected uint GetFlagField(int shift, int bits) => (PipeFlags >> shift) & ((1u << bits) - 1);

    protected void SetFlagField(uint value, int shift, int bits, string propertyName)
    {
        uint max = (1u << bits) - 1;
        if (value > max)
            throw new ArgumentOutOfRangeException(propertyName, value, $"Value must be between 0 and {max}.");
        uint mask = max << shift;
        PipeFlags = (PipeFlags & ~mask) | (value << shift);
    }

    public static PipeInfo Create(GameVersion game) => game >= GameVersion.Incredibles
        ? new PipeInfoMovie(game) : new PipeInfoBFBB(game);

    public static PipeInfo Read(EndianReader reader, GameVersion game) => game >= GameVersion.Incredibles
        ? new PipeInfoMovie(reader, game) : new PipeInfoBFBB(reader, game);

    protected PipeInfo(GameVersion game)
    {
        _game = game;

        Model = 0;
        SubObjectBits.FlagValueInt = 0xFFFFFFFF;
    }

    public override string ToString()
    {
        return $"{HexUIntTypeConverter.StringFromAssetID(Model)} - {SubObjectBits}";
    }

    public override bool Equals(object obj)
    {
        if (obj != null && obj is PipeInfo entry)
            return Model.Equals(entry.Model) && SubObjectBits.FlagValueInt.Equals(entry.SubObjectBits.FlagValueInt);
        return false;
    }

    public override int GetHashCode()
    {
        return Model.GetHashCode();
    }

    public BlendOption GetSharpBlendMode(bool src)
    {
        return GetSharpBlendMode(src ? SourceBlend : DestinationBlend, src);
    }

    internal static BlendOption GetSharpBlendMode(BlendFactorType mode, bool src)
    {
        switch (mode)
        {
            case BlendFactorType.Zero:
                return BlendOption.Zero;
            case BlendFactorType.One:
                return BlendOption.One;
            case BlendFactorType.SourceColor:
                return BlendOption.SourceColor;
            case BlendFactorType.InverseSourceColor:
                return BlendOption.InverseSourceColor;
            case BlendFactorType.SourceAlpha:
                return BlendOption.SourceAlpha;
            case BlendFactorType.InverseSourceAlpha:
                return BlendOption.InverseSourceAlpha;
            case BlendFactorType.DestinationAlpha:
                return BlendOption.DestinationAlpha;
            case BlendFactorType.InverseDestinationAlpha:
                return BlendOption.InverseDestinationAlpha;
            case BlendFactorType.DestinationColor:
                return BlendOption.DestinationColor;
            case BlendFactorType.InverseDestinationColor:
                return BlendOption.InverseDestinationColor;
            case BlendFactorType.SourceAlphaSaturated:
                return BlendOption.SourceAlphaSaturate;
        }

        return src ? BlendOption.Zero : BlendOption.One;
    }

    protected PipeInfo(EndianReader reader, GameVersion game)
    {
        _game = game;

        Model = reader.ReadUInt32();
        SubObjectBits.FlagValueInt = reader.ReadUInt32();
        PipeFlags = reader.ReadUInt32();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Model);
        writer.Write(SubObjectBits.FlagValueInt);
        writer.Write(PipeFlags);
    }

    public PipeInfo Clone()
    {
        using var reader = EndianIO.CreateReader(Serialize(Endianness.Little), Endianness.Little);
        return Read(reader, game);
    }

    internal PipeInfo ForGame(GameVersion targetGame)
    {
        if ((this is PipeInfoMovie) == (targetGame >= GameVersion.Incredibles))
            return this;
        var result = Create(targetGame);
        result.Model = Model;
        result.SubObjectBits.FlagValueInt = SubObjectBits.FlagValueInt;
        result.PipeFlags = PipeFlags;
        return result;
    }
}

public class PipeInfoBFBB : PipeInfo
{
    [Category(categoryNameFlags), DisplayName("Alpha Compare (A)"), Description("Bits 24-31, range 0-255. Pixels must have alpha greater than this threshold.")]
    public byte AlphaCompare
    {
        get => (byte)GetFlagField(24, 8);
        set => SetFlagField(value, 24, 8, nameof(AlphaCompare));
    }

    [Browsable(false)]
    public override byte AlphaDiscard { get => AlphaCompare; set => AlphaCompare = value; }

    [Category(categoryNameFlags), DisplayName("Unknown B (0-15)")]
    public uint UnknownB
    {
        get => GetFlagField(20, 4);
        set => SetFlagField(value, 20, 4, nameof(UnknownB));
    }

    [Category(categoryNameFlags), DisplayName("Unknown C (0-7)")]
    public uint UnknownC
    {
        get => GetFlagField(17, 3);
        set => SetFlagField(value, 17, 3, nameof(UnknownC));
    }

    [Category(categoryNameFlags)]
    public override bool IgnoreFog
    {
        get => GetFlagField(16, 1) != 0;
        set => SetFlagField(value ? 1u : 0u, 16, 1, nameof(IgnoreFog));
    }

    [Category(categoryNameFlags)]
    public override ZWriteMode ZWriteMode
    {
        get => (ZWriteMode)GetFlagField(2, 2);
        set => SetFlagField((uint)value, 2, 2, nameof(ZWriteMode));
    }

    private protected override int DrawLayer => (int)GetFlagField(19, 5);

    [Category(categoryNameFlags), DisplayName("Unknown J (0-3)")]
    public uint UnknownJ
    {
        get => GetFlagField(0, 2);
        set => SetFlagField(value, 0, 2, nameof(UnknownJ));
    }

    public PipeInfoBFBB(GameVersion game) : base(game)
    {
        PipeFlags_Preset = PiptPreset.Default;
    }

    public PipeInfoBFBB(EndianReader reader, GameVersion game) : base(reader, game) { }
}

public class PipeInfoMovie : PipeInfo
{
    [Category(categoryNameFlags)]
    public PipePipeline Pipeline
    {
        get => (PipePipeline)GetFlagField(0, 3);
        set => SetFlagField((uint)value, 0, 3, nameof(Pipeline));
    }

    [Category(categoryNameFlags)]
    public override bool IgnoreFog
    {
        get => GetFlagField(3, 1) != 0;
        set => SetFlagField(value ? 1u : 0u, 3, 1, nameof(IgnoreFog));
    }

    [Category(categoryNameFlags)]
    public override ZWriteMode ZWriteMode
    {
        get => (ZWriteMode)GetFlagField(16, 2);
        set => SetFlagField((uint)value, 16, 2, nameof(ZWriteMode));
    }

    [Category(categoryNameFlags), DisplayName("Unknown Bits 18-19 (0-3)")]
    public uint Unknown18_19
    {
        get => GetFlagField(18, 2);
        set => SetFlagField(value, 18, 2, nameof(Unknown18_19));
    }

    [Category(categoryNameFlags)]
    public PipeForceOpaque ForceOpaque
    {
        get => (PipeForceOpaque)GetFlagField(20, 2);
        set => SetFlagField((uint)value, 20, 2, nameof(ForceOpaque));
    }

    [Category(categoryNameFlags)]
    public bool HDR_Brightening
    {
        get => GetFlagField(22, 1) != 0;
        set => SetFlagField(value ? 1u : 0u, 22, 1, nameof(HDR_Brightening));
    }

    [Category(categoryNameFlags)]
    public PipeMaterialEffect MaterialEffect
    {
        get => (PipeMaterialEffect)GetFlagField(23, 2);
        set => SetFlagField((uint)value, 23, 2, nameof(MaterialEffect));
    }

    [Category(categoryNameFlags)]
    public bool AlphaSortDisable
    {
        get => GetFlagField(25, 1) != 0;
        set => SetFlagField(value ? 1u : 0u, 25, 1, nameof(AlphaSortDisable));
    }

    [Category(categoryNameFlags), DisplayName("Unknown Bits 26-31 (0-63)")]
    public uint Unknown26_31
    {
        get => GetFlagField(26, 6);
        set => SetFlagField(value, 26, 6, nameof(Unknown26_31));
    }

    private PIPTLayerType layer;
    [Category(categoryName)]
    public PIPTLayerType Layer
    {
        get => layer;
        set
        {
            if ((uint)value > byte.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(Layer), value, "Layer must fit in a byte.");
            layer = value;
        }
    }

    private protected override int DrawLayer => (int)Layer;

    private protected override bool IsSortDisabled => AlphaSortDisable;

    [Category(categoryName)]
    public override byte AlphaDiscard { get; set; }
    [Category(categoryName)]
    public ushort PipePad { get; set; }

    public PipeInfoMovie(GameVersion game) : base(game) { }

    public PipeInfoMovie(EndianReader reader, GameVersion game) : base(reader, game)
    {
        Layer = (PIPTLayerType)reader.ReadByte();
        AlphaDiscard = reader.ReadByte();
        PipePad = reader.ReadUInt16();
    }

    public override void Serialize(EndianWriter writer)
    {
        base.Serialize(writer);
        writer.Write((byte)Layer);
        writer.Write(AlphaDiscard);
        writer.Write(PipePad);
    }
}
