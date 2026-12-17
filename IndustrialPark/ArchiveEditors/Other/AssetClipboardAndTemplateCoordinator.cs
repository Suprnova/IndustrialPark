using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.ArchiveEditors;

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

public sealed record PastePreparationResult(
    bool Succeeded,
    bool Canceled,
    bool OverwriteExisting,
    List<Asset> Assets,
    string ErrorMessage);

public sealed record TemplatePlacementResult(
    bool Succeeded,
    List<Asset> Assets,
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

    public string CopyAssetsToClipboard(
        IEnumerable<Asset> selectedAssets,
        bool includeHierarchy,
        Platform platform,
        Func<uint, byte[], byte[]> getSoundData)
    {
        var assets = selectedAssets?.ToList() ?? [];
        if (assets.Count == 0)
            return null;

        if (includeHierarchy)
            assets = [.. AssetService.GetAssetsAndHierarchy(assets)];

        List<AssetClipboard> clipboard = AssetService.AssetsToClipboard(assets, platform, getSoundData);
        string json = JsonConvert.SerializeObject(clipboard, Formatting.None);
        setClipboardText(json);
        return json;
    }

    public List<(Asset asset, int layerIndex)> PrepareDuplicateAssets(
        IEnumerable<Asset> selectedAssets,
        Platform platform,
        Func<uint, int> getLayerFromAssetId,
        Func<uint, bool> containsAsset,
        bool updateReferencesOnCopy)
    {
        var assets = selectedAssets?.ToList() ?? [];
        if (assets.Count == 0)
            return [];

        return AssetService.DuplicateAssets(
            assets,
            platform,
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

    public PastePreparationResult PreparePaste(
        bool autoLayers,
        int selectedLayerIndex,
        Platform platform,
        GameVersion game,
        bool updateReferencesOnCopy,
        bool? replaceAssetsOnPasteSetting,
        Func<uint, bool> containsAsset,
        Func<OverwritePromptChoice> promptOverwrite,
        Func<Platform, GameVersion, bool, bool, Func<uint, bool>, bool, List<AssetClipboard>, List<Asset>> clipboardToAssets = null)
    {
        if (!autoLayers && selectedLayerIndex == -1)
        {
            return new PastePreparationResult(
                Succeeded: false,
                Canceled: false,
                OverwriteExisting: false,
                Assets: null,
                ErrorMessage: "Please select a layer to paste your asset in!");
        }

        ClipboardValidationResult validation = ValidateClipboardJson(getClipboardText(), requireValidAhdr: true);
        if (!validation.IsValid)
        {
            return new PastePreparationResult(
                Succeeded: false,
                Canceled: false,
                OverwriteExisting: false,
                Assets: null,
                ErrorMessage: $"Error pasting assets from clipboard: {validation.ErrorMessage}. Are you sure you have assets copied?");
        }

        OverwriteDecisionResult decision = ResolveOverwriteDecision(
            validation.Items,
            replaceAssetsOnPasteSetting,
            containsAsset,
            promptOverwrite);

        if (!decision.Proceed)
        {
            return new PastePreparationResult(
                Succeeded: false,
                Canceled: true,
                OverwriteExisting: false,
                Assets: null,
                ErrorMessage: null);
        }

        List<Asset> assets = clipboardToAssets != null
            ? clipboardToAssets(
                platform,
                game,
                updateReferencesOnCopy,
                decision.OverwriteExisting,
                containsAsset,
                false,
                validation.Items)
            : AssetService.ClipboardToAssets(
                platform,
                game,
                updateReferencesOnCopy,
                decision.OverwriteExisting,
                containsAsset,
                false,
                validation.Items);

        return new PastePreparationResult(
            Succeeded: true,
            Canceled: false,
            OverwriteExisting: decision.OverwriteExisting,
            Assets: assets,
            ErrorMessage: null);
    }

    public TemplatePlacementResult PrepareTemplatePlacement(
        AssetTemplate template,
        Vector3 position,
        bool autoLayers,
        int selectedLayerIndex,
        GameVersion game,
        Platform platform,
        Func<uint, bool> containsAsset,
        Func<Platform, GameVersion, bool, bool, Func<uint, bool>, bool, List<AssetClipboard>, List<Asset>> clipboardToAssets = null,
        Func<GameVersion, Platform, Func<uint, bool>, AssetTemplate, Vector3, List<Asset>> generateBuiltInTemplate = null)
    {
        if (!autoLayers && selectedLayerIndex == -1)
        {
            return new TemplatePlacementResult(
                Succeeded: false,
                Assets: null,
                ErrorMessage: "Please select a layer to place your asset in!");
        }

        if (template == AssetTemplate.Null)
        {
            return new TemplatePlacementResult(
                Succeeded: false,
                Assets: null,
                ErrorMessage: "Please select a template to place!",
                ErrorTitle: "No template selected");
        }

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
                return new TemplatePlacementResult(Succeeded: false, Assets: null, ErrorMessage: errorMessage);
            }

            List<Asset> assets = clipboardToAssets != null
                ? clipboardToAssets(platform, game, true, false, containsAsset, true, clipboard)
                : AssetService.ClipboardToAssets(platform, game, true, false, containsAsset, true, clipboard);
            AssetTransformer.SetAssetPositionsPreserveRelative(assets.OfType<IPositionableAsset>(), position);
            return new TemplatePlacementResult(Succeeded: true, Assets: assets, ErrorMessage: null);
        }

        List<Asset> builtInAssets = generateBuiltInTemplate != null
            ? generateBuiltInTemplate(game, platform, containsAsset, template, position)
            : AssetFactory.GenerateTemplate(game, platform, containsAsset, template, position: position);

        return new TemplatePlacementResult(Succeeded: true, Assets: builtInAssets, ErrorMessage: null);
    }
}
