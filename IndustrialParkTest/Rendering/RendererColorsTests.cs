using IndustrialPark;
using SharpDX;
using System.Drawing;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public class RendererColorsTests
{
    [Fact]
    public void Presets_HaveExpectedDistinctValuesAndOpaqueAlpha()
    {
        RendererColors def = RendererColors.Default;
        RendererColors classic = RendererColors.Classic;

        Assert.Equal(1f, def.normalColor.W);
        Assert.Equal(1f, def.camColor.W);
        Assert.Equal(1f, def.trigColor.W);
        Assert.Equal(1f, def.mvptColor.W);
        Assert.Equal(1f, def.sfxColor.W);
        Assert.Equal(1f, def.selectedColor.W);
        Assert.Equal(1f, def.selectedObjectColor.W);

        Assert.Equal(1f, classic.selectedColor.W);
        Assert.Equal(1f, classic.selectedObjectColor.W);

        // Classic vs Default differ on camColor and selectedObjectColor
        Assert.NotEqual(def.camColor, classic.camColor);
        Assert.NotEqual(def.selectedObjectColor, classic.selectedObjectColor);
    }

    [Fact]
    public void SetSelectionColor_UpdatesRgbAndPreservesExistingAlpha()
    {
        RendererColors colors = RendererColors.Default;
        colors.selectedColor.W = 0.45f;
        colors.selectedObjectColor.W = 0.75f;

        colors.SetSelectionColor(System.Drawing.Color.FromArgb(12, 51, 102, 204));

        Assert.Equal(51 / 255f, colors.selectedColor.X, precision: 5);
        Assert.Equal(102 / 255f, colors.selectedColor.Y, precision: 5);
        Assert.Equal(204 / 255f, colors.selectedColor.Z, precision: 5);
        Assert.Equal(0.45f, colors.selectedColor.W, precision: 5);

        Assert.Equal(51 / 255f, colors.selectedObjectColor.X, precision: 5);
        Assert.Equal(102 / 255f, colors.selectedObjectColor.Y, precision: 5);
        Assert.Equal(204 / 255f, colors.selectedObjectColor.Z, precision: 5);
        Assert.Equal(0.75f, colors.selectedObjectColor.W, precision: 5);
    }

    [Fact]
    public void SetWidgetTrigMvptSfxColors_PreserveAlphaForBothOverloads()
    {
        RendererColors colors = RendererColors.Default;
        colors.normalColor.W = 0.25f;
        colors.trigColor.W = 0.35f;
        colors.mvptColor.W = 0.55f;
        colors.sfxColor.W = 0.65f;

        colors.SetWidgetColor(new Vector4(0.1f, 0.2f, 0.3f, 0.99f));
        Assert.Equal(new Vector4(0.1f, 0.2f, 0.3f, 0.25f), colors.normalColor);

        colors.SetTrigColor(new Vector4(0.4f, 0.5f, 0.6f, 0.99f));
        Assert.Equal(new Vector4(0.4f, 0.5f, 0.6f, 0.35f), colors.trigColor);

        colors.SetMvptColor(new Vector4(0.7f, 0.8f, 0.9f, 0.99f));
        Assert.Equal(new Vector4(0.7f, 0.8f, 0.9f, 0.55f), colors.mvptColor);

        colors.SetSfxColor(new Vector4(0.2f, 0.4f, 0.8f, 0.99f));
        Assert.Equal(new Vector4(0.2f, 0.4f, 0.8f, 0.65f), colors.sfxColor);

        colors.SetWidgetColor(System.Drawing.Color.FromArgb(0, 255, 0, 128));
        Assert.Equal(1f, colors.normalColor.X, precision: 5);
        Assert.Equal(0f, colors.normalColor.Y, precision: 5);
        Assert.Equal(128 / 255f, colors.normalColor.Z, precision: 5);
        Assert.Equal(0.25f, colors.normalColor.W, precision: 5);

        colors.SetTrigColor(System.Drawing.Color.FromArgb(0, 0, 255, 0));
        Assert.Equal(0.35f, colors.trigColor.W, precision: 5);

        colors.SetMvptColor(System.Drawing.Color.FromArgb(0, 0, 0, 255));
        Assert.Equal(0.55f, colors.mvptColor.W, precision: 5);

        colors.SetSfxColor(System.Drawing.Color.FromArgb(0, 128, 64, 32));
        Assert.Equal(0.65f, colors.sfxColor.W, precision: 5);
    }
}
