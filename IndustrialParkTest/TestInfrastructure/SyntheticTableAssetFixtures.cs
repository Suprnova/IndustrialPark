using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using IndustrialPark.Rendering;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.TestInfrastructure;

internal static class SyntheticTableAssetFixtures
{
    public static AssetGeneric ToSyntheticAsset(
        EvilAsset evilAsset,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var host = AssetHost.FromEvilHop(evilAsset, game, platform);
        return new AssetGeneric(host.ToAssetRecord(game, platform));
    }

    public static AssetGeneric CreateSyntheticMinf(
        string name,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        return ToSyntheticAsset(minf, game, platform);
    }

    public static AssetGeneric CreateSyntheticLodt(
        string name,
        IEnumerable<LODTableAsset.Entry> entries,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var lodt = new LODTableAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var entry in entries)
            lodt.Entries.Add(entry);
        return ToSyntheticAsset(lodt, game, platform);
    }

    private static SoundInfoAsset.DspHeader ParseDspHeader(uint soundId, byte[] rawHeader)
    {
        var dsp = new SoundInfoAsset.DspHeader
        {
            SoundAssetId = new AssetId(soundId)
        };
        if (rawHeader != null && rawHeader.Length >= 0x60)
        {
            ReadOnlySpan<byte> s = rawHeader;
            dsp.SampleCount = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(0, 4));
            dsp.NibbleCount = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(4, 4));
            dsp.SampleRate = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(8, 4));
            dsp.IsLooped = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(12, 2)) != 0;
            dsp.Format = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(14, 2));
            dsp.LoopStart = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(16, 4));
            dsp.LoopEnd = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(20, 4));
            dsp.InitialOffset = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(24, 4));
            dsp.Coefficients.Clear();
            for (int i = 0; i < 16; i++)
                dsp.Coefficients.Add(BinaryPrimitives.ReadInt16BigEndian(s.Slice(28 + i * 2, 2)));
            dsp.Gain = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(60, 2));
            dsp.PredictorScale = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(62, 2));
            dsp.History1 = BinaryPrimitives.ReadInt16BigEndian(s.Slice(64, 2));
            dsp.History2 = BinaryPrimitives.ReadInt16BigEndian(s.Slice(66, 2));
            dsp.LoopPredictorScale = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(68, 2));
            dsp.LoopHistory1 = BinaryPrimitives.ReadInt16BigEndian(s.Slice(70, 2));
            dsp.LoopHistory2 = BinaryPrimitives.ReadInt16BigEndian(s.Slice(72, 2));
            dsp.Unknown.Clear();
            for (int i = 0; i < 22; i++)
                dsp.Unknown.Add(s[74 + i]);
        }
        return dsp;
    }

    public static AssetGeneric CreateSyntheticGcnV1Sndi(
        string name,
        IEnumerable<(uint SoundId, byte[] Header)> effects,
        IEnumerable<(uint SoundId, byte[] Header)> streams,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var sndi = new SoundInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var (soundId, header) in effects)
            sndi.Effects.Add(ParseDspHeader(soundId, header));
        foreach (var (soundId, header) in streams)
            sndi.Streams.Add(ParseDspHeader(soundId, header));
        return ToSyntheticAsset(sndi, game, platform);
    }

    public static SoundInfoAsset.VagHeader ToVagHeader(EntrySoundInfo_PS2 entry)
    {
        uint magic = entry.magic is { Length: >= 4 }
            ? BinaryPrimitives.ReadUInt32LittleEndian(entry.magic)
            : 0x70474156u;
        var vag = new SoundInfoAsset.VagHeader
        {
            Magic = magic,
            Version = entry.Version,
            SoundAssetId = new AssetId(entry.SoundAssetID),
            DataSize = entry.DataSize,
            SampleRate = entry.SampleRate
        };
        byte[] unknownBytes = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(0, 4), entry.StreamInterleaveSize);
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(4, 4), entry.StreamInterleaveCount);
        BinaryPrimitives.WriteUInt32LittleEndian(unknownBytes.AsSpan(8, 4), entry.reserved2);
        vag.Unknown.Clear();
        foreach (byte b in unknownBytes)
            vag.Unknown.Add(b);
        byte[] nameBytes = Encoding.Latin1.GetBytes((entry.TrackName ?? "").PadRight(16, '\0'));
        vag.Name.Clear();
        for (int i = 0; i < 16; i++)
            vag.Name.Add(i < nameBytes.Length ? nameBytes[i] : (byte)0);
        return vag;
    }

    public static AssetGeneric CreateSyntheticPs2Sndi(
        string name,
        IEnumerable<EntrySoundInfo_PS2> effects,
        IEnumerable<EntrySoundInfo_PS2> streams,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.PlayStation2)
    {
        var sndi = new SoundInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var e in effects)
            sndi.Effects.Add(ToVagHeader(e));
        foreach (var s in streams)
            sndi.Streams.Add(ToVagHeader(s));
        return ToSyntheticAsset(sndi, game, platform);
    }

    public static EvilHopMinfModelResourceAdapter CreateMinfAdapter(
        string name,
        uint? id = null,
        IEnumerable<uint> referencedModelIds = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(id ?? BKDRHash.Calculate(name)),
            Name = name
        };
        if (referencedModelIds != null)
        {
            foreach (uint modelId in referencedModelIds)
                minf.ModelInstances.Add(new ModelInfoAsset.Instance { ModelId = new AssetId(modelId) });
        }
        var host = AssetHost.FromEvilHop(minf, game, platform);
        return new EvilHopMinfModelResourceAdapter(host, minf);
    }

    public static AssetHost CreateEvilHopLodtHost(
        string name,
        IEnumerable<LODTableAsset.Entry> entries,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var lodt = new LODTableAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var entry in entries)
            lodt.Entries.Add(entry);
        return AssetHost.FromEvilHop(lodt, game, platform);
    }

    public static AssetHost CreateEvilHopPiptHost(
        string name,
        IEnumerable<PipeInfoTableAsset.Entry> entries,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var pipt = new PipeInfoTableAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        foreach (var entry in entries)
            pipt.Entries.Add(entry);
        return AssetHost.FromEvilHop(pipt, game, platform);
    }
}
