using EvilHop.Primitives;
using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using IndustrialPark.Other;
using IndustrialPark.Assets.Colors;

namespace IndustrialPark.AssetEditors;

internal interface IColorDialogService
{
    (DialogResult Result, Color Color) PickColor(Color initialColor);
}

public class AssetColorEditor : UITypeEditor
{
    private static int[] CustomColors;
    private readonly Func<Color, (DialogResult Result, Color Color)> colorPicker;

    public AssetColorEditor()
    {
    }

    internal AssetColorEditor(Func<Color, (DialogResult Result, Color Color)> colorPicker)
    {
        this.colorPicker = colorPicker;
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog()
    {
        return ShowColorDialog(initialColor: null, owner: null);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(IWin32Window owner)
    {
        return ShowColorDialog(initialColor: null, owner: owner);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(Color color)
    {
        return ShowColorDialog(initialColor: color, owner: null);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(Color color, IWin32Window owner)
    {
        return ShowColorDialog(initialColor: color, owner: owner);
    }

    private static (DialogResult Result, Color Color) ShowColorDialog(Color? initialColor, IWin32Window owner = null)
    {
        using var dialog = new ColorDialog
        {
            AnyColor = true,
            FullOpen = true,
            SolidColorOnly = false,
            ShowHelp = true,
        };

        if (initialColor.HasValue)
            dialog.Color = initialColor.Value;

        if (CustomColors != null)
            dialog.CustomColors = (int[])CustomColors.Clone();

        DialogResult result = dialog.ShowDialog(ModalOwnerResolver.Resolve(owner));

        int[] updatedCustomColors = dialog.CustomColors;
        if (updatedCustomColors != null)
            CustomColors = (int[])updatedCustomColors.Clone();

        return (result, dialog.Color);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(SharpDX.Vector4 color)
    {
        return GetColorFromDialog(color, owner: null);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(SharpDX.Vector4 color, IWin32Window owner)
    {
        return GetColorFromDialog(color.ToColor(), owner);
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(AssetColor color)
    {
        return GetColorFromDialog(Color.FromArgb(color.GetARGB()));
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(Rgba color)
    {
        return GetColorFromDialog(RgbaToDrawingColor(color));
    }

    public static (DialogResult Result, Color Color) GetColorFromDialog(Rgb color)
    {
        return GetColorFromDialog(RgbToDrawingColor(color));
    }

    private static byte ChannelToByte(float channel)
    {
        float clamped = float.IsNaN(channel) ? 0f : Math.Clamp(channel, 0f, 1f);
        return (byte)Math.Round(clamped * 255f, MidpointRounding.AwayFromZero);
    }

    internal static Color RgbaToDrawingColor(Rgba color) =>
        Color.FromArgb(
            ChannelToByte(color.A),
            ChannelToByte(color.R),
            ChannelToByte(color.G),
            ChannelToByte(color.B));

    internal static Color RgbToDrawingColor(Rgb color) =>
        Color.FromArgb(
            255,
            ChannelToByte(color.R),
            ChannelToByte(color.G),
            ChannelToByte(color.B));

    internal static AssetColor ApplyDialogColorToAssetColor(AssetColor existing, Color picked) =>
        new(picked.R, picked.G, picked.B, existing?.A ?? byte.MaxValue);

    internal static Rgba ApplyDialogColorToRgba(Rgba existing, Color picked) =>
        new(picked.R / 255f, picked.G / 255f, picked.B / 255f, existing.A);

    internal static Rgb ApplyDialogColorToRgb(Color picked) =>
        new(picked.R / 255f, picked.G / 255f, picked.B / 255f);

    internal static bool TryResolveSwatchColor(object value, out Color swatchColor)
    {
        if (value is AssetColor assetColor)
        {
            swatchColor = Color.FromArgb(assetColor.GetARGB());
            return true;
        }

        if (value is Rgba rgba)
        {
            swatchColor = RgbaToDrawingColor(rgba);
            return true;
        }

        if (value is Rgb rgb)
        {
            swatchColor = RgbToDrawingColor(rgb);
            return true;
        }

        swatchColor = default;
        return false;
    }

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
    {
        return UITypeEditorEditStyle.Modal;
    }

    public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
    {
        var service = provider?.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
        var dialogService = provider?.GetService(typeof(IColorDialogService)) as IColorDialogService;
        Func<Color, (DialogResult Result, Color Color)> picker =
            colorPicker ?? (dialogService != null ? dialogService.PickColor : null);

        if (service != null || picker != null)
        {
            picker ??= GetColorFromDialog;

            Type rawPropertyType = MultiTargetEditorHelper.ResolvePropertyType(context, value);
            Type targetType = rawPropertyType != null
                ? (Nullable.GetUnderlyingType(rawPropertyType) ?? rawPropertyType)
                : null;

            object seedValue = value;
            if (seedValue == null && MultiTargetEditorHelper.TryGetFirstTargetPropertyValue(context, out object firstTargetValue))
                seedValue = firstTargetValue;

            if (seedValue is AssetColor || targetType == typeof(AssetColor))
            {
                AssetColor seedColor = seedValue as AssetColor;
                Color initialColor = seedColor != null
                    ? Color.FromArgb(seedColor.GetARGB())
                    : Color.White;
                var result = picker(initialColor);
                if (result.Result == DialogResult.OK)
                    value = ApplyDialogColorToAssetColor(seedColor, result.Color);
            }
            else if (seedValue is Rgba rgba || targetType == typeof(Rgba))
            {
                Rgba seedRgba = seedValue is Rgba existingRgba
                    ? existingRgba
                    : new Rgba(0f, 0f, 0f, 1f);
                var result = picker(RgbaToDrawingColor(seedRgba));
                if (result.Result == DialogResult.OK)
                    value = ApplyDialogColorToRgba(seedRgba, result.Color);
            }
            else if (seedValue is Rgb rgb || targetType == typeof(Rgb))
            {
                Rgb seedRgb = seedValue is Rgb existingRgb ? existingRgb : default;
                var result = picker(RgbToDrawingColor(seedRgb));
                if (result.Result == DialogResult.OK)
                    value = ApplyDialogColorToRgb(result.Color);
            }
        }

        return value;
    }

    public override bool GetPaintValueSupported(ITypeDescriptorContext context)
    {
        return true;
    }

    public override void PaintValue(PaintValueEventArgs e)
    {
        if (e?.Graphics == null)
            return;

        if (TryResolveSwatchColor(e.Value, out Color swatchColor))
        {
            using var b = new SolidBrush(swatchColor);
            e.Graphics.FillRectangle(b, e.Bounds);
        }
    }
}
