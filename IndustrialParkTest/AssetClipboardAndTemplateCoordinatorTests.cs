using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class AssetClipboardAndTemplateCoordinatorTests
{
    private static string BuildValidClipboardJson(string assetName = "TEST_TRIG")
    {
        var trig = new AssetTRIG(assetName, Vector3.Zero, AssetTemplate.Box_Trigger);
        List<AssetClipboard> clipboard = AssetService.AssetsToClipboard([trig], Platform.GameCube, (_, d) => d);
        return JsonConvert.SerializeObject(clipboard, Formatting.None);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not valid json")]
    [InlineData("[]")]
    [InlineData("[{\"AHDR\":null}]")]
    public void ValidateClipboardJson_RejectsMalformedOrEmptyPayloads(string payload)
    {
        ClipboardValidationResult result = AssetClipboardAndTemplateCoordinator.ValidateClipboardJson(payload);
        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void PreparePaste_HandlesOverwritePromptBranchingAndSettings()
    {
        string json = BuildValidClipboardJson("PASTE_TRIG");
        ClipboardValidationResult parsed = AssetClipboardAndTemplateCoordinator.ValidateClipboardJson(json);
        Assert.True(parsed.IsValid);
        uint existingId = parsed.Items[0].AHDR.assetID;

        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => json,
            setClipboardText: _ => { });

        // Prompt -> Cancel
        int promptCount = 0;
        PastePreparationResult canceled = coordinator.PreparePaste(
            autoLayers: true,
            selectedLayerIndex: -1,
            platform: Platform.GameCube,
            game: GameVersion.BFBB,
            updateReferencesOnCopy: true,
            replaceAssetsOnPasteSetting: null,
            containsAsset: id => id == existingId,
            promptOverwrite: () =>
            {
                promptCount++;
                return OverwritePromptChoice.Cancel;
            });
        Assert.True(canceled.Canceled);
        Assert.False(canceled.Succeeded);
        Assert.Equal(1, promptCount);

        // Prompt -> Yes (overwrite = true)
        PastePreparationResult overwriteYes = coordinator.PreparePaste(
            autoLayers: true,
            selectedLayerIndex: -1,
            platform: Platform.GameCube,
            game: GameVersion.BFBB,
            updateReferencesOnCopy: true,
            replaceAssetsOnPasteSetting: null,
            containsAsset: id => id == existingId,
            promptOverwrite: () => OverwritePromptChoice.Yes);
        Assert.True(overwriteYes.Succeeded);
        Assert.True(overwriteYes.OverwriteExisting);
        Assert.Single(overwriteYes.Assets);

        // Prompt -> No (overwrite = false)
        PastePreparationResult overwriteNo = coordinator.PreparePaste(
            autoLayers: true,
            selectedLayerIndex: -1,
            platform: Platform.GameCube,
            game: GameVersion.BFBB,
            updateReferencesOnCopy: true,
            replaceAssetsOnPasteSetting: null,
            containsAsset: id => id == existingId,
            promptOverwrite: () => OverwritePromptChoice.No);
        Assert.True(overwriteNo.Succeeded);
        Assert.False(overwriteNo.OverwriteExisting);
        Assert.Single(overwriteNo.Assets);

        // Explicit setting bypasses prompt
        promptCount = 0;
        PastePreparationResult explicitReplace = coordinator.PreparePaste(
            autoLayers: true,
            selectedLayerIndex: -1,
            platform: Platform.GameCube,
            game: GameVersion.BFBB,
            updateReferencesOnCopy: true,
            replaceAssetsOnPasteSetting: true,
            containsAsset: id => id == existingId,
            promptOverwrite: () =>
            {
                promptCount++;
                return OverwritePromptChoice.Cancel;
            });
        Assert.True(explicitReplace.Succeeded);
        Assert.True(explicitReplace.OverwriteExisting);
        Assert.Equal(0, promptCount);
    }

    [Fact]
    public void PrepareTemplatePlacement_ResolvesClipboardUserAndBuiltInTemplates()
    {
        string clipboardJson = BuildValidClipboardJson("CLIP_TRIG");
        string userTemplateJson = BuildValidClipboardJson("USER_TRIG");
        string readPath = null;

        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => clipboardJson,
            setClipboardText: _ => { },
            readFileText: path =>
            {
                readPath = path;
                return userTemplateJson;
            },
            getUserTemplatesFolder: () => "templates",
            getCurrentUserTemplate: () => "my_template.json");

        // Unselected manual layer fails
        TemplatePlacementResult noLayer = coordinator.PrepareTemplatePlacement(
            AssetTemplate.Box_Trigger,
            Vector3.Zero,
            autoLayers: false,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.False(noLayer.Succeeded);
        Assert.Contains("select a layer", noLayer.ErrorMessage);

        // Null template fails with title
        TemplatePlacementResult nullTemplate = coordinator.PrepareTemplatePlacement(
            AssetTemplate.Null,
            Vector3.Zero,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.False(nullTemplate.Succeeded);
        Assert.Equal("No template selected", nullTemplate.ErrorTitle);

        // Clipboard template placement
        var targetPos = new Vector3(10f, 20f, 30f);
        TemplatePlacementResult fromClipboard = coordinator.PrepareTemplatePlacement(
            AssetTemplate.Paste_Clipboard,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(fromClipboard.Succeeded);
        Assert.Single(fromClipboard.Assets);
        var placedTrig = Assert.IsType<AssetTRIG>(fromClipboard.Assets[0]);
        Assert.Equal(targetPos.X, placedTrig.PositionX, 3);
        Assert.Equal(targetPos.Y, placedTrig.PositionY, 3);
        Assert.Equal(targetPos.Z, placedTrig.PositionZ, 3);

        // User template placement
        TemplatePlacementResult fromUserTemplate = coordinator.PrepareTemplatePlacement(
            AssetTemplate.User_Template,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(fromUserTemplate.Succeeded);
        Assert.Single(fromUserTemplate.Assets);
        Assert.NotNull(readPath);
        Assert.EndsWith("my_template.json", readPath);

        // Built-in template placement
        TemplatePlacementResult builtIn = coordinator.PrepareTemplatePlacement(
            AssetTemplate.Box_Trigger,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(builtIn.Succeeded);
        Assert.NotEmpty(builtIn.Assets);
    }

    [Fact]
    public void CopyAssetsToClipboard_WritesValidSerializableJson()
    {
        string captured = null;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => captured,
            setClipboardText: text => captured = text);

        var trig = new AssetTRIG("COPY_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger);
        string json = coordinator.CopyAssetsToClipboard([trig], includeHierarchy: false, Platform.GameCube, (_, d) => d);

        Assert.NotNull(json);
        Assert.Equal(json, captured);
        ClipboardValidationResult validation = AssetClipboardAndTemplateCoordinator.ValidateClipboardJson(captured);
        Assert.True(validation.IsValid);
        Assert.Single(validation.Items);
        Assert.Equal("COPY_TRIG", validation.Items[0].AHDR.assetName);
    }
}
