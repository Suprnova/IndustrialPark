using EvilHop.Assets;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Assets.Colors;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using EvilAsset = EvilHop.Assets.Asset;
using EvilBaseAsset = EvilHop.Assets.BaseAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopDescriptorAndConverterTests
{
    [Fact]
    public void TypeDescriptor_ReturnsExpandableConvertersWithStringAndCreateInstanceSupport_ForVectorsAndRgba()
    {
        AssetMetadataRegistration.EnsureRegistered();

        TypeConverter vec2 = TypeDescriptor.GetConverter(typeof(Vector2));
        TypeConverter vec3 = TypeDescriptor.GetConverter(typeof(Vector3));
        TypeConverter vec4 = TypeDescriptor.GetConverter(typeof(Vector4));
        TypeConverter rgba = TypeDescriptor.GetConverter(typeof(Rgba));
        TypeConverter rgb = TypeDescriptor.GetConverter(typeof(Rgb));

        Assert.IsType<Vector2TypeConverter>(vec2);
        Assert.IsType<Vector3TypeConverter>(vec3);
        Assert.IsType<Vector4TypeConverter>(vec4);
        Assert.IsType<EvilHopRgbaTypeConverter>(rgba);
        Assert.IsType<EvilHopRgbTypeConverter>(rgb);

        foreach (TypeConverter converter in new[] { vec2, vec3, vec4, rgba, rgb })
        {
            Assert.IsAssignableFrom<ExpandableObjectConverter>(converter);
            Assert.True(converter.CanConvertFrom(typeof(string)));
            Assert.True(converter.CanConvertTo(typeof(string)));
            Assert.True(converter.GetPropertiesSupported());
            Assert.True(converter.GetCreateInstanceSupported());
        }
    }

    [Fact]
    public void VectorConverters_RoundTripStringsExposeFieldsAndWriteBackToEntityPosition()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // Vector2
        var vec2Converter = Assert.IsType<Vector2TypeConverter>(TypeDescriptor.GetConverter(typeof(Vector2)));
        var v2 = new Vector2(-1.5f, 42.25f);
        string v2Text = vec2Converter.ConvertToString(v2);
        Assert.Equal("-1.5, 42.25", v2Text);
        Assert.Equal(v2, Assert.IsType<Vector2>(vec2Converter.ConvertFromString(v2Text)));
        Assert.Equal(v2, Assert.IsType<Vector2>(vec2Converter.ConvertFromString("(-1.5, 42.25)")));
        Assert.Equal(string.Empty, vec2Converter.ConvertTo(null, CultureInfo.InvariantCulture, null, typeof(string)));
        Assert.Throws<FormatException>((Action)(() => vec2Converter.ConvertFromString("1, 2, 3")));
        Assert.Throws<FormatException>((Action)(() => vec2Converter.ConvertFromString("abc, 2")));

        PropertyDescriptorCollection v2Props = vec2Converter.GetProperties(v2);
        Assert.Equal(["X", "Y"], v2Props.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray());
        Assert.Equal(-1.5f, v2Props["X"].GetValue(v2));
        Assert.Equal(42.25f, v2Props["Y"].GetValue(v2));
        var v2Created = Assert.IsType<Vector2>(vec2Converter.CreateInstance(new Dictionary<string, object> { ["X"] = 3f, ["Y"] = 4f }));
        Assert.Equal(new Vector2(3f, 4f), v2Created);

        // Vector3
        var vec3Converter = Assert.IsType<Vector3TypeConverter>(TypeDescriptor.GetConverter(typeof(Vector3)));
        var v3 = new Vector3(10f, 20.5f, -30.75f);
        string v3Text = vec3Converter.ConvertToString(v3);
        Assert.Equal("10, 20.5, -30.75", v3Text);
        Assert.Equal(v3, Assert.IsType<Vector3>(vec3Converter.ConvertFromString(v3Text)));
        Assert.Equal(v3, Assert.IsType<Vector3>(vec3Converter.ConvertFromString("<10, 20.5, -30.75>")));
        Assert.Equal(string.Empty, vec3Converter.ConvertTo(null, CultureInfo.InvariantCulture, null, typeof(string)));
        Assert.Throws<FormatException>((Action)(() => vec3Converter.ConvertFromString("10, 20")));
        Assert.Throws<FormatException>((Action)(() => vec3Converter.ConvertFromString("")));

        // Vector4
        var vec4Converter = Assert.IsType<Vector4TypeConverter>(TypeDescriptor.GetConverter(typeof(Vector4)));
        var v4 = new Vector4(1f, 2f, 3f, 4.5f);
        string v4Text = vec4Converter.ConvertToString(v4);
        Assert.Equal("1, 2, 3, 4.5", v4Text);
        Assert.Equal(v4, Assert.IsType<Vector4>(vec4Converter.ConvertFromString(v4Text)));
        Assert.Equal(string.Empty, vec4Converter.ConvertTo(null, CultureInfo.InvariantCulture, null, typeof(string)));
        Assert.Throws<FormatException>((Action)(() => vec4Converter.ConvertFromString("1, 2, 3")));

        PropertyDescriptorCollection v4Props = vec4Converter.GetProperties(v4);
        Assert.Equal(["X", "Y", "Z", "W"], v4Props.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray());
        var v4Created = Assert.IsType<Vector4>(vec4Converter.CreateInstance(new Dictionary<string, object>
        {
            ["X"] = 5f,
            ["Y"] = 6f,
            ["Z"] = 7f,
            ["W"] = 8f
        }));
        Assert.Equal(new Vector4(5f, 6f, 7f, 8f), v4Created);

        // End-to-end EntityAsset.Position sub-property write-back via PropertyDescriptor + CreateInstance
        var simp = new SimpleObjectAsset { Position = new Vector3(1f, 2f, 3f) };
        DynamicTypeDescriptor wrapped = DynamicTypeDescriptor.Create(simp);
        PropertyDescriptor posProp = TypeDescriptor.GetProperties(wrapped)[nameof(EvilEntityAsset.Position)];
        Assert.NotNull(posProp);
        Assert.IsType<Vector3TypeConverter>(posProp.Converter);

        object currentPos = posProp.GetValue(simp);
        PropertyDescriptorCollection childProps = posProp.Converter.GetProperties(null, currentPos, [BrowsableAttribute.Yes]);
        Assert.Equal(["X", "Y", "Z"], childProps.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray());

        var updatedValues = new Hashtable();
        foreach (PropertyDescriptor child in childProps)
            updatedValues[child.Name] = child.GetValue(currentPos);
        updatedValues["Y"] = 99.5f;

        object newPos = posProp.Converter.CreateInstance(null, updatedValues);
        posProp.SetValue(simp, newPos);

        Assert.Equal(new Vector3(1f, 99.5f, 3f), simp.Position);
    }

    [Fact]
    public void EvilHopRgbaTypeConverter_SupportsFloatAndHexStringsAndCreateInstanceWriteBack()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var converter = Assert.IsType<EvilHopRgbaTypeConverter>(TypeDescriptor.GetConverter(typeof(Rgba)));

        // Lossless float string round-trip including HDR value > 1
        var hdrColor = new Rgba(1.5f, 0.25f, 0.75f, 0.5f);
        string text = converter.ConvertToString(hdrColor);
        Assert.Equal("1.5, 0.25, 0.75, 0.5", text);
        Assert.Equal(hdrColor, Assert.IsType<Rgba>(converter.ConvertFromString(text)));

        // Hex RRGGBBAA parsing (bare, #, 0x)
        var fromHex = Assert.IsType<Rgba>(converter.ConvertFromString("FF8040CC"));
        Assert.Equal(1f, fromHex.R, 5);
        Assert.Equal(0x80 / 255f, fromHex.G, 5);
        Assert.Equal(0x40 / 255f, fromHex.B, 5);
        Assert.Equal(0xCC / 255f, fromHex.A, 5);
        Assert.Equal(fromHex, Assert.IsType<Rgba>(converter.ConvertFromString("#FF8040CC")));
        Assert.Equal(fromHex, Assert.IsType<Rgba>(converter.ConvertFromString("0xFF8040CC")));

        // Null and invalid handling
        Assert.Equal(string.Empty, converter.ConvertTo(null, CultureInfo.InvariantCulture, null, typeof(string)));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("ZZZZZZZZ")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("1, 2, 3")));

        // Sub-properties R, G, B, A and CreateInstance write-back on FogAsset.Color
        var fog = new FogAsset { Color = new Rgba(0.1f, 0.2f, 0.3f, 0.8f) };
        DynamicTypeDescriptor wrappedFog = DynamicTypeDescriptor.Create(fog);
        PropertyDescriptor colorProp = TypeDescriptor.GetProperties(wrappedFog)[nameof(FogAsset.Color)];
        Assert.NotNull(colorProp);
        Assert.IsType<EvilHopRgbaTypeConverter>(colorProp.Converter);
        Assert.IsType<AssetColorEditor>(colorProp.GetEditor(typeof(UITypeEditor)));

        PropertyDescriptorCollection channelProps = colorProp.Converter.GetProperties(null, fog.Color, [BrowsableAttribute.Yes]);
        Assert.Equal(["R", "G", "B", "A"], channelProps.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray());

        var values = new Hashtable();
        foreach (PropertyDescriptor channel in channelProps)
            values[channel.Name] = channel.GetValue(fog.Color);
        values["G"] = 0.9f;

        colorProp.SetValue(fog, colorProp.Converter.CreateInstance(null, values));
        Assert.Equal(new Rgba(0.1f, 0.9f, 0.3f, 0.8f), fog.Color);
    }

    [Fact]
    public void EvilHopRgbTypeConverter_SupportsFloatAndHexStringsAndCreateInstanceWriteBack()
    {
        AssetMetadataRegistration.EnsureRegistered();

        var converter = Assert.IsType<EvilHopRgbTypeConverter>(TypeDescriptor.GetConverter(typeof(Rgb)));

        // Lossless float string round-trip including HDR (> 1) and negative values
        var hdrColor = new Rgb(1.5f, -0.25f, 0.75f);
        string text = converter.ConvertToString(hdrColor);
        Assert.Equal("1.5, -0.25, 0.75", text);
        Assert.Equal(hdrColor, Assert.IsType<Rgb>(converter.ConvertFromString(text)));

        // Hex RRGGBB parsing (bare, #, 0x)
        var fromHex = Assert.IsType<Rgb>(converter.ConvertFromString("FF8040"));
        Assert.Equal(1f, fromHex.R, 5);
        Assert.Equal(0x80 / 255f, fromHex.G, 5);
        Assert.Equal(0x40 / 255f, fromHex.B, 5);
        Assert.Equal(fromHex, Assert.IsType<Rgb>(converter.ConvertFromString("#FF8040")));
        Assert.Equal(fromHex, Assert.IsType<Rgb>(converter.ConvertFromString("0xFF8040")));

        // Null and invalid handling (empty, malformed, 4-channel float, 8-digit hex, 2-channel float)
        Assert.Equal(string.Empty, converter.ConvertTo(null, CultureInfo.InvariantCulture, null, typeof(string)));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("   ")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("ZZZZZZ")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("FF8040CC")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("1, 2, 3, 4")));
        Assert.Throws<FormatException>((Action)(() => converter.ConvertFromString("1, 2")));

        // Sub-properties R, G, B ordering and CreateInstance write-back on PickupTypesAsset.Entry.ColorMultiplier
        var entry = new PickupTypesAsset.Entry { ColorMultiplier = new Rgb(0.1f, 0.2f, 0.3f) };
        object wrappedEntry = CollectionEditorCoordinator.WrapItemIfNeeded(entry, isGenericAssetData: false);
        PropertyDescriptor colorProp = TypeDescriptor.GetProperties(wrappedEntry)[nameof(PickupTypesAsset.Entry.ColorMultiplier)];
        Assert.NotNull(colorProp);
        Assert.IsType<EvilHopRgbTypeConverter>(colorProp.Converter);
        Assert.IsType<AssetColorEditor>(colorProp.GetEditor(typeof(UITypeEditor)));

        PropertyDescriptorCollection channelProps = colorProp.Converter.GetProperties(null, entry.ColorMultiplier, [BrowsableAttribute.Yes]);
        Assert.Equal(["R", "G", "B"], channelProps.Cast<PropertyDescriptor>().Select(p => p.Name).ToArray());

        var values = new Hashtable();
        foreach (PropertyDescriptor channel in channelProps)
            values[channel.Name] = channel.GetValue(entry.ColorMultiplier);
        values["G"] = 0.9f;

        colorProp.SetValue(entry, colorProp.Converter.CreateInstance(null, values));
        Assert.Equal(new Rgb(0.1f, 0.9f, 0.3f), entry.ColorMultiplier);
    }

    [Fact]
    public void AssetColorEditor_HandlesRgb_ClampsSwatchesAndSupportsOkCancelFlows()
    {
        AssetMetadataRegistration.EnsureRegistered();

        object registeredEditor = TypeDescriptor.GetEditor(typeof(Rgb), typeof(UITypeEditor));
        Assert.IsType<AssetColorEditor>(registeredEditor);

        // Channel clamping for swatch painting and dialog initialization: negative -> 0, >1 -> 255, NaN -> 0, opaque alpha 255
        Color clamped = AssetColorEditor.RgbToDrawingColor(new Rgb(-0.5f, 1.8f, float.NaN));
        Assert.Equal(0, clamped.R);
        Assert.Equal(255, clamped.G);
        Assert.Equal(0, clamped.B);
        Assert.Equal(255, clamped.A);

        Assert.True(AssetColorEditor.TryResolveSwatchColor(new Rgb(1f, 0f, 0.5f), out Color rgbSwatch));
        Assert.Equal(Color.FromArgb(255, 255, 0, 128), rgbSwatch);

        // EditValue OK for Rgb updates RGB from dialog selection
        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, Color.FromArgb(255, 0x33, 0x66, 0x99));
        });

        var existingRgb = new Rgb(1.5f, -0.25f, 0.5f);
        object editedRgbObj = okEditor.EditValue(null, null, existingRgb);
        var editedRgb = Assert.IsType<Rgb>(editedRgbObj);
        Assert.Equal(Color.FromArgb(255, 255, 0, 128), observedInitial);
        Assert.Equal(0x33 / 255f, editedRgb.R, 5);
        Assert.Equal(0x66 / 255f, editedRgb.G, 5);
        Assert.Equal(0x99 / 255f, editedRgb.B, 5);

        // EditValue Cancel for Rgb preserves original value (including HDR/negative channels)
        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
        Assert.Equal(existingRgb, Assert.IsType<Rgb>(cancelEditor.EditValue(null, null, existingRgb)));

        // Real GDI+ swatch rendering verification on Windows
        if (OperatingSystem.IsWindows())
        {
            var defaultEditor = new AssetColorEditor();
            using var bitmap = new Bitmap(16, 16);
            using var graphics = Graphics.FromImage(bitmap);
            var bounds = new Rectangle(0, 0, 16, 16);

            defaultEditor.PaintValue(new PaintValueEventArgs(null, new Rgb(2.0f, 0.0f, -1.0f), graphics, bounds));
            Color paintedRgb = bitmap.GetPixel(8, 8);
            Assert.Equal(255, paintedRgb.R);
            Assert.Equal(0, paintedRgb.G);
            Assert.Equal(0, paintedRgb.B);
        }
    }

    [Fact]
    public void AssetColorEditor_HandlesRgbaAndLegacyAssetColor_ClampsSwatchesAndPreservesAlpha()
    {
        AssetMetadataRegistration.EnsureRegistered();

        object registeredEditor = TypeDescriptor.GetEditor(typeof(Rgba), typeof(UITypeEditor));
        Assert.IsType<AssetColorEditor>(registeredEditor);

        // Channel clamping for swatch painting: negative -> 0, >1 -> 255, NaN -> 0
        Color clamped = AssetColorEditor.RgbaToDrawingColor(new Rgba(-0.5f, 1.8f, float.NaN, 0.5f));
        Assert.Equal(0, clamped.R);
        Assert.Equal(255, clamped.G);
        Assert.Equal(0, clamped.B);
        Assert.Equal(128, clamped.A);

        Assert.True(AssetColorEditor.TryResolveSwatchColor(new Rgba(1f, 0f, 0.5f, 1f), out Color rgbaSwatch));
        Assert.Equal(Color.FromArgb(255, 255, 0, 128), rgbaSwatch);

        var legacyColor = new AssetColor(0x11, 0x22, 0x33, 0x44);
        Assert.True(AssetColorEditor.TryResolveSwatchColor(legacyColor, out Color legacySwatch));
        Assert.Equal(Color.FromArgb(0x44, 0x11, 0x22, 0x33), legacySwatch);
        Assert.False(AssetColorEditor.TryResolveSwatchColor(null, out _));

        // EditValue OK for Rgba updates RGB and preserves existing alpha (even fractional / HDR)
        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, Color.FromArgb(255, 0x33, 0x66, 0x99));
        });

        var existingRgba = new Rgba(1f, 0f, 0f, 0.37f);
        object editedRgbaObj = okEditor.EditValue(null, null, existingRgba);
        var editedRgba = Assert.IsType<Rgba>(editedRgbaObj);
        Assert.Equal(Color.FromArgb(94, 255, 0, 0), observedInitial);
        Assert.Equal(0x33 / 255f, editedRgba.R, 5);
        Assert.Equal(0x66 / 255f, editedRgba.G, 5);
        Assert.Equal(0x99 / 255f, editedRgba.B, 5);
        Assert.Equal(0.37f, editedRgba.A);

        // EditValue Cancel for Rgba preserves original value
        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.Black));
        Assert.Equal(existingRgba, Assert.IsType<Rgba>(cancelEditor.EditValue(null, null, existingRgba)));

        // EditValue via IServiceProvider IColorDialogService for legacy AssetColor
        var serviceProvider = new SingleServiceProvider(typeof(IColorDialogService), new FakeColorDialogService(DialogResult.OK, Color.FromArgb(0xFF, 0x10, 0x20, 0x30)));
        var defaultEditor = new AssetColorEditor();
        var editedLegacy = Assert.IsType<AssetColor>(defaultEditor.EditValue(null, serviceProvider, legacyColor));
        Assert.Equal(0x10, editedLegacy.R);
        Assert.Equal(0x20, editedLegacy.G);
        Assert.Equal(0x30, editedLegacy.B);
        Assert.Equal(0x44, editedLegacy.A);
        Assert.NotSame(legacyColor, editedLegacy);
        Assert.Equal(0x11, legacyColor.R);
        Assert.Equal(0x22, legacyColor.G);
        Assert.Equal(0x33, legacyColor.B);
        Assert.Equal(0x44, legacyColor.A);

        // Null value handled safely
        Assert.Null(okEditor.EditValue(null, null, null));
        defaultEditor.PaintValue(null);

        // Real GDI+ swatch rendering verification on Windows
        if (OperatingSystem.IsWindows())
        {
            using var bitmap = new Bitmap(16, 16);
            using var graphics = Graphics.FromImage(bitmap);
            var bounds = new Rectangle(0, 0, 16, 16);

            defaultEditor.PaintValue(new PaintValueEventArgs(null, new Rgba(2.0f, 0.0f, -1.0f, 1.0f), graphics, bounds));
            Color paintedRgba = bitmap.GetPixel(8, 8);
            Assert.Equal(255, paintedRgba.R);
            Assert.Equal(0, paintedRgba.G);
            Assert.Equal(0, paintedRgba.B);

            defaultEditor.PaintValue(new PaintValueEventArgs(null, new AssetColor(0x12, 0x34, 0x56, 0xFF), graphics, bounds));
            Color paintedLegacy = bitmap.GetPixel(8, 8);
            Assert.Equal(0x12, paintedLegacy.R);
            Assert.Equal(0x34, paintedLegacy.G);
            Assert.Equal(0x56, paintedLegacy.B);
        }
    }

    [Fact]
    public void AssetColorEditor_EditValue_DoesNotRetainEditorService_AndReturnsOriginalValueWhenProviderIsNull()
    {
        var editor = new AssetColorEditor();

        WeakReference weakService = InvokeEditValueWithTransientEditorService(editor);

        for (int i = 0; i < 5 && weakService.IsAlive; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }

        Assert.False(weakService.IsAlive);

        // Subsequent EditValue calls with a null provider (and no custom picker) must return original values unchanged
        var originalAssetColor = new AssetColor(0x12, 0x34, 0x56, 0x78);
        object unchangedAssetColor = editor.EditValue(null, null, originalAssetColor);
        Assert.Equal(originalAssetColor, Assert.IsType<AssetColor>(unchangedAssetColor));

        var originalRgba = new Rgba(0.25f, 0.5f, 0.75f, 0.9f);
        object unchangedRgba = editor.EditValue(null, null, originalRgba);
        Assert.Equal(originalRgba, Assert.IsType<Rgba>(unchangedRgba));

        var originalRgb = new Rgb(0.25f, 0.5f, 0.75f);
        object unchangedRgb = editor.EditValue(null, null, originalRgb);
        Assert.Equal(originalRgb, Assert.IsType<Rgb>(unchangedRgb));

        // Unexpected object returned for IWindowsFormsEditorService must not throw InvalidCastException
        var unexpectedProvider = new SingleServiceProvider(typeof(IWindowsFormsEditorService), new object());
        Assert.Equal(originalAssetColor, Assert.IsType<AssetColor>(editor.EditValue(null, unexpectedProvider, originalAssetColor)));
        Assert.Equal(originalRgba, Assert.IsType<Rgba>(editor.EditValue(null, unexpectedProvider, originalRgba)));
        Assert.Equal(originalRgb, Assert.IsType<Rgb>(editor.EditValue(null, unexpectedProvider, originalRgb)));

        GC.KeepAlive(editor);
    }

    [Theory]
    [InlineData((byte)0x00)]
    [InlineData((byte)0x44)]
    [InlineData((byte)0x80)]
    [InlineData((byte)0xFF)]
    public void AssetColorEditor_ApplyDialogColorToAssetColor_AndEditValue_PreservesAlphaWithoutMutatingSeed(byte initialAlpha)
    {
        var seed = new AssetColor(0x11, 0x22, 0x33, initialAlpha);
        Color picked = Color.FromArgb(0xFF, 0xA1, 0xB2, 0xC3);

        // Direct helper preserves existing alpha and returns a new instance
        AssetColor applied = AssetColorEditor.ApplyDialogColorToAssetColor(seed, picked);
        Assert.NotSame(seed, applied);
        Assert.Equal(0xA1, applied.R);
        Assert.Equal(0xB2, applied.G);
        Assert.Equal(0xC3, applied.B);
        Assert.Equal(initialAlpha, applied.A);
        Assert.Equal(0x11, seed.R);
        Assert.Equal(0x22, seed.G);
        Assert.Equal(0x33, seed.B);
        Assert.Equal(initialAlpha, seed.A);

        // EditValue OK seeds dialog from existing ARGB, updates RGB, preserves alpha, and does not mutate seed
        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, picked);
        });

        var edited = Assert.IsType<AssetColor>(okEditor.EditValue(null, null, seed));
        Assert.Equal(Color.FromArgb(initialAlpha, 0x11, 0x22, 0x33), observedInitial);
        Assert.NotSame(seed, edited);
        Assert.Equal(0xA1, edited.R);
        Assert.Equal(0xB2, edited.G);
        Assert.Equal(0xC3, edited.B);
        Assert.Equal(initialAlpha, edited.A);
        Assert.Equal(0x11, seed.R);
        Assert.Equal(0x22, seed.G);
        Assert.Equal(0x33, seed.B);
        Assert.Equal(initialAlpha, seed.A);

        // EditValue Cancel leaves original value and instance unchanged
        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, Color.FromArgb(0xFF, 0xDE, 0xAD, 0xBE)));
        var cancelled = Assert.IsType<AssetColor>(cancelEditor.EditValue(null, null, seed));
        Assert.Same(seed, cancelled);
        Assert.Equal(0x11, cancelled.R);
        Assert.Equal(0x22, cancelled.G);
        Assert.Equal(0x33, cancelled.B);
        Assert.Equal(initialAlpha, cancelled.A);
    }

    [Fact]
    public void AssetColorEditor_NullAssetColorSeed_DefaultsAlphaTo255AndHandlesCancel()
    {
        Color picked = Color.FromArgb(0xFF, 0x12, 0x34, 0x56);

        // Direct helper with null existing seed defaults alpha to 255
        AssetColor applied = AssetColorEditor.ApplyDialogColorToAssetColor(null, picked);
        Assert.Equal(0x12, applied.R);
        Assert.Equal(0x34, applied.G);
        Assert.Equal(0x56, applied.B);
        Assert.Equal(0xFF, applied.A);

        // EditValue with AssetColor property context and null value seeds Color.White and defaults alpha to 255
        var holder = new AssetColorHolder { Color = null };
        PropertyDescriptor prop = TypeDescriptor.GetProperties(typeof(AssetColorHolder))[nameof(AssetColorHolder.Color)];
        var context = new SimpleContext(holder, prop);

        Color? observedInitial = null;
        var okEditor = new AssetColorEditor(initial =>
        {
            observedInitial = initial;
            return (DialogResult.OK, picked);
        });

        var edited = Assert.IsType<AssetColor>(okEditor.EditValue(context, null, null));
        Assert.Equal(Color.White, observedInitial);
        Assert.Equal(0x12, edited.R);
        Assert.Equal(0x34, edited.G);
        Assert.Equal(0x56, edited.B);
        Assert.Equal(0xFF, edited.A);

        var cancelEditor = new AssetColorEditor(_ => (DialogResult.Cancel, picked));
        Assert.Null(cancelEditor.EditValue(context, null, null));
    }

    private sealed class AssetColorHolder
    {
        public AssetColor Color { get; set; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference InvokeEditValueWithTransientEditorService(AssetColorEditor editor)
    {
        var transientService = new FakeWindowsFormsEditorService();
        var provider = new CompositeServiceProvider(
            (typeof(IWindowsFormsEditorService), transientService),
            (typeof(IColorDialogService), new FakeColorDialogService(DialogResult.OK, Color.FromArgb(0xFF, 0x11, 0x22, 0x33))));

        var editedAssetColor = Assert.IsType<AssetColor>(editor.EditValue(null, provider, new AssetColor(0x01, 0x02, 0x03, 0xFF)));
        Assert.Equal(0x11, editedAssetColor.R);
        Assert.Equal(0x22, editedAssetColor.G);
        Assert.Equal(0x33, editedAssetColor.B);

        var editedRgba = Assert.IsType<Rgba>(editor.EditValue(null, provider, new Rgba(0f, 0f, 0f, 0.4f)));
        Assert.Equal(0x11 / 255f, editedRgba.R, 5);
        Assert.Equal(0x22 / 255f, editedRgba.G, 5);
        Assert.Equal(0x33 / 255f, editedRgba.B, 5);
        Assert.Equal(0.4f, editedRgba.A);

        var editedRgb = Assert.IsType<Rgb>(editor.EditValue(null, provider, new Rgb(0f, 0f, 0f)));
        Assert.Equal(0x11 / 255f, editedRgb.R, 5);
        Assert.Equal(0x22 / 255f, editedRgb.G, 5);
        Assert.Equal(0x33 / 255f, editedRgb.B, 5);

        return new WeakReference(transientService);
    }

    [Fact]
    public void NestedEvilHopProperties_ExposeExpandableConvertersEditableChildrenAndSafeNullHandling()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // PlatformAsset.Motion (abstract base EvilHop.Assets.Motion with concrete runtime instance + null)
        var platform = new PlatformAsset { Motion = new EntityMotion.Mechanism() };
        PropertyDescriptor platMotionProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(platform))[nameof(PlatformAsset.Motion)];
        Assert.NotNull(platMotionProp);
        Assert.IsType<EvilHopPlatformMotionConverter>(platMotionProp.Converter);
        Assert.True(platMotionProp.Converter.GetPropertiesSupported());
        Assert.NotEmpty(platMotionProp.Converter.GetProperties(null, platform.Motion, [BrowsableAttribute.Yes]));
        Assert.Empty(platMotionProp.Converter.GetProperties(null, null, [BrowsableAttribute.Yes]));
        Assert.Equal(EvilHopPolymorphicSubtypeConverter<EvilHop.Assets.Motion>.NullDisplayLabel, platMotionProp.Converter.ConvertToString(null));

        // ButtonAsset.Motion
        var button = new ButtonAsset();
        PropertyDescriptor btnMotionProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(button))[nameof(ButtonAsset.Motion)];
        Assert.NotNull(btnMotionProp);
        Assert.IsType<EvilHopExpandableObjectConverter>(btnMotionProp.Converter);
        Assert.NotEmpty(btnMotionProp.Converter.GetProperties(null, button.Motion, [BrowsableAttribute.Yes]));

        // PendulumAsset.Motion
        var pendulum = new PendulumAsset();
        PropertyDescriptor pendMotionProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(pendulum))[nameof(PendulumAsset.Motion)];
        Assert.NotNull(pendMotionProp);
        Assert.IsType<EvilHopExpandableObjectConverter>(pendMotionProp.Converter);
        Assert.NotEmpty(pendMotionProp.Converter.GetProperties(null, pendulum.Motion, [BrowsableAttribute.Yes]));

        // VolumeAsset.Shape (abstract VolumeAsset.Bound with concrete Box containing Vector3 children)
        var volume = new VolumeAsset { Shape = new VolumeAsset.Bound.Box() };
        PropertyDescriptor shapeProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(volume))[nameof(VolumeAsset.Shape)];
        Assert.NotNull(shapeProp);
        Assert.IsType<EvilHopVolumeBoundConverter>(shapeProp.Converter);
        PropertyDescriptorCollection boxProps = shapeProp.Converter.GetProperties(null, volume.Shape, [BrowsableAttribute.Yes]);
        Assert.NotEmpty(boxProps);
        PropertyDescriptor vectorChild = boxProps.Cast<PropertyDescriptor>().FirstOrDefault(p => p.PropertyType == typeof(Vector3));
        Assert.NotNull(vectorChild);
        Assert.IsType<Vector3TypeConverter>(vectorChild.Converter);
        Assert.Empty(shapeProp.Converter.GetProperties(null, null, [BrowsableAttribute.Yes]));

        // TalkBoxDynamicAsset.AutoWait
        var talkBox = new TalkBoxDynamicAsset();
        PropertyDescriptor autoWaitProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(talkBox))[nameof(TalkBoxDynamicAsset.AutoWait)];
        Assert.NotNull(autoWaitProp);
        Assert.IsType<EvilHopExpandableObjectConverter>(autoWaitProp.Converter);
        Assert.NotEmpty(autoWaitProp.Converter.GetProperties(null, talkBox.AutoWait, [BrowsableAttribute.Yes]));
        Assert.Empty(autoWaitProp.Converter.GetProperties(null, null, [BrowsableAttribute.Yes]));

        // DuplicatorAsset.Template (nested Villain with Vector3 / AssetId / Rgba children)
        var duplicator = new DuplicatorAsset();
        PropertyDescriptor templateProp = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(duplicator))[nameof(DuplicatorAsset.Template)];
        Assert.NotNull(templateProp);
        Assert.IsType<EvilHopExpandableObjectConverter>(templateProp.Converter);
        PropertyDescriptorCollection templateChildren = templateProp.Converter.GetProperties(null, duplicator.Template, [BrowsableAttribute.Yes]);
        Assert.NotEmpty(templateChildren);
        PropertyDescriptor templatePos = templateChildren.Cast<PropertyDescriptor>().FirstOrDefault(p => p.PropertyType == typeof(Vector3));
        Assert.NotNull(templatePos);
        Assert.IsType<Vector3TypeConverter>(templatePos.Converter);
    }

    [Fact]
    public void CollectionEditorItems_ApplyMetadataOverridesAndRecursiveNestedExpansion()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // LightKitAsset.Light via CollectionEditorCoordinator.WrapItemIfNeeded
        var light = new LightKitAsset.Light();
        object wrappedLight = CollectionEditorCoordinator.WrapItemIfNeeded(light, isGenericAssetData: false);
        PropertyDescriptorCollection lightProps = TypeDescriptor.GetProperties(wrappedLight);
        PropertyDescriptor lightColor = lightProps[nameof(LightKitAsset.Light.Color)];
        PropertyDescriptor lightAt = lightProps[nameof(LightKitAsset.Light.At)];
        Assert.NotNull(lightColor);
        Assert.NotNull(lightAt);
        Assert.IsType<EvilHopRgbaTypeConverter>(lightColor.Converter);
        Assert.IsType<AssetColorEditor>(lightColor.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<Vector3TypeConverter>(lightAt.Converter);

        // FlyAsset.Key via CollectionEditorCoordinator.WrapItemIfNeeded
        var flyKey = new FlyAsset.Key();
        object wrappedKey = CollectionEditorCoordinator.WrapItemIfNeeded(flyKey, isGenericAssetData: false);
        PropertyDescriptorCollection keyProps = TypeDescriptor.GetProperties(wrappedKey);
        Assert.IsType<Vector3TypeConverter>(keyProps[nameof(FlyAsset.Key.Position)].Converter);
        Assert.IsType<Vector3TypeConverter>(keyProps[nameof(FlyAsset.Key.At)].Converter);
        Assert.IsType<Vector2TypeConverter>(keyProps[nameof(FlyAsset.Key.Aperture)].Converter);

        // PickupTypesAsset.Entry -> nested EvilHop.Primitives.Rgb struct uses EvilHopRgbTypeConverter + AssetColorEditor
        var pickupTypeEntry = new PickupTypesAsset.Entry { ColorMultiplier = new Rgb(0.1f, 0.2f, 0.3f) };
        object wrappedPickup = CollectionEditorCoordinator.WrapItemIfNeeded(pickupTypeEntry, isGenericAssetData: false);
        PropertyDescriptor rgbProp = TypeDescriptor.GetProperties(wrappedPickup)[nameof(PickupTypesAsset.Entry.ColorMultiplier)];
        Assert.NotNull(rgbProp);
        Assert.IsType<EvilHopRgbTypeConverter>(rgbProp.Converter);
        Assert.IsType<AssetColorEditor>(rgbProp.GetEditor(typeof(UITypeEditor)));
        var rgbContext = new SimpleContext(pickupTypeEntry, rgbProp);
        Assert.True(rgbProp.Converter.GetCreateInstanceSupported(rgbContext));
        object updatedRgb = rgbProp.Converter.CreateInstance(rgbContext, new Dictionary<string, object>
        {
            [nameof(Rgb.R)] = 0.4f,
            [nameof(Rgb.G)] = 0.5f,
            [nameof(Rgb.B)] = 0.6f
        });
        rgbProp.SetValue(pickupTypeEntry, updatedRgb);
        Assert.Equal(new Rgb(0.4f, 0.5f, 0.6f), pickupTypeEntry.ColorMultiplier);

        // UIMotionCommand.Color -> StartColor and EndColor use EvilHopRgbTypeConverter + AssetColorEditor
        var uiMotionColor = new UIMotionCommand.Color
        {
            StartColor = new Rgb(0.2f, 0.4f, 0.6f),
            EndColor = new Rgb(0.8f, 0.6f, 0.4f)
        };
        object wrappedUiMotionColor = CollectionEditorCoordinator.WrapItemIfNeeded(uiMotionColor, isGenericAssetData: false);
        PropertyDescriptorCollection uiMotionColorProps = TypeDescriptor.GetProperties(wrappedUiMotionColor);
        PropertyDescriptor startColorProp = uiMotionColorProps[nameof(UIMotionCommand.Color.StartColor)];
        PropertyDescriptor endColorProp = uiMotionColorProps[nameof(UIMotionCommand.Color.EndColor)];
        Assert.NotNull(startColorProp);
        Assert.NotNull(endColorProp);
        Assert.IsType<EvilHopRgbTypeConverter>(startColorProp.Converter);
        Assert.IsType<AssetColorEditor>(startColorProp.GetEditor(typeof(UITypeEditor)));
        Assert.IsType<EvilHopRgbTypeConverter>(endColorProp.Converter);
        Assert.IsType<AssetColorEditor>(endColorProp.GetEditor(typeof(UITypeEditor)));
    }

    [Fact]
    public void ExcludedAndLegacyProperties_RetainExistingEditorsBrowsabilityAndConverters()
    {
        AssetMetadataRegistration.EnsureRegistered();

        // Exclusions in IsConventionExpandableEvilHopType
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(int)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(string)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(AssetType)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(EvilHop.Assets.Layer)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(List<EvilHop.Assets.Link>)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(EvilHop.Assets.Link[])));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(ImmutableArray<Parameter>)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(ReadOnlyMemory<byte>)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(Memory<byte>)));
        Assert.False(AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(typeof(EvilHop.Assets.Physical.IEntityAsset)));

        // Links, Events, Layer, Physical, and table Entries
        var simp = new SimpleObjectAsset();
        PropertyDescriptorCollection simpProps = TypeDescriptor.GetProperties(typeof(SimpleObjectAsset));
        Assert.IsType<LinkListEditor>(simpProps[nameof(EvilBaseAsset.Links)].GetEditor(typeof(UITypeEditor)));
        Assert.False(simpProps[nameof(EvilAsset.Layer)].IsBrowsable);
        Assert.IsNotType<EvilHopExpandableObjectConverter>(simpProps[nameof(EvilAsset.Layer)].Converter);
        Assert.IsType<EvilHopPhysicalTypeConverter>(simpProps[nameof(SimpleObjectAsset.Physical)].Converter);

        var script = new ScriptAsset();
        PropertyDescriptor scriptEvents = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(script))[nameof(ScriptAsset.Events)];
        Assert.IsType<LinkListEditor>(scriptEvents.GetEditor(typeof(UITypeEditor)));
        Assert.IsNotType<EvilHopExpandableObjectConverter>(scriptEvents.Converter);

        var coll = new CollisionTableAsset();
        PropertyDescriptor collEntries = TypeDescriptor.GetProperties(DynamicTypeDescriptor.Create(coll))[nameof(CollisionTableAsset.Entries)];
        Assert.IsType<AssetPropertyCollectionEditor>(collEntries.GetEditor(typeof(UITypeEditor)));
        Assert.IsNotType<EvilHopExpandableObjectConverter>(collEntries.Converter);

        // Legacy AssetColor, AssetID, AssetId, GenericAssetDataContainer remain unchanged
        Assert.IsType<AssetColorTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetColor)));
        Assert.IsType<AssetColorEditor>(TypeDescriptor.GetEditor(typeof(AssetColor), typeof(UITypeEditor)));
        Assert.IsType<HexUIntTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetID)));
        Assert.IsType<AssetIDEditor>(TypeDescriptor.GetEditor(typeof(AssetID), typeof(UITypeEditor)));
        Assert.IsType<AssetIdHexUIntTypeConverter>(TypeDescriptor.GetConverter(typeof(AssetId)));
        Assert.IsType<AssetIDEditor>(TypeDescriptor.GetEditor(typeof(AssetId), typeof(UITypeEditor)));
        Assert.IsType<ExpandableObjectConverter>(TypeDescriptor.GetConverter(typeof(GenericAssetDataContainer)));
    }

    [Fact]
    public void ReflectionSweep_AllOptInEvilHopAssetTypesAndDynamicKinds_HaveExpectedDescriptors()
    {
        AssetMetadataRegistration.EnsureRegistered();

        MethodInfo createAssetMethod = typeof(EvilHopStoragePolicy).GetMethod(
            "CreateDefaultAsset",
            BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo createDynamicMethod = typeof(EvilHopStoragePolicy).GetMethod(
            "CreateDefaultDynamicAsset",
            BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(createAssetMethod);
        Assert.NotNull(createDynamicMethod);

        var inspectedAssetTypes = new HashSet<Type>();
        int vectorPropsChecked = 0;
        int rgbaPropsChecked = 0;
        int nestedEvilHopPropsChecked = 0;

        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            var instance = (EvilAsset)createAssetMethod.Invoke(null, [assetType]);
            Assert.NotNull(instance);
            inspectedAssetTypes.Add(instance.GetType());
            VerifyDescriptorProperties(DynamicTypeDescriptor.Create(instance), ref vectorPropsChecked, ref rgbaPropsChecked, ref nestedEvilHopPropsChecked);
        }

        foreach (DynamicKind dynamicKind in EvilHopStoragePolicy.OptInDynamicKinds)
        {
            var instance = (EvilAsset)createDynamicMethod.Invoke(null, [dynamicKind]);
            Assert.NotNull(instance);
            inspectedAssetTypes.Add(instance.GetType());
            VerifyDescriptorProperties(DynamicTypeDescriptor.Create(instance), ref vectorPropsChecked, ref rgbaPropsChecked, ref nestedEvilHopPropsChecked);
        }

        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);
        Assert.True(vectorPropsChecked > 0, "Expected at least one System.Numerics vector property across opt-in EvilHop assets.");
        Assert.True(rgbaPropsChecked > 0, "Expected at least one EvilHop.Primitives.Rgba property across opt-in EvilHop assets.");
        Assert.True(nestedEvilHopPropsChecked > 0, "Expected at least one convention-expanded nested EvilHop property across opt-in EvilHop assets.");
    }

    private static void VerifyDescriptorProperties(
        DynamicTypeDescriptor descriptor,
        ref int vectorPropsChecked,
        ref int rgbaPropsChecked,
        ref int nestedEvilHopPropsChecked)
    {
        foreach (PropertyDescriptor prop in TypeDescriptor.GetProperties(descriptor))
        {
            Type pt = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;

            if (pt == typeof(Vector2))
            {
                Assert.IsType<Vector2TypeConverter>(prop.Converter);
                vectorPropsChecked++;
            }
            else if (pt == typeof(Vector3))
            {
                Assert.IsType<Vector3TypeConverter>(prop.Converter);
                vectorPropsChecked++;
            }
            else if (pt == typeof(Vector4))
            {
                Assert.IsType<Vector4TypeConverter>(prop.Converter);
                vectorPropsChecked++;
            }
            else if (pt == typeof(Rgba))
            {
                Assert.IsType<EvilHopRgbaTypeConverter>(prop.Converter);
                Assert.IsType<AssetColorEditor>(prop.GetEditor(typeof(UITypeEditor)));
                rgbaPropsChecked++;
            }
            else if (pt == typeof(Rgb))
            {
                Assert.IsType<EvilHopRgbTypeConverter>(prop.Converter);
                Assert.IsType<AssetColorEditor>(prop.GetEditor(typeof(UITypeEditor)));
            }
            else if (pt == typeof(AssetId))
            {
                Assert.IsType<AssetIdHexUIntTypeConverter>(prop.Converter);
                Assert.IsType<AssetIDEditor>(prop.GetEditor(typeof(UITypeEditor)));
            }
            else if (AssetTypeDescriptionProvider.IsConventionExpandableEvilHopType(pt))
            {
                Assert.IsAssignableFrom<EvilHopExpandableObjectConverter>(prop.Converter);
                nestedEvilHopPropsChecked++;
            }
            else
            {
                Assert.IsNotAssignableFrom<EvilHopExpandableObjectConverter>(prop.Converter);
            }
        }
    }

    private sealed class SimpleContext(object instance, PropertyDescriptor propertyDescriptor) : ITypeDescriptorContext
    {
        public IContainer Container => null;
        public object Instance => instance;
        public PropertyDescriptor PropertyDescriptor => propertyDescriptor;
        public object GetService(Type serviceType) => null;
        public void OnComponentChanged() { }
        public bool OnComponentChanging() => true;
    }

    private sealed class SingleServiceProvider(Type serviceType, object service) : IServiceProvider
    {
        public object GetService(Type requestedType) => requestedType == serviceType ? service : null;
    }

    private sealed class FakeColorDialogService(DialogResult result, Color color) : IColorDialogService
    {
        public (DialogResult Result, Color Color) PickColor(Color initialColor) => (result, color);
    }

    private sealed class CompositeServiceProvider(params (Type ServiceType, object Service)[] services) : IServiceProvider
    {
        public object GetService(Type requestedType)
        {
            foreach (var (serviceType, service) in services)
            {
                if (requestedType == serviceType)
                    return service;
            }

            return null;
        }
    }

    private sealed class FakeWindowsFormsEditorService : IWindowsFormsEditorService
    {
        public void CloseDropDown() { }
        public void DropDownControl(Control control) { }
        public DialogResult ShowDialog(Form dialog) => DialogResult.Cancel;
    }
}
