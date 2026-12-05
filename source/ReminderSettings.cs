using System.Text.RegularExpressions;

namespace CalendarPlanner;

public enum DailyCueKind { Morning, Evening, Midnight }
public enum SoundKind { Schedule, Alarm }
public enum SoundChoice { SystemHint, SystemAlert, Custom }

public static class DailyCues
{
    private static readonly HashSet<string> Tokens=["时间","日期","农历","节日","节气","日程","下一项"];
    public static readonly DailyCueKind[] Kinds=[DailyCueKind.Morning,DailyCueKind.Evening,DailyCueKind.Midnight];
    public static string Label(DailyCueKind kind)=>kind switch
    {DailyCueKind.Morning=>"早晨提醒",DailyCueKind.Evening=>"晚间提醒",_=>"跨夜提醒"};
    public static int DefaultMinute(DailyCueKind kind)=>kind switch
    {DailyCueKind.Morning=>8*60,DailyCueKind.Evening=>20*60,_=>0};
    public static int ParseMinute(string text)
    {
        if(!TimeOnly.TryParseExact(text,"HH:mm",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var time))
            throw new ArgumentException("请输入 00:00～23:59，格式为 HH:mm。");
        return time.Hour*60+time.Minute;
    }
    public static string TimeText(int minute)=>$"{minute/60:00}:{minute%60:00}";
    public static string DefaultTitle(DailyCueKind kind)=>(kind switch
    {DailyCueKind.Morning=>"早安",DailyCueKind.Evening=>"晚上好",_=>"新的一天"})+" · {时间}";
    public static string DefaultBody(DailyCueKind kind)=>"{日期} · 农历{农历} · {日程} · {节日}";
    public static void ValidateContent(string title,string body)
    {
        if(string.IsNullOrWhiteSpace(title)||title.Length>80||body.Length>240)
            throw new ArgumentException("标题需要 1～80 字，正文最多 240 字。");
        if(title.Contains('\n')||title.Contains('\r')||body.Contains('\n')||body.Contains('\r'))
            throw new ArgumentException("消息只能显示一行，请删除换行符。");
        foreach(Match match in Regex.Matches(title+body,@"\{([^{}]+)\}"))
            if(!Tokens.Contains(match.Groups[1].Value))throw new ArgumentException("不支持占位符 "+match.Value+"。");
    }
    public static DailyCueKind? Due(DateTime now,Func<DailyCueKind,bool> enabled,
        Func<DailyCueKind,int> minute,Func<DailyCueKind,string> lastDate)
    {
        foreach(var kind in Kinds)
            if(enabled(kind) && minute(kind)==now.Hour*60+now.Minute && lastDate(kind)!=now.ToString("yyyyMMdd"))
                return kind;
        return null;
    }
    public static (string Title,string Body) Brief(DailyCueKind kind,DateTime now,CalendarEntry[] entries,
        string? titleTemplate=null,string? bodyTemplate=null)
    {
        titleTemplate??=DefaultTitle(kind);bodyTemplate??=DefaultBody(kind);
        ValidateContent(titleTemplate,bodyTemplate);
        var day=kind==DailyCueKind.Evening?CalendarBounds.AddDays(now.Date,1):now.Date;
        var agenda=CalendarRules.Agenda(entries,day,CalendarBounds.AddDays(day,1).AddTicks(-1));
        var festival=Festivals.Upcoming(now.Date,30).FirstOrDefault();
        var term=SolarTerms.On(now.Date);
        if(term.Length==0)term=SolarTerms.Upcoming(CalendarBounds.AddDays(now.Date,1),20);
        var next=agenda.FirstOrDefault(o=>day>now.Date || o.Start>=now)??agenda.FirstOrDefault();
        string Resolve(Match m)=>m.Groups[1].Value switch
        {
            "时间"=>now.ToString("HH:mm"),
            "日期"=>now.ToString("M月d日")+" 星期"+"日一二三四五六"[(int)now.DayOfWeek],
            "农历"=>Lunar.Text(now),
            "节日"=>festival.Name?.Length>0?festival.Name+(festival.Date==now.Date?"":$" {festival.Date:MM-dd}"):"近期无节日",
            "节气"=>term,
            "日程"=>$"{(kind==DailyCueKind.Evening?"明日":"今日")}{agenda.Length}项日程",
            "下一项"=>next is null?"暂无安排":next.TimeLabel+" "+next.Entry.Title,
            _=>m.Value
        };
        return (Regex.Replace(titleTemplate,@"\{([^{}]+)\}",Resolve),
            Regex.Replace(bodyTemplate,@"\{([^{}]+)\}",Resolve));
    }
}
