using System.IO;
using System.Text.Json;

namespace CalendarPlanner;

public sealed record StickyNote
{
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public string Text {get;init;}="";
    public bool Pinned {get;init;}
    public DateTimeOffset Updated {get;init;}=DateTimeOffset.UtcNow;
}
// Keep the first four values stable for alarms saved by earlier releases.
public enum AlarmRepeat { Once, Daily, Weekdays, Weekends, WeeklyCustom, LegalWorkdays, LegalHolidays }
public static class OfficialDays
{
    // State Council notices: 国办发明电〔2025〕7号 and〔2026〕10号.
    // The adjusted days are annual announcements, not a perpetual calculation.
    private static readonly Dictionary<int,(HashSet<int> Off,HashSet<int> On)> Years=new()
    {
        [2026]=(Dates("0101-0103,0215-0223,0404-0406,0501-0505,0619-0621,0925-0927,1001-1007"),Dates("0104,0214,0228,0509,0920,1010")),
        [2027]=(Dates("0101-0103,0205-0213,0403-0405,0501-0505,0609,0915,1001-1007"),Dates("0131,0214,0508,0926,1009"))
    };
    private static HashSet<int> Dates(string ranges)
    {
        var result=new HashSet<int>();
        foreach(var range in ranges.Split(','))
        {
            int from=int.Parse(range[..4]),to=range.Length==4?from:int.Parse(range[5..]);
            int month=from/100,day=from%100,endMonth=to/100,endDay=to%100;
            for(var d=new DateTime(2024,month,day);d<=new DateTime(2024,endMonth,endDay);d=d.AddDays(1))result.Add(d.Month*100+d.Day);
        }
        return result;
    }
    public static bool HasSchedule(int year)=>Years.ContainsKey(year);
    public static bool IsHoliday(DateTime day)=>Years.TryGetValue(day.Year,out var year) &&
        (year.Off.Contains(day.Month*100+day.Day) || day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday && !year.On.Contains(day.Month*100+day.Day));
    public static bool IsWorkday(DateTime day)=>Years.ContainsKey(day.Year) && !IsHoliday(day);
}
public sealed record AlarmItem
{
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public string Revision {get;init;}=Guid.NewGuid().ToString("N");
    public string Title {get;init;}="闹钟";
    public int Hour {get;init;}=9;
    public int Minute {get;init;}
    public AlarmRepeat Repeat {get;init;}
    public DateTime FirstDate {get;init;}=DateTime.Today;
    public bool DateExplicit {get;init;}
    // Monday is bit 0; preserve a weekday default for old saved data.
    public int WeekMask {get;init;}=0b0011111;
    public int RingDurationMinutes {get;init;}=5;
    public int SnoozeIntervalMinutes {get;init;}=10;
    public int SnoozeCount {get;init;}
    public bool Enabled {get;init;}=true;
    public static int DayBit(DayOfWeek day)=>1<<(((int)day+6)%7);
    public bool Matches(DateTime date)=>date.Date>=FirstDate.Date && (Repeat switch
    {
        AlarmRepeat.Once=>date.Date==FirstDate.Date,
        AlarmRepeat.Daily=>true,
        AlarmRepeat.Weekdays=>date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday,
        AlarmRepeat.Weekends=>date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
        AlarmRepeat.WeeklyCustom=>(WeekMask&DayBit(date.DayOfWeek))!=0,
        AlarmRepeat.LegalWorkdays=>OfficialDays.IsWorkday(date),
        AlarmRepeat.LegalHolidays=>OfficialDays.IsHoliday(date),
        _=>false
    });
    public DateTime? Next(DateTime now)
    {
        if(!Enabled)return null;
        for(int i=-1;i<730;i++)
        {
            if(i==-1 && now.Date==DateTime.MinValue.Date)continue;
            if(i>0 && now.Date>DateTime.MaxValue.Date.AddDays(-i))break;
            var d=now.Date.AddDays(i);if(!Matches(d))continue;
            var first=d.AddHours(Hour).AddMinutes(Minute);
            for(int repeat=0;repeat<=SnoozeCount;repeat++)
            {int minutes=repeat*SnoozeIntervalMinutes;if(first>DateTime.MaxValue.AddMinutes(-minutes))break;
                var at=first.AddMinutes(minutes);if(at>=now)return at;}
        }
        return null;
    }
}
public sealed record Countdown
{
    public string Id {get;init;}=Guid.NewGuid().ToString("N");
    public int TotalSeconds {get;init;}=300;
    public double RemainingSeconds {get;init;}=300;
    public DateTimeOffset? Deadline {get;init;}
    public bool Completed {get;init;}
    public bool Running=>Deadline.HasValue;
    public double Remaining(DateTimeOffset now)=>Deadline is {} at?Math.Max(0,(at-now).TotalSeconds):RemainingSeconds;
}
public sealed record ToolAlert(string Key,string Title,string Body,string? AlarmId,string? Revision,DateTimeOffset Due,int RingDurationMinutes=1);
public sealed class ProductivityState
{
    public int Schema {get;set;}=1;
    public List<StickyNote> Notes {get;set;}=[];
    public List<AlarmItem> Alarms {get;set;}=[];
    public Countdown Timer {get;set;}=new();
    public StopwatchState Stopwatch {get;set;}=new();
    public List<string> WorldClockIds {get;set;}=WorldClocks.Defaults.ToList();
    public Dictionary<string,DateTimeOffset> Fired {get;set;}=[];
}
internal sealed record ProductivityView(long Version,StickyNote[] Notes,AlarmItem[] Alarms,
    Countdown Timer,StopwatchState Stopwatch,string[] WorldClockIds);

public sealed class ProductivityStore
{
    private readonly object gate=new();private readonly string path;
    private ProductivityState state=new();private long version;
    private sealed record ReadState(ProductivityState State,ProductivityView View,bool ReadOnly,AlarmItem[] ActiveAlarms);
    private ReadState readState=new(new(),new(0,[],[],new(),new(),[]),false,[]);
    private readonly object dueGate=new();
    private ReadState? dueState;
    private long dueMinute=-1;
    private ToolAlert[] dueCandidates=[];
    public bool OptimizationsEnabled {get;set;}=true;
    internal ProductivityView View=>Volatile.Read(ref readState).View;
    private static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    public long Version=>View.Version;
    public string Error{get;private set;}="";
    public bool ReadOnly{get;private set;}
    public ProductivityStore(string path)
    {
        this.path=path;if(!File.Exists(path)){PublishReadState();return;}
        try{state=Parse(File.ReadAllText(path));}
        catch{ReadOnly=true;Error="便签/闹钟数据损坏，已只读保护，请恢复 tools.json 备份。";try{state=Parse(File.ReadAllText(path+".bak"));}catch{}}
        PublishReadState();
    }
    private void PublishReadState()
    {
        var view=new ProductivityView(version,state.Notes.OrderByDescending(n=>n.Pinned).ThenByDescending(n=>n.Updated).ToArray(),
            state.Alarms.OrderBy(a=>a.Hour).ThenBy(a=>a.Minute).ToArray(),state.Timer,state.Stopwatch,state.WorldClockIds.ToArray());
        Volatile.Write(ref readState,new(state,view,ReadOnly,state.Alarms.Where(a=>a.Enabled).ToArray()));
    }
    private static ProductivityState Parse(string json)
    {
        var s=JsonSerializer.Deserialize<ProductivityState>(json)??throw new InvalidDataException();
        if(s.Schema!=1||s.Notes==null||s.Alarms==null||s.Timer==null||s.Stopwatch==null||s.WorldClockIds==null||s.Fired==null)throw new InvalidDataException();
        foreach(var n in s.Notes)Validate(n);
        foreach(var a in s.Alarms)Validate(a);
        if(s.Notes.Select(n=>n.Id).Distinct().Count()!=s.Notes.Count || s.Alarms.Select(a=>a.Id).Distinct().Count()!=s.Alarms.Count)throw new InvalidDataException();
        if(s.Timer.TotalSeconds<1||s.Timer.TotalSeconds>TimerSelection.MaxSeconds||!double.IsFinite(s.Timer.RemainingSeconds)||s.Timer.RemainingSeconds<0||s.Timer.RemainingSeconds>TimerSelection.MaxSeconds||string.IsNullOrEmpty(s.Timer.Id))throw new InvalidDataException();
        if(!double.IsFinite(s.Stopwatch.ElapsedSeconds)||s.Stopwatch.ElapsedSeconds<0||s.Stopwatch.ElapsedSeconds>1e11||
           s.Stopwatch.Laps==null||s.Stopwatch.Laps.Length>999||s.Stopwatch.Laps.Where((v,i)=>!double.IsFinite(v)||v<0||v>1e11||(i>0&&v<s.Stopwatch.Laps[i-1])).Any()||
           s.WorldClockIds.Count>WorldClocks.Cities.Length||s.WorldClockIds.Distinct().Count()!=s.WorldClockIds.Count||
           s.WorldClockIds.Any(id=>WorldClocks.Find(id)==null))throw new InvalidDataException();
        return s;
    }
    private static void Validate(StickyNote n)
    {if(string.IsNullOrWhiteSpace(n.Id)||string.IsNullOrWhiteSpace(n.Text)||n.Text.Length>4000)throw new ArgumentException("便签需要1～4000个字符。");}
    private static void Validate(AlarmItem a)
    {if(string.IsNullOrWhiteSpace(a.Id)||string.IsNullOrWhiteSpace(a.Revision)||string.IsNullOrWhiteSpace(a.Title)||a.Title.Length>120||a.Hour is <0 or >23||a.Minute is <0 or >59||!Enum.IsDefined(a.Repeat)||a.FirstDate.Year<1||a.WeekMask is <1 or >127||
         a.RingDurationMinutes is not (1 or 5 or 10 or 15 or 20 or 30)||a.SnoozeIntervalMinutes is not (5 or 10 or 15 or 20 or 25 or 30)||a.SnoozeCount is not (0 or 1 or 3 or 5 or 10))throw new ArgumentException("请检查闹钟的时间、重复方式和再响设置。");}
    private ProductivityState Copy()=>new(){Notes=state.Notes.ToList(),Alarms=state.Alarms.ToList(),Timer=state.Timer,
        Stopwatch=state.Stopwatch with{Laps=[..state.Stopwatch.Laps]},WorldClockIds=state.WorldClockIds.ToList(),Fired=new(state.Fired)};
    private void Commit(ProductivityState next)
    {
        if(ReadOnly)throw new IOException(Error);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);var temp=path+".tmp";
        try
        {
            using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)){JsonSerializer.Serialize(stream,next,Options);stream.Flush(true);}
            if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);
            state=next;Interlocked.Increment(ref version);PublishReadState();Error="";
        }
        catch(Exception ex){Error="工具数据保存失败："+ex.Message;throw;}
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public StickyNote[] Notes => [..View.Notes];
    public AlarmItem[] Alarms => [..View.Alarms];
    public Countdown Timer => View.Timer;
    public StopwatchState Stopwatch {get{var watch=View.Stopwatch;return watch with{Laps=[..watch.Laps]};}}
    public string[] WorldClockIds => [..View.WorldClockIds];
    // Query only the configured lead interval. Reuse the existing recurrence
    // and fired keys, including snoozes crossing midnight.
    public (AlarmItem Item,DateTime At)? NextAlarm(DateTime now,TimeSpan horizon)
    {
        if(horizon<TimeSpan.FromMinutes(1)||horizon>TimeSpan.FromMinutes(5999))throw new ArgumentOutOfRangeException(nameof(horizon));
        {
            var snapshot=Volatile.Read(ref readState);
            var state=snapshot.State;
            if(snapshot.ReadOnly || snapshot.ActiveAlarms.Length==0)return null;
            (AlarmItem Item,DateTime At)? result=null;
            DateTime until=now>DateTime.MaxValue-horizon?DateTime.MaxValue:now.Add(horizon);
            foreach(var alarm in snapshot.ActiveAlarms)
            {
                if(!alarm.Enabled)continue;
                for(int day=-1;day<=((int)Math.Ceiling(horizon.TotalDays))+1;day++)
                {
                    if(day<0 && now.Date==DateTime.MinValue.Date || day>0 && now.Date>DateTime.MaxValue.Date.AddDays(-day))continue;
                    var date=now.Date.AddDays(day);
                    if(!alarm.Matches(date))continue;
                    var first=date.AddHours(alarm.Hour).AddMinutes(alarm.Minute);
                    for(int repeat=0;repeat<=alarm.SnoozeCount;repeat++)
                    {
                        int minutes=repeat*alarm.SnoozeIntervalMinutes;
                        if(first>DateTime.MaxValue.AddMinutes(-minutes))break;
                        var at=first.AddMinutes(minutes);
                        if(at<now || at>until || state.Fired.ContainsKey(AlarmKey(alarm,date,repeat)))continue;
                        if(result is null || at<result.Value.At)result=(alarm,at);
                    }
                }
            }
            return result;
        }
    }
    public (AlarmItem Item,DateTime At)? NextAlarm(DateTime now)=>NextAlarm(now,TimeSpan.FromHours(1));
    public bool HasActiveAlerts {get
    {
        var snapshot=Volatile.Read(ref readState);
        var state=snapshot.State;
        if(snapshot.ReadOnly)return false;
        if(state.Timer.Running)return true;
        var now=DateTime.Now;
        foreach(var alarm in snapshot.ActiveAlarms)
        {
            if(!alarm.Enabled)continue;
            if(alarm.Repeat is AlarmRepeat.LegalWorkdays or AlarmRepeat.LegalHolidays &&
               !OfficialDays.HasSchedule(now.Year) && !(now.DayOfYear==1 && OfficialDays.HasSchedule(now.Year-1)))continue;
            if(alarm.Repeat!=AlarmRepeat.Once || alarm.FirstDate.Date>=now.Date.AddDays(-2))return true;
        }
        return false;
    }}
    public void SaveNote(StickyNote note)
    {Validate(note);lock(gate){var s=Copy();s.Notes.RemoveAll(n=>n.Id==note.Id);s.Notes.Add(note with{Updated=DateTimeOffset.UtcNow});Commit(s);}}
    public void DeleteNote(string id){lock(gate){var s=Copy();s.Notes.RemoveAll(n=>n.Id==id);Commit(s);}}
    public void SaveAlarm(AlarmItem alarm,DateTime now)
    {
        Validate(alarm);lock(gate)
        {
            // Explicit dates survive edits. Old alarms continue to start at the next future occurrence.
            if(alarm.Enabled && alarm.DateExplicit && alarm.FirstDate.Date.AddHours(alarm.Hour).AddMinutes(alarm.Minute)<=now && alarm.Repeat==AlarmRepeat.Once)
                throw new ArgumentException("单次闹钟的响铃日期和时间必须在未来。");
            var start=alarm.DateExplicit?alarm.FirstDate.Date:now.Date.AddDays(now.TimeOfDay>=new TimeSpan(alarm.Hour,alarm.Minute,0)?1:0);
            var a=alarm with{Revision=Guid.NewGuid().ToString("N"),FirstDate=start};
            var s=Copy();s.Alarms.RemoveAll(x=>x.Id==a.Id);s.Alarms.Add(a);Commit(s);
        }
    }
    public void DeleteAlarm(string id){lock(gate){var s=Copy();s.Alarms.RemoveAll(a=>a.Id==id);Commit(s);}}
    public void StartTimer(int seconds,DateTimeOffset now)
    {
        if(seconds<1||seconds>TimerSelection.MaxSeconds)throw new ArgumentException("计时范围为1秒～99小时59分59秒。");
        lock(gate){var s=Copy();s.Timer=new(){TotalSeconds=seconds,RemainingSeconds=seconds,Deadline=now.AddSeconds(seconds)};Commit(s);}
    }
    public void PauseTimer(DateTimeOffset now)
    {lock(gate){if(!state.Timer.Running)return;var s=Copy();s.Timer=s.Timer with{RemainingSeconds=s.Timer.Remaining(now),Deadline=null};Commit(s);}}
    public void ResumeTimer(DateTimeOffset now)
    {lock(gate){if(state.Timer.Running||state.Timer.Completed||state.Timer.RemainingSeconds<=0)return;var s=Copy();s.Timer=s.Timer with{Deadline=now.AddSeconds(s.Timer.RemainingSeconds)};Commit(s);}}
    public void ResetTimer(){lock(gate){var s=Copy();s.Timer=new(){TotalSeconds=s.Timer.TotalSeconds,RemainingSeconds=s.Timer.TotalSeconds};Commit(s);}}
    public void StartStopwatch(DateTimeOffset now)
    {lock(gate){if(state.Stopwatch.Running)return;var s=Copy();s.Stopwatch=s.Stopwatch with{StartedAt=now};Commit(s);}}
    public void PauseStopwatch(DateTimeOffset now)
    {lock(gate){if(!state.Stopwatch.Running)return;var s=Copy();s.Stopwatch=s.Stopwatch with{ElapsedSeconds=s.Stopwatch.Elapsed(now).TotalSeconds,StartedAt=null};Commit(s);}}
    public void LapStopwatch(DateTimeOffset now)
    {
        lock(gate)
        {
            if(!state.Stopwatch.Running)throw new InvalidOperationException("秒表运行时才能计次。");
            if(state.Stopwatch.Laps.Length>=999)throw new InvalidOperationException("最多记录999次，请归零后重新计次。");
            var s=Copy();s.Stopwatch=s.Stopwatch with{Laps=[..s.Stopwatch.Laps,s.Stopwatch.Elapsed(now).TotalSeconds]};Commit(s);
        }
    }
    public void ResetStopwatch()
    {lock(gate){if(!state.Stopwatch.Running&&state.Stopwatch.ElapsedSeconds==0)return;var s=Copy();s.Stopwatch=new();Commit(s);}}
    public void AddWorldClock(string id)
    {
        if(WorldClocks.Find(id)==null)throw new ArgumentException("不支持的城市。",nameof(id));
        lock(gate){if(state.WorldClockIds.Contains(id))return;var s=Copy();s.WorldClockIds.Add(id);Commit(s);}
    }
    public void RemoveWorldClock(string id)
    {lock(gate){if(!state.WorldClockIds.Contains(id))return;var s=Copy();s.WorldClockIds.Remove(id);Commit(s);}}
    public ToolAlert[] Due(DateTimeOffset now)
    {
        var snapshot=Volatile.Read(ref readState);
        if(snapshot.ReadOnly)return [];
        if(!OptimizationsEnabled)return CalculateDue(snapshot.State,now);
        lock(dueGate)
        {
            long minute=now.UtcTicks/TimeSpan.TicksPerMinute;
            if(!ReferenceEquals(snapshot,dueState) || minute!=dueMinute)
            {
                var end=new DateTimeOffset(Math.Min(DateTimeOffset.MaxValue.UtcTicks,(minute+1)*TimeSpan.TicksPerMinute-1),TimeSpan.Zero);
                dueCandidates=CalculateDue(snapshot.State,end,candidates:true);
                dueState=snapshot;dueMinute=minute;
            }
            return dueCandidates.Where(a=>a.Due<=now && (a.AlarmId==null || a.Due>=now.AddHours(-24))).ToArray();
        }
    }
    private static ToolAlert[] CalculateDue(ProductivityState state,DateTimeOffset now,bool candidates=false)
    {
        {
            var alerts=new List<ToolAlert>();
            var timer=state.Timer;
            if(timer.Deadline is {} due && due<=now)
                alerts.Add(new("timer:"+timer.Id,"计时结束",$"{FormatRemaining(new Countdown{RemainingSeconds=timer.TotalSeconds},now)} 倒计时已结束",null,timer.Id,due));
            var local=now.LocalDateTime;
            foreach(var a in state.Alarms.Where(a=>a.Enabled))
            {
                ToolAlert? latest=null;
                for(int i=-1;i<=0;i++)
                {
                    if(i<0 && local.Date==DateTime.MinValue.Date)continue;
                    var d=local.Date.AddDays(i);if(!a.Matches(d))continue;
                    var first=d.AddHours(a.Hour).AddMinutes(a.Minute);
                    for(int repeat=0;repeat<=a.SnoozeCount;repeat++)
                    {
                        int minutes=repeat*a.SnoozeIntervalMinutes;
                        if(first>DateTime.MaxValue.AddMinutes(-minutes))break;
                        var dueLocal=first.AddMinutes(minutes);var at=new DateTimeOffset(dueLocal);
                        var key=AlarmKey(a,d,repeat);
                        if(at<=now && (candidates || at>=now.AddHours(-24)) && !state.Fired.ContainsKey(key))
                            latest=new(key,a.Title,$"{dueLocal:MM-dd HH:mm} · "+(repeat>0?$"第 {repeat} 次再响":"闹钟"),a.Id,a.Revision,at,a.RingDurationMinutes);
                    }
                }
                if(latest!=null)alerts.Add(latest);
            }
            return alerts.OrderBy(a=>a.Due).ToArray();
        }
    }
    public bool IsCurrent(ToolAlert alert)
    {
        lock(gate)return alert.AlarmId==null?state.Timer.Id==alert.Revision&&state.Timer.Running:state.Alarms.Any(a=>a.Id==alert.AlarmId&&a.Revision==alert.Revision&&a.Enabled)&&!state.Fired.ContainsKey(alert.Key);
    }
    public void MarkFired(ToolAlert alert,DateTimeOffset now)
    {
        lock(gate)
        {
            if(!IsCurrent(alert))return;var s=Copy();
            if(alert.AlarmId==null)s.Timer=s.Timer with{Deadline=null,RemainingSeconds=0,Completed=true};
            else
            {
                s.Fired=s.Fired.Where(kv=>kv.Value>=now.AddDays(-90)).ToDictionary(kv=>kv.Key,kv=>kv.Value);
                var a=s.Alarms.First(x=>x.Id==alert.AlarmId);
                var first=alert.Due.LocalDateTime.Date.AddHours(a.Hour).AddMinutes(a.Minute);
                if(alert.Due.LocalDateTime<first)first=first.AddDays(-1);
                int index=Math.Clamp((int)Math.Round((alert.Due.LocalDateTime-first).TotalMinutes/a.SnoozeIntervalMinutes),0,a.SnoozeCount);
                for(int i=0;i<=index;i++)s.Fired[AlarmKey(a,first.Date,i)]=now;
                if(a.Repeat==AlarmRepeat.Once && index==a.SnoozeCount)
                    s.Alarms=s.Alarms.Select(x=>x.Id==a.Id?x with{Enabled=false}:x).ToList();
            }
            Commit(s);
        }
    }
    private static string AlarmKey(AlarmItem a,DateTime day,int index)
        => $"alarm:{a.Id}:{a.Revision}:{day:yyyyMMdd}"+(index==0?"":$":{index}");
    public void Export(string target){lock(gate)File.WriteAllText(target,JsonSerializer.Serialize(state,Options));}
    public static string FormatRemaining(Countdown timer,DateTimeOffset now)
    {var t=TimeSpan.FromSeconds(Math.Ceiling(timer.Remaining(now)));return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";}
}
