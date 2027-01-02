using Newtonsoft.Json;
using SharpDX;
using System;
using System.Collections.Generic;
using IndustrialPark.Rendering;

namespace IndustrialPark.Other
{
    /// <summary>
    /// Preserves legacy v7 ProjectJson integer Platform ordinals
    /// (0 = Unknown/null, 1 = PS2/PlayStation2, 2 = GameCube, 3 = Xbox)
    /// while using EvilHop.Common.Platform? in memory.
    /// </summary>
    public sealed class LegacyPlatformListJsonConverter : JsonConverter<List<Platform?>>
    {
        public override void WriteJson(JsonWriter writer, List<Platform?> value, JsonSerializer serializer)
        {
            if (value == null)
            {
                writer.WriteNull();
                return;
            }

            writer.WriteStartArray();
            foreach (var platform in value)
            {
                int legacyOrdinal = platform switch
                {
                    null => 0,
                    Platform.PlayStation2 => 1,
                    Platform.GameCube => 2,
                    Platform.Xbox => 3,
                    _ => throw new ArgumentOutOfRangeException(nameof(value), platform, "Unsupported Platform."),
                };
                writer.WriteValue(legacyOrdinal);
            }
            writer.WriteEndArray();
        }

        public override List<Platform?> ReadJson(JsonReader reader, Type objectType, List<Platform?> existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null)
                return null;

            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing scoobyPlatforms.");

            var result = new List<Platform?>();
            while (reader.Read() && reader.TokenType != JsonToken.EndArray)
            {
                if (reader.TokenType == JsonToken.Null)
                {
                    result.Add(null);
                }
                else if (reader.TokenType == JsonToken.Integer)
                {
                    result.Add(Convert.ToInt32(reader.Value) switch
                    {
                        0 => null,
                        1 => Platform.PlayStation2,
                        2 => Platform.GameCube,
                        3 => Platform.Xbox,
                        var other => throw new JsonSerializationException($"Unknown legacy Platform ordinal: {other}"),
                    });
                }
                else if (reader.TokenType == JsonToken.String)
                {
                    result.Add((reader.Value as string)?.Trim() switch
                    {
                        null or "" or "Unknown" => null,
                        "PS2" or "PlayStation2" => Platform.PlayStation2,
                        "GameCube" => Platform.GameCube,
                        "Xbox" => Platform.Xbox,
                        var other => throw new JsonSerializationException($"Unknown Platform name: '{other}'"),
                    });
                }
                else
                {
                    throw new JsonSerializationException($"Unexpected token {reader.TokenType} when parsing Platform.");
                }
            }

            return result;
        }
    }

    public class ProjectJson
    {
        public static int getCurrentVersion => 7;

        public static bool IsNetworkOrUncPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            string trimmed = path.Trim();
            if (trimmed.Length >= 2 && IsDirectorySeparator(trimmed[0]) && IsDirectorySeparator(trimmed[1]))
                return true;

            if (trimmed.Length >= 8 &&
                IsDirectorySeparator(trimmed[0]) &&
                trimmed[1] == '?' &&
                trimmed[2] == '?' &&
                IsDirectorySeparator(trimmed[3]) &&
                trimmed.AsSpan(4, 3).Equals("UNC", StringComparison.OrdinalIgnoreCase) &&
                IsDirectorySeparator(trimmed[7]))
                return true;

            if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri uri) && uri.IsUnc)
                return true;

            return false;
        }

        private static bool IsDirectorySeparator(char c) => c == '\\' || c == '/';

        public int version;

        public List<string> hipPaths;

        [JsonConverter(typeof(LegacyPlatformListJsonConverter))]
        public List<Platform?> scoobyPlatforms;

        public List<uint> hiddenAssets;

        public Vector3 CamPos;
        public float Yaw;
        public float Pitch;
        public float FieldOfView;
        public float FarPlane;

        public Color4 BackgroundColor;
        public RendererColors Colors;

        public Vector3 Grid;

        public bool isDrawingUI;

        public Dictionary<string, bool> dontRender;

        public ProjectJson()
        {
            version = getCurrentVersion;

            hipPaths = new List<string>();
            scoobyPlatforms = new List<Platform?>();
            hiddenAssets = new List<uint>();

            CamPos = new Vector3();
            Yaw = 0;
            Pitch = 0;

            FieldOfView = MathUtil.DegreesToRadians(SharpCamera.DEFAULT_FOV);
            FarPlane = SharpCamera.DEFAULT_FAR_PLANE;

            BackgroundColor = SharpRenderer.defaultBackgroundColor;
            Colors = RendererColors.Default;

            Grid = new Vector3(1f, 1f, 1f);

            isDrawingUI = false;

            dontRender = new Dictionary<string, bool>();
        }
    }
}
