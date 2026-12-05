using System.Reflection;
using CalendarPlanner;
using NotchPeninsula.Plugins;
using SkiaSharp;

internal static class Program
{
    private static int count;
    private static void Check(bool okay,string label)
    {if(!okay)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
    private static void Render(IDetailPage page,string name)
    {
        Directory.CreateDirectory("qa");
        using var bitmap=new SKBitmap((int)page.MeasureWidth(),(int)page.MeasureHeight());
        using var canvas=new SKCanvas(bitmap);
        canvas.Clear(new SKColor(22,26,33));
        var frame=new WidgetFrame(new RenderTheme(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false);
        page.Draw(canvas,new SKRect(0,0,bitmap.Width,bitmap.Height),frame);
        using var image=SKImage.FromBitmap(bitmap);
        using var png=image.Encode(SKEncodedImageFormat.Png,100);
        using var file=File.Create(Path.Combine("qa",name));png.SaveTo(file);
        Check(file.Length>500,"compact panel renders: "+name);
    }

    private static void Main()
    {
        var root=Path.Combine(Path.GetTempPath(),"calendar-live-"+Guid.NewGuid());
        Directory.CreateDirectory(root);
        var tools=new ProductivityStore(Path.Combine(root,"tools.json"));
        var proxy=DispatchProxy.Create<IPluginHost,LiveHostProxy>();
        var host=(LiveHostProxy)(object)proxy;
        var enabled=new[]{true,true,true,false};
        bool numbersOnly=false;
        TimeSpan lead=TimeSpan.FromHours(1);
        using var live=new LiveTimeWindows(proxy,tools,f=>enabled[(int)f],()=>lead,v=>lead=v,_=>{},()=>numbersOnly);
        Check(LiveDurationText.Format(0)=="00 秒" && LiveDurationText.Format(5)=="05 秒" &&
            LiveDurationText.Format(59)=="59 秒","seconds alone omit zero hours and minutes");
        Check(LiveDurationText.Format(60)=="01:00" && LiveDurationText.Format(3599)=="59:59",
            "minutes appear at the first minute without a zero hour");
        Check(LiveDurationText.Format(3600)=="01:00:00" && LiveDurationText.Format(3605)=="01:00:05",
            "hours restore the full time while keeping zero minutes meaningful");
        var now=DateTimeOffset.Now;
        live.Sync(now);
        Check(host.Registrations.Count==0,"idle tools create no live bubbles");
        long idleAllocated=GC.GetAllocatedBytesForCurrentThread();
        for(int i=1;i<=1000;i++)live.Sync(now.AddSeconds(i));
        Check(GC.GetAllocatedBytesForCurrentThread()-idleAllocated<1024,"idle live scheduler skips work without repeated allocations");

        tools.StartTimer(120,now);
        live.Sync(now);
        var timer=host.Registrations.Single(w=>w.Id.EndsWith("countdown"));
        Check(host.Registrations.Count==1 && timer.GetVisual().PercentText=="02:00","running countdown registers one compact bubble");
        Check(timer.DetailPage is LiveTimeDetailPage p && p.MeasureWidth()==312 && p.MeasureHeight()==172,
            "countdown opens its own compact panel, not the full calendar");
        var timerPanel=(LiveTimeDetailPage)timer.DetailPage!;
        Render(timerPanel,"live-countdown.png");
        using(var cachedBitmap=new SKBitmap(312,172))using(var cachedCanvas=new SKCanvas(cachedBitmap))
        {
            var cachedFrame=new WidgetFrame(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false);
            timerPanel.Draw(cachedCanvas,new(0,0,312,172),cachedFrame);
            long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<100;i++)timerPanel.Draw(cachedCanvas,new(0,0,312,172),cachedFrame);
            Check(GC.GetAllocatedBytesForCurrentThread()-before<100*128,"live detail cache avoids per-frame text allocations");
        }
        var timerRect=new SKRect(0,0,312,172);
        Check(timerPanel.HitTest(70,151,timerRect).Action=="timer-toggle" &&
            !timerPanel.HitTest(35,76,new SKRect(0,0,156,86)).IsHit,"compact timer buttons respect target and animation size");
        live.Sync(now.AddSeconds(30));
        Check(host.Registrations.Count==1 && timer.GetVisual().PercentText=="01:30" && timer.GetVisual().Progress>0,"snapshot refresh does not register each tick");
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++)_ = timer.GetVisual();
        Check(GC.GetAllocatedBytesForCurrentThread()-allocated<1024,"render getter makes no per-frame allocation");
        tools.StartStopwatch(now);
        live.Sync(now.AddSeconds(5));
        var watch=host.Registrations.Single(w=>w.Id.EndsWith("stopwatch"));
        Check(host.Registrations.Count==2 && watch.GetVisual().PercentText=="05 秒","stopwatch registers separately with compact seconds");
        Check(watch.DetailPage!.MeasureHeight()==204 && watch.DetailPage.MeasureWidth()==312,"stopwatch opens a compact lap panel");
        Render(watch.DetailPage,"live-stopwatch.png");

        numbersOnly=true;live.Sync(now.AddSeconds(5));
        Check(watch.GetVisual().Title=="" && watch.GetVisual().Status=="" && watch.GetVisual().PercentText=="05","numbers-only removes stopwatch labels and seconds suffix");
        Check(timer.GetVisual().Title=="" && timer.GetVisual().PercentText=="01:55","numbers-only preserves countdown digits");
        Check(watch.DetailPage!=null,"numbers-only preserves interactive detail page");
        using(var bitmap=new SKBitmap(150,150))using(var canvas=new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(22,26,33));canvas.Scale(5);
            watch.DrawInner(canvas,new SKRect(0,0,30,30),new(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false));
            using var image=SKImage.FromBitmap(bitmap);using var png=image.Encode(SKEncodedImageFormat.Png,100);
            using var file=File.Create("qa/live-digits.png");png.SaveTo(file);
        }
        numbersOnly=false;live.Sync(now.AddSeconds(5));
        Check(watch.GetVisual().Title=="计时" && watch.GetVisual().PercentText=="05 秒","turning numbers-only off restores labels");
        enabled[0]=false;live.Sync(now.AddSeconds(6));
        Check(host.Active.Count==1 && tools.Timer.Running,"turning off countdown bubble preserves the running timer");
        enabled[0]=true;live.Sync(now.AddSeconds(7));
        Check(host.Registrations.Count==3 && host.Active.Count==2,"re-enabling countdown restores its bubble once");
        tools.PauseStopwatch(now.AddSeconds(8));live.Sync(now.AddSeconds(8));
        Check(host.Active.Count==2 && !tools.Stopwatch.Running && tools.Stopwatch.ElapsedSeconds>0,"paused stopwatch remains available for resume");
        tools.PauseTimer(now.AddSeconds(10));live.Sync(now.AddSeconds(10));
        Check(host.Active.Count==2 && !tools.Timer.Running && tools.Timer.RemainingSeconds>0,"paused countdown remains available for resume");
        Check(((LiveTimeDetailPage)host.Active.Single(w=>w.Id.EndsWith("countdown")).DetailPage!).Current.Secondary=="已暂停","compact countdown shows paused state");
        tools.ResetStopwatch();tools.ResetTimer();live.Sync(now.AddSeconds(11));
        Check(host.Active.Count==0,"resetting both tools releases their bubbles");

        var alarm=new AlarmItem{Title="早起",Hour=now.LocalDateTime.AddMinutes(25).Hour,Minute=now.LocalDateTime.AddMinutes(25).Minute,
            FirstDate=now.LocalDateTime.AddMinutes(25).Date,DateExplicit=true,Repeat=AlarmRepeat.Once};
        tools.SaveAlarm(alarm,now.LocalDateTime);
        var dueLocal=now.LocalDateTime.AddMinutes(25);
        var alarmDue=new DateTimeOffset(new DateTime(dueLocal.Year,dueLocal.Month,dueLocal.Day,dueLocal.Hour,dueLocal.Minute,0));
        Check(tools.NextAlarm(alarmDue.LocalDateTime.AddHours(-2))==null,"faraway alarm does not require a permanent bubble");
        Check(tools.NextAlarm(alarmDue.LocalDateTime.AddHours(-2),TimeSpan.FromHours(3))!=null,"configurable hour lead can include a distant alarm");
        live.Sync(now.AddMinutes(1));
        Check(host.Active.Single().Id.EndsWith("alarm") && host.Active.Single().GetVisual().PercentText==now.LocalDateTime.AddMinutes(25).ToString("HH:mm"),"alarm bubble appears within one hour");
        var alarmPanel=(LiveTimeDetailPage)host.Active.Single().DetailPage!;
        Check(alarmPanel.MeasureWidth()==312 && alarmPanel.MeasureHeight()==184,"alarm has its own compact detail panel");
        Render(alarmPanel,"live-alarm.png");
        alarmPanel.OnAction("lead-open",0,0);
        Render(alarmPanel,"live-alarm-lead.png");
        Check(alarmPanel.MeasureHeight()==216 && alarmPanel.HitTest(130,90,new SKRect(0,0,312,216)).Action=="lead-hour:1","lead editor stays inside compact panel");
        alarmPanel.OnAction("lead-hour:1",0,0);alarmPanel.OnAction("lead-minute:1",0,0);alarmPanel.OnAction("lead-save",0,0);
        Check(lead==TimeSpan.FromMinutes(121) && alarmPanel.MeasureHeight()==184,"alarm lead hours and minutes saved");
        alarmPanel.OnAction("alarm-off",0,0);
        Check(!tools.Alarms.Single().Enabled && host.Active.Count==0,"compact alarm off control disables alarm and removes bubble");
        tools.SaveAlarm(alarm with{Enabled=true},now.LocalDateTime);
        var fired=tools.Due(alarmDue).Single(a=>a.AlarmId==alarm.Id);
        tools.MarkFired(fired,alarmDue);
        live.Sync(alarmDue.AddSeconds(1));
        Check(host.Active.Count==0 && tools.NextAlarm(alarmDue.LocalDateTime.AddSeconds(1))==null,"fired single alarm does not reappear");

        enabled[3]=true;live.Sync(now.AddMinutes(2));
        Check(host.Active.Single().Id.EndsWith("worldclock"),"world clock only appears after opt in");
        var worldPanel=(LiveTimeDetailPage)host.Active.Single().DetailPage!;
        Check(worldPanel.MeasureWidth()==312 && worldPanel.Current.Cities?.Length==3 && worldPanel.MeasureHeight()==197,
            "world clock displays all selected cities in one compact panel");
        Render(worldPanel,"live-world-clock.png");
        worldPanel.OnAction("city-open",0,0);
        Render(worldPanel,"live-city-picker.png");
        Check(worldPanel.MeasureHeight()==430 && worldPanel.HitTest(70,101,new SKRect(0,0,312,430)).Action=="city:Asia/Tokyo",
            "world clock city selection is inside the live panel");
        worldPanel.OnAction("city:Asia/Tokyo",0,0);
        Check(tools.WorldClockIds.Contains("Asia/Tokyo") && worldPanel.Current.Cities?.Length==4,"selected city persists and joins the displayed group");
        worldPanel.OnAction("city:Europe/London",0,0);
        Check(!tools.WorldClockIds.Contains("Europe/London") && worldPanel.Current.Cities?.Length==3,"deselected city leaves the group");
        worldPanel.OnAction("city-done",0,0);
        Check(worldPanel.MeasureHeight()==197,"panel shrinks to selected cities after editing");
        foreach(var id in tools.WorldClockIds)worldPanel.OnAction("city:"+id,0,0);
        Check(worldPanel.Current.Cities?.Length==0 && worldPanel.MeasureHeight()==139 &&
            host.Active.Single().GetVisual().PercentText=="选城市","empty selection keeps an editable world clock bubble");
        worldPanel.OnAction("city-open",0,0);
        worldPanel.OnAction("city:Asia/Shanghai",0,0);
        worldPanel.OnAction("city-done",0,0);
        Check(worldPanel.Current.Cities?.Length==1 && worldPanel.MeasureHeight()==139,"a city can be selected again from the empty state");
        int registrations=host.Registrations.Count;
        live.Sync(now.AddMinutes(2).AddSeconds(1));
        Check(host.Registrations.Count==registrations,"world clock does not re-register per second");
        enabled[3]=false;live.Sync(now.AddMinutes(2));
        Check(host.Active.Count==0,"world clock off releases its bubble");

        host.GlobalEnabled=false;
        tools.StartTimer(120,now.AddMinutes(3));live.Sync(now.AddMinutes(3));
        registrations=host.Registrations.Count;
        live.Sync(now.AddMinutes(3).AddSeconds(1));
        Check(host.Active.Count==0 && host.Registrations.Count==registrations,"host-disabled empty handle is not retried every second");
        tools.ResetTimer();live.Sync(now.AddMinutes(3).AddSeconds(2));
        host.GlobalEnabled=true;tools.StartTimer(120,now.AddMinutes(3).AddSeconds(3));live.Sync(now.AddMinutes(3).AddSeconds(3));
        Check(host.Active.Single().Id.EndsWith("countdown"),"next activity after host re-enable registers normally");
        tools.ResetTimer();live.Sync(DateTimeOffset.Now);
        tools.StartTimer(120,DateTimeOffset.Now);live.Sync(DateTimeOffset.Now);
        var activePanel=(LiveTimeDetailPage)host.Active.Single().DetailPage!;
        activePanel.OnAction("timer-toggle",0,0);
        Check(!tools.Timer.Running && host.Active.Single().GetVisual().Status=="已暂停","compact countdown pause control updates bubble");
        activePanel.OnAction("timer-toggle",0,0);
        Check(tools.Timer.Running && host.Active.Single().GetVisual().Status=="倒计时","compact countdown resume control updates bubble");
        activePanel.OnAction("timer-end",0,0);
        Check(host.Active.Count==0 && !tools.Timer.Running,"compact countdown end control unregisters bubble");
        using(var retiredBitmap=new SKBitmap(312,172))using(var retiredCanvas=new SKCanvas(retiredBitmap))
        {
            activePanel.Draw(retiredCanvas,new SKRect(0,0,312,172),new WidgetFrame(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false));
            activePanel.Dispose();
        }
        Check(true,"retired countdown panel ignores late drawing and repeated disposal");
        for(int race=0;race<30;race++)
        {
            var panel=new LiveTimeDetailPage(LiveTimeFeature.Countdown,tools,()=>new("01:00","运行中","",true,0),()=>TimeSpan.FromHours(1),_=>{},()=>{},_=>{});
            using var started=new ManualResetEventSlim();
            var drawing=Task.Run(()=>{using var b=new SKBitmap(312,172);using var c=new SKCanvas(b);for(int i=0;i<50;i++){panel.Draw(c,new(0,0,312,172),new(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false));started.Set();}});
            if(!started.Wait(5000))throw new Exception("render worker did not start");
            panel.Dispose();drawing.GetAwaiter().GetResult();
        }
        Check(true,"concurrent panel rendering and disposal complete safely");
        live.Dispose();
        Check(host.Active.Count==0,"dispose unregisters all live windows");
        Console.WriteLine($"LIVE CHECKS: {count}");
    }
}

public class LiveHostProxy:DispatchProxy
{
    public bool GlobalEnabled=true;
    public List<ILiveWindow> Active=[];
    public List<ILiveWindow> Registrations=[];
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        if(method!.Name=="RegisterLiveWindow")
        {
            var window=(ILiveWindow)args![0]!;
            Registrations.Add(window);
            if(!GlobalEnabled)return new Handle(null);
            Active.Add(window);
            return new Handle(()=>{Active.Remove(window);window.OnRemoved();});
        }
        return method.ReturnType==typeof(void)?null:method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;
    }
    private sealed class Handle(Action? remove):IDisposable
    {public void Dispose()=>Interlocked.Exchange(ref remove,null)?.Invoke();}
}

namespace NotchPeninsula.Plugins
{
    public enum TextWeight { Normal, SemiBold, Bold }
    public static class WidgetKit
    {
        private static SKTypeface? font;
        public static SKTypeface Typeface(TextWeight weight=TextWeight.Normal)=>font??=Environment.GetEnvironmentVariable("CALENDAR_TEST_FONT") is {} path
            ?SKTypeface.FromFile(path):SKTypeface.Default;
    }
    public static class FontConfig
    {
        public static SKTypeface Normal=>SKTypeface.Default;
        public static SKTypeface Bold=>SKTypeface.Default;
        public static SKTypeface SemiBold=>SKTypeface.Default;
    }
}
