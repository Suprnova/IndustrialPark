using System;
using System.Buffers.Binary;
using System.Globalization;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace IndustrialPark.Archives;

[JsonObject(MemberSerialization.Fields)]
public class AssetClipboard
{
    public Section_AHDR_Clipboard AHDR;
    public AssetID[] jspExtraInfo;
    public int? rwVersion;

    public AssetClipboard(AssetRecord record, AssetID[] jspExtraInfo, int? rwVersion, GameVersion? game = null)
    {
        this.AHDR = new Section_AHDR_Clipboard(record, game);
        this.jspExtraInfo = jspExtraInfo;
        this.rwVersion = rwVersion;
    }
}

/// <summary>
/// Serializes AssetType as its stable 4-letter type code string (e.g. "SIMP", "DYNA", "JSP ")
/// instead of an enum integer that can shift, while remaining backward-compatible with legacy
/// saved templates that stored integer HipHopFile.AssetType ordinals.
/// </summary>
internal sealed class ClipboardAssetTypeJsonConverter : JsonConverter<AssetType>
{
    public override void WriteJson(JsonWriter writer, AssetType value, JsonSerializer serializer) =>
        writer.WriteValue(value.GetCode());

    internal static AssetKind ParseAssetKindFromString(string s)
    {
        if (!string.IsNullOrEmpty(s))
        {
            if (LegacyAssetNameTable.TryParse(s, out var kind))
                return kind;
            if (s.Length <= 4)
                return new AssetKind(EvilHopExtensions.AssetTypeFromCode(s));
        }

        return default;
    }

    internal static AssetKind ParseAssetKindFromInt64(long raw)
    {
        if (raw >= 0x20202020L && raw <= uint.MaxValue)
            return new AssetKind((AssetType)(uint)raw);
        if (LegacyAssetNameTable.TryParseLegacyAssetTypeOrdinal((int)raw, out var legacyKind))
            return legacyKind;

        return default;
    }

    internal static AssetKind ReadAssetKind(JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonToken.Null:
                return default;
            case JsonToken.String:
                return ParseAssetKindFromString(reader.Value as string);
            case JsonToken.Integer:
                return ParseAssetKindFromInt64(reader.Value is long raw ? raw : Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture));
            default:
                reader.Skip();
                return default;
        }
    }

    internal static AssetKind ParseAssetKind(JToken token)
    {
        if (token is null || token.Type == JTokenType.Null)
            return default;

        if (token.Type == JTokenType.String)
            return ParseAssetKindFromString(token.Value<string>());

        if (token.Type == JTokenType.Integer)
            return ParseAssetKindFromInt64(token.Value<long>());

        return default;
    }

    public override AssetType ReadJson(JsonReader reader, Type objectType, AssetType existingValue, bool hasExistingValue, JsonSerializer serializer) =>
        ReadAssetKind(reader).AssetType;
}

/// <summary>
/// Serializes GameVersion? as an explicit string value ("N100F", "BFBB", "Incredibles", "TSSM", "ROTU", "Ratatouille")
/// instead of an enum integer that can shift, while remaining backward-compatible with legacy
/// saved templates that stored integer HipHopFile.Game ordinals.
/// </summary>
internal sealed class ClipboardGameVersionJsonConverter : JsonConverter<GameVersion?>
{
    public override void WriteJson(JsonWriter writer, GameVersion? value, JsonSerializer serializer)
    {
        if (value is null)
        {
            writer.WriteNull();
            return;
        }

        string text = value.Value switch
        {
            GameVersion.N100F => "N100F",
            GameVersion.BFBB => "BFBB",
            GameVersion.Incredibles => "Incredibles",
            GameVersion.TSSM => "TSSM",
            GameVersion.ROTU => "ROTU",
            GameVersion.Ratatouille => "Ratatouille",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported GameVersion."),
        };
        writer.WriteValue(text);
    }

    internal static GameVersion? ReadGameVersion(JsonReader reader)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        if (reader.TokenType == JsonToken.String)
        {
            return (reader.Value as string)?.Trim() switch
            {
                null or "" or "Unknown" => null,
                "N100F" or "Scooby" => GameVersion.N100F,
                "BFBB" => GameVersion.BFBB,
                "Incredibles" => GameVersion.Incredibles,
                "TSSM" => GameVersion.TSSM,
                "ROTU" => GameVersion.ROTU,
                "Ratatouille" or "RatProto" => GameVersion.Ratatouille,
                var other => throw new JsonSerializationException($"Unknown GameVersion in clipboard/template: '{other}'"),
            };
        }

        if (reader.TokenType == JsonToken.Integer)
        {
            long raw = reader.Value is long value ? value : Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture);
            return raw switch
            {
                0 => null,
                1 => GameVersion.N100F,
                2 => GameVersion.BFBB,
                3 => GameVersion.Incredibles,
                4 => GameVersion.ROTU,
                5 => GameVersion.Ratatouille,
                _ => throw new JsonSerializationException($"Unknown legacy Game ordinal in clipboard/template: {raw}"),
            };
        }

        throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing GameVersion.");
    }

    public override GameVersion? ReadJson(JsonReader reader, Type objectType, GameVersion? existingValue, bool hasExistingValue, JsonSerializer serializer) =>
        ReadGameVersion(reader);
}

/// <summary>
/// Serializes Platform? as an explicit string value ("GameCube", "Xbox", "PlayStation2")
/// instead of an enum integer that can shift, while remaining backward-compatible with legacy
/// saved templates that stored integer HipHopFile.Platform ordinals.
/// </summary>
internal sealed class ClipboardPlatformJsonConverter : JsonConverter<Platform?>
{
    public override void WriteJson(JsonWriter writer, Platform? value, JsonSerializer serializer)
    {
        if (value is null)
        {
            writer.WriteNull();
            return;
        }

        string text = value.Value switch
        {
            Platform.GameCube => "GameCube",
            Platform.Xbox => "Xbox",
            Platform.PlayStation2 => "PlayStation2",
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported Platform."),
        };
        writer.WriteValue(text);
    }

    internal static Platform? ReadPlatform(JsonReader reader)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        if (reader.TokenType == JsonToken.String)
        {
            return (reader.Value as string)?.Trim() switch
            {
                null or "" or "Unknown" => null,
                "GameCube" => Platform.GameCube,
                "Xbox" => Platform.Xbox,
                "PlayStation2" or "PS2" => Platform.PlayStation2,
                var other => throw new JsonSerializationException($"Unknown Platform in clipboard/template: '{other}'"),
            };
        }

        if (reader.TokenType == JsonToken.Integer)
        {
            long raw = reader.Value is long value ? value : Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture);
            return raw switch
            {
                0 => null,
                1 => Platform.PlayStation2,
                2 => Platform.GameCube,
                3 => Platform.Xbox,
                var other => throw new JsonSerializationException($"Unknown legacy Platform ordinal in clipboard/template: {other}"),
            };
        }

        throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing Platform.");
    }

    public override Platform? ReadJson(JsonReader reader, Type objectType, Platform? existingValue, bool hasExistingValue, JsonSerializer serializer) =>
        ReadPlatform(reader);
}

/// <summary>
/// Deserializes Section_AHDR_Clipboard while restoring isJspInfo from legacy
/// HipHopFile.AssetType.JSPInfo ordinals or "JSPInfo" names that predate the isJspInfo field,
/// and preserving backward-compatible reading of legacy AHDRFlags numeric and string values.
/// </summary>
internal sealed class SectionAhdrClipboardJsonConverter : JsonConverter<Section_AHDR_Clipboard>
{
    public override bool CanWrite => false;

    public override void WriteJson(JsonWriter writer, Section_AHDR_Clipboard value, JsonSerializer serializer) =>
        throw new NotSupportedException();

    internal static AssetFlags ParseAssetFlags(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return AssetFlags.None;

        ReadOnlySpan<char> remaining = raw.AsSpan().Trim();
        if (long.TryParse(remaining, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numeric))
            return (AssetFlags)unchecked((uint)numeric);

        AssetFlags result = AssetFlags.None;
        while (!remaining.IsEmpty)
        {
            int commaIndex = remaining.IndexOf(',');
            ReadOnlySpan<char> part;
            if (commaIndex < 0)
            {
                part = remaining.Trim();
                remaining = ReadOnlySpan<char>.Empty;
            }
            else
            {
                part = remaining[..commaIndex].Trim();
                remaining = remaining[(commaIndex + 1)..];
            }

            if (part.IsEmpty)
                continue;

            result |= ParseSingleAssetFlag(part);
        }

        return result;
    }

    private static AssetFlags ParseSingleAssetFlag(ReadOnlySpan<char> part) => part switch
    {
        "SOURCE_FILE" or "SourceFile" => AssetFlags.SourceFile,
        "SOURCE_VIRTUAL" or "SourceVirtual" => AssetFlags.SourceVirtual,
        "READ_TRANSFORM" or "ReadTransform" => AssetFlags.ReadTransform,
        "WRITE_TRANSFORM" or "WriteTransform" => AssetFlags.WriteTransform,
        "None" or "0" => AssetFlags.None,
        _ when Enum.TryParse<AssetFlags>(part, ignoreCase: true, out var parsed) => parsed,
        _ => throw new JsonSerializationException($"Unknown AssetFlags value in clipboard/template: '{part.ToString()}'")
    };

    internal static AssetFlags ReadAssetFlags(JsonReader reader) => reader.TokenType switch
    {
        JsonToken.Null => AssetFlags.None,
        JsonToken.Integer => (AssetFlags)unchecked((uint)(reader.Value is long raw ? raw : Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture))),
        JsonToken.String => ParseAssetFlags(reader.Value as string),
        _ => throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing AssetFlags."),
    };

    internal static AssetFlags ParseAssetFlags(JToken token)
    {
        if (token is null || token.Type == JTokenType.Null)
            return AssetFlags.None;

        if (token.Type == JTokenType.Integer)
            return (AssetFlags)unchecked((uint)token.Value<long>());

        if (token.Type == JTokenType.String)
            return ParseAssetFlags(token.Value<string>());

        throw new JsonSerializationException($"Unexpected token {token.Type} when parsing AssetFlags.");
    }

    private static uint ReadUInt32(JsonReader reader, JsonSerializer serializer)
    {
        switch (reader.TokenType)
        {
            case JsonToken.Null:
                return 0;
            case JsonToken.Integer:
                if (reader.Value is long l && l >= 0 && l <= uint.MaxValue)
                    return (uint)l;
                try
                {
                    return Convert.ToUInt32(reader.Value, CultureInfo.InvariantCulture);
                }
                catch (OverflowException ex)
                {
                    throw new JsonSerializationException($"Value '{reader.Value}' is out of range for UInt32 field 'assetID'.", ex);
                }
            case JsonToken.String:
                if (uint.TryParse(reader.Value as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed))
                    return parsed;
                return serializer.Deserialize<uint>(reader);
            default:
                throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing UInt32 field 'assetID'.");
        }
    }

    private static int ReadInt32(JsonReader reader, JsonSerializer serializer)
    {
        switch (reader.TokenType)
        {
            case JsonToken.Null:
                return 0;
            case JsonToken.Integer:
                if (reader.Value is long l && l >= int.MinValue && l <= int.MaxValue)
                    return (int)l;
                try
                {
                    return Convert.ToInt32(reader.Value, CultureInfo.InvariantCulture);
                }
                catch (OverflowException ex)
                {
                    throw new JsonSerializationException($"Value '{reader.Value}' is out of range for Int32 field 'checksum'.", ex);
                }
            case JsonToken.String:
                if (int.TryParse(reader.Value as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    return parsed;
                return serializer.Deserialize<int>(reader);
            default:
                throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing Int32 field 'checksum'.");
        }
    }

    private static string ReadNullableString(JsonReader reader) => reader.TokenType switch
    {
        JsonToken.Null => null,
        JsonToken.String => reader.Value as string,
        JsonToken.Integer or JsonToken.Float or JsonToken.Boolean => Convert.ToString(reader.Value, CultureInfo.InvariantCulture),
        _ => throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing string field."),
    };

    private static bool ReadBooleanOrDefault(JsonReader reader) => reader.TokenType switch
    {
        JsonToken.Null => false,
        JsonToken.Boolean => (bool)reader.Value,
        JsonToken.Integer => (reader.Value is long raw ? raw : Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture)) != 0,
        JsonToken.String when bool.TryParse(reader.Value as string, out bool parsed) => parsed,
        _ => throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing boolean field 'isJspInfo'."),
    };

    private static byte[] ReadByteArrayProperty(JsonReader reader)
    {
        try
        {
            return reader.ReadAsBytes();
        }
        catch (FormatException ex)
        {
            throw new JsonSerializationException("Invalid base64 string when parsing Section_AHDR_Clipboard 'data'.", ex);
        }
        catch (OverflowException ex)
        {
            throw new JsonSerializationException("Byte value is out of range when parsing Section_AHDR_Clipboard 'data' array.", ex);
        }
        catch (JsonReaderException ex)
        {
            throw new JsonSerializationException($"Invalid value when parsing Section_AHDR_Clipboard 'data': {ex.Message}", ex);
        }
    }

    public override Section_AHDR_Clipboard ReadJson(JsonReader reader, Type objectType, Section_AHDR_Clipboard existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        if (reader.TokenType != JsonToken.StartObject)
            throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing Section_AHDR_Clipboard.");

        var result = new Section_AHDR_Clipboard();
        AssetKind kind = default;
        bool explicitIsJspInfo = false;

        while (reader.Read())
        {
            if (reader.TokenType == JsonToken.Comment)
                continue;

            if (reader.TokenType == JsonToken.EndObject)
            {
                result.assetType = kind.AssetType;
                result.isJspInfo = explicitIsJspInfo || kind.IsJspInfo;
                return result;
            }

            if (reader.TokenType != JsonToken.PropertyName)
                throw new JsonSerializationException($"Unexpected token {reader.TokenType} when reading Section_AHDR_Clipboard property.");

            string propertyName = (string)reader.Value;

            if (propertyName == "data")
            {
                result.data = ReadByteArrayProperty(reader);
                continue;
            }

            if (!reader.Read())
                throw new JsonSerializationException("Unexpected end of JSON while reading Section_AHDR_Clipboard.");

            switch (propertyName)
            {
                case "assetID":
                    result.assetID = ReadUInt32(reader, serializer);
                    break;
                case "assetType":
                    kind = ClipboardAssetTypeJsonConverter.ReadAssetKind(reader);
                    break;
                case "customAssetTypeCode":
                    result.customAssetTypeCode = ReadNullableString(reader);
                    break;
                case "isJspInfo":
                    explicitIsJspInfo = ReadBooleanOrDefault(reader);
                    break;
                case "flags":
                    result.flags = ReadAssetFlags(reader);
                    break;
                case "assetName":
                    result.assetName = ReadNullableString(reader);
                    break;
                case "assetFileName":
                    result.assetFileName = ReadNullableString(reader);
                    break;
                case "checksum":
                    result.checksum = ReadInt32(reader, serializer);
                    break;
                case "game":
                    result.game = ClipboardGameVersionJsonConverter.ReadGameVersion(reader);
                    break;
                case "platform":
                    result.platform = ClipboardPlatformJsonConverter.ReadPlatform(reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        throw new JsonSerializationException("Unexpected end of JSON while reading Section_AHDR_Clipboard.");
    }
}

/// <summary>
/// A more basic class of AHDR for clipboard and saved user templates.
/// Stores the 4-letter asset type code and explicit game/platform strings
/// rather than enum integers that can shift.
/// </summary>
[JsonObject(MemberSerialization.Fields)]
[JsonConverter(typeof(SectionAhdrClipboardJsonConverter))]
public class Section_AHDR_Clipboard
{
    internal uint assetID;

    [JsonConverter(typeof(ClipboardAssetTypeJsonConverter))]
    internal AssetType assetType;

    // Kept for reading legacy clipboards/templates that serialized AssetType.Custom + customAssetTypeCode
    internal string customAssetTypeCode;

    internal bool isJspInfo;
    internal AssetFlags flags;
    internal string assetName;
    internal string assetFileName;
    internal int checksum;
    internal byte[] data;

    [JsonConverter(typeof(ClipboardGameVersionJsonConverter))]
    internal GameVersion? game;

    [JsonConverter(typeof(ClipboardPlatformJsonConverter))]
    internal Platform? platform;

    [JsonConstructor]
    internal Section_AHDR_Clipboard() { }

    internal Section_AHDR_Clipboard(AssetRecord record, GameVersion? gameOverride = null)
    {
        assetID = record.AssetID;
        assetType = record.AssetKind.AssetType;
        customAssetTypeCode = null;
        isJspInfo = record.AssetKind.IsJspInfo;
        flags = record.Flags;
        assetName = record.AssetName;
        assetFileName = record.AssetFileName;
        checksum = record.Checksum;
        data = record.Data;
        game = gameOverride ?? record.Game;
        platform = record.Platform;
    }

    internal AssetRecord ToAssetRecord(Platform? defaultPlatform = null, GameVersion? defaultGame = null)
    {
        AssetType resolvedType = assetType;
        string resolvedCustomCode = null;
        if (resolvedType == default && !string.IsNullOrEmpty(customAssetTypeCode) &&
            EvilHopExtensions.TryAssetTypeFromCode(customAssetTypeCode, out var customType))
        {
            resolvedType = customType;
        }

        if (!isJspInfo && resolvedType != AssetType.Dynamic && !resolvedType.IsKnownAssetType() && resolvedType != default)
        {
            resolvedCustomCode = resolvedType.GetCode();
        }

        Platform? resolvedPlatform = platform ?? defaultPlatform;
        GameVersion? resolvedGame = game ?? defaultGame;

        DynamicKind? dynaKind = null;
        if (resolvedType == AssetType.Dynamic && data != null && data.Length >= 12)
        {
            uint hash = resolvedPlatform == Platform.GameCube
                ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8, 4))
                : BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8, 4));
            dynaKind = (DynamicKind)hash;
        }

        var kind = new AssetKind(resolvedType, dynaKind, isJspInfo);
        return new AssetRecord
        {
            AssetID = assetID,
            AssetKind = kind,
            Flags = flags,
            AssetName = assetName ?? "",
            AssetFileName = assetFileName ?? "",
            Checksum = checksum,
            CustomAssetTypeCode = resolvedCustomCode,
            Data = data ?? [],
            Game = resolvedGame,
            Platform = resolvedPlatform,
            FileSize = data?.Length ?? 0
        };
    }
}
