using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public enum LinkParameterKind
{
    Unknown,
    Int,
    Float,
    AssetId,
    Raw
}

[JsonObject]
public class Link : GenericAssetDataContainer
{
    public const int sizeOfStruct = 32;

    [ValidReferenceRequired]
    public AssetID TargetAsset { get; set; }
    public ushort EventReceiveID { get; set; }
    public ushort EventSendID { get; set; }
    [IgnoreVerification]
    public AssetID Parameter1 { get; set; }
    [IgnoreVerification]
    public AssetID Parameter2 { get; set; }
    [IgnoreVerification]
    public AssetID Parameter3 { get; set; }
    [IgnoreVerification]
    public AssetID Parameter4 { get; set; }
    [Browsable(false)]
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public LinkParameterKind ParameterKind1 { get; set; }
    [Browsable(false)]
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public LinkParameterKind ParameterKind2 { get; set; }
    [Browsable(false)]
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public LinkParameterKind ParameterKind3 { get; set; }
    [Browsable(false)]
    [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
    public LinkParameterKind ParameterKind4 { get; set; }
    [JsonIgnore]
    public float FloatParameter1
    {
        get => BitConverter.ToSingle(BitConverter.GetBytes(Parameter1), 0);
        set => Parameter1 = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
    }
    [JsonIgnore]
    public float FloatParameter2
    {
        get => BitConverter.ToSingle(BitConverter.GetBytes(Parameter2), 0);
        set => Parameter2 = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
    }
    [JsonIgnore]
    public float FloatParameter3
    {
        get => BitConverter.ToSingle(BitConverter.GetBytes(Parameter3), 0);
        set => Parameter3 = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
    }
    [JsonIgnore]
    public float FloatParameter4
    {
        get => BitConverter.ToSingle(BitConverter.GetBytes(Parameter4), 0);
        set => Parameter4 = BitConverter.ToUInt32(BitConverter.GetBytes(value), 0);
    }
    public AssetID ArgumentAsset { get; set; }
    public AssetID SourceCheckAsset { get; set; }

    public float Time { get; set; } // only for progress, timed and timed rotu
    public int Flags { get; set; } // only for progress
    public bool Enabled { get; set; } = true; // only for timed rotu
    [JsonIgnore]
    public LinkType LinkType { get; set; } = LinkType.Normal;

    [JsonIgnore]
    public N100FEvent EventReceiveScooby
    {
        get => (N100FEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public N100FEvent EventSendScooby
    {
        get => (N100FEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public BFBBEvent EventReceiveBFBB
    {
        get => (BFBBEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public BFBBEvent EventSendBFBB
    {
        get => (BFBBEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public TSSMEvent EventReceiveTSSM
    {
        get => (TSSMEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public TSSMEvent EventSendTSSM
    {
        get => (TSSMEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public IncrediblesEvent EventReceiveIncredibles
    {
        get => (IncrediblesEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public IncrediblesEvent EventSendIncredibles
    {
        get => (IncrediblesEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public ROTUEvent EventReceiveROTU
    {
        get => (ROTUEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public ROTUEvent EventSendROTU
    {
        get => (ROTUEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public RatatouilleEvent EventReceiveRatProto
    {
        get => (RatatouilleEvent)unchecked((short)EventReceiveID);
        set => EventReceiveID = unchecked((ushort)(short)value);
    }
    [JsonIgnore]
    public RatatouilleEvent EventSendRatProto
    {
        get => (RatatouilleEvent)unchecked((short)EventSendID);
        set => EventSendID = unchecked((ushort)(short)value);
    }

    [JsonConstructor]
    private Link()
    {
    }

    public Link(GameVersion game)
    {
        _game = game;
    }

    public Link Clone() => (Link)MemberwiseClone();

    public LinkParameterKind GetParameterKind(int index) => index switch
    {
        0 => ParameterKind1,
        1 => ParameterKind2,
        2 => ParameterKind3,
        3 => ParameterKind4,
        _ => throw new ArgumentOutOfRangeException(nameof(index), index, "Parameter index must be between 0 and 3.")
    };

    public void SetParameterKind(int index, LinkParameterKind kind)
    {
        switch (index)
        {
            case 0: ParameterKind1 = kind; break;
            case 1: ParameterKind2 = kind; break;
            case 2: ParameterKind3 = kind; break;
            case 3: ParameterKind4 = kind; break;
            default: throw new ArgumentOutOfRangeException(nameof(index), index, "Parameter index must be between 0 and 3.");
        }
    }

    public Link(EndianReader reader, LinkType type, GameVersion game)
    {
        _game = game;
        LinkType = type;

        if (type == LinkType.Normal)
        {
            EventReceiveID = reader.ReadUInt16();
            EventSendID = reader.ReadUInt16();
            TargetAsset = reader.ReadUInt32();
            Parameter1 = reader.ReadUInt32();
            Parameter2 = reader.ReadUInt32();
            Parameter3 = reader.ReadUInt32();
            Parameter4 = reader.ReadUInt32();
            ArgumentAsset = reader.ReadUInt32();
            SourceCheckAsset = reader.ReadUInt32();
        }
        else
        {
            Time = reader.ReadSingle();
            if (type == LinkType.Progress)
                Flags = reader.ReadInt32();
            TargetAsset = reader.ReadUInt32();
            EventSendID = (ushort)reader.ReadUInt32();
            Parameter1 = reader.ReadUInt32();
            Parameter2 = reader.ReadUInt32();
            Parameter3 = reader.ReadUInt32();
            Parameter4 = reader.ReadUInt32();
            ArgumentAsset = reader.ReadUInt32();
        }
        if (type == LinkType.TimedRotu)
        {
            Enabled = reader.ReadBoolean();
            reader.ReadBytes(3);
        }
    }

    public override void Serialize(EndianWriter writer) { }

    public void Serialize(LinkType type, EndianWriter writer)
    {
        if (type == LinkType.Normal)
        {
            writer.Write(EventReceiveID);
            writer.Write(EventSendID);
            writer.Write(TargetAsset);
            writer.Write(Parameter1);
            writer.Write(Parameter2);
            writer.Write(Parameter3);
            writer.Write(Parameter4);
            writer.Write(ArgumentAsset);
            writer.Write(SourceCheckAsset);
        }
        else
        {
            writer.Write(Time);
            if (type == LinkType.Progress)
                writer.Write(Flags);
            writer.Write(TargetAsset);
            writer.Write((int)EventSendID);
            writer.Write(Parameter1);
            writer.Write(Parameter2);
            writer.Write(Parameter3);
            writer.Write(Parameter4);
            writer.Write(ArgumentAsset);
        }
        if (type == LinkType.TimedRotu)
        {
            writer.Write(Enabled);
            writer.Write(new byte[3]);
        }
        
    }

    public override string ToString()
    {
        string recEvent = GameEvents.NameOf(game, unchecked((short)EventReceiveID)) ?? EventReceiveID.ToString();
        string sndEvent = GameEvents.NameOf(game, unchecked((short)EventSendID)) ?? EventSendID.ToString();

        string assetName = HexUIntTypeConverter.StringFromAssetID(TargetAsset);
        if (LinkType == LinkType.Normal)
            return $"{recEvent} => {sndEvent} => {assetName}";
        else
            return $"{(LinkType == LinkType.TimedRotu && Enabled == false ? "[DISABLED] " : "")}{Time.ToString()} => {sndEvent} => {assetName}";
    }

    public override void Verify(IAssetVerificationService verificationService, List<string> result)
    {
        base.Verify(verificationService, result);

        var eventCount = GameEvents.CountOf(game);

        if (EventReceiveID == 0 || EventReceiveID >= eventCount)
            result.Add("Link receives event of unknown type: " + EventReceiveID.ToString());
        if (EventSendID == 0 || EventSendID >= eventCount)
            result.Add("Link sends event of unknown type: " + EventSendID.ToString());
    }
}