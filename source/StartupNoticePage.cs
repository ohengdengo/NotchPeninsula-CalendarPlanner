using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

// The official detail page provides a shared date/weather heading,
// followed by the calendar summary and the optional saying.
internal sealed class StartupNoticePage(
    (string Title,string Calendar,string Weather,string Saying) content,
    int seconds,Action openCalendar) : IDetailPage
{
    private readonly float Width=ContentWidth(content);
    private static float ContentWidth((string Title,string Calendar,string Weather,string Saying) value)
    {
        using var measure=new SKPaint{Typeface=WidgetKit.Typeface(TextWeight.Bold),TextSize=17};
        float width=measure.MeasureText(value.Title)+measure.MeasureText(value.Weather)+46;
        measure.Typeface=WidgetKit.Typeface();measure.TextSize=13;
        width=Math.Max(width,Math.Max(measure.MeasureText(value.Calendar),measure.MeasureText(value.Saying))+32);
        return Math.Clamp(MathF.Ceiling(width),520,900);
    }
    private int RowCount=>1+(content.Calendar.Length>0?1:0)+
        (content.Saying.Length>0?1:0);
    public float MeasureWidth()=>Width;
    public float MeasureHeight()=>22+RowCount*27;
    public TimeSpan AutoCollapseDelay=>TimeSpan.FromSeconds(seconds);

    public void Draw(SKCanvas canvas,SKRect rect,WidgetFrame frame)
    {
        float width=MeasureWidth(),height=MeasureHeight();
        float scale=Math.Min(1,Math.Min(rect.Width/width,rect.Height/height));
        if(scale<=0 || !float.IsFinite(scale))return;
        canvas.Save();
        try
        {
            canvas.ClipRect(rect);
            canvas.Translate(rect.MidX,rect.MidY);
            canvas.Scale(scale);
            canvas.Translate(-width/2,-height/2);
            using var paint=new SKPaint{IsAntialias=true};
            float y=32;
            void Row(string value,float size,bool bold,SKColor color,float x=16,bool advance=true,SKColor? decoration=null,bool alert=false)
            {
                if(value.Length==0)return;
                paint.Typeface=WidgetKit.Typeface(bold?TextWeight.Bold:TextWeight.Normal);
                paint.TextSize=size;
                paint.Color=color.WithAlpha(frame.Alpha);
                float limit=width-19-x;
                while(value.Length>1 && paint.MeasureText(value)>limit)
                    value=value[..^2]+"…";
                canvas.DrawText(value,x,y+frame.TextOffsetY,paint);
                if(decoration is {} line)WeatherAppearance.Decorate(canvas,paint,value,x,y+frame.TextOffsetY,line,frame.Alpha,alert);
                if(advance)y+=27;
            }
            Row(content.Title,17,true,frame.Theme.TextColor,advance:content.Weather.Length==0);
            if(content.Weather.Length>0)
            {
                float weatherX=16+paint.MeasureText(content.Title)+14;
                Row(WeatherAppearance.DisplayWeather(content.Weather),17,true,frame.Theme.TextColor,weatherX,decoration:WeatherAppearance.DecorationColor(content.Weather),alert:WeatherAppearance.HasAlert(content.Weather));
            }
            Row(content.Calendar,13,false,ThemeText.Secondary(frame.Theme,frame.Alpha));
            Row(content.Saying,13,false,frame.Theme.TextColor,decoration:WeatherAppearance.SayingLine);
        }
        finally{canvas.Restore();}
    }
    public WidgetHit HitTest(float x,float y,SKRect rect)=>
        x>=0 && y>=0 && x<=rect.Width && y<=rect.Height?new("open"):WidgetHit.None;
    public void OnAction(string? action,float x,float y)
    {
        if(action=="open")openCalendar();
    }
}
