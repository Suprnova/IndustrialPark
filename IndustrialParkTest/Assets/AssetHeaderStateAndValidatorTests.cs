using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;

namespace IndustrialParkTest.Assets;

public class AssetHeaderStateAndValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("    ")]
    [InlineData("\t")]
    [InlineData("ABCDE")]
    [InlineData("SIMP")]
    [InlineData("BSP")]
    [InlineData("BSP ")]
    [InlineData(" BSP")]
    [InlineData("MODL")]
    [InlineData("SND")]
    [InlineData("A\x00B")]
    [InlineData("A\x1FB")]
    [InlineData("A\x7FB")]
    [InlineData("café")]
    [InlineData("€")]
    public void AssetTypeCodeValidator_IsValidCustomTypeCode_RejectsInvalidAndKnownCodes(string code)
    {
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode(code));
    }

    [Theory]
    [InlineData("X")]
    [InlineData("XY")]
    [InlineData("XYZ")]
    [InlineData("WXYZ")]
    [InlineData("1234")]
    [InlineData("A_1!")]
    [InlineData("simp")]
    public void AssetTypeCodeValidator_IsValidCustomTypeCode_AcceptsValid1To4BytePrintableAsciiCodes(string code)
    {
        Assert.True(AssetTypeCodeValidator.IsValidCustomTypeCode(code));
    }

    [Fact]
    public void AssetTypeCodeValidator_IsValidCustomTypeCode_AllowsUnchangedOriginalCodeWithinSingleByteBounds()
    {
        // Unchanged original code is allowed even if it contains non-ASCII Latin-1, control chars, or matches a known code.
        Assert.True(AssetTypeCodeValidator.IsValidCustomTypeCode("café", originalCode: "café"));
        Assert.True(AssetTypeCodeValidator.IsValidCustomTypeCode("A\x01B", originalCode: "A\x01B"));
        Assert.True(AssetTypeCodeValidator.IsValidCustomTypeCode("SIMP", originalCode: "SIMP"));
        Assert.True(AssetTypeCodeValidator.IsValidCustomTypeCode("   ", originalCode: "   "));

        // Modifying away from originalCode enforces full validation again.
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode("SIMP", originalCode: "WXYZ"));
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode("café", originalCode: "WXYZ"));

        // Null, empty, >4 chars, or multi-byte (>255) characters are always rejected even when unchanged.
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode(null, originalCode: null));
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode("", originalCode: ""));
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode("ABCDE", originalCode: "ABCDE"));
        Assert.False(AssetTypeCodeValidator.IsValidCustomTypeCode("€", originalCode: "€"));
    }

    [Fact]
    public void AssetTypeCodeValidator_HexParsing_HandlesValidAndInvalidInputs()
    {
        Assert.True(AssetTypeCodeValidator.TryParseHexUInt32("0xDEADBEEF", out uint uValue));
        Assert.Equal(0xDEADBEEFu, uValue);
        Assert.True(AssetTypeCodeValidator.TryParseHexUInt32("  0X00000001 ", out uValue));
        Assert.Equal(1u, uValue);
        Assert.True(AssetTypeCodeValidator.TryParseHexUInt32("FFFFFFFF", out uValue));
        Assert.Equal(uint.MaxValue, uValue);

        Assert.True(AssetTypeCodeValidator.TryParseHexInt32("0x80000000", out int iValue));
        Assert.Equal(int.MinValue, iValue);
        Assert.True(AssetTypeCodeValidator.TryParseHexInt32("0xFFFFFFFF", out iValue));
        Assert.Equal(-1, iValue);

        foreach (string bad in new[] { null, "", "   ", "0x", "0X", "-1", "+1", "0x100000000", "XYZ" })
        {
            Assert.False(AssetTypeCodeValidator.TryParseHexUInt32(bad, out uValue));
            Assert.Equal(0u, uValue);
            Assert.False(AssetTypeCodeValidator.TryParseHexInt32(bad, out iValue));
            Assert.Equal(0, iValue);
        }
    }

    [Fact]
    public void AssetHeaderState_NewMode_InitializesOptionsAndDefaults()
    {
        var state = new AssetHeaderState(GameVersion.BFBB, Platform.GameCube);

        Assert.False(state.IsEditMode);
        Assert.Equal(GameVersion.BFBB, state.Game);
        Assert.Equal(Platform.GameCube, state.Platform);
        Assert.Equal(-1, state.InitialSelectedAssetTypeIndex);
        Assert.Equal(AssetHeaderState.CustomOptionLabel, state.AssetTypeOptions[^1]);
        Assert.Equal(Enum.GetValues<AssetType>().Length + 1, state.AssetTypeOptions.Count);

        Assert.False(state.HasRawData);
        Assert.False(state.HasSelectedAssetType);
        Assert.False(state.HasValidAssetID);
        Assert.True(state.HasValidChecksum);
        Assert.Equal("0x00000000", state.ChecksumText);
        Assert.Equal(0, state.Checksum);
        Assert.False(state.CanConfirm);
    }

    [Fact]
    public void AssetHeaderState_EditMode_PopulatesSelectableOptionsForTextureSimpleObjectAndGenericKinds()
    {
        var texRecord = new AssetRecord("tex_1", AssetType.StreamingTexture, AssetFlags.SourceFile, [1, 2], GameVersion.BFBB, Platform.GameCube);
        var texState = new AssetHeaderState(texRecord, GameVersion.BFBB, Platform.GameCube);
        Assert.True(texState.IsEditMode);
        Assert.Equal(2, texState.AssetTypeOptions.Count);
        Assert.Equal(1, texState.InitialSelectedAssetTypeIndex);
        Assert.Equal(AssetType.Texture, ((AssetTypeContainer)texState.AssetTypeOptions[0]).assetType?.AssetType);
        Assert.Equal(AssetType.StreamingTexture, ((AssetTypeContainer)texState.AssetTypeOptions[1]).assetType?.AssetType);

        var trackRecord = new AssetRecord("track_1", EvilHopExtensions.AssetTypeTrack, AssetFlags.SourceFile, [3], GameVersion.BFBB, Platform.GameCube);
        var trackState = new AssetHeaderState(trackRecord, GameVersion.BFBB, Platform.GameCube);
        Assert.Equal(2, trackState.AssetTypeOptions.Count);
        Assert.Equal(1, trackState.InitialSelectedAssetTypeIndex);
        Assert.Equal(AssetType.SimpleObject, ((AssetTypeContainer)trackState.AssetTypeOptions[0]).assetType?.AssetType);
        Assert.Equal(EvilHopExtensions.AssetTypeTrack, ((AssetTypeContainer)trackState.AssetTypeOptions[1]).assetType?.AssetType);

        var dynaKind = AssetKind.FromDynamic(DynamicKind.TextBox);
        var dynaRecord = new AssetRecord("dyna_1", dynaKind, AssetFlags.SourceVirtual, [4], GameVersion.BFBB, Platform.GameCube);
        var dynaState = new AssetHeaderState(dynaRecord, GameVersion.BFBB, Platform.GameCube);
        Assert.Single(dynaState.AssetTypeOptions);
        Assert.Equal(0, dynaState.InitialSelectedAssetTypeIndex);
        Assert.False(dynaState.IsCustomType);
        Assert.True(dynaState.CanConfirm);

        // Single-option edit mode ignores SelectAssetTypeOption calls.
        Assert.False(dynaState.SelectAssetTypeOption(AssetHeaderState.CustomOptionLabel));
        Assert.False(dynaState.IsCustomType);
    }

    [Fact]
    public void AssetHeaderState_EditMode_InfersCustomTypeCodeWhenCustomAssetTypeCodeIsNull()
    {
        AssetType customType = EvilHopExtensions.AssetTypeFromCode("WXYZ");
        var record = new AssetRecord
        {
            AssetID = 0x11223344u,
            AssetKind = new AssetKind(customType),
            Flags = AssetFlags.SourceFile,
            AssetName = "custom_asset",
            AssetFileName = "custom.bin",
            Checksum = unchecked((int)0x80000001u),
            CustomAssetTypeCode = null,
            Data = [0xAA, 0xBB],
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
        };

        var state = new AssetHeaderState(record, GameVersion.BFBB, Platform.GameCube);

        Assert.True(state.IsCustomType);
        Assert.Equal("WXYZ", state.OriginalCustomCode);
        Assert.Equal("WXYZ", state.CustomTypeCode);
        Assert.Equal("0x11223344", state.AssetIDText);
        Assert.Equal("0x80000001", state.ChecksumText);
        Assert.True(state.CanConfirm);
    }

    [Fact]
    public void AssetHeaderState_SetAssetName_SanitizesSemicolonsAndDerivesBkdrHash()
    {
        var state = new AssetHeaderState(GameVersion.BFBB, Platform.GameCube);

        string sanitized = state.SetAssetName("my;cool;asset");

        Assert.Equal("my_cool_asset", sanitized);
        Assert.Equal("my_cool_asset", state.AssetName);
        uint expectedHash = BKDRHash.Calculate("my_cool_asset");
        Assert.Equal(expectedHash, state.AssetID);
        Assert.Equal("0x" + expectedHash.ToString("X8"), state.AssetIDText);
        Assert.True(state.HasValidAssetID);
    }

    [Fact]
    public void AssetHeaderState_ApplyImportedRawData_SetsDataNameAndDerivedId()
    {
        var state = new AssetHeaderState(GameVersion.BFBB, Platform.GameCube);
        byte[] payload = [0x10, 0x20, 0x30];
        string path = Path.Combine("raw", "my;mesh.bin");

        state.ApplyImportedRawData(path, payload);

        Assert.True(state.HasRawData);
        Assert.Same(payload, state.Data);
        Assert.Equal("my_mesh.bin", state.AssetName);
        Assert.Equal(BKDRHash.Calculate("my_mesh.bin"), state.AssetID);
        Assert.True(state.HasValidAssetID);
    }

    [Fact]
    public void AssetHeaderState_ValidateForConfirm_ReturnsStructuredFailuresAndSuccess()
    {
        var state = new AssetHeaderState(GameVersion.BFBB, Platform.GameCube);

        // 1. Missing asset type
        AssetHeaderValidationResult missingType = state.ValidateForConfirm();
        Assert.False(missingType.IsValid);
        Assert.Equal(AssetHeaderValidationFailure.MissingAssetType, missingType.Failure);
        Assert.Equal("Asset type required", missingType.Title);

        // 2. Invalid custom type code
        Assert.True(state.SelectAssetTypeOption(AssetHeaderState.CustomOptionLabel));
        state.SetCustomTypeCode("SIMP");
        AssetHeaderValidationResult invalidCustom = state.ValidateForConfirm();
        Assert.False(invalidCustom.IsValid);
        Assert.Equal(AssetHeaderValidationFailure.InvalidCustomTypeCode, invalidCustom.Failure);
        Assert.Equal("Invalid custom type", invalidCustom.Title);

        // 3. Invalid Asset ID
        state.SetCustomTypeCode("WXYZ");
        Assert.False(state.UpdateAssetIDText("not-hex"));
        AssetHeaderValidationResult invalidId = state.ValidateForConfirm();
        Assert.False(invalidId.IsValid);
        Assert.Equal(AssetHeaderValidationFailure.InvalidAssetID, invalidId.Failure);
        Assert.Equal("Invalid Asset ID", invalidId.Title);
        Assert.False(state.HasValidAssetID);

        // 4. Invalid Checksum
        Assert.True(state.UpdateAssetIDText("0xCAFEBABE"));
        Assert.False(state.UpdateChecksumText("0x100000000"));
        AssetHeaderValidationResult invalidChecksum = state.ValidateForConfirm();
        Assert.False(invalidChecksum.IsValid);
        Assert.Equal(AssetHeaderValidationFailure.InvalidChecksum, invalidChecksum.Failure);
        Assert.Equal("Invalid Checksum", invalidChecksum.Title);
        Assert.False(state.HasValidChecksum);

        // 5. Success
        Assert.True(state.UpdateChecksumText("0x80000000"));
        AssetHeaderValidationResult valid = state.ValidateForConfirm();
        Assert.True(valid.IsValid);
        Assert.Equal(AssetHeaderValidationFailure.None, valid.Failure);
        Assert.Equal(0xCAFEBABEu, state.AssetID);
        Assert.Equal(int.MinValue, state.Checksum);
    }

    [Fact]
    public void AssetHeaderState_PreservesUpperFlagsAndBuildsAssetRecord()
    {
        const AssetFlags upperBit = (AssetFlags)0x80000000u;
        const AssetFlags extraBit = (AssetFlags)0x00010010u;

        var existing = new AssetRecord
        {
            AssetID = 0x01020304u,
            AssetKind = new AssetKind(AssetType.BSP),
            Flags = upperBit | extraBit | AssetFlags.SourceFile | AssetFlags.ReadTransform,
            AssetName = "level_bsp",
            AssetFileName = "level.bsp",
            Checksum = 0x12345678,
            Data = [1, 2, 3, 4],
            Game = GameVersion.N100F,
            Platform = Platform.GameCube,
        };

        var state = new AssetHeaderState(existing, GameVersion.N100F, Platform.GameCube);
        Assert.Equal(upperBit | extraBit, state.PreservedNonCheckboxFlags);
        Assert.True(state.SourceFile);
        Assert.False(state.SourceVirtual);
        Assert.True(state.ReadTransform);
        Assert.False(state.WriteTransform);

        // Toggle checkboxes and verify preserved upper/extra bits survive in BuildAssetRecord().
        state.SetCheckboxFlags(sourceFile: false, sourceVirtual: true, readTransform: false, writeTransform: true);
        state.SetAssetFileName("updated.bsp");
        Assert.True(state.UpdateChecksumText("0xFFFFFFFF"));

        AssetRecord built = state.BuildAssetRecord();
        Assert.Equal(0x01020304u, built.AssetID);
        Assert.Equal(new AssetKind(AssetType.BSP), built.AssetKind);
        Assert.Equal(upperBit | extraBit | AssetFlags.SourceVirtual | AssetFlags.WriteTransform, built.Flags);
        Assert.Equal("level_bsp", built.AssetName);
        Assert.Equal("updated.bsp", built.AssetFileName);
        Assert.Equal(-1, built.Checksum);
        Assert.Null(built.CustomAssetTypeCode);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, built.Data);
        Assert.Equal(GameVersion.N100F, built.Game);
        Assert.Equal(Platform.GameCube, built.Platform);
    }

    [Fact]
    public void AssetHeaderState_BuildAssetRecord_ResolvesCustomAssetTypeAndCode()
    {
        var state = new AssetHeaderState(GameVersion.BFBB, Platform.PlayStation2);
        byte[] raw = [0xDE, 0xAD];
        state.ApplyImportedRawData("custom_entry.dat", raw);
        Assert.True(state.SelectAssetTypeOption(AssetHeaderState.CustomOptionLabel));
        Assert.True(state.ShowUnknownFlagsNote);

        state.SetCustomTypeCode("Q123");
        state.SetAssetFileName("custom.file");
        state.SetCheckboxFlags(sourceFile: true, sourceVirtual: false, readTransform: false, writeTransform: false);

        AssetHeaderValidationResult validation = state.ValidateForConfirm();
        Assert.True(validation.IsValid);
        Assert.True(state.CanConfirm);

        AssetRecord built = state.BuildAssetRecord();
        Assert.Equal(new AssetKind(EvilHopExtensions.AssetTypeFromCode("Q123")), built.AssetKind);
        Assert.Equal("Q123", built.CustomAssetTypeCode);
        Assert.Equal(AssetFlags.SourceFile, built.Flags);
        Assert.Equal("custom_entry.dat", built.AssetName);
        Assert.Equal("custom.file", built.AssetFileName);
        Assert.Same(raw, built.Data);
        Assert.Equal(GameVersion.BFBB, built.Game);
        Assert.Equal(Platform.PlayStation2, built.Platform);
    }

    [Fact]
    public void AssetHeaderState_SelectAssetTypeOption_ComputesN100FGameCubeFlags()
    {
        var state = new AssetHeaderState(GameVersion.N100F, Platform.GameCube);
        AssetTypeContainer bspOption = state.AssetTypeOptions
            .OfType<AssetTypeContainer>()
            .First(c => c.assetType?.AssetType == AssetType.BSP);

        Assert.True(state.SelectAssetTypeOption(bspOption));
        Assert.False(state.IsCustomType);
        Assert.False(state.ShowUnknownFlagsNote);

        AssetFlags expectedFlags = AssetService.AssetFlagsFromAssetType(new AssetKind(AssetType.BSP), GameVersion.N100F, Platform.GameCube);
        Assert.Equal(expectedFlags, state.CurrentFlags);
        Assert.Equal((AssetFlags)0x80000000u, state.PreservedNonCheckboxFlags);
    }
}
