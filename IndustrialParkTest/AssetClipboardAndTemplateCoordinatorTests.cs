using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class AssetClipboardAndTemplateCoordinatorTests
{
    private static string BuildValidClipboardJson(string assetName = "TEST_TRIG")
    {
        var trig = AssetHost.FromLegacy(new AssetTRIG(assetName, Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        List<AssetClipboard> clipboard = AssetService.AssetHostsToClipboard([trig], Platform.GameCube, (_, d) => d);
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
        PasteHostPreparationResult canceled = coordinator.PreparePasteHosts(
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
        PasteHostPreparationResult overwriteYes = coordinator.PreparePasteHosts(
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
        Assert.Single(overwriteYes.Hosts);

        // Prompt -> No (overwrite = false)
        PasteHostPreparationResult overwriteNo = coordinator.PreparePasteHosts(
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
        Assert.Single(overwriteNo.Hosts);

        // Explicit setting bypasses prompt
        promptCount = 0;
        PasteHostPreparationResult explicitReplace = coordinator.PreparePasteHosts(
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
        TemplateHostPlacementResult noLayer = coordinator.PrepareTemplatePlacementHosts(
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
        TemplateHostPlacementResult nullTemplate = coordinator.PrepareTemplatePlacementHosts(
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
        TemplateHostPlacementResult fromClipboard = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Paste_Clipboard,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(fromClipboard.Succeeded);
        Assert.Single(fromClipboard.Hosts);
        var placedTrig = Assert.IsType<EvilHop.Assets.TriggerAsset>(fromClipboard.Hosts[0].EvilHopAsset);
        Assert.Equal(targetPos.X, placedTrig.Position.X, 3);
        Assert.Equal(targetPos.Y, placedTrig.Position.Y, 3);
        Assert.Equal(targetPos.Z, placedTrig.Position.Z, 3);

        // User template placement
        TemplateHostPlacementResult fromUserTemplate = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.User_Template,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(fromUserTemplate.Succeeded);
        Assert.Single(fromUserTemplate.Hosts);
        Assert.NotNull(readPath);
        Assert.EndsWith("my_template.json", readPath);

        // Built-in template placement
        TemplateHostPlacementResult builtIn = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Box_Trigger,
            targetPos,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);
        Assert.True(builtIn.Succeeded);
        Assert.NotEmpty(builtIn.Hosts);
    }

    [Fact]
    public void CopyAssetsToClipboard_WritesValidSerializableJson()
    {
        string captured = null;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => captured,
            setClipboardText: text => captured = text);

        var trig = AssetHost.FromLegacy(new AssetTRIG("COPY_TRIG", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        string json = coordinator.CopyAssetHostsToClipboard([trig], includeHierarchy: false, Platform.GameCube, (_, d) => d);

        Assert.NotNull(json);
        Assert.Equal(json, captured);
        ClipboardValidationResult validation = AssetClipboardAndTemplateCoordinator.ValidateClipboardJson(captured);
        Assert.True(validation.IsValid);
        Assert.Single(validation.Items);
        Assert.Equal("COPY_TRIG", validation.Items[0].AHDR.assetName);
    }

    [Fact]
    public void PrepareTemplatePlacementHostsBatch_UserTemplate_ReadsFileOnceAndGeneratesUniqueAssetIdsAcross100Positions()
    {
        const int positionCount = 100;
        string userTemplateJson = BuildValidClipboardJson("USER_BATCH_TRIG");
        int readFileCalls = 0;

        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => string.Empty,
            setClipboardText: _ => { },
            readFileText: _ =>
            {
                readFileCalls++;
                return userTemplateJson;
            },
            getUserTemplatesFolder: () => "templates",
            getCurrentUserTemplate: () => "batch_template.json");

        var positions = new List<Vector3>(positionCount);
        for (int i = 0; i < positionCount; i++)
            positions.Add(new Vector3(i * 5f, 1f, i * -2f));

        TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.User_Template,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);

        Assert.True(result.Succeeded);
        Assert.Equal(1, readFileCalls);
        Assert.NotNull(result.Hosts);
        Assert.Equal(positionCount, result.Hosts.Count);

        var uniqueIds = new HashSet<uint>();
        for (int i = 0; i < positionCount; i++)
        {
            Assert.True(uniqueIds.Add(result.Hosts[i].AssetID), $"Duplicate AssetID 0x{result.Hosts[i].AssetID:X8} at index {i}.");
            var trig = Assert.IsType<EvilHop.Assets.TriggerAsset>(result.Hosts[i].EvilHopAsset);
            Assert.Equal(positions[i].X, trig.Position.X, 3);
            Assert.Equal(positions[i].Y, trig.Position.Y, 3);
            Assert.Equal(positions[i].Z, trig.Position.Z, 3);
        }
    }

    [Fact]
    public void PrepareTemplatePlacementHostsBatch_MultiAssetClipboardTemplate_PreservesUniqueIdsAndInternalLinks()
    {
        var marker = new AssetMRKR("LINKED_MRKR", new Vector3(1f, 2f, 3f));
        var trig = new AssetTRIG("LINKED_TRIG", new Vector3(0f, 0f, 0f), AssetTemplate.Box_Trigger);
        marker.SetGame(GameVersion.BFBB);
        trig.SetGame(GameVersion.BFBB);
        trig.Links =
        [
            new Link(GameVersion.BFBB)
            {
                EventReceiveID = 1,
                EventSendID = 2,
                TargetAsset = marker.assetID,
            }
        ];

        string json = JsonConvert.SerializeObject(
            AssetService.AssetHostsToClipboard(
                [AssetHost.FromLegacy(marker, Platform.GameCube), AssetHost.FromLegacy(trig, Platform.GameCube)],
                Platform.GameCube,
                (_, d) => d),
            Formatting.None);

        int clipboardReads = 0;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () =>
            {
                clipboardReads++;
                return json;
            },
            setClipboardText: _ => { });

        var existingArchiveIds = new HashSet<uint> { marker.assetID };
        var positions = new List<Vector3>();
        for (int i = 0; i < 20; i++)
            positions.Add(new Vector3(i * 10f, 0f, 0f));

        TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.Paste_Clipboard,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            existingArchiveIds.Contains);

        Assert.True(result.Succeeded);
        Assert.Equal(1, clipboardReads);
        Assert.Equal(40, result.Hosts.Count);

        var allIds = new HashSet<uint>(existingArchiveIds);
        for (int i = 0; i < positions.Count; i++)
        {
            AssetHost copyMarker = result.Hosts[i * 2];
            AssetHost copyTrig = result.Hosts[i * 2 + 1];

            Assert.True(allIds.Add(copyMarker.AssetID));
            Assert.True(allIds.Add(copyTrig.AssetID));

            var evilTrig = Assert.IsType<EvilHop.Assets.TriggerAsset>(copyTrig.EvilHopAsset);
            Assert.Single(evilTrig.Links);
            Assert.Equal(copyMarker.AssetID, evilTrig.Links[0].DestinationAssetId.Value);
        }
    }

    [Fact]
    public void PrepareTemplatePlacementHostsBatch_BuiltInTemplate_GeneratesUniqueIdsAcrossBatch()
    {
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => string.Empty,
            setClipboardText: _ => { });

        var positions = new List<Vector3>();
        for (int i = 0; i < 25; i++)
            positions.Add(new Vector3(i * 3f, 0f, 0f));

        TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.Box_Trigger,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);

        Assert.True(result.Succeeded);
        Assert.Equal(25, result.Hosts.Count);
        Assert.Equal(25, result.Hosts.Select(h => h.AssetID).Distinct().Count());
    }

    [Fact]
    public void PrepareTemplatePlacementHostsBatch_MalformedUserTemplate_ReadsOnceAndFailsWithoutHosts()
    {
        int readFileCalls = 0;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => string.Empty,
            setClipboardText: _ => { },
            readFileText: _ =>
            {
                readFileCalls++;
                return "{ invalid json";
            },
            getUserTemplatesFolder: () => "templates",
            getCurrentUserTemplate: () => "broken.json");

        var positions = Enumerable.Range(0, 10).Select(i => new Vector3(i, 0f, 0f)).ToList();

        TemplateHostPlacementResult result = coordinator.PrepareTemplatePlacementHostsBatch(
            AssetTemplate.User_Template,
            positions,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.BFBB,
            Platform.GameCube,
            _ => false);

        Assert.False(result.Succeeded);
        Assert.Null(result.Hosts);
        Assert.Equal(1, readFileCalls);
        Assert.Contains("Error placing user template", result.ErrorMessage);
    }
}
