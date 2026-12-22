using EvilHop.Assets;
using EvilHop.Serialization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives.Container;

/// <summary>
/// Recognizes archives left over from builds that predate their game's release asset layouts.
/// </summary>
/// <remarks>
/// The archive's blocks look the same in these builds, so <see cref="Serializer.Sniff(Stream)"/> reports the release
/// <see cref="FormatProfile"/>. Only the assets tell them apart.
/// </remarks>
internal static class FormatProfileDetector
{
    private static readonly Func<FormatProfile, FormatProfile>[] BfbbBuilds =
    [
        // b3/b301.HIP
        profile => profile with { SurfaceHasDamageFields = false },
        // db/db05.HIP on GameCube and PlayStation 2
        profile => profile with
        {
            TimerHasRandomRange = false,
            BoulderHasSoundFalloff = false,
            ShrapnelSoundHasExtendedFields = false,
        },
        // db/db05.HIP on Xbox
        profile => profile with
        {
            EntityHasPadding = false,
            TimerHasRandomRange = false,
            BoulderHasSoundFalloff = false,
            ShrapnelHasExtendedFragFields = false,
            ShrapnelSoundHasExtendedFields = false,
            ShrapnelProjectileHasIntermediateFields = true,
        },
        // gl/Working/gl01.HIP and gl/New Folder/gl01.HIP
        profile => profile with
        {
            EntityHasPadding = false,
            VillainHasTaskWidgetSecondId = false,
            TimerHasRandomRange = false,
            SurfaceHasDamageFields = false,
            DestructibleObjectHasSwapEffects = false,
            BoulderHasSoundFalloff = false,
            ShrapnelHasExtendedFragFields = false,
            ShrapnelSoundHasExtendedFields = false,
        },
    ];

    private static readonly Func<FormatProfile, FormatProfile>[] IncrediblesBuilds =
    [
        // 2004-07-19 prototype
        profile => profile with
        {
            PickupTypesHasPulseFields = false,
            UIHasForceAlphaWrite = false,
            FlameEmitterHasSound = false,
        },
    ];

    /// <summary>
    /// Switches <paramref name="container"/> to the older <see cref="FormatProfile"/> its assets were written with.
    /// </summary>
    /// <remarks>
    /// Does nothing unless the game and platform are known, the current profile is the game's default, that default fails
    /// to read an asset, and exactly one known build reads every asset and writes it back unchanged.
    /// </remarks>
    public static void Apply(ArchiveContainer container)
    {
        if (container is not { Game: { } game, Platform: { } platform, FormatProfile: { } profile })
            return;

        var builds = game switch
        {
            GameVersion.BFBB => BfbbBuilds,
            GameVersion.Incredibles => IncrediblesBuilds,
            _ => []
        };
        if (builds.Length == 0)
            return;

        var release = Serializer.Create(game, platform);
        if (profile != release.Profile)
            return;

        var records = container.Assets
            .Where(record => record.Data is { Length: > 0 } && DependsOnBuild(record.AssetKind))
            .ToList();
        if (records.All(record => Read(record, release) != null))
            return;

        // Reading a short layout as a long one fails, but the reverse only leaves bytes over.
        var tails = records.ConvertAll(record => TailLength(Read(record, release)));
        var matches = builds
            .Select(build => Serializer.Create(build(profile)))
            .Where(serializer => records.Zip(tails).All(pair => Fits(pair.First, serializer, pair.Second)))
            .Take(2)
            .ToList();

        if (matches is not [var match])
            return;

        container.FormatProfile = match.Profile;
        if (container.EvilHopArchive is { } archive)
            container.EvilHopArchive = new EvilHop.Archive(match, archive.Roots);
    }

    private static bool DependsOnBuild(AssetKind kind) => kind.AssetType switch
    {
        AssetType.Dynamic => kind.DynamicKind is DynamicKind.UIBox or DynamicKind.UIImage or DynamicKind.FlameEmitter,
        AssetType.Boulder or AssetType.Button or AssetType.DestructibleObject or AssetType.ElectricArcGenerator or
        AssetType.Hangable or AssetType.NPC or AssetType.Pendulum or AssetType.Pickup or AssetType.PickupTypes or
        AssetType.Platform or AssetType.Player or AssetType.Shrapnel or AssetType.SimpleObject or AssetType.Surface or
        AssetType.Timer or AssetType.Trigger or AssetType.UI or AssetType.UIFont or AssetType.Villain => true,
        _ => false
    };

    private static bool Fits(AssetRecord record, Serializer serializer, int tailLength) =>
        Read(record, serializer) is { } asset &&
        TailLength(asset) == tailLength &&
        AssetCodec.Write(asset, serializer.Profile).AsSpan().SequenceEqual(record.Data);

    private static int TailLength(EvilHop.Assets.Asset asset) => asset?.GetUnparsedTail().Length ?? 0;

    private static EvilHop.Assets.Asset Read(AssetRecord record, Serializer serializer)
    {
        var header = AssetHost.BuildEvilHopHeader(serializer, record);
        var asset = AssetCodec.Read(record.Data, header, serializer.Profile, out var diagnostic);
        return diagnostic is null ? asset : null;
    }
}
