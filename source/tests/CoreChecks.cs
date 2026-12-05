using CalendarPlanner;
int count=0;
void Check(bool ok,string name){if(!ok)throw new Exception("FAILED: "+name);count++;Console.WriteLine("PASS "+name);}
CalendarEntry Entry(DateTime d,RepeatRule rule=RepeatRule.None)=>new(){Title="测试",Start=d,End=d.AddHours(1),Repeat=rule};
Check(Lunar.Text(new(2026,2,17))=="正月初一","2026 lunar new year");
Check(Lunar.Festival(new(2026,2,17)).Contains("春节"),"spring festival");
Check(Lunar.Festival(new(2026,2,16)).Contains("除夕"),"new year eve");
Check(Lunar.Festival(new(2026,9,25)).Contains("中秋"),"mid-autumn");
Check(Lunar.Festival(new(2026,4,5)).Contains("清明节"),"Qingming appears as festival as well as term");
Check(Lunar.Festival(new(2026,3,12)).Contains("植树节"),"tree planting day");
Check(Lunar.Festival(new(2026,9,3)).Contains("抗战胜利"),"national commemoration");
Check(Lunar.Festival(new(2026,10,1)).Contains("国庆节"),"national day");
Check(Festivals.Upcoming(new(2026,11,3),41).Any(x=>x.Name.Contains("国家公祭")),"upcoming festival list includes December observance");
Check(Festivals.Upcoming(new(2026,1,1),366).Any(x=>x.Name.Contains("龙抬头")),"lunar traditional festival listed");
Check(Festivals.Upcoming(new(2026,1,1),366).Any(x=>x.Name.Contains("中国农民丰收")),"autumn equinox harvest festival");
var leapFestivalDay=new System.Globalization.ChineseLunisolarCalendar().ToDateTime(2023,new System.Globalization.ChineseLunisolarCalendar().GetLeapMonth(2023),2,0,0,0,0);
Check(!Lunar.Festival(leapFestivalDay).Contains("龙抬头"),"traditional lunar festival not duplicated in leap month");
Check(SolarTerms.On(new(2026,11,7))=="立冬","official 2026 winter commencement");
Check(SolarTerms.On(new(2026,4,5))=="清明","official 2026 clear and bright");
Check(SolarTerms.On(new(2026,11,6))=="","non-term day");
Check(SolarTerms.Upcoming(new(2026,11,2))=="立冬 11-07","next solar term");
Check(Lunar.Upcoming(new(2026,11,2)).Contains("立冬 11-07"),"upcoming includes solar term");
Check(SolarTerms.On(new(2100,1,1))=="","non-term future date");
Check(SolarTerms.On(new(2100,2,4))=="立春"&&SolarTerms.On(new(2100,12,22))=="冬至","computed year 2100 agrees with observatory dates");
Check(Enumerable.Range(1902,198).All(y=>Enumerable.Range(0,DateTime.IsLeapYear(y)?366:365)
    .Count(i=>SolarTerms.On(new DateTime(y,1,1).AddDays(i)).Length>0)==24),"24 terms per year 1902-2099");
Check(new[]{2100,2200,2400}.All(y=>Enumerable.Range(0,DateTime.IsLeapYear(y)?366:365)
    .Count(i=>SolarTerms.On(new DateTime(y,1,1).AddDays(i)).Length>0)==24),"24 computed terms per year after 2099");
Check(Lunar.Text(new(2100,2,10)).Contains("月")&&Lunar.Text(new(2200,2,10)).Contains("月"),"lunar dates after 2099");
Check(Lunar.Text(new(1,7,1)).Contains("月")&&Lunar.Text(new(9999,7,1)).Contains("月"),"lunar calculations near representable endpoints");
Check(Enumerable.Range(0,365).Count(i=>SolarTerms.On(new DateTime(9999,1,1).AddDays(i)).Length>0)==24,"solar terms in year 9999");
Check(Lunar.Anniversary(new(2100,2,10),2101) is {} anniversary && anniversary.Year==2101,"lunar yearly anniversary after 2100");
Check(CalendarRules.Agenda([new(){Title="未来生日",Important=true,AllDay=true,Repeat=RepeatRule.LunarYearly,Start=new(2100,2,10),End=new(2100,2,10,1,0,0)}],new(2101,1,1),new(2101,12,31)).Length==1,"future lunar recurring schedule");
var brief=CalendarBrief.Build(new(2026,11,7),[new(){Title="考试",Start=new(2026,11,7,10,0,0),End=new(2026,11,7,11,0,0)}]);
Check(brief.Title.Contains("11月7日")&&brief.Body.Contains("农历")&&brief.Body.Contains("立冬")&&brief.Body.Contains("今日1项")&&!brief.Body.Contains('\n'),"startup brief fits single-line host toast");
Check(brief.Body.Contains("记者节")&&brief.Body.Contains("11-08"),"nearby festival is not displaced by solar term");
var onlyFestival=CalendarBrief.Build(new(2026,11,7),[],StartupFields.Festival);
Check(onlyFestival.Title=="日历速览"&&onlyFestival.Body.Contains("记者节")&&!onlyFestival.Body.Contains("农历")&&!onlyFestival.Body.Contains("立冬")&&!onlyFestival.Body.Contains("日程"),"startup fields selectable");
Check(CalendarBrief.Build(new(2026,11,7),[],StartupFields.Date).Body=="","date-only brief");
var combined=CalendarBrief.BuildNotice(new(2026,11,7),[],StartupFields.All,"北京 晴 23°","示例句子");
Check(combined.Title.Contains("11月7日") && combined.Calendar.Contains("农历") &&
      combined.Weather=="北京 晴 23°" && combined.Saying=="示例句子" &&
      !combined.Title.Contains("天气") && !combined.Saying.Contains("一言"),
      "startup notice keeps calendar, weather and saying on separate rows without labels");
var weatherOnly=CalendarBrief.BuildNotice(new(2026,11,7),[],StartupFields.All,"北京 晴 23°","");
Check(weatherOnly.Weather=="北京 晴 23°" && weatherOnly.Saying=="" &&
      weatherOnly.Calendar==CalendarBrief.Build(new(2026,11,7),[],StartupFields.All).Body,
      "missing saying retains calendar row and centered weather row");
var sayingOnly=CalendarBrief.BuildNotice(new(2026,11,7),[],StartupFields.All,"","示例句子");
Check(sayingOnly.Calendar.Contains("农历") && sayingOnly.Weather=="" && sayingOnly.Saying=="示例句子",
      "missing weather retains calendar and saying rows");
var absent=CalendarBrief.BuildNotice(new(2026,11,7),[],StartupFields.All,"","");
Check(absent.Title==CalendarBrief.Build(new(2026,11,7),[],StartupFields.All).Title &&
      absent.Calendar==weatherOnly.Calendar && absent.Weather=="" && absent.Saying=="",
      "missing MSP data preserves calendar notice");
var off=CalendarBrief.BuildNotice(new(2026,11,7),[],StartupFields.Date,"北京 晴 23°","示例句子");
Check(off.Weather=="" && off.Saying=="","disabled provider fields stay hidden");
Check(DailyCues.ParseMinute("00:00")==0&&DailyCues.ParseMinute("23:59")==1439,"minute-precision daily cue times");
bool badTime=false;try{DailyCues.ParseMinute("24:00");}catch(ArgumentException){badTime=true;}Check(badTime,"reject invalid daily cue time");
var cueNow=new DateTime(2026,11,7,8,0,31);
Check(DailyCues.Due(cueNow,_=>true,DailyCues.DefaultMinute,_=>"")==DailyCueKind.Morning,"morning cue due in configured minute");
Check(DailyCues.Due(cueNow,_=>true,DailyCues.DefaultMinute,_=>"20261107")==null,"daily cue deduplicated by local date");
Check(DailyCues.Due(cueNow.AddMinutes(1),_=>true,DailyCues.DefaultMinute,_=>"")==null,"missed time does not fire later");
Check(DailyCues.Due(new DateTime(2026,11,8,0,0,0),_=>true,DailyCues.DefaultMinute,_=>"20261107")==DailyCueKind.Midnight,"midnight cue belongs to new local date");
var evening=DailyCues.Brief(DailyCueKind.Evening,new DateTime(2026,11,7,20,0,0),[new(){Title="明天",Start=new(2026,11,8,9,0,0),End=new(2026,11,8,10,0,0)}]);
Check(DailyCues.DefaultTitle(DailyCueKind.Evening)=="晚上好 · {时间}"&&evening.Title=="晚上好 · 20:00","evening default title says good evening");
Check(evening.Title.Contains("20:00")&&evening.Body.Contains("明日1项"),"evening cue summarizes tomorrow");
var customMorning=DailyCues.Brief(DailyCueKind.Morning,new DateTime(2026,11,7,8,0,0),[],"晨间提示 {时间}","{日期} · {节气} · {日程}");
Check(customMorning.Title=="晨间提示 08:00"&&customMorning.Body.Contains("11月7日")&&customMorning.Body.Contains("立冬")&&customMorning.Body.Contains("今日0项"),"morning title and body templates expand independently");
var customEvening=DailyCues.Brief(DailyCueKind.Evening,new DateTime(2026,11,7,20,0,0),[new(){Title="整理书包",Start=new(2026,11,8,9,0,0),End=new(2026,11,8,10,0,0)}],"晚安","下一项：{下一项}");
Check(customEvening.Title=="晚安"&&customEvening.Body.Contains("整理书包")&&customEvening.Body.Contains("09:00"),"evening next-item placeholder uses tomorrow");
Check(DailyCues.Brief(DailyCueKind.Midnight,new DateTime(2026,11,8,0,0,0),[],"新一天 {时间}","").Body=="","empty body displays title only");
bool unknownToken=false;try{DailyCues.ValidateContent("测试 {天气}","");}catch(ArgumentException){unknownToken=true;}Check(unknownToken,"unknown placeholder rejected");
Check(DailyCues.Brief(DailyCueKind.Morning,new DateTime(2026,11,7,8,0,0),[],"显示 {节日}","固定文字").Body=="固定文字","fixed message text retained");
var island=IslandDisplaySettings.Default;
Check(island.Order[0]==IslandPart.Time && island.Visible(IslandPart.Time) && island.Visible(IslandPart.Date) && island.Visible(IslandPart.Weekday) && !island.Visible(IslandPart.Icon),"island display defaults to time first and legacy icon hidden");
Check(island.Text(IslandPart.Time,new DateTime(2026,11,4,9,7,5))=="09:07","island clock defaults without seconds");
Check(island.Toggle(IslandFields.Seconds).Text(IslandPart.Time,new DateTime(2026,11,4,9,7,5))=="09:07:05","island seconds toggle changes clock text");
Check(island.Text(IslandPart.Weekday,new DateTime(2026,11,4))=="周三" && island.Toggle(IslandFields.FullWeekday).Text(IslandPart.Weekday,new DateTime(2026,11,4))=="星期三","island weekday switches between short and full wording");
var movedIsland=island.Move(IslandPart.Icon,-1).Move(IslandPart.Time,1);
Check(movedIsland.Order.SequenceEqual([IslandPart.Date,IslandPart.Time,IslandPart.Icon,IslandPart.Weekday]),"island item up and down change order");
Check(IslandDisplaySettings.Load(movedIsland.PersistedOrder,movedIsland.PersistedFields,false).Order.SequenceEqual(movedIsland.Order),"island order and fields roundtrip");
Check(IslandDisplaySettings.Load("bad","invalid",true).Order[0]==IslandPart.Time && IslandDisplaySettings.Load("","",true).Visible(IslandPart.Icon),"invalid saved island settings recover and legacy icon carries forward");
bool islandEmpty=false;try{island.Toggle(IslandFields.Date).Toggle(IslandFields.Weekday).Toggle(IslandFields.Time);}catch(ArgumentException){islandEmpty=true;}Check(islandEmpty,"island cannot hide all content");
var one=Entry(new(2026,11,1,10,0,0));
Check(CalendarRules.Between(one,new(2026,11,1),new(2026,11,1,23,59,59)).Count()==1,"single event");
Check(!CalendarRules.Between(one,new(2026,11,2),new(2026,11,3)).Any(),"single does not repeat");
var overnight=one with{Start=new(2026,10,31,23,0,0),End=new(2026,11,1,2,0,0)};
Check(CalendarRules.Between(overnight,new(2026,11,1),new(2026,11,1,23,59,59)).Count()==1,"overnight overlap");
Check(CalendarRules.Between(one with{Repeat=RepeatRule.Daily},new(2026,11,1),new(2026,11,7,23,59,59)).Count()==7,"daily seven occurrences");
Check(CalendarRules.Between(one with{Repeat=RepeatRule.Weekdays},new(2026,11,1),new(2026,11,7,23,59,59)).Count()==5,"weekdays excludes weekends");
Check(CalendarRules.Between(one with{Repeat=RepeatRule.Weekly},new(2026,11,1),new(2026,11,30)).Count()==5,"weekly");
var monthly=Entry(new(2026,1,31,10,0,0),RepeatRule.Monthly);
Check(CalendarRules.Between(monthly,new(2026,2,1),new(2026,3,31,23,59,59)).Single().Start.Month==3,"monthly skip absent date");
var leap=Entry(new(2024,2,29,10,0,0),RepeatRule.Yearly);
Check(!CalendarRules.Between(leap,new(2025,1,1),new(2025,12,31)).Any(),"Feb 29 skips common year");
Check(CalendarRules.Between(leap,new(2028,1,1),new(2028,12,31)).Count()==1,"Feb 29 leap year");
var birthday=Entry(new(2025,1,29),RepeatRule.LunarYearly) with{Important=true,AllDay=true};
Check(CalendarRules.Between(birthday,new(2026,1,1),new(2026,12,31)).Single().Start==new DateTime(2026,2,17),"lunar annual birthday");
var c=new System.Globalization.ChineseLunisolarCalendar();
var leapMonthAnchor=c.ToDateTime(2023,c.GetLeapMonth(2023),1,0,0,0,0);
var fallback=Lunar.Anniversary(leapMonthAnchor,2024)!.Value;
Check(Lunar.Parts(fallback).Month==2 && !Lunar.Parts(fallback).Leap,"leap lunar month fallback");
var fired=new Dictionary<string,DateTime>();
Check(CalendarRules.Due([one],fired,new(2026,11,1,9,49,59)).Length==0,"not early");
var due=CalendarRules.Due([one],fired,new(2026,11,1,9,50,0));
Check(due.Length==1,"advance trigger");
fired[due[0].Key]=new(2026,11,1,9,50,0);
Check(CalendarRules.Due([one],fired,new(2026,11,1,10,0,0)).Length==0,"dedup");
Check(CalendarRules.Due([one],new Dictionary<string,DateTime>(),new(2026,11,2,9,49,59)).Length==1,"restart within 24 hours catches up");
Check(CalendarRules.Due([one],new Dictionary<string,DateTime>(),new(2026,11,2,9,50,1)).Length==0,"older than 24 hours not replayed");
var far=one with{Start=new(2026,11,8,10,0,0),End=new(2026,11,8,11,0,0),AdvanceMinutes=10080};
Check(CalendarRules.Due([far],new Dictionary<string,DateTime>(),new(2026,11,1,10,0,0)).Length==1,"7 day advance");
Check(CalendarRules.Due([one with{Reminder=ReminderMode.None}],new Dictionary<string,DateTime>(),new(2026,11,1,10,0,0)).Length==0,"disabled reminder");
var all=one with{AllDay=true,Start=new(2026,11,1),End=new(2026,11,1,23,59,59),AdvanceMinutes=0};
Check(CalendarRules.Due([all],new Dictionary<string,DateTime>(),new(2026,11,1,9,0,0)).Length==1,"all day 09:00");
string root=Path.Combine(Path.GetTempPath(),"calendar-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var path=Path.Combine(root,"calendar.json");
try
{
 var store=new CalendarStore(path);Check(!store.HasReminders,"empty calendar skips reminder scan");
 store.Save(one with{Reminder=ReminderMode.None});Check(!store.HasReminders,"disabled schedule skips reminder scan");
 store.Save(one);Check(store.HasReminders&&store.Entries.Length==1,"enabled reminder resumes scan");
 var saved=store.Entries[0];Check(saved.Revision!=one.Revision,"revision changes on edit");
 var occurrence=store.Due(new(2026,11,1,10,0,0)).Single();long beforeFired=store.ContentVersion;store.MarkFired(occurrence,new(2026,11,1,10,0,0));Check(store.ContentVersion==beforeFired,"acknowledging reminders preserves calendar content cache");
 var restart=new CalendarStore(path);Check(restart.Entries.Length==1 && restart.Due(new(2026,11,1,10,1,0)).Length==0,"persisted dedup across restart");
 store.Save(saved with{Title="修改"});Check(!store.IsCurrent(occurrence),"stale reminder rejected after edit");
 var export=Path.Combine(root,"export.json");store.Export(export);Check(new CalendarStore(export).Entries[0].Title=="修改","export restore");
 store.Delete(saved.Id);Check(new CalendarStore(path).Entries.Length==0,"delete persists");
 File.WriteAllText(path,"broken json");var corrupt=new CalendarStore(path);Check(corrupt.ReadOnly && corrupt.Error.Length>0,"corrupt data protected");
 Check(corrupt.Entries.Length==1,"last backup loaded");
 bool blocked=false;try{corrupt.Save(one);}catch(IOException){blocked=true;}Check(blocked && File.ReadAllText(path)=="broken json","cannot overwrite corrupt original");
 bool invalid=false;try{store.Save(one with{Title=""});}catch(ArgumentException){invalid=true;}Check(invalid,"invalid title rejected");
}
finally{Directory.Delete(root,true);}
Console.WriteLine($"ALL {count} CHECKS PASSED");

// Compare optimized recurrence generation with the former day-by-day rule.
IEnumerable<DateTime> LegacyStarts(CalendarEntry entry,DateTime from,DateTime to)
{
    var duration=entry.End-entry.Start;
    var begin=from.Date.AddDays(-Math.Ceiling(duration.TotalDays));
    if(begin<entry.Start.Date)begin=entry.Start.Date;
    for(var day=begin;day<=to.Date;day=day.AddDays(1))
    {
        bool match=entry.Repeat switch
        {
            RepeatRule.None=>day==entry.Start.Date,RepeatRule.Daily=>true,
            RepeatRule.Weekdays=>day.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday,
            RepeatRule.Weekly=>day.DayOfWeek==entry.Start.DayOfWeek,RepeatRule.Monthly=>day.Day==entry.Start.Day,
            RepeatRule.Yearly=>day.Month==entry.Start.Month && day.Day==entry.Start.Day,
            RepeatRule.LunarYearly=>Lunar.Anniversary(entry.Start,Lunar.Parts(day).Year)==day,_=>false
        };
        if(match && day+entry.Start.TimeOfDay<=to && day+entry.Start.TimeOfDay+duration>=from)
            yield return day+entry.Start.TimeOfDay;
    }
}
foreach(var repeat in Enum.GetValues<RepeatRule>())
foreach(var anchor in new[]{new DateTime(2024,2,29,9,30,0),new DateTime(2023,3,25,9,30,0)})
{
    var entry=new CalendarEntry{Title="边界重复",Start=anchor,End=anchor.AddHours(36),Repeat=repeat,Important=true};
    DateTime from=new(2024,1,1),to=new(2026,3,5,12,0,0);
    Check(CalendarRules.Between(entry,from,to).Select(o=>o.Start).SequenceEqual(LegacyStarts(entry,from,to)),"optimized recurrence agrees with daily scan: "+repeat+" "+anchor.ToString("yyyyMMdd"));
}
var cancellation=new CancellationTokenSource();cancellation.Cancel();
bool cancelled=false;try{CalendarRules.Agenda([],DateTime.Today,DateTime.Today.AddDays(1),cancellation.Token);}catch(OperationCanceledException){cancelled=true;}
// An empty source performs no recurrence work. Verify cancellation on actual work.
try{CalendarRules.Agenda([new(){Title="取消",Start=DateTime.Today,End=DateTime.Today.AddHours(1),Repeat=RepeatRule.Daily}],DateTime.Today,DateTime.Today.AddDays(100),cancellation.Token);}catch(OperationCanceledException){cancelled=true;}
Check(cancelled,"background recurrence can be cancelled");
Console.WriteLine($"TOTAL {count} CORE CHECKS PASSED");
