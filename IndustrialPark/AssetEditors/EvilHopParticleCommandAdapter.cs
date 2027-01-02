using EvilHop.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using IndustrialPark.Other;
using IndustrialPark.Assets;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Decodes and re-encodes EvilHop <see cref="ParticleSystemAsset"/> raw
/// <see cref="Physical.IParticleSystemAsset.CommandData"/> bytes into legacy
/// <see cref="ParticleCommand"/> instances for PropertyGrid collection editing.
/// </summary>
internal static class EvilHopParticleCommandAdapter
{
    internal static object EditParticleSystemCommands(
        IReadOnlyList<Physical.IParticleSystemAsset> particleTargets,
        object instance,
        IServiceProvider provider,
        AssetPropertyCollectionOptionsAttribute options,
        object originalValue,
        Func<GameVersion, Type, Array, AssetPropertyCollectionOptionsAttribute, Array> openEditor)
    {
        Physical.IParticleSystemAsset primaryTarget = particleTargets[0];
        GameVersion game = CollectionEditorContextResolver.ResolveGameVersion(instance, provider);
        Endianness endianness = CollectionEditorContextResolver.ResolveEndianness(instance, provider);
        byte[] rawBytes = originalValue as byte[] ?? primaryTarget.CommandData;

        ParticleCommand[] decoded = DecodeCommands(
            rawBytes,
            primaryTarget.CommandCount,
            game,
            endianness);

        Array result = openEditor(game, typeof(ParticleCommand), decoded, options);
        if (result == null)
            return originalValue;

        ParticleCommand[] edited = result.Cast<ParticleCommand>().ToArray();
        byte[] encoded = EncodeCommands(edited, endianness);
        byte commandCount = (byte)Math.Min(edited.Length, byte.MaxValue);

        for (int i = 0; i < particleTargets.Count; i++)
        {
            particleTargets[i].CommandCount = commandCount;
            particleTargets[i].CommandData = i == 0 ? encoded : (byte[])encoded.Clone();
        }

        if (particleTargets.Count > 1)
        {
            if (provider?.GetService(typeof(IAssetPropertyChangeNotifier)) is IAssetPropertyChangeNotifier notifier)
                notifier.NotifyPropertyChanged();
            return originalValue;
        }

        return encoded;
    }

    internal static ParticleCommand[] DecodeCommands(
        byte[] commandData,
        byte commandCount,
        GameVersion game,
        Endianness endianness)
    {
        if (commandData == null || commandData.Length == 0 || commandCount == 0)
            return [];

        using var reader = EndianIO.CreateReader(commandData, endianness);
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

        using var writer = EndianIO.CreateWriter(endianness);
        foreach (var command in commands)
            command?.Serialize(writer);

        return writer.ToArray();
    }

    internal static ParticleCommand CreateEntry(ParticleCommandType type, GameVersion game) =>
        type switch
        {
            ParticleCommandType.Move => new ParticleCommand_Move(),
            ParticleCommandType.MoveRandom => new ParticleCommand_MoveRandom(),
            ParticleCommandType.MoveRandomPar => new ParticleCommand_MoveRandomPar(),
            ParticleCommandType.Accelerate => new ParticleCommand_Accelerate(),
            ParticleCommandType.VelocityApply => new ParticleCommand_VelocityApply(),
            ParticleCommandType.Jet => new ParticleCommand_Jet(),
            ParticleCommandType.KillSlow => new ParticleCommand_KillSlow(),
            ParticleCommandType.Follow => new ParticleCommand_Follow(),
            ParticleCommandType.OrbitPoint => new ParticleCommand_OrbitPoint(),
            ParticleCommandType.OrbitLine => new ParticleCommand_OrbitLine(),
            ParticleCommandType.Scale3rdPolyReg => new ParticleCommand_Scale3rdPolyReg(),
            ParticleCommandType.Alpha3rdPolyReg => new ParticleCommand_Alpha3rdPolyReg(),
            ParticleCommandType.Tex => new ParticleCommand_Tex(),
            ParticleCommandType.TexAnim => new ParticleCommand_TexAnim(),
            ParticleCommandType.PlayerCollision => new ParticleCommand_PlayerCollision(),
            ParticleCommandType.RotPar => new ParticleCommand_RotPar(),
            ParticleCommandType.RandomVelocityPar => new ParticleCommand_RandomVelocityPar(),
            ParticleCommandType.Custom => new ParticleCommand_Custom(),
            ParticleCommandType.KillDistance => new ParticleCommand_KillDistance(),
            ParticleCommandType.Age => new ParticleCommand_Age(),
            ParticleCommandType.ApplyWind => new ParticleCommand_ApplyWind(),
            ParticleCommandType.ApplyCamMat => new ParticleCommand_ApplyCamMat(),
            ParticleCommandType.RotateAround => new ParticleCommand_RotateAround(),
            ParticleCommandType.SmokeAlpha => new ParticleCommand_SmokeAlpha(),
            ParticleCommandType.Scale => new ParticleCommand_Scale(),
            ParticleCommandType.ClipVolumes => new ParticleCommand_ClipVolumes(),
            ParticleCommandType.AnimalMagentism => new ParticleCommand_AnimalMagentism(),
            ParticleCommandType.DamagePlayer => new ParticleCommand_DamagePlayer(game),
            ParticleCommandType.CollideFall => new ParticleCommand_CollideFall(),
            ParticleCommandType.FallSticky => new ParticleCommand_CollideFallSticky(),
            ParticleCommandType.Shaper => new ParticleCommand_Shaper(),
            ParticleCommandType.AlphaInOut => new ParticleCommand_AlphaInOut(),
            ParticleCommandType.SizeInOut => new ParticleCommand_SizeInOut(),
            ParticleCommandType.DampenSpeed => new ParticleCommand_DampenData(),
            _ => throw new InvalidOperationException($"Unsupported Particle command: {type}")
        };

    private static ParticleCommand ReadCommand(ParticleCommandType parType, EndianReader reader, GameVersion game) =>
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
            ParticleCommandType.PlayerCollision => new ParticleCommand_PlayerCollision(reader),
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
