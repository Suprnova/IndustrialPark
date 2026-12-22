using SharpDX;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.Linq;

namespace IndustrialPark.Assets;

public class MinfReference : GenericAssetDataContainer
{
    public static int Size => 56;
    [ValidReferenceRequired]
    public AssetID Model { get; set; }
    public ushort Flags { get; set; }
    public byte Parent { get; set; }
    public byte Bone { get; set; }
    public AssetSingle RightX { get; set; }
    public AssetSingle RightY { get; set; }
    public AssetSingle RightZ { get; set; }
    public AssetSingle UpX { get; set; }
    public AssetSingle UpY { get; set; }
    public AssetSingle UpZ { get; set; }
    public AssetSingle AtX { get; set; }
    public AssetSingle AtY { get; set; }
    public AssetSingle AtZ { get; set; }
    public AssetSingle PosX { get; set; }
    public AssetSingle PosY { get; set; }
    public AssetSingle PosZ { get; set; }

    public MinfReference()
    {
        RightX = 1f;
        UpY = 1f;
        AtZ = 1f;
    }

    public MinfReference(EndianReader reader)
    {
        Model = reader.ReadUInt32();
        Flags = reader.ReadUInt16();
        Parent = reader.ReadByte();
        Bone = reader.ReadByte();
        RightX = reader.ReadSingle();
        RightY = reader.ReadSingle();
        RightZ = reader.ReadSingle();
        UpX = reader.ReadSingle();
        UpY = reader.ReadSingle();
        UpZ = reader.ReadSingle();
        AtX = reader.ReadSingle();
        AtY = reader.ReadSingle();
        AtZ = reader.ReadSingle();
        PosX = reader.ReadSingle();
        PosY = reader.ReadSingle();
        PosZ = reader.ReadSingle();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Model);
        writer.Write(Flags);
        writer.Write(Parent);
        writer.Write(Bone);
        writer.Write(RightX);
        writer.Write(RightY);
        writer.Write(RightZ);
        writer.Write(UpX);
        writer.Write(UpY);
        writer.Write(UpZ);
        writer.Write(AtX);
        writer.Write(AtY);
        writer.Write(AtZ);
        writer.Write(PosX);
        writer.Write(PosY);
        writer.Write(PosZ);
    }

    public override string ToString() => HexUIntTypeConverter.StringFromAssetID(Model);
}

public class MinfParam : GenericAssetDataContainer
{
    private static readonly FrozenSet<uint> s_validParamTypes =
        Enum.GetValues<EMinfParamType>().Select(p => (uint)p).ToFrozenSet();

    private readonly string originalValue = null;
    private readonly byte[] originalData = null;
    private readonly byte originalWordLength = 0;

    public AssetID Type_Hex { get; set; }
    public EMinfParamType Type_Enum
    {
        get
        {
            uint value = Type_Hex;
            return s_validParamTypes.Contains(value) ? (EMinfParamType)value : EMinfParamType.Unknown;
        }
        set => Type_Hex = (uint)value;
    }
    [Description("Value is a string (in this case, representing one or more numbers), but it's not an actual number - so be careful with the formatting! Anything you type will be accepted.")]
    public string Value { get; set; }

    public MinfParam()
    {
        Type_Hex = 0;
        Value = "0.0";
    }

    public MinfParam(EndianReader reader)
    {
        Type_Hex = reader.ReadUInt32();
        originalWordLength = reader.ReadByte();
        int length = originalWordLength * 4 + 3;
        long start = reader.BaseStream.Position;
        string text = reader.ReadString(length);
        reader.BaseStream.Position = start;
        originalData = reader.ReadBytes(length);
        int terminator = text.IndexOf('\0');
        Value = terminator < 0 ? text : text[..terminator];
        originalValue = Value;
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.Write(Type_Hex);

        if (originalData != null && Value == originalValue)
        {
            writer.Write(originalWordLength);
            writer.Write(originalData);
            return;
        }

        var pDataLen = Value.Length + 2;
        while (pDataLen % 4 != 0)
            pDataLen++;

        writer.Write((byte)(pDataLen / 4 - 1));
        writer.WriteRawString(Value);

        do
            writer.Write((byte)0);
        while (writer.BaseStream.Length % 4 != 0);
    }

    public override string ToString() => $"[{Type_Enum}] " + Value;
}

public class AssetMINF : Asset
{
    private static readonly FrozenSet<uint> s_validBrainIdsBfbb =
        Enum.GetValues<EBrainID_BFBB>().Select(p => (uint)p).ToFrozenSet();
    private static readonly FrozenSet<uint> s_validBrainIdsMovie =
        Enum.GetValues<EBrainID_Movie>().Select(p => (uint)p).ToFrozenSet();
    private static readonly FrozenSet<uint> s_validBrainIdsIncredibles =
        Enum.GetValues<EBrainID_Incredibles>().Select(p => (uint)p).ToFrozenSet();
    private static readonly FrozenSet<uint> s_validBrainIdsRotu =
        Enum.GetValues<EBrainID_ROTU>().Select(p => (uint)p).ToFrozenSet();
    private static readonly FrozenSet<uint> s_validBrainIdsRatProto =
        Enum.GetValues<EBrainID_RatProto>().Select(p => (uint)p).ToFrozenSet();

    private const string categoryName = "Model Info";
    public override string AssetInfo => string.Join(", ", References.Select(r => HexUIntTypeConverter.StringFromAssetID(r.Model)));

    [Category(categoryName), ValidReferenceRequired]
    public AssetID AnimationTable { get; set; }
    [Category(categoryName)]
    public AssetID CombatID { get; set; }

    private const string categoryNameBrain = categoryName + ": Brain ID";

    [Category(categoryNameBrain)]
    public AssetID BrainID { get; set; }
    [Category(categoryNameBrain)]
    public EBrainID_BFBB BrainID_BFBB
    {
        get
        {
            uint value = BrainID;
            return s_validBrainIdsBfbb.Contains(value) ? (EBrainID_BFBB)value : EBrainID_BFBB.Unknown;
        }
        set { BrainID = (uint)value; }
    }
    [Category(categoryNameBrain)]
    public EBrainID_Movie BrainID_Movie
    {
        get
        {
            uint value = BrainID;
            return s_validBrainIdsMovie.Contains(value) ? (EBrainID_Movie)value : EBrainID_Movie.Unknown;
        }
        set { BrainID = (uint)value; }
    }
    [Category(categoryNameBrain)]
    public EBrainID_Incredibles BrainID_Incredibles
    {
        get
        {
            uint value = BrainID;
            return s_validBrainIdsIncredibles.Contains(value) ? (EBrainID_Incredibles)value : EBrainID_Incredibles.Unknown;
        }
        set { BrainID = (uint)value; }
    }
    [Category(categoryNameBrain)]
    public EBrainID_ROTU BrainID_ROTU
    {
        get
        {
            uint value = BrainID;
            return s_validBrainIdsRotu.Contains(value) ? (EBrainID_ROTU)value : EBrainID_ROTU.Unknown;
        }
        set { BrainID = (uint)value; }
    }
    [Category(categoryNameBrain)]
    public EBrainID_RatProto BrainID_RatProto
    {
        get
        {
            uint value = BrainID;
            return s_validBrainIdsRatProto.Contains(value) ? (EBrainID_RatProto)value : EBrainID_RatProto.Unknown;
        }
        set { BrainID = (uint)value; }
    }

    [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public MinfReference[] References { get; set; }

    private MinfParam[] _parameters;
    [Category(categoryName), Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public MinfParam[] Parameters
    {
        get => _parameters;
        set
        {
            _parameters = value ?? Array.Empty<MinfParam>();
            CalculateTransformation();
        }
    }

    public AssetMINF(string assetName) : base(assetName, AssetType.ModelInfo)
    {
        References = new MinfReference[0];
        _parameters = new MinfParam[0];
        TransformMatrix = Matrix.Identity;
    }

    public AssetMINF(AssetRecord record, EndianReader reader) : base(record)
    {
        reader.ReadInt32();
        int amountOfReferences = reader.ReadInt32();
        AnimationTable = reader.ReadUInt32();
        if (game != GameVersion.N100F)
        {
            CombatID = reader.ReadUInt32();
            BrainID = reader.ReadUInt32();
        }

        References = new MinfReference[reader.RequireEntries(amountOfReferences, 4)];
        for (int i = 0; i < References.Length; i++)
            References[i] = new MinfReference(reader);

        var mParams = new List<MinfParam>();
        while (!reader.IsEndOfStream())
            mParams.Add(new MinfParam(reader));
        _parameters = mParams.ToArray();

        CalculateTransformation();
    }

    public override void Serialize(EndianWriter writer)
    {
        writer.WriteMagic("MINF");
        writer.Write(References.Length);
        writer.Write(AnimationTable);

        if (game != GameVersion.N100F)
        {
            writer.Write(CombatID);
            writer.Write(BrainID);
        }

        foreach (var r in References)
            r.Serialize(writer);
        foreach (var b in _parameters)
            b.Serialize(writer);
    }

    [Browsable(false)]
    public string fileNameWithoutExtension => assetName.Replace(".MINF", "");


    public static bool drawOnlyFirst = false;

    [Browsable(false)]
    public Matrix TransformMatrix { get; private set; }

    public void CalculateTransformation()
    {
        TransformMatrix = Matrix.Scaling(GetScaleParameter());
    }

    private Vector3 GetScaleParameter()
    {
        if (_parameters == null)
            return Vector3.One;

        foreach (var param in _parameters)
            if (param != null && (uint)param.Type_Hex == (uint)EMinfParamType.ScaleModel)
                return ParamToVector(param.Value);
        return Vector3.One;
    }

    private static Vector3 ParamToVector(string paramValue)
    {
        if (string.IsNullOrWhiteSpace(paramValue))
            return Vector3.One;

        ReadOnlySpan<char> span = paramValue.AsSpan().Trim().Trim("{}");
        int firstComma = span.IndexOf(',');
        if (firstComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> firstToken = span.Slice(0, firstComma);
        ReadOnlySpan<char> rest = span.Slice(firstComma + 1);
        int secondComma = rest.IndexOf(',');
        if (secondComma < 0)
            return Vector3.One;

        ReadOnlySpan<char> secondToken = rest.Slice(0, secondComma);
        ReadOnlySpan<char> afterSecond = rest.Slice(secondComma + 1);
        int thirdComma = afterSecond.IndexOf(',');
        ReadOnlySpan<char> thirdToken = thirdComma >= 0 ? afterSecond.Slice(0, thirdComma) : afterSecond;

        if (!TryParseFiniteFloat(firstToken, out float x) ||
            !TryParseFiniteFloat(secondToken, out float y) ||
            !TryParseFiniteFloat(thirdToken, out float z))
        {
            return Vector3.One;
        }

        return new Vector3(x, y, z);
    }

    private static bool TryParseFiniteFloat(ReadOnlySpan<char> token, out float value) =>
        float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);

    public override void SetDynamicProperties(DynamicTypeDescriptor dt)
    {
        if (game == GameVersion.N100F)
        {
            dt.RemoveProperty("CombatID");
            dt.RemoveProperty("BrainID");
        }
        if (game != GameVersion.BFBB)
            dt.RemoveProperty("BrainID_BFBB");
        if (!game.IsIncrediblesOrTssm())
        {
            dt.RemoveProperty("BrainID_Movie");
            dt.RemoveProperty("BrainID_Incredibles");
        }
        if (game != GameVersion.ROTU)
            dt.RemoveProperty("BrainID_ROTU");
        if (game != GameVersion.Ratatouille)
            dt.RemoveProperty("BrainID_RatProto");

        base.SetDynamicProperties(dt);
    }

    public void ApplyScale(Vector3 scale)
    {
        static string VectorToParam(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "{{ {0:.0###########}, {1:.0###########}, {2:.0###########} }}", v.X, v.Y, v.Z);

        var mparams = _parameters != null ? _parameters.ToList() : new List<MinfParam>();

        var sparamIndex = -1;
        for (int i = 0; i < mparams.Count; i++)
            if (mparams[i] != null && (uint)mparams[i].Type_Hex == (uint)EMinfParamType.ScaleModel)
            {
                sparamIndex = i;
                break;
            }

        if (sparamIndex == -1)
        {
            mparams.Add(new MinfParam() { Type_Enum = EMinfParamType.ScaleModel, Value = VectorToParam(scale) });
        }
        else
        {
            var scaleParam = mparams[sparamIndex];
            Vector3 prevScale = ParamToVector(scaleParam.Value);
            mparams[sparamIndex].Value = VectorToParam(new Vector3(prevScale.X * scale.X, prevScale.Y * scale.Y, prevScale.Z * scale.Z));
        }

        Parameters = mparams.ToArray();
    }
}