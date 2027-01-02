using SharpDX;

namespace IndustrialPark.Rendering;

public struct RendererColors
{
    public Vector4 normalColor;
    public Vector4 trigColor;
    public Vector4 mvptColor;
    public Vector4 sfxColor;
    public Vector4 camColor;
    public Vector4 selectedColor;
    public Vector4 selectedObjectColor;

    public static RendererColors Default => new()
    {
        normalColor = new Vector4(0.2f, 0.6f, 0.8f, 1f),
        camColor = new Vector4(0.6f, 0.8f, 0.9f, 1f),
        trigColor = new Vector4(0.3f, 0.8f, 0.7f, 1f),
        mvptColor = new Vector4(0.62f, 0.28f, 0.82f, 1f),
        sfxColor = new Vector4(1f, 0.35f, 0.3f, 1f),
        selectedColor = new Vector4(1f, 0.7f, 0f, 1f),
        selectedObjectColor = new Vector4(1f, 0.7f, 0f, 1f),
    };

    public static RendererColors Classic => new()
    {
        normalColor = new Vector4(0.2f, 0.6f, 0.8f, 1f),
        camColor = new Vector4(0.2f, 0.6f, 0.8f, 1f),
        trigColor = new Vector4(0.3f, 0.8f, 0.7f, 1f),
        mvptColor = new Vector4(0.7f, 0.2f, 0.6f, 1f),
        sfxColor = new Vector4(1f, 0.2f, 0.2f, 1f),
        selectedColor = new Vector4(1f, 0.5f, 0.1f, 1f),
        selectedObjectColor = new Vector4(1f, 0f, 0f, 1f),
    };

    public void SetSelectionColor(System.Drawing.Color color)
    {
        selectedColor = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, selectedColor.W);
        selectedObjectColor = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, selectedObjectColor.W);
    }

    public void SetWidgetColor(System.Drawing.Color color) =>
        SetWidgetColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, normalColor.W));

    public void SetWidgetColor(Vector4 widgetColor)
    {
        widgetColor.W = normalColor.W;
        normalColor = widgetColor;
    }

    public void SetTrigColor(System.Drawing.Color color) =>
        SetTrigColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, trigColor.W));

    public void SetTrigColor(Vector4 widgetColor)
    {
        widgetColor.W = trigColor.W;
        trigColor = widgetColor;
    }

    public void SetMvptColor(System.Drawing.Color color) =>
        SetMvptColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, mvptColor.W));

    public void SetMvptColor(Vector4 widgetColor)
    {
        widgetColor.W = mvptColor.W;
        mvptColor = widgetColor;
    }

    public void SetSfxColor(System.Drawing.Color color) =>
        SetSfxColor(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, sfxColor.W));

    public void SetSfxColor(Vector4 widgetColor)
    {
        widgetColor.W = sfxColor.W;
        sfxColor = widgetColor;
    }
}
