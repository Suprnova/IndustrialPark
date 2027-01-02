using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow.Other
{
    internal static class UserTemplateClipboardParser
    {
        private const int MaxTemplateFileNameLength = 200;

        internal static string SanitizeTemplateFileName(string name) =>
            ExportPathSanitizer.SanitizeFileName(name, fallbackName: string.Empty, maxLength: MaxTemplateFileNameLength);

        internal static string BuildTemplateFileName(IEnumerable<AssetClipboard> clipboard)
        {
            if (clipboard == null)
                return string.Empty;

            var parts = new List<string>();
            foreach (var asset in clipboard)
            {
                if (asset?.AHDR == null)
                    continue;
                parts.Add($"[{asset.AHDR.assetType}][{asset.AHDR.assetName}]");
            }

            if (parts.Count == 0)
                return string.Empty;

            string sanitized = SanitizeTemplateFileName(string.Concat(parts));
            return string.IsNullOrEmpty(sanitized) ? "Template" : sanitized;
        }

        private static readonly JsonReaderOptions ClipboardJsonReaderOptions = new()
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        private static bool IsAhdrPropertyName(ref Utf8JsonReader reader)
        {
            if (!reader.ValueIsEscaped)
            {
                ReadOnlySpan<byte> span = reader.ValueSpan;
                return span.Length == 4
                    && (span[0] | 0x20) == 'a'
                    && (span[1] | 0x20) == 'h'
                    && (span[2] | 0x20) == 'd'
                    && (span[3] | 0x20) == 'r';
            }

            return string.Equals(reader.GetString(), "AHDR", StringComparison.OrdinalIgnoreCase);
        }

        private static AssetType ParseClipboardAssetTypeToken(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return default;

            if (reader.TokenType == JsonTokenType.String)
            {
                string s = reader.GetString();
                if (!string.IsNullOrEmpty(s))
                {
                    if (LegacyAssetNameTable.TryParse(s, out var kind))
                        return kind.AssetType;
                    if (s.Length <= 4)
                        return EvilHopExtensions.AssetTypeFromCode(s);
                }

                return default;
            }

            if (reader.TokenType == JsonTokenType.Number)
            {
                if (reader.TryGetInt64(out long raw))
                {
                    if (raw >= 0x20202020L && raw <= uint.MaxValue)
                        return (AssetType)(uint)raw;
                    if (raw >= int.MinValue && raw <= int.MaxValue &&
                        LegacyAssetNameTable.TryParseLegacyAssetTypeOrdinal((int)raw, out var legacyKind))
                        return legacyKind.AssetType;
                }

                return default;
            }

            reader.Skip();
            return default;
        }

        private static bool TryReadAhdrHeaderFields(
            ref Utf8JsonReader reader,
            out AssetType assetType,
            out string assetName,
            out string errorMessage)
        {
            assetType = default;
            assetName = null;
            errorMessage = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return true;

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected token while reading AHDR object. Are you sure you have assets copied?";
                    return false;
                }

                bool isAssetType = reader.ValueTextEquals("assetType"u8);
                bool isAssetName = !isAssetType && reader.ValueTextEquals("assetName"u8);

                if (!reader.Read())
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end while reading AHDR object. Are you sure you have assets copied?";
                    return false;
                }

                if (isAssetType)
                {
                    assetType = ParseClipboardAssetTypeToken(ref reader);
                }
                else if (isAssetName)
                {
                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        assetName = null;
                    }
                    else if (reader.TokenType == JsonTokenType.String)
                    {
                        assetName = reader.GetString();
                    }
                    else if (reader.TokenType == JsonTokenType.StartObject || reader.TokenType == JsonTokenType.StartArray)
                    {
                        errorMessage = "Error pasting objects from clipboard: Invalid assetName in AHDR object. Are you sure you have assets copied?";
                        return false;
                    }
                    else if (reader.TokenType == JsonTokenType.True)
                    {
                        assetName = bool.TrueString;
                    }
                    else if (reader.TokenType == JsonTokenType.False)
                    {
                        assetName = bool.FalseString;
                    }
                    else if (reader.TokenType == JsonTokenType.Number)
                    {
                        assetName = Encoding.UTF8.GetString(reader.ValueSpan);
                    }
                    else
                    {
                        assetName = null;
                    }
                }
                else
                {
                    reader.Skip();
                }
            }

            errorMessage = "Error pasting objects from clipboard: Unexpected end while reading AHDR object. Are you sure you have assets copied?";
            return false;
        }

        private static bool TryReadAssetClipboardElement(
            ref Utf8JsonReader reader,
            out bool hasAhdr,
            out AssetType assetType,
            out string assetName,
            out string errorMessage)
        {
            hasAhdr = false;
            assetType = default;
            assetName = null;
            errorMessage = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                    return true;

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected token while reading asset object. Are you sure you have assets copied?";
                    return false;
                }

                bool isAhdr = IsAhdrPropertyName(ref reader);

                if (!reader.Read())
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end while reading asset object. Are you sure you have assets copied?";
                    return false;
                }

                if (isAhdr)
                {
                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        hasAhdr = false;
                        continue;
                    }

                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        errorMessage = "Error pasting objects from clipboard: Expected AHDR object in clipboard JSON. Are you sure you have assets copied?";
                        return false;
                    }

                    if (!TryReadAhdrHeaderFields(ref reader, out assetType, out assetName, out errorMessage))
                        return false;

                    hasAhdr = true;
                }
                else
                {
                    reader.Skip();
                }
            }

            errorMessage = "Error pasting objects from clipboard: Unexpected end while reading asset object. Are you sure you have assets copied?";
            return false;
        }

        internal static bool TryExtractTemplateFileNameFromJson(string json, out string templateName, out string errorMessage)
        {
            templateName = string.Empty;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                return false;
            }

            int utf8ByteCount = Encoding.UTF8.GetByteCount(json);
            byte[] rentedBuffer = ArrayPool<byte>.Shared.Rent(utf8ByteCount);
            try
            {
                int writtenBytes = Encoding.UTF8.GetBytes(json, rentedBuffer);
                var reader = new Utf8JsonReader(rentedBuffer.AsSpan(0, writtenBytes), ClipboardJsonReaderOptions);

                if (!reader.Read())
                {
                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                if (reader.TokenType == JsonTokenType.Null)
                {
                    if (reader.Read())
                    {
                        errorMessage = "Error pasting objects from clipboard: Additional text encountered after finished reading JSON content. Are you sure you have assets copied?";
                        return false;
                    }

                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                if (reader.TokenType != JsonTokenType.StartArray)
                {
                    errorMessage = "Error pasting objects from clipboard: Clipboard JSON must be a JSON array. Are you sure you have assets copied?";
                    return false;
                }

                var nameBuilder = new StringBuilder();
                int validAssetCount = 0;

                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                        break;

                    if (reader.TokenType == JsonTokenType.Null)
                        continue;

                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        errorMessage = "Error pasting objects from clipboard: Expected asset object in clipboard JSON array. Are you sure you have assets copied?";
                        return false;
                    }

                    if (!TryReadAssetClipboardElement(ref reader, out bool hasAhdr, out AssetType assetType, out string assetName, out errorMessage))
                        return false;

                    if (hasAhdr)
                    {
                        validAssetCount++;
                        nameBuilder.Append('[').Append(assetType).Append("][").Append(assetName).Append(']');
                    }
                }

                if (reader.TokenType != JsonTokenType.EndArray)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end when reading JSON array. Are you sure you have assets copied?";
                    return false;
                }

                if (reader.Read())
                {
                    errorMessage = "Error pasting objects from clipboard: Additional text encountered after finished reading JSON content. Are you sure you have assets copied?";
                    return false;
                }

                if (validAssetCount == 0)
                {
                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                string sanitized = SanitizeTemplateFileName(nameBuilder.ToString());
                templateName = string.IsNullOrEmpty(sanitized) ? "Template" : sanitized;
                return true;
            }
            catch (JsonException ex)
            {
                errorMessage = "Error pasting objects from clipboard: " + ex.Message + ". Are you sure you have assets copied?";
                return false;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rentedBuffer);
            }
        }
    }
}
