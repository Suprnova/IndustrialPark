using EvilHop.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using IndustrialPark.Assets;
using EvilLink = EvilHop.Assets.Link;
using Link = IndustrialPark.Assets.Link;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Pure non-UI codecs for translating between EvilHop link/event models and legacy
/// IndustrialPark <see cref="Link"/> arrays, plus deep-cloning legacy link arrays.
/// </summary>
internal static class LinkListCodec
{
    internal static Link[] CloneLegacyLinks(Link[] links)
    {
        if (links == null || links.Length == 0)
            return Array.Empty<Link>();

        var cloned = new Link[links.Length];
        for (int i = 0; i < links.Length; i++)
        {
            Link source = links[i];
            if (source == null)
                continue;

            cloned[i] = new Link(source.game)
            {
                LinkType = source.LinkType,
                TargetAsset = source.TargetAsset,
                EventReceiveID = source.EventReceiveID,
                EventSendID = source.EventSendID,
                Parameter1 = source.Parameter1,
                Parameter2 = source.Parameter2,
                Parameter3 = source.Parameter3,
                Parameter4 = source.Parameter4,
                ParameterKind1 = source.ParameterKind1,
                ParameterKind2 = source.ParameterKind2,
                ParameterKind3 = source.ParameterKind3,
                ParameterKind4 = source.ParameterKind4,
                ArgumentAsset = source.ArgumentAsset,
                SourceCheckAsset = source.SourceCheckAsset,
                Time = source.Time,
                Flags = source.Flags,
                Enabled = source.Enabled
            };
        }

        return cloned;
    }

    internal static Link[] ToIndustrialParkLinks(IList<EvilLink> evilLinks, GameVersion game, LinkType linkType, bool isBigEndian = false)
    {
        if (evilLinks == null || evilLinks.Count == 0)
            return Array.Empty<Link>();

        var result = new Link[evilLinks.Count];
        for (int i = 0; i < evilLinks.Count; i++)
        {
            EvilLink source = evilLinks[i];
            var link = new Link(game) { LinkType = linkType };
            if (source != null)
            {
                link.EventReceiveID = unchecked((ushort)source.SourceEvent);
                link.EventSendID = unchecked((ushort)source.DestinationEvent);
                link.TargetAsset = source.DestinationAssetId.Value;
                link.Parameter1 = ParameterToUInt32(source.Params, 0, isBigEndian);
                link.Parameter2 = ParameterToUInt32(source.Params, 1, isBigEndian);
                link.Parameter3 = ParameterToUInt32(source.Params, 2, isBigEndian);
                link.Parameter4 = ParameterToUInt32(source.Params, 3, isBigEndian);
                link.ParameterKind1 = GetParameterKind(source.Params, 0);
                link.ParameterKind2 = GetParameterKind(source.Params, 1);
                link.ParameterKind3 = GetParameterKind(source.Params, 2);
                link.ParameterKind4 = GetParameterKind(source.Params, 3);
                link.ArgumentAsset = source.ParamWidgetAssetId.Value;
                link.SourceCheckAsset = source.CheckAssetId.Value;
            }
            result[i] = link;
        }

        return result;
    }

    internal static List<EvilLink> ToEvilHopLinks(Link[] links, bool isBigEndian = false)
    {
        var result = new List<EvilLink>(links?.Length ?? 0);
        if (links == null)
            return result;

        for (int i = 0; i < links.Length; i++)
        {
            Link source = links[i];
            if (source == null)
                continue;

            var converted = new EvilLink
            {
                SourceEvent = unchecked((short)source.EventReceiveID),
                DestinationEvent = unchecked((short)source.EventSendID),
                DestinationAssetId = new AssetId((uint)source.TargetAsset),
                ParamWidgetAssetId = new AssetId((uint)source.ArgumentAsset),
                CheckAssetId = new AssetId((uint)source.SourceCheckAsset),
                Params = ImmutableArray.Create(
                    UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian))
            };
            result.Add(converted);
        }

        return result;
    }

    internal static Link[] ToIndustrialParkScriptLinks(IList<ScriptAsset.ScriptEvent> scriptEvents, GameVersion game, LinkType linkType, bool isBigEndian = false)
    {
        if (scriptEvents == null || scriptEvents.Count == 0)
            return Array.Empty<Link>();

        var result = new Link[scriptEvents.Count];
        for (int i = 0; i < scriptEvents.Count; i++)
        {
            ScriptAsset.ScriptEvent source = scriptEvents[i];
            var link = new Link(game) { LinkType = linkType };
            if (source != null)
            {
                link.Time = source.Time;
                link.TargetAsset = source.WidgetId.Value;
                link.EventSendID = unchecked((ushort)source.ParamEvent);
                link.Parameter1 = ParameterToUInt32(source.Param, 0, isBigEndian);
                link.Parameter2 = ParameterToUInt32(source.Param, 1, isBigEndian);
                link.Parameter3 = ParameterToUInt32(source.Param, 2, isBigEndian);
                link.Parameter4 = ParameterToUInt32(source.Param, 3, isBigEndian);
                link.ParameterKind1 = GetParameterKind(source.Param, 0);
                link.ParameterKind2 = GetParameterKind(source.Param, 1);
                link.ParameterKind3 = GetParameterKind(source.Param, 2);
                link.ParameterKind4 = GetParameterKind(source.Param, 3);
                link.ArgumentAsset = source.ParamWidgetId.Value;
                link.Enabled = source.Enabled;
            }
            result[i] = link;
        }

        return result;
    }

    internal static List<ScriptAsset.ScriptEvent> ToEvilHopScriptEvents(Link[] links, bool isBigEndian = false)
    {
        var result = new List<ScriptAsset.ScriptEvent>(links?.Length ?? 0);
        if (links == null)
            return result;

        for (int i = 0; i < links.Length; i++)
        {
            Link source = links[i];
            if (source == null)
                continue;

            result.Add(new ScriptAsset.ScriptEvent
            {
                Time = source.Time,
                WidgetId = new AssetId((uint)source.TargetAsset),
                ParamEvent = source.EventSendID,
                Param = ImmutableArray.Create(
                    UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian)),
                ParamWidgetId = new AssetId((uint)source.ArgumentAsset),
                Enabled = source.Enabled
            });
        }

        return result;
    }

    internal static Link[] ToIndustrialParkProgressLinks(IList<ProgressScriptAsset.ProgressEvent> progressEvents, GameVersion game, bool isBigEndian = false)
    {
        if (progressEvents == null || progressEvents.Count == 0)
            return Array.Empty<Link>();

        var result = new Link[progressEvents.Count];
        for (int i = 0; i < progressEvents.Count; i++)
        {
            ProgressScriptAsset.ProgressEvent source = progressEvents[i];
            var link = new Link(game) { LinkType = LinkType.Progress };
            if (source != null)
            {
                link.Time = source.Percent;
                link.Flags = (int)source.Flags;
                link.TargetAsset = source.WidgetId.Value;
                link.EventSendID = unchecked((ushort)source.ParamEvent);
                link.Parameter1 = ParameterToUInt32(source.Param, 0, isBigEndian);
                link.Parameter2 = ParameterToUInt32(source.Param, 1, isBigEndian);
                link.Parameter3 = ParameterToUInt32(source.Param, 2, isBigEndian);
                link.Parameter4 = ParameterToUInt32(source.Param, 3, isBigEndian);
                link.ParameterKind1 = GetParameterKind(source.Param, 0);
                link.ParameterKind2 = GetParameterKind(source.Param, 1);
                link.ParameterKind3 = GetParameterKind(source.Param, 2);
                link.ParameterKind4 = GetParameterKind(source.Param, 3);
                link.ArgumentAsset = source.ParamWidgetId.Value;
            }
            result[i] = link;
        }

        return result;
    }

    internal static List<ProgressScriptAsset.ProgressEvent> ToEvilHopProgressEvents(Link[] links, bool isBigEndian = false)
    {
        var result = new List<ProgressScriptAsset.ProgressEvent>(links?.Length ?? 0);
        if (links == null)
            return result;

        for (int i = 0; i < links.Length; i++)
        {
            Link source = links[i];
            if (source == null)
                continue;

            result.Add(new ProgressScriptAsset.ProgressEvent
            {
                Percent = source.Time,
                Flags = (ProgressScriptAsset.Behavior)source.Flags,
                WidgetId = new AssetId((uint)source.TargetAsset),
                ParamEvent = source.EventSendID,
                Param = ImmutableArray.Create(
                    UInt32ToParameter((uint)source.Parameter1, source.ParameterKind1, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter2, source.ParameterKind2, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter3, source.ParameterKind3, isBigEndian),
                    UInt32ToParameter((uint)source.Parameter4, source.ParameterKind4, isBigEndian)),
                ParamWidgetId = new AssetId((uint)source.ArgumentAsset)
            });
        }

        return result;
    }

    internal static LinkParameterKind GetParameterKind(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return LinkParameterKind.Unknown;

        return parameters[index] switch
        {
            FloatParameter => LinkParameterKind.Float,
            IntParameter => LinkParameterKind.Int,
            AssetIdParameter => LinkParameterKind.AssetId,
            RawParameter => LinkParameterKind.Raw,
            _ => LinkParameterKind.Unknown
        };
    }

    internal static uint ParameterToUInt32(ImmutableArray<Parameter> parameters, int index, bool isBigEndian)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return 0u;

        return parameters[index] switch
        {
            FloatParameter fp => BitConverter.SingleToUInt32Bits(fp.Value),
            IntParameter ip => unchecked((uint)ip.Value),
            AssetIdParameter ap => ap.Value.Value,
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                isBigEndian
                    ? BinaryPrimitives.ReadUInt32BigEndian(rp.Bytes.AsSpan())
                    : BinaryPrimitives.ReadUInt32LittleEndian(rp.Bytes.AsSpan()),
            _ => 0u
        };
    }

    internal static Parameter UInt32ToParameter(uint value, LinkParameterKind kind, bool isBigEndian)
    {
        switch (kind)
        {
            case LinkParameterKind.Float:
                return new FloatParameter(BitConverter.UInt32BitsToSingle(value));
            case LinkParameterKind.AssetId:
                return new AssetIdParameter(new AssetId(value));
            case LinkParameterKind.Raw:
            {
                byte[] bytes = new byte[4];
                if (isBigEndian)
                    BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                else
                    BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
                return new RawParameter(bytes);
            }
            case LinkParameterKind.Int:
            case LinkParameterKind.Unknown:
            default:
                return new IntParameter(unchecked((int)value));
        }
    }
}
