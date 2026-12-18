using System;
using System.Buffers.Binary;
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

    internal static AssetKind ParseAssetKind(JToken token)
    {
        if (token is null || token.Type == JTokenType.Null)
            return default;

        if (token.Type == JTokenType.String)
        {
            string s = token.Value<string>();
            if (!string.IsNullOrEmpty(s))
            {
                if (LegacyAssetNameTable.TryParse(s, out var kind))
                    return kind;
                if (s.Length <= 4)
                    return new AssetKind(EvilHopExtensions.AssetTypeFromCode(s));
            }
        }
        else if (token.Type == JTokenType.Integer)
        {
            long raw = token.Value<long>();
            if (raw >= 0x20202020L && raw <= uint.MaxValue)
                return new AssetKind((AssetType)(uint)raw);
            if (LegacyAssetNameTable.TryParseLegacyAssetTypeOrdinal((int)raw, out var legacyKind))
                return legacyKind;
        }

        return default;
    }

    public override AssetType ReadJson(JsonReader reader, Type objectType, AssetType existingValue, bool hasExistingValue, JsonSerializer serializer) =>
        ParseAssetKind(JToken.Load(reader)).AssetType;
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

    public override GameVersion? ReadJson(JsonReader reader, Type objectType, GameVersion? existingValue, bool hasExistingValue, JsonSerializer serializer)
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
            int raw = Convert.ToInt32(reader.Value);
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

    public override Platform? ReadJson(JsonReader reader, Type objectType, Platform? existingValue, bool hasExistingValue, JsonSerializer serializer)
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
            return Convert.ToInt32(reader.Value) switch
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

    internal static AssetFlags ParseAssetFlags(JToken token)
    {
        if (token is null || token.Type == JTokenType.Null)
            return AssetFlags.None;

        if (token.Type == JTokenType.Integer)
            return (AssetFlags)unchecked((uint)token.Value<long>());

        if (token.Type == JTokenType.String)
        {
            string raw = token.Value<string>();
            if (string.IsNullOrWhiteSpace(raw))
                return AssetFlags.None;

            if (long.TryParse(raw.Trim(), out long numeric))
                return (AssetFlags)unchecked((uint)numeric);

            AssetFlags result = AssetFlags.None;
            foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                result |= part switch
                {
                    "SOURCE_FILE" or "SourceFile" => AssetFlags.SourceFile,
                    "SOURCE_VIRTUAL" or "SourceVirtual" => AssetFlags.SourceVirtual,
                    "READ_TRANSFORM" or "ReadTransform" => AssetFlags.ReadTransform,
                    "WRITE_TRANSFORM" or "WriteTransform" => AssetFlags.WriteTransform,
                    "None" or "0" => AssetFlags.None,
                    _ when Enum.TryParse<AssetFlags>(part, ignoreCase: true, out var parsed) => parsed,
                    _ => throw new JsonSerializationException($"Unknown AssetFlags value in clipboard/template: '{part}'")
                };
            }
            return result;
        }

        throw new JsonSerializationException($"Unexpected token {token.Type} when parsing AssetFlags.");
    }

    public override Section_AHDR_Clipboard ReadJson(JsonReader reader, Type objectType, Section_AHDR_Clipboard existingValue, bool hasExistingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        var obj = JObject.Load(reader);
        var kind = ClipboardAssetTypeJsonConverter.ParseAssetKind(obj["assetType"]);

        var result = new Section_AHDR_Clipboard
        {
            assetID = obj["assetID"]?.ToObject<uint>(serializer) ?? 0,
            assetType = kind.AssetType,
            customAssetTypeCode = obj["customAssetTypeCode"]?.Value<string>(),
            isJspInfo = (obj["isJspInfo"]?.Value<bool>() ?? false) || kind.IsJspInfo,
            flags = ParseAssetFlags(obj["flags"]),
            assetName = obj["assetName"]?.Value<string>(),
            assetFileName = obj["assetFileName"]?.Value<string>(),
            checksum = obj["checksum"]?.ToObject<int>(serializer) ?? 0,
            data = obj["data"]?.ToObject<byte[]>(serializer),
        };

        var gameToken = obj["game"];
        if (gameToken != null)
        {
            using var gameReader = gameToken.CreateReader();
            gameReader.Read();
            result.game = new ClipboardGameVersionJsonConverter().ReadJson(gameReader, typeof(GameVersion?), null, false, serializer);
        }

        var platformToken = obj["platform"];
        if (platformToken != null)
        {
            using var platformReader = platformToken.CreateReader();
            platformReader.Read();
            result.platform = new ClipboardPlatformJsonConverter().ReadJson(platformReader, typeof(Platform?), null, false, serializer);
        }

        return result;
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
