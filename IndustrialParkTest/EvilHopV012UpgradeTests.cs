#nullable enable
using System;
using System.Collections.Immutable;
using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using Endianness = IndustrialPark.Endianness;

namespace IndustrialParkTest;

public sealed class EvilHopV012UpgradeTests
{
    [Theory]
    [InlineData(GameVersion.N100F, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    public void ParticleSystemAsset_FlagsAboveBit7_ThrowsOverflowExceptionOnPreTssm(GameVersion game, Platform platform)
    {
        var pars = new ParticleSystemAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "PARS_OVERFLOW_TEST",
            Flags = (ParticleSystemAsset.Behavior)0x00000101u
        };

        var host = AssetHost.FromEvilHop(pars, game, platform);
        Assert.Throws<OverflowException>(() => host.ToAssetRecord(game, platform));
    }

    [Theory]
    [InlineData(GameVersion.TSSM, Platform.PlayStation2)]
    [InlineData(GameVersion.TSSM, Platform.GameCube)]
    [InlineData(GameVersion.ROTU, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    [InlineData(GameVersion.Ratatouille, Platform.PlayStation2)]
    [InlineData(GameVersion.Ratatouille, Platform.GameCube)]
    public void ParticleSystemAsset_WideFlagsWithCommandDataAndLinks_RoundTripsWithCommandAdapter(GameVersion game, Platform platform)
    {
        Endianness endianness = platform.Endianness();
        var wideFlags = (ParticleSystemAsset.Behavior)0x00000181u;

        var pars = new ParticleSystemAsset
        {
            Id = new AssetId(0x61000010u),
            Name = $"PARS_WIDE_{game}_{platform}",
            ParentId = new AssetId(0x61000011u),
            TextureId = new AssetId(0x61000012u),
            Flags = wideFlags,
            Priority = 2,
            MaxParticles = 48,
            RenderFunction = ParticleSystemAsset.RenderingFunction.Sprite,
            SourceBlend = RwBlendFunction.SourceAlpha,
            DestinationBlend = RwBlendFunction.InverseSourceAlpha
        };
        pars.Physical.SystemType = 1;
        pars.Physical.CommandCount = 1;
        pars.Physical.CommandData = EvilHopParticleCommandAdapter.EncodeCommands(
            [new ParticleCommand_Age { Enabled = true, Mode = 1, AgeRate = 2.25f }],
            endianness);
        pars.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = 1,
            DestinationEvent = 2,
            DestinationAssetId = new AssetId(0x61000020u),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(1.0f),
                new IntParameter(2),
                new IntParameter(3),
                new IntParameter(4))
        });

        AssetRecord record = AssetHost.FromEvilHop(pars, game, platform).ToAssetRecord(game, platform);
        AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.True(reloadedHost.IsEvilHopBacked);
        Assert.Null(reloadedHost.LoadDiagnostic);
        var reloaded = Assert.IsType<ParticleSystemAsset>(reloadedHost.EvilHopAsset);

        Assert.Equal(wideFlags, reloaded.Flags);
        Assert.Single(reloaded.Links);

        ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(
            reloaded.Physical.CommandData,
            reloaded.Physical.CommandCount,
            game,
            endianness);
        var age = Assert.IsType<ParticleCommand_Age>(Assert.Single(decoded));
        Assert.True(age.Enabled);
        Assert.Equal((byte)1, (byte)age.Mode);
        Assert.Equal(2.25f, (float)age.AgeRate);
        Assert.Equal(record.Data, reloadedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.BFBB, Platform.GameCube)]
    [InlineData(GameVersion.TSSM, Platform.PlayStation2)]
    public void AnimationTableAsset_RawIndicesAndStateEffects_RoundTripWithoutUnparsedTail(GameVersion game, Platform platform)
    {
        var atbl = new AnimationTableAsset
        {
            Id = new AssetId(0x62000001u),
            Name = $"ATBL_V012_{game}_{platform}",
            ConstructFunc = 1u
        };
        atbl.Raw.Add(new AssetId(0x62000010u));
        atbl.Raw.Add(new AssetId(0x62000011u));

        var file = new AnimationTableAsset.File
        {
            Flags = AnimationTableAsset.File.Behavior.Reverse,
            Duration = 1.5f,
            TimeOffset = 0.25f,
            NumAnimsX = 2,
            NumAnimsY = 1,
            Physics = -1,
            StartPose = -1,
            EndPose = -1
        };
        file.RawIndices.Add(0);
        file.RawIndices.Add(1);
        atbl.Files.Add(file);

        var state = new AnimationTableAsset.State
        {
            StateId = 0x62000100u,
            FileIndex = 0u,
            Speed = 1.25f,
            SubStateId = 0u,
            SubStateCount = 0u
        };
        state.Effects.Add(new AnimationTableAsset.Effect
        {
            StartTime = 0.25f,
            EndTime = 0.75f,
            Flags = AnimationTableAsset.Effect.Behavior.StartsAtStartTime | AnimationTableAsset.Effect.Behavior.StopsAtEndTime,
            Kind = AnimationTableAsset.EffectKind.Sound,
            Probability = 100,
            Data = game == GameVersion.BFBB
                ? new AnimationTableAsset.EffectData.Sound { SoundId = new AssetId(0x62000200u) }
                : new AnimationTableAsset.EffectData.SoundGroup { SoundGroupId = new AssetId(0x62000200u) }
        });
        atbl.States.Add(state);

        AssetRecord record = AssetHost.FromEvilHop(atbl, game, platform).ToAssetRecord(game, platform);
        AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.True(reloadedHost.IsEvilHopBacked);
        Assert.Null(reloadedHost.LoadDiagnostic);
        var reloaded = Assert.IsType<AnimationTableAsset>(reloadedHost.EvilHopAsset);

        Assert.True(reloaded.GetUnparsedTail().IsEmpty);
        var reloadedFile = Assert.Single(reloaded.Files);
        Assert.Equal([0u, 1u], reloadedFile.RawIndices);
        Assert.True(reloadedFile.Physical.RawDataOffset > 0u);

        var reloadedState = Assert.Single(reloaded.States);
        Assert.Equal(1u, reloadedState.Physical.EffectCount);
        Assert.True(reloadedState.Physical.EffectOffset > 0u);
        var reloadedEffect = Assert.Single(reloadedState.Effects);
        Assert.Equal(0.25f, reloadedEffect.StartTime);
        Assert.Equal(0.75f, reloadedEffect.EndTime);
        if (game == GameVersion.BFBB)
        {
            var soundData = Assert.IsType<AnimationTableAsset.EffectData.Sound>(reloadedEffect.Data);
            Assert.Equal(new AssetId(0x62000200u), soundData.SoundId);
        }
        else
        {
            var sgData = Assert.IsType<AnimationTableAsset.EffectData.SoundGroup>(reloadedEffect.Data);
            Assert.Equal(new AssetId(0x62000200u), sgData.SoundGroupId);
        }
        Assert.Equal(record.Data, reloadedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    public void CutsceneTableEntry_TimeChunkOffsetsVisibilityAndBreaks_RoundTripWithoutUnparsedTail(GameVersion game, Platform platform)
    {
        var ctoc = new CutsceneTableAsset
        {
            Id = new AssetId(0x63000001u),
            Name = $"CTOC_V012_{game}_{platform}"
        };

        var entry = new CutsceneTableEntry
        {
            SoundLeft = "CUT_L",
            SoundRight = "CUT_R"
        };
        entry.Physical.HeaderSize = 80u;
        entry.TimeChunkOffsets.Add(0x100u);
        entry.TimeChunkOffsets.Add(0x300u);
        var vis = new CutsceneTableEntry.VisibilityTrack
        {
            ModelIndex = 1,
            AtomicIndex = 2,
            StartFrame = 10,
            EndFrame = 20
        };
        vis.Frames.Add(0x000007FFu);
        entry.Visibility.Add(vis);
        entry.Breaks.Add(new CutsceneTableEntry.TimeBreak
        {
            Time = 1.5f,
            ModelIndex = CutsceneTableEntry.TimeBreak.Camera
        });
        ctoc.Cutscenes.Add(entry);

        AssetRecord record = AssetHost.FromEvilHop(ctoc, game, platform).ToAssetRecord(game, platform);
        AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.Null(reloadedHost.LoadDiagnostic);
        Assert.True(reloadedHost.IsEvilHopBacked);
        var reloaded = Assert.IsType<CutsceneTableAsset>(reloadedHost.EvilHopAsset);

        var reloadedEntry = Assert.Single(reloaded.Cutscenes);
        Assert.True(reloadedEntry.GetUnparsedTail().IsEmpty);
        Assert.Equal([0x100u, 0x300u], reloadedEntry.TimeChunkOffsets);
        var reloadedVis = Assert.Single(reloadedEntry.Visibility);
        Assert.Equal((ushort)1, reloadedVis.ModelIndex);
        Assert.Equal((ushort)2, reloadedVis.AtomicIndex);
        var reloadedBreak = Assert.Single(reloadedEntry.Breaks);
        Assert.Equal(1.5f, reloadedBreak.Time);
        Assert.Equal(CutsceneTableEntry.TimeBreak.Camera, reloadedBreak.ModelIndex);
        Assert.Equal(record.Data, reloadedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void ShrapnelAsset_TssmParticleFragment_RoundTripsWithoutShortRead(Platform platform)
    {
        var shrp = new ShrapnelAsset
        {
            Id = new AssetId(0x64000001u),
            Name = $"SHRP_PARTICLE_{platform}"
        };
        byte[] particlePayload = new byte[480];
        particlePayload[0] = 0x5A;
        particlePayload[479] = 0xAB;
        shrp.Frags.Add(new ShrapnelAsset.Fragment
        {
            Kind = ShrapnelAsset.FragmentKind.Particle,
            Id = new AssetId(0x64000010u),
            Data = particlePayload
        });

        AssetRecord record = AssetHost.FromEvilHop(shrp, GameVersion.TSSM, platform).ToAssetRecord(GameVersion.TSSM, platform);
        AssetHost reloadedHost = AssetHost.FromRecord(record, preferEvilHop: true);

        Assert.Null(reloadedHost.LoadDiagnostic);
        Assert.True(reloadedHost.IsEvilHopBacked);
        var reloaded = Assert.IsType<ShrapnelAsset>(reloadedHost.EvilHopAsset);
        var frag = Assert.Single(reloaded.Frags);
        Assert.Equal(ShrapnelAsset.FragmentKind.Particle, frag.Kind);
        Assert.Equal(new AssetId(0x64000010u), frag.Id);
        Assert.Equal(480, frag.Data.Length);
        Assert.Equal((byte)0x5A, frag.Data[0]);
        Assert.Equal((byte)0xAB, frag.Data[479]);
        Assert.Equal(record.Data, reloadedHost.ToAssetRecord(GameVersion.TSSM, platform).Data);
    }

    [Theory]
    [InlineData(GameVersion.TSSM, Platform.PlayStation2)]
    [InlineData(GameVersion.ROTU, Platform.GameCube)]
    public void DestructibleAsset_StrippedPaddingInput_PreservesExactLengthOnRoundTrip(GameVersion game, Platform platform)
    {
        var dest = new DestructibleAsset
        {
            Id = new AssetId(0x65000001u),
            Name = $"DEST_STRIP_{game}_{platform}",
            ModelInfoId = new AssetId(0x65000010u),
            RespawnTime = 3.5f,
            TargetPriority = 1
        };

        AssetRecord fullRecord = AssetHost.FromEvilHop(dest, game, platform).ToAssetRecord(game, platform);
        int strippedLength = fullRecord.Data.Length - 4;
        byte[] strippedBytes = fullRecord.Data[..strippedLength];

        var strippedRecord = new AssetRecord
        {
            AssetID = fullRecord.AssetID,
            AssetKind = fullRecord.AssetKind,
            Flags = fullRecord.Flags,
            AssetName = fullRecord.AssetName,
            AssetFileName = fullRecord.AssetFileName,
            Checksum = fullRecord.Checksum,
            Data = strippedBytes,
            Game = game,
            Platform = platform,
            Alignment = fullRecord.Alignment,
            FileOffset = 0,
            FileSize = strippedBytes.Length,
            PlusValue = 0
        };

        AssetHost parsedHost = AssetHost.FromRecord(strippedRecord, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<DestructibleAsset>(parsedHost.EvilHopAsset);
        Assert.True(parsed.GetUnparsedTail().IsEmpty);
        Assert.Equal(strippedBytes, parsedHost.ToAssetRecord(game, platform).Data);
    }
}
