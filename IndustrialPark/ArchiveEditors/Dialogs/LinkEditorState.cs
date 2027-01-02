using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace IndustrialPark.ArchiveEditors.Dialogs;

public readonly record struct LinkParameterEditResult(
    bool Succeeded,
    bool IsHexMode,
    AssetID ParsedAssetId,
    float ParsedFloat);

public readonly record struct LinkSourceCheckOrFlagsEditResult(
    bool Succeeded,
    bool UpdatedSourceCheckReference,
    AssetID ParsedAssetId,
    int ParsedFlags);

public readonly record struct LinkReorderResult(
    bool Changed,
    int NewSelectedIndex);

public enum LinkEditorField
{
    Time,
    TargetAsset,
    ArgumentAsset,
    SourceCheckOrFlags,
    Parameter1,
    Parameter2,
    Parameter3,
    Parameter4,
}

public sealed class LinkEditorState
{
    public const int ParameterCount = 4;

    private readonly List<Link> links;
    private readonly SortedSet<LinkEditorField> invalidFields = [];

    public LinkEditorState(IEnumerable<Link> initialLinks = null)
    {
        links = initialLinks != null ? [.. initialLinks] : [];
    }

    public IList<Link> Links => links;

    public int Count => links.Count;

    public bool HasInvalidFields => invalidFields.Count > 0;

    public bool CanConfirm => !HasInvalidFields;

    public static LinkEditorField GetParameterField(int parameterIndex) => parameterIndex switch
    {
        0 => LinkEditorField.Parameter1,
        1 => LinkEditorField.Parameter2,
        2 => LinkEditorField.Parameter3,
        3 => LinkEditorField.Parameter4,
        _ => throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3."),
    };

    public bool IsFieldInvalid(LinkEditorField field) => invalidFields.Contains(field);

    public void SetFieldValidity(LinkEditorField field, bool isValid)
    {
        if (isValid)
            invalidFields.Remove(field);
        else
            invalidFields.Add(field);
    }

    public void MarkFieldInvalid(LinkEditorField field) => invalidFields.Add(field);

    public void MarkFieldValid(LinkEditorField field) => invalidFields.Remove(field);

    public bool TryGetFirstInvalidField(out LinkEditorField field)
    {
        if (invalidFields.Count > 0)
        {
            field = invalidFields.Min;
            return true;
        }

        field = default;
        return false;
    }

    public void ClearFieldErrors() => invalidFields.Clear();

    public void ClearParameterErrors()
    {
        invalidFields.Remove(LinkEditorField.Parameter1);
        invalidFields.Remove(LinkEditorField.Parameter2);
        invalidFields.Remove(LinkEditorField.Parameter3);
        invalidFields.Remove(LinkEditorField.Parameter4);
    }

    public static AssetID GetParameterAssetId(Link link, int parameterIndex)
    {
        ArgumentNullException.ThrowIfNull(link);
        return parameterIndex switch
        {
            0 => link.Parameter1,
            1 => link.Parameter2,
            2 => link.Parameter3,
            3 => link.Parameter4,
            _ => throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3."),
        };
    }

    public static void SetParameterAssetId(Link link, int parameterIndex, AssetID value)
    {
        ArgumentNullException.ThrowIfNull(link);
        switch (parameterIndex)
        {
            case 0: link.Parameter1 = value; break;
            case 1: link.Parameter2 = value; break;
            case 2: link.Parameter3 = value; break;
            case 3: link.Parameter4 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3.");
        }
    }

    public static float GetParameterFloat(Link link, int parameterIndex)
    {
        ArgumentNullException.ThrowIfNull(link);
        return parameterIndex switch
        {
            0 => link.FloatParameter1,
            1 => link.FloatParameter2,
            2 => link.FloatParameter3,
            3 => link.FloatParameter4,
            _ => throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3."),
        };
    }

    public static void SetParameterFloat(Link link, int parameterIndex, float value)
    {
        ArgumentNullException.ThrowIfNull(link);
        switch (parameterIndex)
        {
            case 0: link.FloatParameter1 = value; break;
            case 1: link.FloatParameter2 = value; break;
            case 2: link.FloatParameter3 = value; break;
            case 3: link.FloatParameter4 = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3.");
        }
    }

    public static string FormatParameterText(
        Link link,
        int parameterIndex,
        bool isHexMode,
        Func<AssetID, string> formatAssetId = null)
    {
        ArgumentNullException.ThrowIfNull(link);

        if (isHexMode)
        {
            AssetID id = GetParameterAssetId(link, parameterIndex);
            return formatAssetId != null ? formatAssetId(id) : HexUIntTypeConverter.StringFromAssetID(id);
        }

        return GetParameterFloat(link, parameterIndex).ToString("0.0000", CultureInfo.InvariantCulture);
    }

    private static bool IsEnteredAsAssetName(string text)
    {
        if (HexUIntTypeConverter.Legacy || string.IsNullOrWhiteSpace(text))
            return false;

        return !text.Trim().StartsWith("0x", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKnownAssetDefault(AssetID assetId)
    {
        var archiveContext = AssetServices.ArchiveContext;
        if (archiveContext == null)
            return false;

        uint id = (uint)assetId;
        return archiveContext.ContainsAssetInOpenArchives(id) || archiveContext.AssetExists(id);
    }

    public LinkParameterEditResult ApplyParameterText(
        int parameterIndex,
        string text,
        bool isHexMode,
        IEnumerable<int> selectedIndices,
        Func<string, AssetID> parseAssetId = null,
        Func<string, float> parseFloat = null,
        Func<AssetID, bool> isKnownAsset = null)
    {
        if (parameterIndex < 0 || parameterIndex >= ParameterCount)
            throw new ArgumentOutOfRangeException(nameof(parameterIndex), parameterIndex, "Parameter index must be between 0 and 3.");

        LinkEditorField parameterField = GetParameterField(parameterIndex);
        IReadOnlyList<int> validIndices = GetSortedSelectionIndices(selectedIndices);

        try
        {
            if (isHexMode)
            {
                AssetID value = parseAssetId != null
                    ? parseAssetId(text)
                    : LinkEditor.ParseAssetID(text);

                bool recordAssetId = (uint)value != 0 &&
                    (IsEnteredAsAssetName(text) || (isKnownAsset != null ? isKnownAsset(value) : IsKnownAssetDefault(value)));

                foreach (int index in validIndices)
                {
                    Link link = links[index];
                    SetParameterAssetId(link, parameterIndex, value);
                    if (recordAssetId && link.GetParameterKind(parameterIndex) == LinkParameterKind.Unknown)
                        link.SetParameterKind(parameterIndex, LinkParameterKind.AssetId);
                }

                SetFieldValidity(parameterField, true);
                return new LinkParameterEditResult(Succeeded: true, IsHexMode: true, ParsedAssetId: value, ParsedFloat: 0f);
            }
            else
            {
                float value = parseFloat != null
                    ? parseFloat(text)
                    : LinkEditor.ParseLinkFloatParameter(text);

                foreach (int index in validIndices)
                {
                    Link link = links[index];
                    SetParameterFloat(link, parameterIndex, value);
                    if (link.GetParameterKind(parameterIndex) == LinkParameterKind.Unknown)
                        link.SetParameterKind(parameterIndex, LinkParameterKind.Float);
                }

                SetFieldValidity(parameterField, true);
                return new LinkParameterEditResult(Succeeded: true, IsHexMode: false, ParsedAssetId: default, ParsedFloat: value);
            }
        }
        catch
        {
            SetFieldValidity(parameterField, false);
            return new LinkParameterEditResult(Succeeded: false, IsHexMode: isHexMode, ParsedAssetId: default, ParsedFloat: 0f);
        }
    }

    public LinkSourceCheckOrFlagsEditResult ApplySourceCheckOrFlagsText(
        string text,
        LinkType linkType,
        IEnumerable<int> selectedIndices,
        Func<string, int> parseFlags = null,
        Func<string, AssetID> parseAssetId = null)
    {
        IReadOnlyList<int> validIndices = GetSortedSelectionIndices(selectedIndices);

        try
        {
            if (linkType == LinkType.Progress)
            {
                int flags = parseFlags != null
                    ? parseFlags(text)
                    : LinkEditor.ParseLinkFlags(text);

                foreach (int index in validIndices)
                    links[index].Flags = flags;

                SetFieldValidity(LinkEditorField.SourceCheckOrFlags, true);
                return new LinkSourceCheckOrFlagsEditResult(
                    Succeeded: true,
                    UpdatedSourceCheckReference: false,
                    ParsedAssetId: default,
                    ParsedFlags: flags);
            }

            if (linkType == LinkType.Normal)
            {
                AssetID sourceCheckAsset = parseAssetId != null
                    ? parseAssetId(text)
                    : LinkEditor.ParseAssetID(text);

                foreach (int index in validIndices)
                    links[index].SourceCheckAsset = sourceCheckAsset;

                SetFieldValidity(LinkEditorField.SourceCheckOrFlags, true);
                return new LinkSourceCheckOrFlagsEditResult(
                    Succeeded: true,
                    UpdatedSourceCheckReference: true,
                    ParsedAssetId: sourceCheckAsset,
                    ParsedFlags: 0);
            }

            SetFieldValidity(LinkEditorField.SourceCheckOrFlags, true);
            return new LinkSourceCheckOrFlagsEditResult(
                Succeeded: true,
                UpdatedSourceCheckReference: false,
                ParsedAssetId: default,
                ParsedFlags: 0);
        }
        catch
        {
            SetFieldValidity(LinkEditorField.SourceCheckOrFlags, false);
            return new LinkSourceCheckOrFlagsEditResult(
                Succeeded: false,
                UpdatedSourceCheckReference: false,
                ParsedAssetId: default,
                ParsedFlags: 0);
        }
    }

    public LinkReorderResult MoveUp(IReadOnlyList<int> selectedIndices)
    {
        if (selectedIndices == null || selectedIndices.Count != 1)
            return new LinkReorderResult(Changed: false, NewSelectedIndex: -1);

        int prevIndex = selectedIndices[0];
        if (prevIndex < 0 || prevIndex >= links.Count)
            return new LinkReorderResult(Changed: false, NewSelectedIndex: -1);

        bool moved = false;
        if (prevIndex > 0)
        {
            (links[prevIndex - 1], links[prevIndex]) = (links[prevIndex], links[prevIndex - 1]);
            moved = true;
        }

        return new LinkReorderResult(Changed: moved, NewSelectedIndex: Math.Max(prevIndex - 1, 0));
    }

    public LinkReorderResult MoveDown(IReadOnlyList<int> selectedIndices)
    {
        if (selectedIndices == null || selectedIndices.Count != 1)
            return new LinkReorderResult(Changed: false, NewSelectedIndex: -1);

        int prevIndex = selectedIndices[0];
        if (prevIndex < 0 || prevIndex >= links.Count)
            return new LinkReorderResult(Changed: false, NewSelectedIndex: -1);

        bool moved = false;
        if (prevIndex < links.Count - 1)
        {
            (links[prevIndex + 1], links[prevIndex]) = (links[prevIndex], links[prevIndex + 1]);
            moved = true;
        }

        return new LinkReorderResult(Changed: moved, NewSelectedIndex: Math.Min(prevIndex + 1, links.Count - 1));
    }

    public static int ClampEventIndex(int eventId, int itemCount)
    {
        if (itemCount <= 0 || eventId < 0 || eventId >= itemCount)
            return -1;

        return eventId;
    }

    public static decimal ClampTimeValue(float time, decimal minimum, decimal maximum)
    {
        if (minimum > maximum)
            throw new ArgumentException("Minimum cannot be greater than maximum.", nameof(minimum));

        if (!float.IsFinite(time))
            return Math.Clamp(0m, minimum, maximum);

        decimal value;
        try
        {
            value = (decimal)time;
        }
        catch (OverflowException)
        {
            return time > 0f ? maximum : minimum;
        }

        return Math.Clamp(value, minimum, maximum);
    }

    public bool ApplyEnabledState(bool enabled, IEnumerable<int> selectedIndices)
    {
        IReadOnlyList<int> validIndices = GetSortedSelectionIndices(selectedIndices);
        if (validIndices.Count == 0)
            return false;

        foreach (int index in validIndices)
            links[index].Enabled = enabled;

        return true;
    }

    public IReadOnlyList<int> GetSortedSelectionIndices(IEnumerable<int> selectedIndices)
    {
        if (selectedIndices == null)
            return [];

        var result = new List<int>();
        foreach (int index in selectedIndices)
        {
            if (index >= 0 && index < links.Count)
                result.Add(index);
        }

        result.Sort();
        return result;
    }
}
