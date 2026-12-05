namespace CalendarPlanner;

public static class TimerSelection
{
    public const int MaxSeconds=99*3600+59*60+59;
    public static int Change(int value,int column,int direction)
    {
        int h=value/3600,m=value/60%60,s=value%60;
        switch(column)
        {
            case 0:h=(h+direction%100+100)%100;break;
            case 1:m=(m+direction%60+60)%60;break;
            case 2:s=(s+direction%60+60)%60;break;
            default:throw new ArgumentOutOfRangeException(nameof(column));
        }
        return h*3600+m*60+s;
    }
    public static string Text(int value)=>$"{value/3600:00}:{value/60%60:00}:{value%60:00}";
    public static int Parse(string text)
    {
        var parts=text.Split(':');
        if(parts.Length!=3 || parts.Any(p=>p.Length!=2 || p.Any(ch=>!char.IsAsciiDigit(ch))) ||
           !int.TryParse(parts[0],out int h)||!int.TryParse(parts[1],out int m)||!int.TryParse(parts[2],out int s)||
           h is <0 or >99 || m is <0 or >59 || s is <0 or >59 || h+m+s==0)
            throw new ArgumentException("请输入 00:00:01～99:59:59，格式 HH:mm:ss。");
        return h*3600+m*60+s;
    }
}

public sealed record StopwatchState
{
    public double ElapsedSeconds { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public double[] Laps { get; init; }=[];
    public bool Running=>StartedAt.HasValue;
    public TimeSpan Elapsed(DateTimeOffset now)=>TimeSpan.FromSeconds(Math.Max(0,ElapsedSeconds+
        (StartedAt is {} started?Math.Max(0,(now-started).TotalSeconds):0)));
    public static string Format(double seconds)
    {
        var time=TimeSpan.FromSeconds(Math.Max(0,seconds));
        return $"{(long)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds/10:00}";
    }
}

public static class WorldClocks
{
    public sealed record City(string Id,string Name,string WindowsId);
    public static readonly City[] Cities=
    [
        new("Asia/Shanghai","北京","China Standard Time"),
        new("Asia/Tokyo","东京","Tokyo Standard Time"),
        new("Europe/London","伦敦","GMT Standard Time"),
        new("Europe/Paris","巴黎","Romance Standard Time"),
        new("America/New_York","纽约","Eastern Standard Time"),
        new("America/Los_Angeles","洛杉矶","Pacific Standard Time"),
        new("Australia/Sydney","悉尼","AUS Eastern Standard Time"),
        new("Asia/Dubai","迪拜","Arabian Standard Time"),
        new("Asia/Singapore","新加坡","Singapore Standard Time"),
        new("Europe/Berlin","柏林","W. Europe Standard Time"),
        new("Europe/Moscow","莫斯科","Russian Standard Time"),
        new("Asia/Seoul","首尔","Korea Standard Time")
    ];
    public static readonly string[] Defaults=["Asia/Shanghai","Europe/London","Europe/Paris"];
    private static readonly Dictionary<string,TimeZoneInfo> zones=new(StringComparer.Ordinal);
    public static City? Find(string id)=>Cities.FirstOrDefault(c=>c.Id==id);
    public static DateTimeOffset Time(string id,DateTimeOffset now)
    {
        var city=Find(id)??throw new ArgumentException("不支持的城市。",nameof(id));
        lock(zones)
        {
            if(!zones.TryGetValue(id,out var zone))
            {
                try{zone=TimeZoneInfo.FindSystemTimeZoneById(city.Id);}
                catch(TimeZoneNotFoundException){zone=TimeZoneInfo.FindSystemTimeZoneById(city.WindowsId);}
                zones[id]=zone;
            }
            return TimeZoneInfo.ConvertTime(now,zone);
        }
    }
}
