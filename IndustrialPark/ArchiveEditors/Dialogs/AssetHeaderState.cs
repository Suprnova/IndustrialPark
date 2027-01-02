using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public enum AssetHeaderValidationFailure
{
    None = 0,
    MissingAssetType,
    InvalidCustomTypeCode,
    InvalidAssetID,
    InvalidChecksum,
}

public readonly record struct AssetHeaderValidationResult(
    bool IsValid,
    AssetHeaderValidationFailure Failure,
    string Title,
    string Message)
{
    public static AssetHeaderValidationResult Success =>
        new(true, AssetHeaderValidationFailure.None, null, null);
}

public sealed class AssetHeaderState
{
    public const string CustomOptionLabel = "Custom";
    public const AssetFlags CheckboxFlagsMask =
        AssetFlags.SourceFile | AssetFlags.SourceVirtual | AssetFlags.ReadTransform | AssetFlags.WriteTransform;

    private readonly List<object> assetTypeOptions;

    public GameVersion Game { get; }
    public Platform Platform { get; }
    public bool IsEditMode { get; }
    public IReadOnlyList<object> AssetTypeOptions => assetTypeOptions;
    public int InitialSelectedAssetTypeIndex { get; }

    public uint AssetID { get; private set; }
    public string AssetIDText { get; private set; } = "";
    public AssetKind AssetKind { get; private set; }
    public string AssetName { get; private set; } = "";
    public string AssetFileName { get; private set; } = "";
    public int Checksum { get; private set; }
    public string ChecksumText { get; private set; } = "0x00000000";
    public byte[] Data { get; private set; } = [];

    public string OriginalCustomCode { get; }
    public string CustomTypeCode { get; private set; } = "";
    public bool IsCustomType { get; private set; }

    public bool HasRawData { get; private set; }
    public bool HasSelectedAssetType { get; private set; }
    public bool HasValidAssetID { get; private set; }
    public bool HasValidChecksum { get; private set; } = true;

    public AssetFlags PreservedNonCheckboxFlags { get; private set; } = AssetFlags.None;
    public bool SourceFile { get; private set; }
    public bool SourceVirtual { get; private set; }
    public bool ReadTransform { get; private set; }
    public bool WriteTransform { get; private set; }
    public bool ShowUnknownFlagsNote { get; private set; }

    public AssetFlags CurrentFlags =>
        CombineFlags(SourceFile, SourceVirtual, ReadTransform, WriteTransform, PreservedNonCheckboxFlags);

    public bool CanConfirm =>
        CanConfirmSelection(HasRawData, HasSelectedAssetType, AssetKind, IsCustomType, HasValidAssetID, HasValidChecksum);

    public AssetHeaderState(GameVersion game, Platform platform)
    {
        Game = game;
        Platform = platform;
        IsEditMode = false;
        assetTypeOptions = BuildSelectableAssetTypeOptions(null, out int selectedIndex);
        InitialSelectedAssetTypeIndex = selectedIndex;
        OriginalCustomCode = null;
        CustomTypeCode = "";
        HasRawData = false;
        HasSelectedAssetType = false;
        HasValidAssetID = false;
        HasValidChecksum = true;
    }

    public AssetHeaderState(AssetRecord record, GameVersion game, Platform platform)
    {
        ArgumentNullException.ThrowIfNull(record);

        Game = game;
        Platform = platform;
        IsEditMode = true;
        assetTypeOptions = BuildSelectableAssetTypeOptions(record, out int selectedIndex);
        InitialSelectedAssetTypeIndex = selectedIndex;

        HasRawData = true;
        HasSelectedAssetType = true;
        HasValidAssetID = true;
        HasValidChecksum = true;

        AssetID = record.AssetID;
        AssetIDText = FormatHexUInt32(record.AssetID);
        AssetKind = record.AssetKind;
        AssetName = record.AssetName ?? "";
        AssetFileName = record.AssetFileName ?? "";
        Checksum = record.Checksum;
        ChecksumText = FormatHexInt32(record.Checksum);
        Data = record.Data ?? [];

        ApplyFlags(record.Flags);

        IsCustomType = IsCustomAssetKind(record.AssetKind);
        OriginalCustomCode = record.CustomAssetTypeCode ?? (IsCustomType ? record.AssetType.GetCode().TrimEnd(' ') : null);
        CustomTypeCode = OriginalCustomCode ?? "";
    }

    public static List<object> BuildSelectableAssetTypeOptions(AssetRecord record, out int selectedIndex)
    {
        var options = new List<object>();

        if (record == null)
        {
            foreach (AssetType assetType in Enum.GetValues<AssetType>().OrderBy(f => f.ToString()))
                options.Add(new AssetTypeContainer(assetType));
            options.Add(CustomOptionLabel);
            selectedIndex = -1;
            return options;
        }

        if (record.AssetType == AssetType.Texture || record.AssetType == AssetType.StreamingTexture)
        {
            options.Add(new AssetTypeContainer(AssetType.Texture));
            options.Add(new AssetTypeContainer(AssetType.StreamingTexture));
            selectedIndex = record.AssetType == AssetType.Texture ? 0 : 1;
        }
        else if (record.AssetType == AssetType.SimpleObject || record.AssetType == EvilHopExtensions.AssetTypeTrack)
        {
            options.Add(new AssetTypeContainer(AssetType.SimpleObject));
            options.Add(new AssetTypeContainer(EvilHopExtensions.AssetTypeTrack));
            selectedIndex = record.AssetType == AssetType.SimpleObject ? 0 : 1;
        }
        else
        {
            options.Add(new AssetTypeContainer(record.AssetKind));
            selectedIndex = 0;
        }

        return options;
    }

    public static bool IsCustomAssetKind(AssetKind assetKind) =>
        !assetKind.IsDynamic && !assetKind.IsJspInfo && !assetKind.AssetType.IsKnownAssetType();

    public static string SanitizeAssetName(string rawName) =>
        (rawName ?? "").Replace(";", "_");

    public static uint DeriveAssetID(string assetName) =>
        BKDRHash.Calculate(assetName ?? "");

    public static string FormatHexUInt32(uint value) =>
        "0x" + value.ToString("X8");

    public static string FormatHexInt32(int value) =>
        "0x" + value.ToString("X8");

    public static AssetFlags ExtractPreservedFlags(AssetFlags flags) =>
        flags & ~CheckboxFlagsMask;

    public static AssetFlags CombineFlags(
        bool sourceFile,
        bool sourceVirtual,
        bool readTransform,
        bool writeTransform,
        AssetFlags preservedNonCheckboxFlags)
    {
        AssetFlags checkboxFlags =
            (sourceFile ? AssetFlags.SourceFile : AssetFlags.None) |
            (sourceVirtual ? AssetFlags.SourceVirtual : AssetFlags.None) |
            (readTransform ? AssetFlags.ReadTransform : AssetFlags.None) |
            (writeTransform ? AssetFlags.WriteTransform : AssetFlags.None);
        return (preservedNonCheckboxFlags & ~CheckboxFlagsMask) | checkboxFlags;
    }

    public static bool HasValidAssetTypeSelection(bool hasSelectedAssetType, AssetKind assetKind, bool isCustomType) =>
        hasSelectedAssetType && (isCustomType || assetKind.AssetType != default);

    public static bool CanConfirmSelection(
        bool hasRawData,
        bool hasSelectedAssetType,
        AssetKind assetKind,
        bool isCustomType,
        bool hasValidAssetID = true,
        bool hasValidChecksum = true) =>
        hasRawData &&
        HasValidAssetTypeSelection(hasSelectedAssetType, assetKind, isCustomType) &&
        hasValidAssetID &&
        hasValidChecksum;

    public bool SelectAssetTypeOption(object selectedItem)
    {
        if (assetTypeOptions.Count < 2)
            return false;

        if (selectedItem is AssetTypeContainer container && container.assetType.HasValue)
        {
            AssetKind = container.assetType.Value;
            HasSelectedAssetType = true;
            IsCustomType = IsCustomAssetKind(AssetKind);
        }
        else if (Equals(selectedItem, CustomOptionLabel))
        {
            AssetKind = default;
            HasSelectedAssetType = true;
            IsCustomType = true;
        }
        else
        {
            AssetKind = default;
            HasSelectedAssetType = false;
            IsCustomType = false;
        }

        AssetFlags flags = !HasSelectedAssetType || IsCustomType
            ? AssetFlags.None
            : AssetService.AssetFlagsFromAssetType(AssetKind, Game, Platform);

        ApplyFlags(flags);
        ShowUnknownFlagsNote = flags == AssetFlags.None;
        return true;
    }

    public string SetAssetName(string rawName)
    {
        string sanitized = SanitizeAssetName(rawName);
        AssetName = sanitized;
        AssetID = DeriveAssetID(sanitized);
        AssetIDText = FormatHexUInt32(AssetID);
        HasValidAssetID = true;
        return sanitized;
    }

    public void SetAssetFileName(string fileName) =>
        AssetFileName = fileName ?? "";

    public void SetCustomTypeCode(string code) =>
        CustomTypeCode = code ?? "";

    public void SetCheckboxFlags(bool sourceFile, bool sourceVirtual, bool readTransform, bool writeTransform)
    {
        SourceFile = sourceFile;
        SourceVirtual = sourceVirtual;
        ReadTransform = readTransform;
        WriteTransform = writeTransform;
    }

    public bool UpdateAssetIDText(string text)
    {
        AssetIDText = text ?? "";
        if (AssetTypeCodeValidator.TryParseHexUInt32(AssetIDText, out uint parsedAssetID))
        {
            AssetID = parsedAssetID;
            HasValidAssetID = true;
            return true;
        }

        HasValidAssetID = false;
        return false;
    }

    public bool UpdateChecksumText(string text)
    {
        ChecksumText = text ?? "";
        if (AssetTypeCodeValidator.TryParseHexInt32(ChecksumText, out int parsedChecksum))
        {
            Checksum = parsedChecksum;
            HasValidChecksum = true;
            return true;
        }

        HasValidChecksum = false;
        return false;
    }

    public void ApplyImportedRawData(string filePath, byte[] rawData)
    {
        Data = rawData ?? [];
        HasRawData = true;
        SetAssetName(Path.GetFileName(filePath) ?? "");
    }

    public AssetHeaderValidationResult ValidateForConfirm()
    {
        if (!HasValidAssetTypeSelection(HasSelectedAssetType, AssetKind, IsCustomType))
        {
            return new AssetHeaderValidationResult(
                IsValid: false,
                Failure: AssetHeaderValidationFailure.MissingAssetType,
                Title: "Asset type required",
                Message: "Select a valid asset type before confirming.");
        }

        if (IsCustomType && !AssetTypeCodeValidator.IsValidCustomTypeCode(CustomTypeCode, OriginalCustomCode))
        {
            return new AssetHeaderValidationResult(
                IsValid: false,
                Failure: AssetHeaderValidationFailure.InvalidCustomTypeCode,
                Title: "Invalid custom type",
                Message: "Enter an unrecognized asset type code of 1 to 4 printable single-byte characters.");
        }

        if (!UpdateAssetIDText(AssetIDText))
        {
            return new AssetHeaderValidationResult(
                IsValid: false,
                Failure: AssetHeaderValidationFailure.InvalidAssetID,
                Title: "Invalid Asset ID",
                Message: "Enter a valid 32-bit hexadecimal Asset ID before confirming.");
        }

        if (!UpdateChecksumText(ChecksumText))
        {
            return new AssetHeaderValidationResult(
                IsValid: false,
                Failure: AssetHeaderValidationFailure.InvalidChecksum,
                Title: "Invalid Checksum",
                Message: "Enter a valid 32-bit hexadecimal Checksum before confirming.");
        }

        return AssetHeaderValidationResult.Success;
    }

    public AssetRecord BuildAssetRecord()
    {
        AssetKind resolvedKind = IsCustomType
            ? new AssetKind(EvilHopExtensions.AssetTypeFromCode(CustomTypeCode))
            : AssetKind;

        return new AssetRecord
        {
            AssetID = AssetID,
            AssetKind = resolvedKind,
            Flags = CurrentFlags,
            AssetName = AssetName,
            AssetFileName = AssetFileName,
            Checksum = Checksum,
            CustomAssetTypeCode = IsCustomType ? CustomTypeCode : null,
            Data = Data,
            Game = Game,
            Platform = Platform,
        };
    }

    private void ApplyFlags(AssetFlags flags)
    {
        PreservedNonCheckboxFlags = ExtractPreservedFlags(flags);
        SourceFile = (flags & AssetFlags.SourceFile) != 0;
        SourceVirtual = (flags & AssetFlags.SourceVirtual) != 0;
        ReadTransform = (flags & AssetFlags.ReadTransform) != 0;
        WriteTransform = (flags & AssetFlags.WriteTransform) != 0;
    }
}
