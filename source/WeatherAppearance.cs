using SkiaSharp;

namespace CalendarPlanner;

internal static class WeatherAppearance
{
    internal static readonly SKColor SayingLine=new(190,145,75);
    internal static bool HasAlert(string weather)=>
        weather.StartsWith("⚠ ",StringComparison.Ordinal) || weather.StartsWith("红色预警",StringComparison.Ordinal) ||
        weather.StartsWith("橙色预警",StringComparison.Ordinal) || weather.StartsWith("黄色预警",StringComparison.Ordinal) ||
        weather.StartsWith("蓝色预警",StringComparison.Ordinal) || weather.StartsWith("天气预警",StringComparison.Ordinal);
    internal static string DisplayWeather(string weather)
    {
        int separator=weather.IndexOf(" · ",StringComparison.Ordinal);
        return HasAlert(weather) && separator>=0
            ?weather[(separator+3)..]+" · "+weather[..separator].Replace("⚠ ","") :weather;
    }
    internal static SKColor DecorationColor(string weather)=>Palette(weather,new(145,155,170));

    // Reuse the caller's paint; decorate the visible (possibly ellipsized) text only.
    internal static void Decorate(SKCanvas canvas,SKPaint paint,string visible,float x,float baseline,
        SKColor color,byte alpha,bool alert)
    {
        if(visible.Length==0)return;
        var oldColor=paint.Color;var oldStyle=paint.Style;float oldWidth=paint.StrokeWidth;
        paint.Color=color.WithAlpha(alpha);paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=1.5f;
        float right=x+paint.MeasureText(visible);
        if(alert)canvas.DrawRoundRect(new SKRect(x-3,baseline+paint.FontMetrics.Ascent-3,right+3,baseline+4),3,3,paint);
        else canvas.DrawLine(x,baseline+4,right,baseline+4,paint);
        paint.Color=oldColor;paint.Style=oldStyle;paint.StrokeWidth=oldWidth;
    }

    internal static int AlertRank(string level)
    {
        if(level.Contains("红") || level.Contains("red",StringComparison.OrdinalIgnoreCase))return 4;
        if(level.Contains("橙") || level.Contains("orange",StringComparison.OrdinalIgnoreCase))return 3;
        if(level.Contains("黄") || level.Contains("yellow",StringComparison.OrdinalIgnoreCase))return 2;
        if(level.Contains("蓝") || level.Contains("blue",StringComparison.OrdinalIgnoreCase))return 1;
        return 0;
    }

    // The host has already sampled/interpolated the backdrop. Use its text
    // polarity instead of assuming BackgroundColor represents the glass below.
    internal static SKColor ReadableAccent(SKColor accent,SKColor hostText)
    {
        float brightness=(.2126f*hostText.Red+.7152f*hostText.Green+.0722f*hostText.Blue)/255f;
        float scale=.35f+.65f*brightness;
        return new((byte)MathF.Round(accent.Red*scale),(byte)MathF.Round(accent.Green*scale),
            (byte)MathF.Round(accent.Blue*scale),accent.Alpha);
    }
    internal static SKColor Saying(SKColor hostText)=>ReadableAccent(new(230,205,165),hostText);

    internal static SKColor Color(string weather,SKColor fallback)=>ReadableAccentColor(weather,fallback);
    private static SKColor ReadableAccentColor(string weather,SKColor fallback)
    {
        var accent=Palette(weather,fallback);
        return accent==fallback?fallback:ReadableAccent(accent,fallback);
    }
    private static SKColor Palette(string weather,SKColor fallback)
    {
        if(HasAlert(weather))
        {
            string alert=weather.Split(" · ")[0];
            return AlertRank(alert) switch
            {
                4=>new(255,115,115),
                3=>new(255,175,90),
                2=>new(250,220,105),
                1=>new(125,190,255),
                _=>new(255,190,115)
            };
        }
        // The city precedes the first space. Match the condition, not city names.
        string condition=weather[(weather.IndexOf(' ')+1)..];
        if(condition.Contains('雷'))return new(200,165,255);
        if(condition.Contains('雪') || condition.Contains('冰'))return new(175,225,245);
        if(condition.Contains('雨'))return new(140,205,255);
        if(condition.Contains('雾') || condition.Contains('霾') || condition.Contains('沙'))return new(215,190,155);
        if(condition.Contains('云') || condition.Contains('阴'))return new(195,205,220);
        if(condition.Contains('晴'))return new(255,215,130);
        return fallback;
    }
}

// 次级文字配色方案。Auto 由宿主背景色推断：玻璃(alpha=0)维持原样，
// 实体/亚克力按底色明暗选黑/白方案；其余三档由用户手动指定。
public enum BackdropTone { Auto=0, Glass=1, DarkOpaque=2, LightOpaque=3 }

// 次级文字配色：三套方案 + 自动识别。
//   Glass（液态玻璃）→ 跟随宿主主文字色明暗：浅底黑字用深灰55，深底白字用浅灰200；
//     玻璃拿不到底色(alpha=0)，但 TextColor 逐帧自适应壁纸，用它判断即可避免灰底同色看不见。
//   LightOpaque（实体/亚克力白底）→ 深灰55；DarkOpaque（黑底）→ 浅灰200。
// 主文字色与天气/一言装饰色另走各自路径，不受此处影响。
internal static class ThemeText
{
    internal static readonly SKColor SecondaryDark=new(55,55,55);
    internal static readonly SKColor SecondaryLight=new(200,200,200);
    // 深色字基准，供折叠态等只认颜色的调用点读取。
    internal static SKColor IslandSecondary=>SecondaryDark;

    // 由插件注入当前用户选择；未注入时按自动识别（测试桩即走此默认）。
    private static Func<BackdropTone> toneProvider=()=>BackdropTone.Auto;
    internal static void BindTone(Func<BackdropTone> provider)=>toneProvider=provider??(()=>BackdropTone.Auto);

    internal static BackdropTone Resolve(BackdropTone mode,NotchPeninsula.Plugins.RenderTheme theme)
    {
        if(mode!=BackdropTone.Auto)return mode;
        // 玻璃材质下宿主给的底色 alpha=0 —— 维持原方案；
        // 实体/亚克力底色不透明，按亮度区分白底/黑底。
        if(theme.BackgroundColor.Alpha==0)return BackdropTone.Glass;
        float luma=(.2126f*theme.BackgroundColor.Red+.7152f*theme.BackgroundColor.Green+.0722f*theme.BackgroundColor.Blue)/255f;
        return luma>=0.5f?BackdropTone.LightOpaque:BackdropTone.DarkOpaque;
    }
    internal static bool TextOnDark(NotchPeninsula.Plugins.RenderTheme theme)
    {
        float luma=(.2126f*theme.TextColor.Red+.7152f*theme.TextColor.Green+.0722f*theme.TextColor.Blue)/255f;
        return luma>=0.5f;   // 主文字偏白 → 底偏深
    }
    internal static SKColor Secondary(NotchPeninsula.Plugins.RenderTheme theme,byte alpha)
    {
        var tone=Resolve(toneProvider(),theme);
        bool dark=tone switch
        {
            BackdropTone.DarkOpaque=>true,
            BackdropTone.LightOpaque=>false,
            _=>TextOnDark(theme)   // Glass / Auto 且玻璃：跟随宿主主文字色明暗
        };
        var c=dark?SecondaryLight:SecondaryDark;
        return new(c.Red,c.Green,c.Blue,alpha);
    }
    // 兼容旧调用：只有宿主文字色时按明度推断（无底色信息），主要用于缓存键与测试。
    internal static SKColor Secondary(SKColor hostText)
        =>new(SecondaryDark.Red,SecondaryDark.Green,SecondaryDark.Blue,hostText.Alpha);
}
