using Newtonsoft.Json;
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace IndustrialPark.SaveFile;

internal static class HansClipboardHelper
{
    public static string SerializeBlock(Block block)
    {
        if (block == null)
            throw new ArgumentNullException(nameof(block));

        return JsonConvert.SerializeObject(
            (
                block.sectionIdentifier,
                JsonConvert.SerializeObject(block, Formatting.Indented)
            ),
            Formatting.Indented);
    }

    public static bool TryCopyBlock(Block block, Action<string> setClipboardText, out string errorMessage)
    {
        errorMessage = null;
        if (block == null || setClipboardText == null)
        {
            errorMessage = "No section selected to copy.";
            return false;
        }

        string payload = SerializeBlock(block);
        try
        {
            setClipboardText(payload);
            return true;
        }
        catch (ExternalException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
        catch (ThreadStateException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static Block DeserializeBlock(string clipboardText, SaveFileGame currentGame)
    {
        if (string.IsNullOrWhiteSpace(clipboardText))
            throw new InvalidDataException("Clipboard does not contain a copied section.");

        (SaveFileSection Section, string Payload)? container;
        try
        {
            container = JsonConvert.DeserializeObject<(SaveFileSection, string)?>(clipboardText);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid section clipboard JSON: " + ex.Message, ex);
        }

        if (container == null)
            throw new InvalidDataException("Clipboard does not contain a valid section payload.");

        SaveFileSection section = container.Value.Section;
        string payload = container.Value.Payload;

        if (string.IsNullOrWhiteSpace(payload))
            throw new InvalidDataException("Clipboard section payload is empty.");

        Block block;
        try
        {
            block = section switch
            {
                SaveFileSection.CNTR => JsonConvert.DeserializeObject<Section_CNTR>(payload),
                SaveFileSection.GDAT => JsonConvert.DeserializeObject<Section_GDAT>(payload),
                SaveFileSection.LEDR => JsonConvert.DeserializeObject<Section_LEDR>(payload),
                SaveFileSection.PLYR => JsonConvert.DeserializeObject<Section_PLYR>(payload),
                SaveFileSection.PREF => currentGame switch
                {
                    SaveFileGame.Scooby => JsonConvert.DeserializeObject<Section_PREF_Scooby>(payload),
                    SaveFileGame.Movie or SaveFileGame.Incredibles => JsonConvert.DeserializeObject<Section_PREF_TSSM>(payload),
                    SaveFileGame.BFBB => JsonConvert.DeserializeObject<Section_PREF_BFBB>(payload),
                    _ => throw new InvalidDataException($"Unsupported game for PREF section: {currentGame}.")
                },
                SaveFileSection.ROOM => JsonConvert.DeserializeObject<Section_ROOM>(payload),
                SaveFileSection.SFIL => JsonConvert.DeserializeObject<Section_SFIL>(payload),
                SaveFileSection.SVID => JsonConvert.DeserializeObject<Section_SVID>(payload),
                SaveFileSection.Scene => JsonConvert.DeserializeObject<Section_Scene>(payload),
                _ => throw new InvalidDataException($"Unknown section type: {section}.")
            };
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid {section} section JSON: {ex.Message}", ex);
        }

        if (block == null)
            throw new InvalidDataException($"Clipboard payload for section {section} deserialized to null.");

        return block;
    }

    public static bool TryPasteBlock(
        Func<string> getClipboardText,
        SaveFileGame currentGame,
        out Block block,
        out string errorMessage)
    {
        block = null;
        errorMessage = null;
        if (getClipboardText == null)
        {
            errorMessage = "Clipboard reader is unavailable.";
            return false;
        }

        string clipboardText;
        try
        {
            clipboardText = getClipboardText();
        }
        catch (ExternalException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
        catch (ThreadStateException ex)
        {
            errorMessage = ex.Message;
            return false;
        }

        try
        {
            block = DeserializeBlock(clipboardText, currentGame);
            return true;
        }
        catch (InvalidDataException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
