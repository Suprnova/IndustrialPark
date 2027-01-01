using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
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
        Assert.False(state.HasValidAssetType);

        // Import before selecting a type: extension stripped initially, but confirmation remains blocked.
        state.AddFile(Path.Combine("C:", "models", "walk.anm"), [1, 2]);
        state.AddFile(Path.Combine("C:", "models", "idle.anm"), [3, 4]);
        Assert.False(state.CanConfirm);
        Assert.Equal(["walk", "idle"], state.AssetNames);

        // Selecting default (zero) AssetType must still block confirmation.
        state.SetAssetType(default(AssetType));
        Assert.False(state.HasValidAssetType);
        Assert.False(state.CanConfirm);

        // Switching to Animation enables confirmation and restores ".anm" extension in assetNames.
        state.SetAssetType(AssetType.Animation);
        Assert.True(state.HasValidAssetType);
        Assert.False(state.IsCustomType);
        Assert.True(state.CanConfirm);
        Assert.Equal(["walk.anm", "idle.anm"], state.AssetNames);

        // Switching to Custom mode keeps confirmation enabled and strips ".anm" extension.
        state.SetCustomType();
        Assert.True(state.IsCustomType);
        Assert.Null(state.AssetType);
        Assert.True(state.HasValidAssetType);
        Assert.True(state.CanConfirm);
        Assert.Equal(["walk", "idle"], state.AssetNames);

        // Switching back to Animation restores ".anm" extension and clears Custom mode.
        state.SetAssetType(AssetType.Animation);
        Assert.False(state.IsCustomType);
        Assert.True(state.CanConfirm);
        Assert.Equal(["walk.anm", "idle.anm"], state.AssetNames);

        // Switching to SimpleObject strips extension again and keeps confirmation enabled.
        state.SetAssetType(AssetType.SimpleObject);
        Assert.False(state.IsCustomType);
        Assert.True(state.CanConfirm);
        Assert.Equal(["walk", "idle"], state.AssetNames);

        // Clearing asset type disables confirmation again.
        state.SetAssetType(null);
        Assert.False(state.HasValidAssetType);
        Assert.False(state.CanConfirm);

        state.SetAssetType(AssetType.SimpleObject);
        Assert.True(state.CanConfirm);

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
    public void AssetHeader_CanConfirmSelection_RequiresRawDataAndValidAssetTypeOrCustomType()
    {
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: false, hasSelectedAssetType: false, default, isCustomType: false));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: false, default, isCustomType: false));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, default(AssetType), isCustomType: false));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: false, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: false, hasSelectedAssetType: true, default, isCustomType: true));

        Assert.True(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false));
        Assert.True(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetKind.FromDynamic(DynamicKind.TextBox), isCustomType: false));
        Assert.True(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetKind.JspInfo, isCustomType: false));
        Assert.True(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, default, isCustomType: true));

        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false, hasValidAssetID: false, hasValidChecksum: true));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false, hasValidAssetID: true, hasValidChecksum: false));
        Assert.False(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false, hasValidAssetID: false, hasValidChecksum: false));
        Assert.True(AssetHeader.CanConfirmSelection(hasRawData: true, hasSelectedAssetType: true, AssetType.SimpleObject, isCustomType: false, hasValidAssetID: true, hasValidChecksum: true));
    }

    [Fact]
    public void AssetHeader_TryParseHexUInt32_ValidatesHexInputWithoutThrowing()
    {
        Assert.True(AssetHeader.TryParseHexUInt32("0x1234ABCD", out uint parsed));
        Assert.Equal(0x1234ABCDu, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("  0XdeadBEEF  ", out parsed));
        Assert.Equal(0xDEADBEEFu, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("1A2B3C4D", out parsed));
        Assert.Equal(0x1A2B3C4Du, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("0x00000000", out parsed));
        Assert.Equal(0u, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("0", out parsed));
        Assert.Equal(0u, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("0x80000000", out parsed));
        Assert.Equal(0x80000000u, parsed);

        Assert.True(AssetHeader.TryParseHexUInt32("0xFFFFFFFF", out parsed));
        Assert.Equal(0xFFFFFFFFu, parsed);

        foreach (string invalid in new[] { null, "", "   ", "0x", "0X", "0x0x1", "0x 1", "not-hex", "0x1234G", "-1", "-0x1", "+1", "0x-1", "100000000", "0x100000000" })
        {
            Assert.False(AssetHeader.TryParseHexUInt32(invalid, out parsed));
            Assert.Equal(0u, parsed);
        }
    }

    [Fact]
    public void AssetHeader_TryParseHexInt32_ValidatesHexAndHighBitChecksumsWithoutThrowing()
    {
        Assert.True(AssetHeader.TryParseHexInt32("0x12345678", out int parsed));
        Assert.Equal(0x12345678, parsed);

        Assert.True(AssetHeader.TryParseHexInt32("  0X7FFFFFFF  ", out parsed));
        Assert.Equal(int.MaxValue, parsed);

        Assert.True(AssetHeader.TryParseHexInt32("CAFEBABE", out parsed));
        Assert.Equal(unchecked((int)0xCAFEBABE), parsed);

        Assert.True(AssetHeader.TryParseHexInt32("0x80000000", out parsed));
        Assert.Equal(int.MinValue, parsed);
        Assert.Equal("80000000", parsed.ToString("X8"));

        Assert.True(AssetHeader.TryParseHexInt32("0xFFFFFFFF", out parsed));
        Assert.Equal(-1, parsed);
        Assert.Equal("FFFFFFFF", parsed.ToString("X8"));

        Assert.True(AssetHeader.TryParseHexInt32("0x00000000", out parsed));
        Assert.Equal(0, parsed);

        Assert.True(AssetHeader.TryParseHexInt32("0", out parsed));
        Assert.Equal(0, parsed);

        foreach (string invalid in new[] { null, "", "   ", "0x", "0X", "0x0x1", "0x 1", "not-hex", "0x1234G", "-1", "-0x1", "+1", "0x-1", "100000000", "0x100000000" })
        {
            Assert.False(AssetHeader.TryParseHexInt32(invalid, out parsed));
            Assert.Equal(0, parsed);
        }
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

    [Fact]
    public void ChangeRWVersion_ParseHeaderVersion_GuardsNullAndShortBuffersAndReadsValidHeader()
    {
        Assert.Equal(RWVersion.Undefined, ChangeRWVersion.ParseHeaderVersion(null));
        Assert.Equal(RWVersion.Undefined, ChangeRWVersion.ParseHeaderVersion([]));
        Assert.Equal(RWVersion.Undefined, ChangeRWVersion.ParseHeaderVersion(new byte[8]));
        Assert.Equal(RWVersion.Undefined, ChangeRWVersion.ParseHeaderVersion(new byte[11]));

        var expectedVersion = new RWVersion(3, 5, 0, 0);
        byte[] validHeader = new byte[12];
        BitConverter.GetBytes((int)Section.String).CopyTo(validHeader, 0);
        BitConverter.GetBytes(0).CopyTo(validHeader, 4);
        BitConverter.GetBytes(expectedVersion.Write()).CopyTo(validHeader, 8);

        Assert.Equal(expectedVersion, ChangeRWVersion.ParseHeaderVersion(validHeader));
    }

    [Fact]
    public void ChangeRWVersion_ModifyVersion_GuardsNullShortUndefinedEmptyNullSectionsAndMalformedPayloads()
    {
        var targetVersion = new RWVersion(3, 6, 0, 3);

        Assert.Null(ChangeRWVersion.ModifyVersion(null, targetVersion));

        byte[] shortBuffer = new byte[11];
        Assert.Same(shortBuffer, ChangeRWVersion.ModifyVersion(shortBuffer, targetVersion));

        byte[] validHeader = new byte[12];
        BitConverter.GetBytes((int)Section.String).CopyTo(validHeader, 0);
        BitConverter.GetBytes(0).CopyTo(validHeader, 4);
        BitConverter.GetBytes(new RWVersion(3, 5, 0, 0).Write()).CopyTo(validHeader, 8);

        Assert.Same(validHeader, ChangeRWVersion.ModifyVersion(validHeader, null));
        Assert.Same(validHeader, ChangeRWVersion.ModifyVersion(validHeader, RWVersion.Undefined));

        // Null or empty RWSection[] from reader returns original buffer unchanged and resets treatStuffAsByteArray.
        Assert.Same(validHeader, ChangeRWVersion.ModifyVersion(validHeader, targetVersion, _ => null, ReadFileMethods.ExportRenderWareFile));
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        Assert.Same(validHeader, ChangeRWVersion.ModifyVersion(validHeader, targetVersion, _ => [], ReadFileMethods.ExportRenderWareFile));
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        // Malformed Clump payload throws inside ReadRenderWareFile; ModifyVersion catches, returns original bytes, and resets flag.
        byte[] malformedClump = new byte[12];
        BitConverter.GetBytes((int)Section.Clump).CopyTo(malformedClump, 0);
        BitConverter.GetBytes(0).CopyTo(malformedClump, 4);
        BitConverter.GetBytes(new RWVersion(3, 5, 0, 0).Write()).CopyTo(malformedClump, 8);

        Assert.Same(malformedClump, ChangeRWVersion.ModifyVersion(malformedClump, targetVersion));
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        // Valid RenderWare section updates the exported header version and resets flag.
        byte[] converted = ChangeRWVersion.ModifyVersion(validHeader, targetVersion);
        Assert.NotNull(converted);
        Assert.Equal(targetVersion, ChangeRWVersion.ParseHeaderVersion(converted));
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        // Preserves caller's prior treatStuffAsByteArray=true on both valid and malformed payloads.
        bool originalTreatStuff = ReadFileMethods.treatStuffAsByteArray;
        try
        {
            ReadFileMethods.treatStuffAsByteArray = true;
            Assert.Same(malformedClump, ChangeRWVersion.ModifyVersion(malformedClump, targetVersion));
            Assert.True(ReadFileMethods.treatStuffAsByteArray);

            byte[] convertedWhileTrue = ChangeRWVersion.ModifyVersion(validHeader, targetVersion);
            Assert.NotNull(convertedWhileTrue);
            Assert.Equal(targetVersion, ChangeRWVersion.ParseHeaderVersion(convertedWhileTrue));
            Assert.True(ReadFileMethods.treatStuffAsByteArray);
        }
        finally
        {
            ReadFileMethods.treatStuffAsByteArray = originalTreatStuff;
        }
    }

    [Fact]
    public void ChangeRWVersion_StripClumpCollisionExtensions_GuardsNullSubstructuresAndRemovesOnlyCollisionPlg()
    {
        // Null, empty, and non-clump section arrays are safe no-ops.
        ChangeRWVersion.StripClumpCollisionExtensions(null);
        ChangeRWVersion.StripClumpCollisionExtensions([]);

        using var emptyReader = new BinaryReader(new MemoryStream(new byte[8]));
        var genericSection = new GenericSection(emptyReader, Section.String);
        ChangeRWVersion.StripClumpCollisionExtensions([genericSection]);

        // Clump with null geometryList.
        var clumpNullGeometryList = new Clump_0010(null, null, [], null);
        ChangeRWVersion.StripClumpCollisionExtensions([clumpNullGeometryList]);

        // Clump with null geometryList.geometryList array.
        var clumpNullGeometryArray = new Clump_0010(null, new GeometryList_001A([]) { geometryList = null }, [], null);
        ChangeRWVersion.StripClumpCollisionExtensions([clumpNullGeometryArray]);

        // Clump with null geometry entry, null geometryExtension, null extensionSectionList, and valid mixed extensions.
        using var collisionReader = new BinaryReader(new MemoryStream(new byte[8]));
        var collisionExt = new GenericSection(collisionReader, Section.CollisionPLG);
        using var userDataReader = new BinaryReader(new MemoryStream(new byte[8]));
        var userDataExt = new GenericSection(userDataReader, Section.UserDataPLG);

        var mixedExtension = new Extension_0003([null, collisionExt, userDataExt]);
        var geometryWithMixed = new Geometry_000F(null, null, mixedExtension);
        var geometryWithNullExtension = new Geometry_000F(null, null, null);
        var geometryWithNullExtensionList = new Geometry_000F(null, null, new Extension_0003((RWSection[])null));

        var clumpMixed = new Clump_0010(
            null,
            new GeometryList_001A([null, geometryWithNullExtension, geometryWithNullExtensionList, geometryWithMixed]),
            [],
            null);

        ChangeRWVersion.StripClumpCollisionExtensions([clumpMixed]);

        Assert.DoesNotContain(mixedExtension.extensionSectionList, ex => ex != null && ex.sectionIdentifier == Section.CollisionPLG);
        Assert.Contains(mixedExtension.extensionSectionList, ex => ReferenceEquals(ex, userDataExt));
    }
}
