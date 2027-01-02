using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    internal readonly record struct LinkEditorLayoutConfig(
        string SourceEventLabel,
        string SourceCheckOrFlagsLabel,
        bool ShowSourceCheckOrFlags,
        bool ShowEnabledCheckBox,
        bool ShowTimeNumeric,
        bool ShowReceiveEventCombo);

    internal static class LinkEditorCoordinator
    {
        private static readonly Regex TrailingDigitsRegex = new(@"\d+$", RegexOptions.Compiled);

        internal static LinkEditorLayoutConfig GetLayoutConfig(LinkType linkType) => linkType switch
        {
            LinkType.Timed => new LinkEditorLayoutConfig("Time", null, false, false, true, false),
            LinkType.TimedRotu => new LinkEditorLayoutConfig("Time", null, false, true, true, false),
            LinkType.Progress => new LinkEditorLayoutConfig("Percent", "Flags", true, false, true, false),
            _ => new LinkEditorLayoutConfig(null, null, true, false, false, true),
        };

        internal static AssetID ParseAssetID(string assetName)
        {
            if (HexUIntTypeConverter.Legacy)
                return Convert.ToUInt32(assetName, 16);
            return HexUIntTypeConverter.AssetIDFromString(assetName);
        }

        internal static int ParseLinkFlags(string text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

        internal static float ParseLinkFloatParameter(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

        internal static Link CreateDefaultLink(GameVersion game, LinkType linkType) =>
            new(game)
            {
                LinkType = linkType,
            };

        internal static void NormalizePastedLink(Link link, GameVersion game, LinkType linkType)
        {
            ArgumentNullException.ThrowIfNull(link);

            link.SetGame(game);
            link.LinkType = linkType;

            if (linkType == LinkType.Normal)
            {
                link.Time = 0;
                link.Flags = 0;
            }
            else
            {
                link.EventReceiveID = 0;
                if (linkType == LinkType.Progress)
                    link.Flags = 0;
                else if (linkType == LinkType.TimedRotu)
                    link.Enabled = true;
            }
        }

        internal static Link[] FinalizeLinks(IEnumerable<Link> links, LinkType linkType)
        {
            ArgumentNullException.ThrowIfNull(links);
            Link[] result = links.ToArray();
            foreach (Link link in result)
            {
                if (link != null)
                    link.LinkType = linkType;
            }

            if (linkType == LinkType.Timed || linkType == LinkType.TimedRotu)
                return result.OrderBy(link => link.Time).ToArray();
            return result;
        }

        internal static string SerializeLinks(IEnumerable<Link> links)
        {
            ArgumentNullException.ThrowIfNull(links);
            return JsonConvert.SerializeObject(links.ToList(), Formatting.Indented);
        }

        internal static List<Link> DeserializeAndNormalizeLinks(string clipboardText, GameVersion game, LinkType linkType)
        {
            var links = JsonConvert.DeserializeObject<List<Link>>(clipboardText);
            if (links == null)
                throw new InvalidOperationException("Clipboard does not contain valid links.");

            foreach (var link in links)
            {
                if (link == null)
                    throw new InvalidOperationException("Clipboard does not contain valid links.");
                NormalizePastedLink(link, game, linkType);
            }

            return links;
        }

        internal static bool ShouldUseHexParameters(Link link, Func<AssetID, string> formatAssetName)
        {
            ArgumentNullException.ThrowIfNull(link);
            ArgumentNullException.ThrowIfNull(formatAssetName);

            if (link.ParameterKind1 == LinkParameterKind.AssetId ||
                link.ParameterKind2 == LinkParameterKind.AssetId ||
                link.ParameterKind3 == LinkParameterKind.AssetId ||
                link.ParameterKind4 == LinkParameterKind.AssetId)
                return true;

            return !(formatAssetName(link.Parameter1).StartsWith("0x", StringComparison.Ordinal) &&
                     formatAssetName(link.Parameter2).StartsWith("0x", StringComparison.Ordinal) &&
                     formatAssetName(link.Parameter3).StartsWith("0x", StringComparison.Ordinal) &&
                     formatAssetName(link.Parameter4).StartsWith("0x", StringComparison.Ordinal));
        }

        internal static (string P1, string P2, string P3, string P4) FormatParameters(
            Link link,
            bool hexMode,
            Func<AssetID, string> formatAssetName)
        {
            ArgumentNullException.ThrowIfNull(link);
            ArgumentNullException.ThrowIfNull(formatAssetName);

            if (hexMode)
            {
                return (
                    formatAssetName(link.Parameter1),
                    formatAssetName(link.Parameter2),
                    formatAssetName(link.Parameter3),
                    formatAssetName(link.Parameter4));
            }

            return (
                link.FloatParameter1.ToString("0.0000", CultureInfo.InvariantCulture),
                link.FloatParameter2.ToString("0.0000", CultureInfo.InvariantCulture),
                link.FloatParameter3.ToString("0.0000", CultureInfo.InvariantCulture),
                link.FloatParameter4.ToString("0.0000", CultureInfo.InvariantCulture));
        }

        internal static bool TryIncrementSequenceName(string assetName, out string incrementedName)
        {
            if (string.IsNullOrEmpty(assetName))
            {
                incrementedName = null;
                return false;
            }

            var match = TrailingDigitsRegex.Match(assetName);
            if (match.Success && int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
            {
                incrementedName = string.Concat(assetName.AsSpan(0, match.Index), (num + 1).ToString($"D{match.Length}", CultureInfo.InvariantCulture));
                return true;
            }

            incrementedName = null;
            return false;
        }
    }
}
