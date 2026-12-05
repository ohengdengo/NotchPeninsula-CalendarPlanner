using System.IO;
using System.Globalization;
using System.Text.Json;

namespace CalendarPlanner;

public enum RepeatRule { None, Daily, Weekdays, Weekly, Monthly, Yearly, LunarYearly }
public enum ReminderMode { None, Island, IslandSound, PopupSound }
internal static class CalendarBounds
{
    public static DateTime AddDays(DateTime date,int days)
        => days>0 && date.Date>DateTime.MaxValue.Date.AddDays(-days)?DateTime.MaxValue:date.Date.AddDays(days);
}
public sealed record CalendarEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Revision { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = "";
    public string Place { get; init; } = "";
    public string Notes { get; init; } = "";
    public bool Important { get; init; }
    public bool AllDay { get; init; }
    public DateTime Start { get; init; } = DateTime.Today.AddHours(9);
    public DateTime End { get; init; } = DateTime.Today.AddHours(10);
    public RepeatRule Repeat { get; init; }
    public ReminderMode Reminder { get; init; } = ReminderMode.Island;
    public int AdvanceMinutes { get; init; } = 10;
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 120) throw new ArgumentException("标题需要 1～120 个字符。");
        if (Place.Length > 200 || Notes.Length > 4000) throw new ArgumentException("地点最多 200 字，说明最多 4000 字。");
        if (End < Start) throw new ArgumentException("结束不能早于开始。");
        if (End - Start > TimeSpan.FromDays(366)) throw new ArgumentException("单次日程跨度不能超过 366 天。");
        if (AdvanceMinutes < 0 || AdvanceMinutes > 10080) throw new ArgumentException("提前提醒范围为 0～10080 分钟（7 天）。");
        if (!Enum.IsDefined(Repeat) || !Enum.IsDefined(Reminder)) throw new ArgumentException("不支持的重复或提醒方式。");
        if (Repeat == RepeatRule.LunarYearly && !Important) throw new ArgumentException("农历每年重复仅用于重要日。");
        if (string.IsNullOrEmpty(Id) || string.IsNullOrEmpty(Revision)) throw new ArgumentException("日程标识无效。");
    }
}
public sealed record Occurrence(CalendarEntry Entry, DateTime Start, DateTime End)
{
    public DateTime Due => (Entry.AllDay || Entry.Important ? Start.Date.AddHours(9) : Start).AddMinutes(-Entry.AdvanceMinutes);
    public string Key => $"{Entry.Id}:{Entry.Revision}:{Start:yyyyMMddHHmmss}";
    public string TimeLabel => Entry.Important ? "重要日" : Entry.AllDay ? "全天" : Start.ToString("HH:mm") + "–" + (End.Date == Start.Date ? End.ToString("HH:mm") : End.ToString("MM-dd HH:mm"));
}
public static class Lunar
{
    // Framework calendar supports 1901-02-19 through 2101-01-28.
    [ThreadStatic] private static ChineseLunisolarCalendar? calendar;
    private static ChineseLunisolarCalendar Calendar => calendar??=new();
    private static readonly string[] Months=["正","二","三","四","五","六","七","八","九","十","冬","腊"];
    private static readonly string[] Digits=["一","二","三","四","五","六","七","八","九","十"];
    public static (int Year, int Month, int Day, bool Leap) Parts(DateTime date)
    {
        if(date.Year is <1902 or >2099)
        {
            var l=tyme.solar.SolarDay.FromYmd(date.Year,date.Month,date.Day).GetLunarDay();
            return (l.Year,Math.Abs(l.Month),l.Day,l.Month<0);
        }
        var c = Calendar; int y=c.GetYear(date), m=c.GetMonth(date), leap=c.GetLeapMonth(y);
        return (y, leap>0 && m>=leap ? m-1:m, c.GetDayOfMonth(date), leap>0 && m==leap);
    }
    public static string Text(DateTime date)
    {
        var p=Parts(date);
        string d=p.Day switch {10=>"初十",20=>"二十",30=>"三十",_ => (p.Day<10?"初":p.Day<20?"十":"廿")+Digits[(p.Day-1)%10]};
        return (p.Leap?"闰":"")+Months[p.Month-1]+"月"+d;
    }
    public static DateTime? Anniversary(DateTime anchor, int lunarYear)
    {
        var p=Parts(anchor); var c=Calendar;
        if(lunarYear<1 || lunarYear>9999) return null;
        if(lunarYear is <1901 or >2100)
        {
            int selectedMonth= p.Leap && tyme.lunar.LunarYear.FromYear(lunarYear).LeapMonth==p.Month ? -p.Month:p.Month;
            var m=tyme.lunar.LunarMonth.FromYm(lunarYear,selectedMonth);
            var s=tyme.lunar.LunarDay.FromYmd(lunarYear,selectedMonth,Math.Min(p.Day,m.DayCount)).GetSolarDay();
            return s.Year is >=1 and <=9999?new DateTime(s.Year,s.Month,s.Day):null;
        }
        int leap=c.GetLeapMonth(lunarYear), month=p.Month;
        // A leap-month birthday uses the regular month in years without the matching leap month.
        if(p.Leap && leap==p.Month+1) month=leap;
        else if(leap>0 && month>=leap) month++;
        int day=Math.Min(p.Day,c.GetDaysInMonth(lunarYear,month));
        return c.ToDateTime(lunarYear,month,day,0,0,0,0);
    }
    public static string Festival(DateTime date)=>Festivals.On(date);
    public static string Upcoming(DateTime date) => string.Join("  /  ",Enumerable.Range(0,61).Select(i=>CalendarBounds.AddDays(date,i)).Distinct()
        .Select(d=>(Date:d,Name:string.Join(" · ",new[]{Festival(d),SolarTerms.On(d)}.Where(s=>s.Length>0))))
        .Where(x=>x.Name.Length>0).Take(3).Select(x=>$"{x.Name} {x.Date:MM-dd}"));
}
public static class CalendarRules
{
    public static IEnumerable<Occurrence> Between(CalendarEntry e, DateTime from, DateTime to,CancellationToken stop=default)
    {
        var duration=e.End-e.Start;
        if(to<from) yield break;
        stop.ThrowIfCancellationRequested();
        if(e.Repeat==RepeatRule.None)
        {
            if(e.Start<=to && e.End>=from)yield return new(e,e.Start,e.End);
            yield break;
        }
        // Include events which began before the visible interval but overlap it.
        DateTime begin=new(Math.Max(0,from.Date.Ticks-(long)Math.Ceiling(duration.TotalDays)*TimeSpan.TicksPerDay),from.Kind);
        if(begin<e.Start.Date) begin=e.Start.Date;
        // An annual event has at most one candidate per year. Lunar conversion
        // for every day of a 400-day important-date query was particularly costly.
        if(e.Repeat is RepeatRule.Yearly or RepeatRule.LunarYearly)
        {
            int first=e.Repeat==RepeatRule.LunarYearly?Math.Max(1,begin.Year-1):begin.Year;
            int last=e.Repeat==RepeatRule.LunarYearly?Math.Min(9999,to.Year+1):to.Year;
            for(int year=first;year<=last;year++)
            {
                stop.ThrowIfCancellationRequested();
                DateTime? date=e.Repeat==RepeatRule.LunarYearly?Lunar.Anniversary(e.Start,year):
                    e.Start.Day<=DateTime.DaysInMonth(year,e.Start.Month)?new DateTime(year,e.Start.Month,e.Start.Day):null;
                if(date is not {} day || day<begin || day>to.Date)continue;
                long ticks=day.Ticks+e.Start.TimeOfDay.Ticks;
                if(ticks>DateTime.MaxValue.Ticks-duration.Ticks)continue;
                var occurrence=new Occurrence(e,new DateTime(ticks,from.Kind),new DateTime(ticks+duration.Ticks,from.Kind));
                if(occurrence.Start<=to && occurrence.End>=from)yield return occurrence;
            }
            yield break;
        }
        for(var d=begin;d<=to.Date;d=d==DateTime.MaxValue.Date?DateTime.MaxValue:d.AddDays(1))
        {
            stop.ThrowIfCancellationRequested();
            bool match=e.Repeat switch
            {
                RepeatRule.None=>d==e.Start.Date,
                RepeatRule.Daily=>true,
                RepeatRule.Weekdays=>d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday,
                RepeatRule.Weekly=>d.DayOfWeek==e.Start.DayOfWeek,
                RepeatRule.Monthly=>d.Day==e.Start.Day,
                _=>false
            };
            if(!match) continue;
            var start=d+e.Start.TimeOfDay; var end=start+duration;
            if(start<=to && end>=from) yield return new(e,start,end);
        }
    }
    public static Occurrence[] Agenda(IEnumerable<CalendarEntry> entries, DateTime from, DateTime to,CancellationToken stop=default) => entries.SelectMany(e=>Between(e,from,to,stop)).OrderBy(e=>e.Start).ThenBy(e=>e.Entry.Title,StringComparer.Ordinal).ToArray();
    public static Occurrence[] Due(IEnumerable<CalendarEntry> entries, IReadOnlyDictionary<string,DateTime> fired, DateTime now) => entries.Where(e=>e.Reminder!=ReminderMode.None)
        .SelectMany(e=>Between(e,now.AddDays(-2),now.AddDays(8)))
        .Where(o=>o.Due<=now && o.Due>=now.AddHours(-24) && !fired.ContainsKey(o.Key)).OrderBy(o=>o.Due).ToArray();
}
public sealed class CalendarState
{
    public int Schema { get; set; } = 1;
    public List<CalendarEntry> Entries { get; set; } = [];
    public Dictionary<string,DateTime> Fired { get; set; } = [];
}
public sealed class CalendarStore
{
    private readonly object gate=new();
    private readonly string path;
    private CalendarState state=new();
    private long version;
    private sealed record ReadState(long Version,long ContentVersion,CalendarEntry[] Entries,IReadOnlyDictionary<string,DateTime> Fired,bool ReadOnly,bool HasReminders);
    private ReadState readState=new(0,0,[],new Dictionary<string,DateTime>(),false,false);
    private readonly object dueGate=new();
    private ReadState? dueState;
    private long dueMinute=-1;
    private Occurrence[] dueCandidates=[];
    public bool OptimizationsEnabled {get;set;}=true;
    public long Version => Volatile.Read(ref readState).Version;
    internal long ContentVersion=>Volatile.Read(ref readState).ContentVersion;
    internal CalendarEntry[] ReadEntries()=>Volatile.Read(ref readState).Entries;
    public string Error {get;private set;}="";
    public bool ReadOnly {get;private set;}
    public string DirectoryPath => Path.GetDirectoryName(path)!;
    private static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};
    public CalendarStore(string path) {this.path=path; Load();PublishReadState();}
    private void PublishReadState()
    {
        var previous=Volatile.Read(ref readState);
        bool same=previous.Entries.Length==state.Entries.Count;
        for(int i=0;same && i<previous.Entries.Length;i++)same=ReferenceEquals(previous.Entries[i],state.Entries[i]);
        var entries=same?previous.Entries:state.Entries.ToArray();
        bool reminders=!ReadOnly && (same?previous.HasReminders:entries.Any(e=>e.Reminder!=ReminderMode.None));
        Volatile.Write(ref readState,new(version,previous.ContentVersion+(same?0:1),entries,state.Fired,ReadOnly,reminders));
    }
    private static CalendarState Parse(string text)
    {
        var value=JsonSerializer.Deserialize<CalendarState>(text)??throw new InvalidDataException("数据为空");
        if(value.Schema!=1 || value.Entries==null || value.Fired==null) throw new InvalidDataException("数据版本不受支持");
        foreach(var e in value.Entries) e.Validate();
        if(value.Entries.Select(e=>e.Id).Distinct().Count()!=value.Entries.Count) throw new InvalidDataException("存在重复标识");
        return value;
    }
    private void Load()
    {
        if(!File.Exists(path))return;
        try {state=Parse(File.ReadAllText(path));}
        catch
        {
            ReadOnly=true; Error="数据读取失败，已进入只读保护。请备份数据文件后恢复，未覆盖原文件。";
            try {state=Parse(File.ReadAllText(path+".bak")); Error+=" 当前显示上一次备份。";}catch{ }
        }
    }
    public CalendarEntry[] Entries => [..Volatile.Read(ref readState).Entries];
    public bool HasReminders => Volatile.Read(ref readState).HasReminders;
    public Occurrence[] Due(DateTime now)
    {
        var snapshot=Volatile.Read(ref readState);
        if(snapshot.ReadOnly)return [];
        if(!OptimizationsEnabled)return CalendarRules.Due(snapshot.Entries,snapshot.Fired,now);
        lock(dueGate)
        {
            long minute=now.Ticks/TimeSpan.TicksPerMinute;
            if(!ReferenceEquals(snapshot,dueState) || minute!=dueMinute)
            {
                dueCandidates=snapshot.Entries.Where(e=>e.Reminder!=ReminderMode.None)
                    .SelectMany(e=>CalendarRules.Between(e,now.AddDays(-2),now.AddDays(8)))
                    .Where(o=>!snapshot.Fired.ContainsKey(o.Key)).OrderBy(o=>o.Due).ToArray();
                dueState=snapshot;dueMinute=minute;
            }
            return dueCandidates.Where(o=>o.Due<=now && o.Due>=now.AddHours(-24)).ToArray();
        }
    }
    public bool IsCurrent(Occurrence o) {lock(gate)return state.Entries.Any(e=>e.Id==o.Entry.Id && e.Revision==o.Entry.Revision) && !state.Fired.ContainsKey(o.Key);}
    private void Commit(CalendarState next)
    {
        if(ReadOnly)throw new IOException(Error);
        Directory.CreateDirectory(DirectoryPath);
        string temp=path+".tmp";
        try
        {
            using(var fs=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
            {JsonSerializer.Serialize(fs,next,JsonOptions);fs.Flush(true);}
            if(File.Exists(path))File.Replace(temp,path,path+".bak"); else File.Move(temp,path);
            state=next; Interlocked.Increment(ref version);PublishReadState();Error="";
        }
        catch(Exception ex){Error="保存失败："+ex.Message;throw;}
        finally {try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public void Save(CalendarEntry entry)
    {
        entry.Validate(); lock(gate)
        {
            var items=state.Entries.Where(e=>e.Id!=entry.Id).Append(entry with{Revision=Guid.NewGuid().ToString("N")}).ToList();
            Commit(new(){Entries=items,Fired=new(state.Fired)});
        }
    }
    public void Delete(string id) {lock(gate)Commit(new(){Entries=state.Entries.Where(e=>e.Id!=id).ToList(),Fired=new(state.Fired)});}
    public void MarkFired(Occurrence o,DateTime now)
    {
        lock(gate)
        {
            var fired=state.Fired.Where(x=>x.Value>=now.AddDays(-90)).ToDictionary(x=>x.Key,x=>x.Value);
            fired[o.Key]=now;Commit(new(){Entries=state.Entries.ToList(),Fired=fired});
        }
    }
    public void Export(string target) {lock(gate)File.WriteAllText(target,JsonSerializer.Serialize(state,JsonOptions));}
}
