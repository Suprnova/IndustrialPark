using EvilHop.Assets;
using HipHopFile;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Assets;

/// <summary>
/// Decodes and re-encodes EvilHop <see cref="ParticleSystemAsset"/> raw
/// <see cref="Physical.IParticleSystemAsset.CommandData"/> bytes into legacy
/// <see cref="ParticleCommand"/> instances for PropertyGrid collection editing.
/// </summary>
internal static class EvilHopParticleCommandAdapter
{
    internal static ParticleCommand[] DecodeCommands(
        byte[] commandData,
        byte commandCount,
        GameVersion game,
        Endianness endianness)
    {
        if (commandData == null || commandData.Length == 0 || commandCount == 0)
            return [];

        using var reader = new EndianBinaryReader(commandData, endianness);
        var commands = new List<ParticleCommand>(commandCount);
        for (int i = 0; i < commandCount && reader.BaseStream.Position + 4 <= reader.BaseStream.Length; i++)
        {
            var parType = (ParticleCommandType)reader.ReadInt32();
            commands.Add(ReadCommand(parType, reader, game));
        }

        return commands.ToArray();
    }

    internal static byte[] EncodeCommands(IReadOnlyList<ParticleCommand> commands, Endianness endianness)
    {
        if (commands == null || commands.Count == 0)
            return [];

        using var writer = new EndianBinaryWriter(endianness);
        foreach (var command in commands)
            command?.Serialize(writer);

        return writer.ToArray();
    }

    private static ParticleCommand ReadCommand(ParticleCommandType parType, EndianBinaryReader reader, GameVersion game) =>
        parType switch
        {
            ParticleCommandType.Move => new ParticleCommand_Move(reader),
            ParticleCommandType.MoveRandom => new ParticleCommand_MoveRandom(reader),
            ParticleCommandType.MoveRandomPar => new ParticleCommand_MoveRandomPar(reader),
            ParticleCommandType.Accelerate => new ParticleCommand_Accelerate(reader),
            ParticleCommandType.VelocityApply => new ParticleCommand_VelocityApply(reader),
            ParticleCommandType.Jet => new ParticleCommand_Jet(reader),
            ParticleCommandType.KillSlow => new ParticleCommand_KillSlow(reader),
            ParticleCommandType.Follow => new ParticleCommand_Follow(reader),
            ParticleCommandType.OrbitPoint => new ParticleCommand_OrbitPoint(reader),
            ParticleCommandType.OrbitLine => new ParticleCommand_OrbitLine(reader),
            ParticleCommandType.Scale3rdPolyReg => new ParticleCommand_Scale3rdPolyReg(reader),
            ParticleCommandType.Alpha3rdPolyReg => new ParticleCommand_Alpha3rdPolyReg(reader),
            ParticleCommandType.Tex => new ParticleCommand_Tex(reader),
            ParticleCommandType.TexAnim => new ParticleCommand_TexAnim(reader),
            ParticleCommandType.PlayerCollision => new ParticleCommand_Scale3rdPolyReg(reader),
            ParticleCommandType.RotPar => new ParticleCommand_RotPar(reader),
            ParticleCommandType.RandomVelocityPar => new ParticleCommand_RandomVelocityPar(reader),
            ParticleCommandType.Custom => new ParticleCommand_Custom(reader),
            ParticleCommandType.KillDistance => new ParticleCommand_KillDistance(reader),
            ParticleCommandType.Age => new ParticleCommand_Age(reader),
            ParticleCommandType.ApplyWind => new ParticleCommand_ApplyWind(reader),
            ParticleCommandType.ApplyCamMat => new ParticleCommand_ApplyCamMat(reader),
            ParticleCommandType.RotateAround => new ParticleCommand_RotateAround(reader),
            ParticleCommandType.SmokeAlpha => new ParticleCommand_SmokeAlpha(reader),
            ParticleCommandType.Scale => new ParticleCommand_Scale(reader),
            ParticleCommandType.ClipVolumes => new ParticleCommand_ClipVolumes(reader),
            ParticleCommandType.AnimalMagentism => new ParticleCommand_AnimalMagentism(reader),
            ParticleCommandType.DamagePlayer => new ParticleCommand_DamagePlayer(reader, game),
            ParticleCommandType.CollideFall => new ParticleCommand_CollideFall(reader),
            ParticleCommandType.FallSticky => new ParticleCommand_CollideFallSticky(reader),
            ParticleCommandType.Shaper => new ParticleCommand_Shaper(reader),
            ParticleCommandType.AlphaInOut => new ParticleCommand_AlphaInOut(reader),
            ParticleCommandType.SizeInOut => new ParticleCommand_SizeInOut(reader),
            ParticleCommandType.DampenSpeed => new ParticleCommand_DampenData(reader),
            _ => throw new InvalidOperationException($"Unsupported Particle command: {parType}")
        };
}
