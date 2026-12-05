using CalendarPlanner;
var root=Path.Combine(Path.GetTempPath(),"calendar-tools-tests-"+Guid.NewGuid());Directory.CreateDirectory(root);
int count=0;void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
void Reject(Action action,string label){try{action();}catch{Check(true,label);return;}throw new Exception(label);}
var now=new DateTimeOffset(new DateTime(2026,11,2,10,0,0,DateTimeKind.Local));
ProductivityStore Fresh(string name)=>new(Path.Combine(root,name+".json"));
try{
var s=Fresh("tools");Check(!s.HasActiveAlerts,"empty tools skip alert scan");var n=new StickyNote{Text="中文便签\n第二行"};s.SaveNote(n);
Check(s.Notes.Single().Text==n.Text,"note preserves unicode and line breaks");
var n2=new StickyNote{Text="置顶",Pinned=true};s.SaveNote(n2);Check(s.Notes.First().Id==n2.Id,"pinned first");
s.SaveNote(n with{Text="修改"});Check(s.Notes.Length==2&&s.Notes.Last().Text=="修改","edit replaces note");
Check(Fresh("tools").Notes.Length==2,"notes survive restart");s.DeleteNote(n.Id);Check(s.Notes.Length==1,"delete note");
Reject(()=>s.SaveNote(new(){Text=" "}),"empty note rejected");Reject(()=>s.SaveNote(new(){Text=new string('a',4001)}),"oversized note rejected");
s.StartTimer(60,now);Check(s.HasActiveAlerts,"running timer keeps alert scan active");Check(s.Due(now.AddSeconds(59)).Length==0,"timer not early");
s.PauseTimer(now.AddSeconds(20));Check(!s.HasActiveAlerts,"paused timer skips alert scan");Check(s.Timer.RemainingSeconds==40&&!s.Timer.Running,"pause preserves remainder");
Check(Fresh("tools").Timer.RemainingSeconds==40,"pause survives restart");
s.ResumeTimer(now.AddHours(1));Check(s.Timer.Deadline==now.AddHours(1).AddSeconds(40),"resume excludes pause time");
var restarted=Fresh("tools");var alert=restarted.Due(now.AddDays(2)).Single();Check(alert.AlarmId==null,"expired timer recovers after long shutdown");
restarted.MarkFired(alert,now.AddDays(2));Check(restarted.Timer.Completed&&restarted.Due(now.AddDays(2)).Length==0,"timer acknowledged once");
Check(Fresh("tools").Due(now.AddDays(2)).Length==0,"timer dedup survives restart");
restarted.ResumeTimer(now);Check(!restarted.Timer.Running,"completed timer cannot resume");
restarted.ResetTimer();Check(restarted.Timer.RemainingSeconds==60&&!restarted.Timer.Completed,"reset restores duration");
restarted.StartTimer(86400,now);Check(ProductivityStore.FormatRemaining(restarted.Timer,now)=="24:00:00","24 hour display");
Reject(()=>restarted.StartTimer(0,now),"zero duration rejected");Reject(()=>restarted.StartTimer(TimerSelection.MaxSeconds+1,now),"excess duration rejected");
Check(TimerSelection.Parse("99:59:59")==TimerSelection.MaxSeconds&&TimerSelection.Text(600)=="00:10:00","HH:mm:ss duration range");
Reject(()=>TimerSelection.Parse("00:00:00"),"zero typed duration rejected");
Reject(()=>TimerSelection.Parse("0:10:00"),"timer text requires two-digit groups");
Check(TimerSelection.Change(600,1,-1)==540&&TimerSelection.Change(0,2,-1)==59&&TimerSelection.Change(0,0,-1)==99*3600,"picker column wrap");
var clockStore=Fresh("clocks");Check(clockStore.WorldClockIds.SequenceEqual(WorldClocks.Defaults),"world clock defaults");
var legacy=Path.Combine(root,"legacy.json");File.WriteAllText(legacy,"{\"Schema\":1,\"Notes\":[],\"Alarms\":[],\"Timer\":{\"Id\":\"old\",\"TotalSeconds\":300,\"RemainingSeconds\":300},\"Fired\":{}}");
var upgraded=new ProductivityStore(legacy);Check(!upgraded.ReadOnly&&upgraded.WorldClockIds.SequenceEqual(WorldClocks.Defaults)&&!upgraded.Stopwatch.Running,"v1.5.6 tool data upgrades without losing defaults");
clockStore.AddWorldClock("Asia/Tokyo");clockStore.AddWorldClock("Asia/Tokyo");Check(clockStore.WorldClockIds.Count(id=>id=="Asia/Tokyo")==1,"duplicate city skipped");
clockStore.RemoveWorldClock("Europe/Paris");Check(Fresh("clocks").WorldClockIds.Contains("Asia/Tokyo")&&!Fresh("clocks").WorldClockIds.Contains("Europe/Paris"),"city selection survives restart");
Reject(()=>clockStore.AddWorldClock("Fake/City"),"unknown city rejected");
var winter=new DateTimeOffset(2026,1,5,12,0,0,TimeSpan.Zero);var summer=new DateTimeOffset(2026,7,5,12,0,0,TimeSpan.Zero);
Check(WorldClocks.Time("Europe/London",winter).Hour==12&&WorldClocks.Time("Europe/London",summer).Hour==13,"world clock observes seasonal offset");
Check(WorldClocks.Time("Asia/Shanghai",winter).Hour==20,"China city local time");
Check(!clockStore.HasActiveAlerts,"world clock alone skips alert scan");
clockStore.StartStopwatch(now);Check(clockStore.Stopwatch.Running&&Math.Abs(clockStore.Stopwatch.Elapsed(now.AddSeconds(12.34)).TotalSeconds-12.34)<0.01,"stopwatch counts upward");
clockStore.LapStopwatch(now.AddSeconds(5));clockStore.LapStopwatch(now.AddSeconds(12));Check(clockStore.Stopwatch.Laps.SequenceEqual([5d,12d]),"lap timestamps accumulate");
Check(!clockStore.HasActiveAlerts,"running stopwatch skips alert scan");
Check(StopwatchState.Format(25*3600+2.34)=="25:00:02.34","long stopwatch laps keep total hours");
clockStore.PauseStopwatch(now.AddSeconds(12));Check(!clockStore.Stopwatch.Running&&clockStore.Stopwatch.Elapsed(now.AddHours(2)).TotalSeconds==12&&Fresh("clocks").Stopwatch.Laps.Length==2,"paused stopwatch and laps persist");
Reject(()=>clockStore.LapStopwatch(now.AddSeconds(13)),"cannot lap paused stopwatch");
clockStore.StartStopwatch(now.AddHours(1));Check(Fresh("clocks").Stopwatch.Elapsed(now.AddHours(1).AddSeconds(5)).TotalSeconds==17,"stopwatch survives restart and resume");
clockStore.ResetStopwatch();Check(clockStore.Stopwatch.Elapsed(now.AddHours(2))==TimeSpan.Zero&&!clockStore.Stopwatch.Running&&clockStore.Stopwatch.Laps.Length==0,"stopwatch reset clears laps");
var pending=restarted.Due(now.AddDays(1)).Single();restarted.StartTimer(5,now);Check(!restarted.IsCurrent(pending),"replaced timer invalidates pending notification");
restarted.StartTimer(TimerSelection.MaxSeconds,now);Check(Fresh("tools").Timer.TotalSeconds==TimerSelection.MaxSeconds,"extended timer survives restart");
var a=Fresh("alarms");var once=new AlarmItem{Hour=9,Minute=30};a.SaveAlarm(once,now.LocalDateTime);
Check(a.Alarms.Single().Next(now.LocalDateTime)==now.Date.AddDays(1).AddHours(9.5),"past single alarm scheduled tomorrow");
Check(a.Due(now).Length==0,"new alarm never catches yesterday");
var tomorrow=now.AddDays(1);var due=a.Due(tomorrow).Single();a.MarkFired(due,tomorrow);
Check(!a.Alarms.Single().Enabled&&a.Due(tomorrow).Length==0,"single alarm disables on delivery");
a.SaveAlarm(a.Alarms.Single() with{Enabled=true},tomorrow.LocalDateTime);Check(a.Alarms.Single().FirstDate==tomorrow.Date.AddDays(1),"reenable advances to future");
var daily=Fresh("daily");daily.SaveAlarm(new(){Hour=11,Repeat=AlarmRepeat.Daily},now.LocalDateTime);
var later=now.AddHours(2);var first=daily.Due(later).Single();Check(first.Title=="闹钟","daily alarm due");daily.MarkFired(first,later);
Check(daily.Due(later).Length==0&&Fresh("daily").Due(later).Length==0,"daily dedup persists");
Check(daily.Due(later.AddDays(1)).Length==1,"daily next occurrence");
Check(daily.Due(later.AddDays(5)).Length==1,"alarm catchup limited to 24 hours");
var stale=daily.Due(later.AddDays(1)).Single();daily.SaveAlarm(daily.Alarms.Single() with{Hour=12},later.LocalDateTime);Check(!daily.IsCurrent(stale),"editing invalidates queued alarm");
var current=daily.Due(later.AddDays(1)).Last();daily.DeleteAlarm(daily.Alarms.Single().Id);Check(!daily.IsCurrent(current)&&daily.Due(later).Length==0,"delete invalidates queued alarm");
var weekdays=new AlarmItem{Hour=9,Repeat=AlarmRepeat.Weekdays,FirstDate=now.Date};Check(weekdays.Next(new DateTime(2026,11,6,10,0,0))==new DateTime(2026,11,9,9,0,0),"weekdays skip weekend");
var weekends=weekdays with{Repeat=AlarmRepeat.Weekends};Check(weekends.Next(now.LocalDateTime)==new DateTime(2026,11,7,9,0,0),"weekend schedule");
Check(OfficialDays.IsWorkday(new DateTime(2026,9,20))&&OfficialDays.IsHoliday(new DateTime(2026,9,25)),"2026 adjusted workday and Mid-Autumn break");
Check(OfficialDays.IsWorkday(new DateTime(2027,2,14))&&OfficialDays.IsHoliday(new DateTime(2027,6,9)),"2027 adjusted Sunday and Dragon Boat break");
Check(!OfficialDays.HasSchedule(2028)&&new AlarmItem{Repeat=AlarmRepeat.LegalHolidays,FirstDate=new DateTime(2028,1,1)}.Next(new DateTime(2028,1,1))==null,"unknown annual schedule never guessed");
var chosen=Fresh("chosen");var chosenDate=new DateTime(2027,2,5);
chosen.SaveAlarm(new(){Repeat=AlarmRepeat.Once,FirstDate=chosenDate,DateExplicit=true,Hour=8},now.LocalDateTime);
Check(chosen.Alarms.Single().FirstDate==chosenDate&&Fresh("chosen").Alarms.Single().Next(now.LocalDateTime)==chosenDate.AddHours(8),"explicit ring date persists through restart");
Reject(()=>chosen.SaveAlarm(new(){FirstDate=now.Date.AddDays(-1),DateExplicit=true},now.LocalDateTime),"expired single ring date rejected");
var weekly=new AlarmItem{Repeat=AlarmRepeat.WeeklyCustom,FirstDate=now.Date,WeekMask=AlarmItem.DayBit(DayOfWeek.Friday)};
Check(weekly.Next(new DateTime(2026,11,2))==new DateTime(2026,11,6,9,0,0),"custom weekly weekday mask");
var snooze=Fresh("snooze");snooze.SaveAlarm(new(){Hour=11,Repeat=AlarmRepeat.Once,SnoozeIntervalMinutes=5,SnoozeCount=3,RingDurationMinutes=10},now.LocalDateTime);
var firstSnooze=snooze.Due(now.AddHours(1)).Single();Check(firstSnooze.RingDurationMinutes==10,"custom ringing duration carried into alert");
snooze.MarkFired(firstSnooze,now.AddHours(1));Check(snooze.Alarms.Single().Enabled&&snooze.Due(now.AddHours(1).AddMinutes(4)).Length==0&&
    snooze.Alarms.Single().Next(now.LocalDateTime.AddHours(1).AddMinutes(1))==now.LocalDateTime.AddHours(1).AddMinutes(5),"snooze waits for interval and shows next ring");
var secondSnooze=snooze.Due(now.AddHours(1).AddMinutes(5)).Single();snooze.MarkFired(secondSnooze,now.AddHours(1).AddMinutes(5));
Check(Fresh("snooze").Due(now.AddHours(1).AddMinutes(5)).Length==0,"snooze dedup survives restart");
var lastSnooze=snooze.Due(now.AddHours(1).AddMinutes(15)).Single();snooze.MarkFired(lastSnooze,now.AddHours(1).AddMinutes(15));
Check(!snooze.Alarms.Single().Enabled&&snooze.Due(now.AddHours(2)).Length==0,"single alarm disables after final repeat");
var midnight=Fresh("midnight");midnight.SaveAlarm(new(){Hour=23,Minute=55,Repeat=AlarmRepeat.Once,SnoozeIntervalMinutes=10,SnoozeCount=1},now.LocalDateTime);
var night=now.Date.AddHours(23).AddMinutes(55);var firstNight=midnight.Due(new DateTimeOffset(night)).Single();midnight.MarkFired(firstNight,new DateTimeOffset(night));
var afterMidnight=new DateTimeOffset(night.AddMinutes(10));var nextNight=midnight.Due(afterMidnight).Single();
Check(nextNight.Body.Contains("再响")&&midnight.Alarms.Single().Next(night.AddMinutes(1))==night.AddMinutes(10),"cross-midnight repeat remains visible and fires");
midnight.MarkFired(nextNight,afterMidnight);Check(!midnight.Alarms.Single().Enabled,"cross-midnight final repeat disables once alarm");
var dormant=Fresh("dormant");dormant.SaveAlarm(new(){Hour=9,FirstDate=DateTime.Today.AddDays(-5),DateExplicit=true},DateTime.Today.AddDays(-6));
Check(!dormant.HasActiveAlerts,"expired single alarm does not keep background scan active");
Reject(()=>a.SaveAlarm(new(){Hour=24},now.LocalDateTime),"invalid hour rejected");
s.Export(Path.Combine(root,"export.json"));Check(new ProductivityStore(Path.Combine(root,"export.json")).Notes.Length==1,"export restores data");
File.WriteAllText(Path.Combine(root,"tools.json"),"broken");var damaged=Fresh("tools");Check(damaged.ReadOnly&&damaged.Notes.Length>0,"corruption loads backup read only");
Reject(()=>damaged.SaveNote(new(){Text="blocked"}),"read only prevents overwriting damaged original");Check(damaged.Due(now.AddDays(10)).Length==0,"corrupt store suppresses notifications");
Console.WriteLine($"{count} checks passed");
}finally{Directory.Delete(root,true);}

var perfRoot=Path.Combine(Path.GetTempPath(),"calendar-due-cache-"+Guid.NewGuid());Directory.CreateDirectory(perfRoot);
try
{
    var cache=new ProductivityStore(Path.Combine(perfRoot,"tools.json"));
    var minute=new DateTimeOffset(new DateTime(2026,11,2,10,0,0,DateTimeKind.Local));
    cache.StartTimer(15,minute.AddMilliseconds(125));
    foreach(var instant in new[]{minute,minute.AddSeconds(14),minute.AddSeconds(15),minute.AddSeconds(15.2),minute.AddDays(2)})
    {
        cache.OptimizationsEnabled=false;var legacy=cache.Due(instant);
        cache.OptimizationsEnabled=true;var optimized=cache.Due(instant);
        Check(legacy.Select(a=>a.Key).SequenceEqual(optimized.Select(a=>a.Key)),"cached timer exact deadline and long shutdown "+instant.ToString("O"));
    }
    cache.ResetTimer();
    cache.SaveAlarm(new(){Title="昨日闹钟",Hour=10,Minute=0,FirstDate=minute.LocalDateTime.Date.AddDays(-1),DateExplicit=true,Repeat=AlarmRepeat.Once},minute.LocalDateTime.AddDays(-2));
    foreach(var instant in new[]{minute,minute.AddTicks(1),minute.AddSeconds(59),minute.AddMinutes(1)})
    {
        cache.OptimizationsEnabled=false;var legacy=cache.Due(instant);
        cache.OptimizationsEnabled=true;var optimized=cache.Due(instant);
        Check(legacy.Select(a=>a.Key).SequenceEqual(optimized.Select(a=>a.Key)),"cached alarm 24-hour catch-up boundary "+instant.ToString("O"));
    }
    var external=cache.Alarms;external[0]=external[0] with{Title="外部修改"};
    Check(cache.Alarms[0].Title!="外部修改","public arrays preserve store encapsulation");
}
finally{Directory.Delete(perfRoot,true);}
Console.WriteLine($"TOTAL {count} PRODUCTIVITY CHECKS PASSED");
