using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Security;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerSettingsLoadStatus
    {
        Loaded,
        NotFound,
        Failed
    }

    public sealed record RandomizerSettingsLoadResult(
        RandomizerSettingsLoadStatus Status,
        Randomizer_JSON_Settings Settings,
        string ErrorMessage = null)
    {
        public bool Succeeded => Status == RandomizerSettingsLoadStatus.Loaded;
        public bool IsFirstRun => Status == RandomizerSettingsLoadStatus.NotFound;
    }

    public sealed record RandomizerIoResult(
        bool Succeeded,
        string ErrorMessage = null)
    {
        public static RandomizerIoResult Ok() => new(true);
        public static RandomizerIoResult Fail(string errorMessage) => new(false, errorMessage);
    }

    public enum RandomizerPresetLoadStatus
    {
        Loaded,
        VersionMismatch,
        InvalidPayload,
        Failed
    }

    public sealed record RandomizerPresetLoadResult(
        RandomizerPresetLoadStatus Status,
        Randomizer Preset,
        string ErrorMessage = null)
    {
        public bool Succeeded => Status == RandomizerPresetLoadStatus.Loaded && Preset != null;
    }

    public static class RandomizerSettingsStore
    {
        public static RandomizerSettingsLoadResult LoadMenuSettings(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return new RandomizerSettingsLoadResult(
                    RandomizerSettingsLoadStatus.Failed,
                    new Randomizer_JSON_Settings(),
                    "Randomizer settings path is empty. Default settings will be used.");
            }

            try
            {
                if (Directory.Exists(path))
                {
                    return new RandomizerSettingsLoadResult(
                        RandomizerSettingsLoadStatus.Failed,
                        new Randomizer_JSON_Settings(),
                        $"Failed to load randomizer settings: '{path}' is a directory. Default settings will be used.");
                }

                if (!File.Exists(path))
                {
                    return new RandomizerSettingsLoadResult(
                        RandomizerSettingsLoadStatus.NotFound,
                        new Randomizer_JSON_Settings());
                }

                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new RandomizerSettingsLoadResult(
                        RandomizerSettingsLoadStatus.Failed,
                        new Randomizer_JSON_Settings(),
                        "Randomizer settings file is empty. Default settings will be used.");
                }

                Randomizer_JSON_Settings settings = JsonConvert.DeserializeObject<Randomizer_JSON_Settings>(json);
                if (settings == null)
                {
                    return new RandomizerSettingsLoadResult(
                        RandomizerSettingsLoadStatus.Failed,
                        new Randomizer_JSON_Settings(),
                        "Randomizer settings file did not contain valid settings. Default settings will be used.");
                }

                return new RandomizerSettingsLoadResult(RandomizerSettingsLoadStatus.Loaded, settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or SecurityException)
            {
                return new RandomizerSettingsLoadResult(
                    RandomizerSettingsLoadStatus.Failed,
                    new Randomizer_JSON_Settings(),
                    $"Failed to load randomizer settings: {ex.Message}\nDefault settings will be used.");
            }
        }

        public static RandomizerIoResult SaveMenuSettings(string path, Randomizer_JSON_Settings settings)
        {
            if (string.IsNullOrWhiteSpace(path))
                return RandomizerIoResult.Fail("Randomizer settings path is empty.");

            settings ??= new Randomizer_JSON_Settings();

            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, JsonConvert.SerializeObject(settings, Formatting.Indented));
                return RandomizerIoResult.Ok();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or SecurityException)
            {
                return RandomizerIoResult.Fail($"Failed to save randomizer settings: {ex.Message}");
            }
        }

        public static RandomizerIoResult SavePreset(string path, Randomizer randomizer)
        {
            if (string.IsNullOrWhiteSpace(path))
                return RandomizerIoResult.Fail("Preset file path is empty.");

            if (randomizer == null)
                return RandomizerIoResult.Fail("No active randomizer configuration to save.");

            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(path, JsonConvert.SerializeObject(randomizer, Formatting.Indented));
                return RandomizerIoResult.Ok();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or SecurityException)
            {
                return RandomizerIoResult.Fail($"Failed to save randomizer preset: {ex.Message}");
            }
        }

        public static RandomizerPresetLoadResult LoadPreset(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return new RandomizerPresetLoadResult(
                    RandomizerPresetLoadStatus.Failed,
                    null,
                    "Preset file path is empty.");
            }

            try
            {
                if (Directory.Exists(path))
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.Failed,
                        null,
                        $"Failed to load randomizer preset: '{path}' is a directory.");
                }

                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.InvalidPayload,
                        null,
                        "The selected preset file is empty or does not contain valid randomizer settings.");
                }

                JToken token = JToken.Parse(json);
                if (token is not JObject obj)
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.InvalidPayload,
                        null,
                        "The selected preset file is empty or does not contain valid randomizer settings.");
                }

                JToken versionToken = obj["version"];
                if (versionToken == null || versionToken.Type != JTokenType.Integer || versionToken.Value<int>() != Randomizer.currVersion)
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.VersionMismatch,
                        null,
                        "Randomizer settings file was made with a different version of Industrial Park Randomizer and cannot be opened.");
                }

                JToken settingsToken = obj["settings"];
                if (settingsToken == null || settingsToken.Type != JTokenType.Object)
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.InvalidPayload,
                        null,
                        "The selected preset file is missing randomizer settings and cannot be opened.");
                }

                Randomizer preset = obj.ToObject<Randomizer>();
                if (preset == null || preset.settings == null)
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.InvalidPayload,
                        null,
                        "The selected preset file is missing randomizer settings and cannot be opened.");
                }

                if (preset.version != Randomizer.currVersion)
                {
                    return new RandomizerPresetLoadResult(
                        RandomizerPresetLoadStatus.VersionMismatch,
                        null,
                        "Randomizer settings file was made with a different version of Industrial Park Randomizer and cannot be opened.");
                }

                return new RandomizerPresetLoadResult(RandomizerPresetLoadStatus.Loaded, preset);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or SecurityException)
            {
                return new RandomizerPresetLoadResult(
                    RandomizerPresetLoadStatus.Failed,
                    null,
                    $"Failed to load randomizer preset: {ex.Message}");
            }
        }
    }
}
