using System.IO;
using SkiaSharp;

namespace CalendarPlanner;

internal static class CalendarIcon
{
    private static readonly Lazy<byte[]> Png=new(() =>
    {
        using var stream=typeof(CalendarIcon).Assembly.GetManifestResourceStream("CalendarPlanner.CalendarIcon")
            ?? throw new InvalidOperationException("日历图标资源缺失");
        using var memory=new MemoryStream();stream.CopyTo(memory);return memory.ToArray();
    });
    private static readonly Lazy<SKBitmap?> Bitmap=new(()=>SKBitmap.Decode(Png.Value));
    public static string DataUri=>"data:image/png;base64,"+Convert.ToBase64String(Png.Value);
    public static void Draw(SKCanvas canvas,SKRect target,byte alpha)
    {
        if(Bitmap.Value is not {} bitmap)return;
        using var paint=new SKPaint{IsAntialias=true,FilterQuality=SKFilterQuality.Medium,Color=SKColors.White.WithAlpha(alpha)};
        canvas.DrawBitmap(bitmap,target,paint);
    }
}
