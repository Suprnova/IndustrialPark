using EvilHop.Serialization;
using IndustrialPark.Archives;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Other;

public enum OverwritePromptChoice
{
    Yes,
    No,
    Cancel,
}

public sealed record ClipboardValidationResult(
    bool IsValid,
    List<AssetClipboard> Items,
    string ErrorMessage);

public sealed record OverwriteDecisionResult(
    bool Proceed,
    bool OverwriteExisting);

public sealed record PasteHostPreparationResult(
    bool Succeeded,
    bool Canceled,
    bool OverwriteExisting,
    List<AssetHost> Hosts,
    string ErrorMessage);

public sealed record TemplateHostPlacementResult(
    bool Succeeded,
    List<AssetHost> Hosts,
    string ErrorMessage,
    string ErrorTitle = null);

public sealed class AssetClipboardAndTemplateCoordinator
{
    private readonly Func<string> getClipboardText;
    private readonly Action<string> setClipboardText;
    private readonly Func<string, string> readFileText;
    private readonly Func<string> getUserTemplatesFolder;
    private readonly Func<string> getCurrentUserTemplate;

    public AssetClipboardAndTemplateCoordinator(
        Func<string> getClipboardText,
        Action<string> setClipboardText,
        Func<string, string> readFileText = null,
        Func<string> getUserTemplatesFolder = null,
        Func<string> getCurrentUserTemplate = null)
    {
        this.getClipboardText = getClipboardText ?? (() => string.Empty);
        this.setClipboardText = setClipboardText ?? (_ => { });
        this.readFileText = readFileText ?? File.ReadAllText;
        this.getUserTemplatesFolder = getUserTemplatesFolder ?? (() => UserTemplateManager.UserTemplatesFolder);
        this.getCurrentUserTemplate = getCurrentUserTemplate ?? (() => string.Empty);
    }

    public string CopyAssetHostsToClipboard(
        IEnumerable<AssetHost> selectedHosts,
        bool includeHierarchy,
        Platform platform,
        Func<uint, byte[], byte[]> getSoundData,
        IArchiveWorkspaceHost workspace = null)
    {
        var hosts = selectedHosts?.ToList() ?? [];
        if (hosts.Count == 0)
            return null;

        if (includeHierarchy)
            hosts = [.. AssetService.GetAssetHostsAndHierarchy(hosts, workspace)];

        List<AssetClipboard> clipboard = AssetService.AssetHostsToClipboard(hosts, platform, getSoundData);
        string json = JsonConvert.SerializeObject(clipboard, Formatting.None);
        setClipboardText(json);
        return json;
    }

    public List<(AssetHost host, int layerIndex)> PrepareDuplicateAssetHosts(
        IEnumerable<AssetHost> selectedHosts,
        Func<uint, int> getLayerFromAssetId,
        Func<uint, bool> containsAsset,
        bool updateReferencesOnCopy)
    {
        var hosts = selectedHosts?.ToList() ?? [];
        if (hosts.Count == 0)
            return [];

        return AssetService.DuplicateAssetHosts(
            hosts,
            getLayerFromAssetId,
            containsAsset,
            updateReferencesOnCopy).ToList();
    }

    public static ClipboardValidationResult ValidateClipboardJson(string json, bool requireValidAhdr = true)
    {
        try
        {
            var clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(json ?? string.Empty);
            if (clipboard == null || clipboard.Count == 0)
                throw new InvalidDataException("no assets found");
            if (requireValidAhdr && clipboard.Any(item => item?.AHDR == null))
                throw new InvalidDataException("invalid asset data");

            return new ClipboardValidationResult(IsValid: true, Items: clipboard, ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new ClipboardValidationResult(IsValid: false, Items: null, ErrorMessage: ex.Message);
        }
    }

    public static OverwriteDecisionResult ResolveOverwriteDecision(
        IReadOnlyList<AssetClipboard> clipboard,
        bool? replaceAssetsOnPasteSetting,
        Func<uint, bool> containsAsset,
        Func<OverwritePromptChoice> promptOverwrite)
    {
        bool? replaceExisting = replaceAssetsOnPasteSetting;
        if (!replaceExisting.HasValue &&
            clipboard != null &&
            containsAsset != null &&
            clipboard.Any(item => item?.AHDR != null && containsAsset(item.AHDR.assetID)))
        {
            OverwritePromptChoice choice = promptOverwrite?.Invoke() ?? OverwritePromptChoice.Cancel;
            if (choice == OverwritePromptChoice.Cancel)
                return new OverwriteDecisionResult(Proceed: false, OverwriteExisting: false);

            replaceExisting = choice == OverwritePromptChoice.Yes;
        }

        return new OverwriteDecisionResult(Proceed: true, OverwriteExisting: replaceExisting.GetValueOrDefault());
    }

    public PasteHostPreparationResult PreparePasteHosts(
        bool autoLayers,
        int selectedLayerIndex,
        Platform platform,
        GameVersion game,
        bool updateReferencesOnCopy,
        bool? replaceAssetsOnPasteSetting,
        Func<uint, bool> containsAsset,
        Func<OverwritePromptChoice> promptOverwrite,
        Func<Platform, GameVersion, bool, bool, Func<uint, bool>, bool, List<AssetClipboard>, List<AssetHost>> clipboardToAssetHosts = null,
        FormatProfile formatProfile = null)
    {
        if (!autoLayers && selectedLayerIndex == -1)
        {
            return new PasteHostPreparationResult(
                Succeeded: false,
                Canceled: false,
                OverwriteExisting: false,
                Hosts: null,
                ErrorMessage: "Please select a layer to paste your asset in!");
        }

        ClipboardValidationResult validation = ValidateClipboardJson(getClipboardText(), requireValidAhdr: true);
        if (!validation.IsValid)
        {
            return new PasteHostPreparationResult(
                Succeeded: false,
                Canceled: false,
                OverwriteExisting: false,
                Hosts: null,
                ErrorMessage: $"Error pasting assets from clipboard: {validation.ErrorMessage}. Are you sure you have assets copied?");
        }

        OverwriteDecisionResult decision = ResolveOverwriteDecision(
            validation.Items,
            replaceAssetsOnPasteSetting,
            containsAsset,
            promptOverwrite);

        if (!decision.Proceed)
        {
            return new PasteHostPreparationResult(
                Succeeded: false,
                Canceled: true,
                OverwriteExisting: false,
                Hosts: null,
                ErrorMessage: null);
        }

        List<AssetHost> hosts = clipboardToAssetHosts != null
            ? clipboardToAssetHosts(
                platform,
                game,
                updateReferencesOnCopy,
                decision.OverwriteExisting,
                containsAsset,
                false,
                validation.Items)
            : AssetService.ClipboardToAssetHosts(
                platform,
                game,
                updateReferencesOnCopy,
                decision.OverwriteExisting,
                containsAsset,
                false,
                validation.Items,
                formatProfile: formatProfile);

        return new PasteHostPreparationResult(
            Succeeded: true,
            Canceled: false,
            OverwriteExisting: decision.OverwriteExisting,
            Hosts: hosts,
            ErrorMessage: null);
    }

    public TemplateHostPlacementResult PrepareTemplatePlacementHosts(
        AssetTemplate template,
        Vector3 position,
        bool autoLayers,
        int selectedLayerIndex,
        GameVersion game,
        Platform platform,
        Func<uint, bool> containsAsset,
        Func<Platform, GameVersion, bool, bool, Func<uint, bool>, bool, List<AssetClipboard>, List<AssetHost>> clipboardToAssetHosts = null,
        Func<GameVersion, Platform, Func<uint, bool>, AssetTemplate, Vector3, List<AssetHost>> generateBuiltInTemplate = null,
        FormatProfile formatProfile = null) =>
        PrepareTemplatePlacementHostsBatch(
            template,
            [position],
            autoLayers,
            selectedLayerIndex,
            game,
            platform,
            containsAsset,
            clipboardToAssetHosts,
            generateBuiltInTemplate,
            formatProfile);

    public TemplateHostPlacementResult PrepareTemplatePlacementHostsBatch(
        AssetTemplate template,
        IReadOnlyList<Vector3> positions,
        bool autoLayers,
        int selectedLayerIndex,
        GameVersion game,
        Platform platform,
        Func<uint, bool> containsAsset,
        Func<Platform, GameVersion, bool, bool, Func<uint, bool>, bool, List<AssetClipboard>, List<AssetHost>> clipboardToAssetHosts = null,
        Func<GameVersion, Platform, Func<uint, bool>, AssetTemplate, Vector3, List<AssetHost>> generateBuiltInTemplate = null,
        FormatProfile formatProfile = null)
    {
        if (!autoLayers && selectedLayerIndex == -1)
        {
            return new TemplateHostPlacementResult(
                Succeeded: false,
                Hosts: null,
                ErrorMessage: "Please select a layer to place your asset in!");
        }

        if (template == AssetTemplate.Null)
        {
            return new TemplateHostPlacementResult(
                Succeeded: false,
                Hosts: null,
                ErrorMessage: "Please select a template to place!",
                ErrorTitle: "No template selected");
        }

        if (positions == null || positions.Count == 0)
            return new TemplateHostPlacementResult(Succeeded: true, Hosts: [], ErrorMessage: null);

        Func<uint, bool> baseContainsAsset = containsAsset ?? (_ => false);
        var reservedIds = new HashSet<uint>();
        bool ContainsOrReserved(uint id) => baseContainsAsset(id) || reservedIds.Contains(id);

        if (template == AssetTemplate.Paste_Clipboard || template == AssetTemplate.User_Template)
        {
            List<AssetClipboard> clipboard;
            try
            {
                string text = template == AssetTemplate.Paste_Clipboard
                    ? getClipboardText()
                    : readFileText(Path.Combine(getUserTemplatesFolder(), getCurrentUserTemplate()));

                clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(text ?? string.Empty);
                if (clipboard == null || clipboard.Count == 0)
                    throw new InvalidDataException("no assets found");
                if (clipboard.Any(item => item?.AHDR == null))
                    throw new InvalidDataException("invalid asset data");
            }
            catch (Exception ex)
            {
                string errorMessage = template == AssetTemplate.Paste_Clipboard
                    ? $"Error pasting assets from clipboard: {ex.Message}"
                    : $"Error placing user template: {ex.Message}";
                return new TemplateHostPlacementResult(Succeeded: false, Hosts: null, ErrorMessage: errorMessage);
            }

            var allHosts = new List<AssetHost>(positions.Count * clipboard.Count);
            for (int i = 0; i < positions.Count; i++)
            {
                List<AssetHost> hosts = clipboardToAssetHosts != null
                    ? clipboardToAssetHosts(platform, game, true, false, ContainsOrReserved, true, clipboard)
                    : AssetService.ClipboardToAssetHosts(platform, game, true, false, ContainsOrReserved, true, clipboard, formatProfile: formatProfile);

                if (hosts == null || hosts.Count == 0)
                    continue;

                AssetTransformer.SetAssetPositionsPreserveRelative(hosts, positions[i]);
                for (int j = 0; j < hosts.Count; j++)
                {
                    AssetHost host = hosts[j];
                    if (host == null)
                        continue;

                    reservedIds.Add(host.AssetID);
                    allHosts.Add(host);
                }
            }

            return new TemplateHostPlacementResult(Succeeded: true, Hosts: allHosts, ErrorMessage: null);
        }

        var suffixCursor = new TemplateBatchSuffixCursor();
        var allBuiltInHosts = new List<AssetHost>(positions.Count);
        for (int i = 0; i < positions.Count; i++)
        {
            List<AssetHost> builtInHosts = generateBuiltInTemplate != null
                ? generateBuiltInTemplate(game, platform, ContainsOrReserved, template, positions[i])
                : AssetFactory.GenerateTemplateHosts(
                    game,
                    platform,
                    ContainsOrReserved,
                    template,
                    assetName: null,
                    position: positions[i],
                    ignoreNumber: false,
                    formatProfile: formatProfile,
                    suffixCursor: suffixCursor);

            if (builtInHosts == null || builtInHosts.Count == 0)
                continue;

            for (int j = 0; j < builtInHosts.Count; j++)
            {
                AssetHost host = builtInHosts[j];
                if (host == null)
                    continue;

                reservedIds.Add(host.AssetID);
                allBuiltInHosts.Add(host);
            }
        }

        return new TemplateHostPlacementResult(Succeeded: true, Hosts: allBuiltInHosts, ErrorMessage: null);
    }
}
