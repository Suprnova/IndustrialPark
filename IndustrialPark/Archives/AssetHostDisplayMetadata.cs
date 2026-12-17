using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// WinForms-free and SharpDX-free display metadata helpers for <see cref="AssetHost"/> instances,
/// supporting both transitional legacy assets and native EvilHop-backed assets.
/// </summary>
public static class AssetHostDisplayMetadata
{
    public static string FormatInfo(AssetHost host, Func<uint, string> formatAssetId = null)
    {
        if (host == null)
            return string.Empty;

        if (host.LegacyAsset != null)
            return host.LegacyAsset.AssetInfo ?? string.Empty;

        Func<uint, string> formatId = formatAssetId ?? DefaultFormatAssetId;

        return host.EvilHopAsset switch
        {
            CollisionTableAsset col => $"{col.Entries.Count} entries",
            JawDataTableAsset jaw => $"{jaw.Entries.Count} entries",
            LODTableAsset lod => $"{lod.Entries.Count} entries",
            PipeInfoTableAsset pipt => $"{pipt.Entries.Count} entries",
            SimpleShadowTableAsset shdw => $"{shdw.Entries.Count} entries",
            SoundInfoAsset sndi => FormatSoundInfo(sndi, host.Game, host.Platform),
            CameraCurveAsset ccrv => formatId(ccrv.CurveId1.Value),
            CreditsAsset crdt => $"{crdt.Duration} seconds",
            CutsceneTableAsset ctoc => $"{ctoc.Cutscenes.Count} cutscenes",
            OneLinerAsset onel => $"{onel.Entries.Count} entries",
            ReactiveAnimationAsset ranm => FormatItems(ranm.Rows.Count, "animation"),
            SubtitlesAsset subt => FormatItems(subt.Lines.Count, "line"),
            ThrowableTableAsset trwt => $"{trwt.Rows.Count} entries",
            // Legacy AssetVILP inherits Asset.AssetInfo => "".
            VillainPropertiesAsset => string.Empty,

            // Wave 1 opted-in EvilHop types with legacy AssetInfo overrides:
            CounterAsset cntr => $"Count: {cntr.InitialValue}",
            TimerAsset timr => $"Time: {timr.Seconds}",
            PortalAsset port => port.SceneId ?? string.Empty,
            GustAsset gust => formatId(gust.VolumeId.Value),
            LobMasterAsset lobm => formatId(lobm.ProjectileId.Value),
            ProjectileAsset prjt => formatId(prjt.ModelId.Value),
            ParticleEmitterAsset pare => formatId(pare.PropId.Value == 0
                ? (pare.InlineProperties?.ParSysId.Value ?? 0u)
                : pare.PropId.Value),
            ParticleEmitterPropertyAsset parp => formatId(parp.ParSysId.Value),
            ParticleSystemAsset pars => formatId(pars.TextureId.Value),
            ShrapnelAsset shrp => $"{shrp.Frags.Count} entries",
            SplinePathAsset splp => formatId(splp.SplineId.Value),
            UIMotionAsset uim => $"{uim.Commands.Count} commands",
            LightKitAsset lkit => $"{lkit.Lights.Count} entries",
            PickupTableAsset pick => $"{pick.Entries.Count} entries",
            BusStopDynamicAsset bus => formatId(bus.MarkerId.Value),
            FlythroughDynamicAsset fly => formatId(fly.FlyId.Value),
            TaskBoxDynamicAsset task => formatId(task.TalkBoxId.Value),

            _ => string.Empty
        };
    }

    public static string FormatLinkCount(AssetHost host)
    {
        if (host == null)
            return "-";

        if (host.LegacyAsset != null)
            return host.LegacyAsset.AssetInfoLinks;

        if (host.EvilHopAsset is EvilBaseAsset evilBase)
            return evilBase.Links.Count.ToString();

        return "-";
    }

    public static string GetIconSubtype(AssetHost host)
    {
        if (host == null)
            return null;

        if (host.LegacyAsset != null)
            return GetIconSubtype(host.LegacyAsset);

        return host.EvilHopAsset switch
        {
            PlatformAsset plat => FormatPlatformSubtype(plat.Physical.PlatformType),
            TriggerAsset trig => trig.Kind.ToString(),
            ButtonAsset butn => FormatButtonSubtype(butn.Kind),
            _ => null
        };
    }

    internal static string GetIconSubtype(LegacyAsset asset) => asset switch
    {
        AssetPLAT plat => plat.PlatformType.ToString(),
        AssetTRIG trig => trig.Shape.ToString(),
        AssetBUTN butn => butn.ActMethod.ToString(),
        _ => null
    };

    public static bool TryGetModelFileNameWithoutExtension(AssetHost host, out string alias)
    {
        alias = null;
        if (host == null)
            return false;

        if (host.LegacyAsset != null)
        {
            switch (host.LegacyAsset)
            {
                case AssetMODL modl:
                    alias = modl.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                case AssetMINF minf:
                    alias = minf.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                case IAssetWithModel iawm:
                    alias = iawm.fileNameWithoutExtension;
                    return !string.IsNullOrEmpty(alias);
                default:
                    return false;
            }
        }

        if (host.AssetType == AssetType.Model)
        {
            string name = host.AssetName;
            if (string.IsNullOrEmpty(name))
                return false;

            alias = name.Replace(".dff", "");
            return !string.IsNullOrEmpty(alias);
        }

        if (host.AssetType == AssetType.ModelInfo)
        {
            string name = host.AssetName;
            if (string.IsNullOrEmpty(name))
                return false;

            alias = name.Replace(".MINF", "");
            return !string.IsNullOrEmpty(alias);
        }

        return false;
    }

    private static string FormatSoundInfo(SoundInfoAsset sndi, GameVersion game, Platform platform) => platform switch
    {
        Platform.PlayStation2 => $"PS2, {sndi.Effects.Count + sndi.Streams.Count} entries",
        Platform.Xbox => $"Xbox, {sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count} entries",
        Platform.GameCube when game >= GameVersion.Incredibles => $"GameCube {game}, {sndi.Sounds.Count} entries",
        Platform.GameCube => $"GameCube {game}, {sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count} entries",
        _ => $"{sndi.Effects.Count + sndi.Streams.Count + sndi.Cutscenes.Count + sndi.Sounds.Count} entries"
    };

    private static string FormatItems(int count, string name) =>
        count == 1 ? $"1 {name}" : $"{count} {name}s";

    private static string FormatPlatformSubtype(PlatformType platformType) => platformType switch
    {
        PlatformType.Falling => nameof(PlatType.FallingPlatform),
        PlatformType.ForwardReturn => nameof(PlatType.FR),
        PlatformType.Breakaway => nameof(PlatType.BreakawayPlatform),
        _ => platformType.ToString()
    };

    private static string FormatButtonSubtype(ButtonAsset.ButtonKind buttonKind) => buttonKind switch
    {
        ButtonAsset.ButtonKind.Latching => nameof(ButnActMethod.Button),
        ButtonAsset.ButtonKind.PressurePlate => nameof(ButnActMethod.PressurePlate),
        _ => buttonKind.ToString()
    };

    private static string DefaultFormatAssetId(uint assetId) => $"0x{assetId:X8}";
}
