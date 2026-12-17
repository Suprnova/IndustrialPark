using System;
using SharpDX;
using SharpDX.DXGI;
using SharpDX.Direct2D1;
using SharpDX.Mathematics.Interop;

namespace IndustrialPark;

/// <summary>
/// Permit to draw font
/// </summary>
public class Sharp2D : IDisposable
{
    /// <summary>
    /// Device reference
    /// </summary>
    public SharpDevice Device { get; private set; }

    /// <summary>
    /// Direct3D Render Target
    /// </summary>
    public RenderTarget Direct2DRenderTarget
    {
        get
        {
            return _direct2DRenderTarget;
        }
        set
        {
            _direct2DRenderTarget = value;
        }
    }

    private SharpDX.DirectWrite.TextFormat _directWriteTextFormat;
    private SharpDX.Direct2D1.SolidColorBrush _directWriteFontColor;
    private SharpDX.Direct2D1.RenderTarget _direct2DRenderTarget;


    private string _fontName = "Arial";
    private int _fontSize = 18;
    private Color _fontColor = Color.Red;
    private int initialWidth;
    private int initialHeight;

    /// <summary>
    /// Create a batch manager for drawing text and sprite
    /// </summary>
    /// <param name="device">Device pointer</param>
    internal Sharp2D(SharpDevice device)
    {
        Device = device;
        initialHeight = device.Control.Height;
        initialWidth = device.Control.Width;
    }


    /// <summary>
    /// Begin a 2D drawing session
    /// </summary>
    public void Begin()
    {
        _direct2DRenderTarget?.BeginDraw();
    }

    /// <summary>
    /// End drawing session
    /// </summary>
    public void End()
    {
        _direct2DRenderTarget?.EndDraw();
        Device?.InvalidatePipelineStateCache();
    }

    /// <summary>
    /// Release all resources
    /// </summary>
    internal void Release()
    {
        Utilities.Dispose(ref _directWriteTextFormat);
        Utilities.Dispose(ref _directWriteFontColor);
        Utilities.Dispose(ref _direct2DRenderTarget);
    }

    /// <summary>
    /// Update all resources
    /// </summary>
    /// <param name="backBuffer">BackBuffer</param>
    internal void UpdateResources(SharpDX.Direct3D11.Texture2D backBuffer)
    {
        Release();

        using var d2dFactory = new SharpDX.Direct2D1.Factory();
        using var d2dSurface = backBuffer.QueryInterface<Surface>();
        _direct2DRenderTarget = new SharpDX.Direct2D1.RenderTarget(d2dFactory, d2dSurface, new SharpDX.Direct2D1.RenderTargetProperties(new SharpDX.Direct2D1.PixelFormat(Format.Unknown, SharpDX.Direct2D1.AlphaMode.Premultiplied)));

        if (initialWidth <= 0 && _direct2DRenderTarget.Size.Width > 0)
            initialWidth = (int)_direct2DRenderTarget.Size.Width;
        if (initialHeight <= 0 && _direct2DRenderTarget.Size.Height > 0)
            initialHeight = (int)_direct2DRenderTarget.Size.Height;

        InitFont();
    }

    /// <summary>
    /// Set font parameters
    /// </summary>
    /// <param name="fontColor">Font Color</param>
    /// <param name="fontName">Font Name</param>
    /// <param name="fontSize">Font Size</param>
    public void SetFont(Color fontColor, string fontName, int fontSize)
    {
        _fontColor = fontColor;
        _fontName = fontName;
        _fontSize = fontSize;

        InitFont();
    }

    private void InitFont()
    {
        Utilities.Dispose(ref _directWriteTextFormat);
        Utilities.Dispose(ref _directWriteFontColor);

        if (_direct2DRenderTarget == null)
            return;

        using var directWriteFactory = new SharpDX.DirectWrite.Factory();
        _directWriteTextFormat = new SharpDX.DirectWrite.TextFormat(directWriteFactory, _fontName, _fontSize) { TextAlignment = SharpDX.DirectWrite.TextAlignment.Leading, ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Near };
        _directWriteFontColor = new SharpDX.Direct2D1.SolidColorBrush(_direct2DRenderTarget, _fontColor);
    }

    internal static float ScaleOverlayCoordinate(int coordinate, float targetExtent, int referenceExtent) =>
        referenceExtent > 0 && targetExtent > 0f
            ? coordinate * targetExtent / referenceExtent
            : coordinate;

    /// <summary>
    /// Draw text
    /// </summary>
    /// <param name="text">Text</param>
    /// <param name="x">Left position</param>
    /// <param name="y">Top position</param>
    /// <param name="width">Max width</param>
    /// <param name="height">Max heigh</param>
    public void DrawString(string text, int x, int y)
    {
        if (_direct2DRenderTarget == null)
            return;

        if (initialWidth <= 0 && _direct2DRenderTarget.Size.Width > 0)
            initialWidth = (int)_direct2DRenderTarget.Size.Width;
        if (initialHeight <= 0 && _direct2DRenderTarget.Size.Height > 0)
            initialHeight = (int)_direct2DRenderTarget.Size.Height;

        float scaledX = ScaleOverlayCoordinate(x, _direct2DRenderTarget.Size.Width, initialWidth);
        float scaledY = ScaleOverlayCoordinate(y, _direct2DRenderTarget.Size.Height, initialHeight);
        _direct2DRenderTarget.DrawText(text, _directWriteTextFormat, new RawRectangleF(scaledX, scaledY, _direct2DRenderTarget.Size.Width, _direct2DRenderTarget.Size.Height), _directWriteFontColor);
    }

    /// <summary>
    /// Dispose
    /// </summary>
    public void Dispose()
    {
        Release();
    }


}