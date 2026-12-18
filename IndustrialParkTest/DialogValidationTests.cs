using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using SharpDX;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace IndustrialParkTest;

public class DialogValidationTests
{
    [Fact]
    public void UserTemplateManager_SanitizeTemplateFileName_StripsInvalidCharsAndTraversal()
    {
        Assert.Equal(string.Empty, UserTemplateManager.SanitizeTemplateFileName(null));
        Assert.Equal(string.Empty, UserTemplateManager.SanitizeTemplateFileName("   "));
        Assert.Equal(string.Empty, UserTemplateManager.SanitizeTemplateFileName("..."));

        string sanitized = UserTemplateManager.SanitizeTemplateFileName(@"..\evil/path:name*?<|>""");
        Assert.DoesNotContain("..", sanitized);
        Assert.DoesNotContain('/', sanitized);
        Assert.DoesNotContain('\\', sanitized);
        Assert.DoesNotContain(':', sanitized);
        Assert.DoesNotContain('*', sanitized);
        Assert.DoesNotContain('?', sanitized);
        Assert.DoesNotContain('<', sanitized);
        Assert.DoesNotContain('>', sanitized);
        Assert.DoesNotContain('|', sanitized);
        Assert.DoesNotContain('"', sanitized);

        string veryLong = new('a', 300);
        string truncated = UserTemplateManager.SanitizeTemplateFileName(veryLong);
        Assert.True(truncated.Length <= 200);
    }

    [Fact]
    public void UserTemplateManager_BuildTemplateFileName_GuardsNullEmptyAndSanitizesAssetNames()
    {
        Assert.Equal(string.Empty, UserTemplateManager.BuildTemplateFileName(null));
        Assert.Equal(string.Empty, UserTemplateManager.BuildTemplateFileName([]));
        var nullAhdrEntries = JsonConvert.DeserializeObject<List<AssetClipboard>>("[{\"AHDR\":null}]");
        Assert.Equal(string.Empty, UserTemplateManager.BuildTemplateFileName(nullAhdrEntries));

        var record = new AssetRecord("dir/sub:name*", AssetType.SimpleObject, AssetFlags.None, [1, 2, 3], GameVersion.BFBB, Platform.GameCube);
        var entry = new AssetClipboard(record, null, null, GameVersion.BFBB);

        string name = UserTemplateManager.BuildTemplateFileName([entry]);
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(':', name);
        Assert.DoesNotContain('*', name);
    }

    [Fact]
    public void ImportModel_PersistedOptionNames_IncludesVisibleSimps()
    {
        Assert.Contains("checkBoxVisibleSimps", ImportModel.PersistedOptionNames);
    }

    [Fact]
    public void ImportModel_ResolveRestoredOptions_RespectsDisabledPlatformAndReplaceConstraints()
    {
        var savedOptions = new Dictionary<string, bool>
        {
            ["checkBoxFlipUVs"] = true,
            ["checkBoxCreatePIPT"] = false,     // Disabled on PS2 (forced true for Model non-replace)
            ["checkBoxOverwrite"] = false,      // Disabled when isReplacing (forced true)
            ["checkBoxVisibleSimps"] = false,   // Enabled when GenSimps is true
            ["checkBoxSplitClump"] = true,      // Disabled when not JSP
        };

        var constraints = new Dictionary<string, (bool Enabled, bool DefaultChecked)>
        {
            ["checkBoxFlipUVs"] = (Enabled: true, DefaultChecked: false),
            ["checkBoxCreatePIPT"] = (Enabled: false, DefaultChecked: true),
            ["checkBoxOverwrite"] = (Enabled: false, DefaultChecked: true),
            ["checkBoxVisibleSimps"] = (Enabled: true, DefaultChecked: true),
            ["checkBoxSplitClump"] = (Enabled: false, DefaultChecked: false),
        };

        var resolved = ImportModel.ResolveRestoredOptions(savedOptions, constraints);

        Assert.True(resolved["checkBoxFlipUVs"]);
        Assert.True(resolved["checkBoxCreatePIPT"]);
        Assert.True(resolved["checkBoxOverwrite"]);
        Assert.False(resolved["checkBoxVisibleSimps"]);
        Assert.False(resolved["checkBoxSplitClump"]);
    }

    [Fact]
    public void ImportModel_ApplyDroppedFiles_RespectsIsReplacingSingleFileConstraint()
    {
        var paths = new List<string> { "old.dff" };

        ImportModel.ApplyDroppedFiles(paths, ["first.dff", "second.dff"], isReplacing: true);
        Assert.Equal(["first.dff"], paths);

        ImportModel.ApplyDroppedFiles(paths, ["third.dff", "fourth.dff"], isReplacing: false);
        Assert.Equal(["first.dff", "third.dff", "fourth.dff"], paths);
    }

    [Fact]
    public void AddMultipleAssetsState_KeepsCanConfirmAndAssetNamesInSyncAcrossTypeChangesAndDeletions()
    {
        var state = new AddMultipleAssets.AddMultipleAssetsState();
        Assert.False(state.CanConfirm);

        // Import before selecting Animation: extension stripped initially.
        state.AddFile(Path.Combine("C:", "models", "walk.anm"), [1, 2]);
        state.AddFile(Path.Combine("C:", "models", "idle.anm"), [3, 4]);
        Assert.True(state.CanConfirm);
        Assert.Equal(["walk", "idle"], state.AssetNames);

        // Switching to Animation restores ".anm" extension in assetNames.
        state.SetAssetType(AssetType.Animation);
        Assert.Equal(["walk.anm", "idle.anm"], state.AssetNames);

        // Switching back to SimpleObject strips extension again.
        state.SetAssetType(AssetType.SimpleObject);
        Assert.Equal(["walk", "idle"], state.AssetNames);

        // Deleting items keeps CanConfirm accurate; deleting the last item disables OK.
        Assert.True(state.RemoveAt(0));
        Assert.True(state.CanConfirm);
        Assert.Equal(["idle"], state.AssetNames);

        Assert.True(state.RemoveAt(0));
        Assert.False(state.CanConfirm);
        Assert.Empty(state.AssetNames);

        // Out-of-bounds removal is a safe no-op.
        Assert.False(state.RemoveAt(0));
        Assert.False(state.RemoveAt(-1));
    }

    [Fact]
    public void ArchiveEditorManager_BuildClipboardForHosts_SkipsHostsWithMissingArchive()
    {
        var host1 = AssetHost.FromLegacy(new AssetTRIG("trig_1", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var host2 = AssetHost.FromLegacy(new AssetTRIG("trig_2", Vector3.Zero, AssetTemplate.Box_Trigger), Platform.GameCube);
        var fakeArchive = new object();

        // host1 resolves to null (e.g., ArchiveEditorContainingAsset returned null); host2 resolves to fakeArchive.
        List<AssetClipboard> clipboard = ArchiveEditorManager.BuildClipboardForHosts(
            [host1, null, host2],
            host => ReferenceEquals(host, host2) ? fakeArchive : null,
            _ => Platform.GameCube,
            _ => (_, data) => data);

        Assert.Single(clipboard);
        Assert.Equal("trig_2", clipboard[0].AHDR.assetName);
    }
}
