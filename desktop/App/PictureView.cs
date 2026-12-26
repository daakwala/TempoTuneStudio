using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace TempoTuneStudio.Desktop;

/// <summary>Shows one picture at a time, upright and as large as fits.</summary>
public sealed class PictureView : Control
{
    private WriteableBitmap? bitmap;
    private PictureInfo? picture;

    /// <summary>Empties the view and prepares it for a file, or for none.</summary>
    public void Reset(PictureInfo? info)
    {
        picture = info;
        bitmap?.Dispose();
        bitmap = null;
        InvalidateVisual();
    }

    public void Show(VideoFrame frame)
    {
        bitmap ??= new WriteableBitmap(
            new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var target = bitmap.Lock())
        {
            var rowBytes = frame.Width * 4;
            for (var row = 0; row < frame.Height; row++)
            {
                Marshal.Copy(frame.Pixels, row * rowBytes, target.Address + row * target.RowBytes, rowBytes);
            }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (bitmap == null || picture == null) return;
        var sideways = picture.Rotation % 180 != 0;
        var shape = sideways ? 1 / picture.Shape : picture.Shape;
        var width = Math.Min(Bounds.Width, Bounds.Height * shape);
        var height = width / shape;
        if (sideways) (width, height) = (height, width);
        var transform = Matrix.CreateRotation(picture.Rotation * Math.PI / 180) *
            Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2);
        using (context.PushTransform(transform))
        {
            context.DrawImage(bitmap, new Rect(-width / 2, -height / 2, width, height));
        }
    }
}
