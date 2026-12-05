using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal enum LiveTimeFeature { Countdown, Stopwatch, Alarm, WorldClock }

internal static class LiveDurationText
{
    internal static string Format(long seconds)
    {
        seconds = Math.Max(0, seconds);
        long hours = seconds / 3600, minutes = seconds / 60 % 60;
        long remainder = seconds % 60;
        if (hours > 0) return $"{hours:00}:{minutes:00}:{remainder:00}";
        if (minutes > 0) return $"{minutes:00}:{remainder:00}";
        return $"{remainder:00} 秒";
    }
}

// The host renders each bubble every frame. The existing reminder scheduler
// prepares immutable bubble/panel snapshots once per second (or minute).
internal sealed class LiveTimeWindows : IDisposable
{
    private readonly IPluginHost host;
    private readonly ProductivityStore tools;
    private readonly Func<LiveTimeFeature, bool> enabled;
    private readonly Func<TimeSpan> alarmLead;
    private readonly Action<TimeSpan> setAlarmLead;
    private readonly Action<string> report;
    private readonly Func<bool> numbersOnly;
    private readonly Func<bool> optimized;
    private readonly Func<bool> cachePage;
    private bool cachedNumbersOnly;
    private (long Time,long Version,int Flags,long Lead,bool Numbers)? lastSync;
    private double[]? captionLaps;
    private string watchCaption="";
    private readonly LiveTimeWindow?[] windows = new LiveTimeWindow?[4];
    private readonly IDisposable?[] handles = new IDisposable?[4];
    private readonly object gate = new();
    private long alarmVersion = -1, alarmMinute = -1, worldVersion = -1, worldMinute = -1;
    private TimeSpan cachedAlarmLead;
    private (AlarmItem Item, DateTime At)? nextAlarm;
    private bool disposed;

    internal LiveTimeWindows(IPluginHost host, ProductivityStore tools, Func<LiveTimeFeature, bool> enabled,
        Func<TimeSpan> alarmLead, Action<TimeSpan> setAlarmLead, Action<string> report,Func<bool>? numbersOnly=null,Func<bool>? optimized=null,Func<bool>? cachePage=null)
    {
        this.host = host; this.tools = tools; this.enabled = enabled;
        this.alarmLead = alarmLead; this.setAlarmLead = setAlarmLead; this.report = report;
        this.numbersOnly=numbersOnly??(()=>false);
        this.optimized=optimized??(()=>true);
        this.cachePage=cachePage??(()=>true);
    }

    internal void Sync(DateTimeOffset now) { lock (gate) SyncLocked(now); }

    private void SyncLocked(DateTimeOffset now)
    {
        if (disposed) return;
        var view=tools.View;
        bool nextNumbersOnly=numbersOnly();
        if(optimized())
        {
            int flags=0;
            for(int i=0;i<4;i++)if(enabled((LiveTimeFeature)i))flags|=1<<i;
            bool ticking=((flags&1)!=0 && view.Timer.Running) || ((flags&2)!=0 && view.Stopwatch.Running) ||
                ((flags&4)!=0 && nextAlarm!=null);
            bool minuteUpdates=(flags&8)!=0 || ((flags&4)!=0 && view.Alarms.Any(a=>a.Enabled));
            long time=ticking?now.ToUnixTimeSeconds():minuteUpdates?now.ToUnixTimeSeconds()/60:0;
            var key=(time,view.Version,flags,alarmLead().Ticks,nextNumbersOnly);
            if(lastSync==key)return;
            lastSync=key;
        }
        else lastSync=null;
        if(nextNumbersOnly!=cachedNumbersOnly){cachedNumbersOnly=nextNumbersOnly;worldMinute=-1;}
        if (enabled(LiveTimeFeature.Countdown))
        {
            var timer = view.Timer;
            bool active = !timer.Completed && timer.Remaining(now) > 0 &&
                (timer.Running || timer.RemainingSeconds < timer.TotalSeconds);
            if (active)
            {
                double left = timer.Remaining(now);
                float progress = Math.Clamp((float)(1 - left / timer.TotalSeconds), 0, 1);
                var remaining = LiveDurationText.Format((long)Math.Ceiling(left));
                Show(LiveTimeFeature.Countdown, new LiveWindowVisual
                {
                    Progress = progress, Status = timer.Running ? "倒计时" : "已暂停",
                    Title = "剩余", PercentText = remaining, ProgressColor = new SKColor(50, 136, 255)
                }, new LivePanelSnapshot(remaining, timer.Running ? "正在倒计时" : "已暂停",
                    "总时长 " + LiveDurationText.Format(timer.TotalSeconds), timer.Running, progress));
            }
            else Hide(LiveTimeFeature.Countdown);
        }
        else Hide(LiveTimeFeature.Countdown);

        if (enabled(LiveTimeFeature.Stopwatch))
        {
            var watch = view.Stopwatch;
            bool active = watch.Running || watch.ElapsedSeconds > 0;
            if (active)
            {
                var elapsed = watch.Elapsed(now);
                float progress = (float)((elapsed.TotalSeconds % 60) / 60);
                string time = LiveDurationText.Format((long)elapsed.TotalSeconds);
                int laps = watch.Laps.Length;
                if(!ReferenceEquals(captionLaps,watch.Laps))
                {
                    captionLaps=watch.Laps;
                    string lastLap=laps>0?"最近计次 "+StopwatchState.Format(watch.Laps[^1]-(laps>1?watch.Laps[^2]:0)):"还没有计次";
                    watchCaption=$"已记 {laps} 次 · {lastLap}";
                }
                Show(LiveTimeFeature.Stopwatch, new LiveWindowVisual
                {
                    Progress = progress, Status = watch.Running ? "秒表" : "已暂停", Title = "计时",
                    PercentText = time, ProgressColor = new SKColor(255, 113, 52)
                }, new LivePanelSnapshot(time, watch.Running ? "正在计时" : "已暂停",
                    watchCaption, watch.Running, progress));
            }
            else Hide(LiveTimeFeature.Stopwatch);
        }
        else Hide(LiveTimeFeature.Stopwatch);

        if (enabled(LiveTimeFeature.Alarm))
        {
            long minute = now.ToUnixTimeSeconds() / 60, version = view.Version;
            TimeSpan lead = alarmLead();
            if (minute != alarmMinute || version != alarmVersion || lead != cachedAlarmLead)
            {
                nextAlarm = tools.NextAlarm(now.LocalDateTime, lead);
                alarmMinute = minute; alarmVersion = version; cachedAlarmLead = lead;
            }
            if (nextAlarm is {} alarm && alarm.At >= now.LocalDateTime)
            {
                double seconds = (alarm.At - now.LocalDateTime).TotalSeconds;
                float progress = Math.Clamp((float)(1 - seconds / lead.TotalSeconds), 0, 1);
                Show(LiveTimeFeature.Alarm, new LiveWindowVisual
                {
                    Progress = progress, Status = "闹钟", Title = "将响铃",
                    PercentText = alarm.At.ToString("HH:mm"), ProgressColor = new SKColor(255, 181, 58)
                }, new LivePanelSnapshot(alarm.At.ToString("HH:mm"), alarm.Item.Title,
                    $"{alarm.At:M月d日} · 约 {Math.Ceiling(seconds / 60)} 分钟后", true, progress,
                    AlarmId: alarm.Item.Id));
            }
            else Hide(LiveTimeFeature.Alarm);
        }
        else Hide(LiveTimeFeature.Alarm);

        if (enabled(LiveTimeFeature.WorldClock))
        {
            long minute = now.ToUnixTimeSeconds() / 60, version = view.Version;
            if (minute != worldMinute || version != worldVersion || handles[(int)LiveTimeFeature.WorldClock] == null)
            {
                var ids = view.WorldClockIds;
                var cities=new LiveWorldRow[ids.Length];
                for(int i=0;i<ids.Length;i++)
                {
                    string id=ids[i];
                    var city = WorldClocks.Find(id)!;
                    var time = WorldClocks.Time(id, now);
                    cities[i]=new(id,city.Name,time.ToString("HH:mm"),time.ToString("M月d日"));
                }
                var first = cities.FirstOrDefault();
                string shownTime = first?.Time ?? "选城市";
                Show(LiveTimeFeature.WorldClock, new LiveWindowVisual
                {
                    Progress = first == null ? 0 : (float)(int.Parse(shownTime[3..5]) / 60.0),
                    Status = "世界时钟", Title = first?.Name ?? "城市", PercentText = shownTime,
                    ProgressColor = new SKColor(80, 207, 180)
                }, new LivePanelSnapshot(shownTime, first?.Name ?? "还没有选择城市",
                    "", false, 0, Cities: cities, SelectedCityIds: ids));
                worldMinute = minute; worldVersion = version;
            }
        }
        else Hide(LiveTimeFeature.WorldClock);
    }

    private void Show(LiveTimeFeature feature, LiveWindowVisual visual, LivePanelSnapshot panel)
    {
        if(cachedNumbersOnly)
            visual=visual with {Status="",Title="",PercentText=new string((visual.PercentText??"").Where(c=>char.IsAsciiDigit(c) || c==':').ToArray())};
        int index = (int)feature;
        // A disabled host returns an empty handle. Retain it until this activity
        // ends; registering again every tick cannot override the host switch.
        if (handles[index] == null)
        {
            var window = new LiveTimeWindow(feature, tools, alarmLead, setAlarmLead,
                () => Sync(DateTimeOffset.Now), report,cachePage);
            window.SetSnapshot(visual, panel);
            windows[index] = window;
            handles[index] = host.RegisterLiveWindow(window);
        }
        else windows[index]!.SetSnapshot(visual, panel);
    }

    private void Hide(LiveTimeFeature feature)
    {
        int index = (int)feature;
        var handle = handles[index]; handles[index] = null; windows[index] = null;
        handle?.Dispose();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var feature in Enum.GetValues<LiveTimeFeature>()) Hide(feature);
        }
    }

    private sealed class LiveTimeWindow : ILiveWindow
    {
        private sealed record Snapshot(LiveWindowVisual Visual, LivePanelSnapshot Panel);
        private Snapshot current = new(new LiveWindowVisual(), new LivePanelSnapshot("", "", "", false, 0));
        private readonly LiveTimeFeature feature;
        private readonly LiveTimeDetailPage page;
        private readonly object renderGate=new();
        private bool removed;
        private readonly SKPaint numberPaint=new(){IsAntialias=true,TextAlign=SKTextAlign.Center};
        internal LiveTimeWindow(LiveTimeFeature feature, ProductivityStore tools,
            Func<TimeSpan> alarmLead, Action<TimeSpan> setAlarmLead, Action refresh, Action<string> report,Func<bool> cachePage)
        {
            this.feature = feature;
            page = new LiveTimeDetailPage(feature, tools, () => Volatile.Read(ref current).Panel,
                alarmLead, setAlarmLead, refresh, report,cachePage);
        }
        public string Id => "calendar-planner." + feature.ToString().ToLowerInvariant();
        public IDetailPage DetailPage => page;
        internal void SetSnapshot(LiveWindowVisual visual, LivePanelSnapshot panel)
            => Volatile.Write(ref current, new Snapshot(visual, panel));
        public LiveWindowVisual GetVisual() => Volatile.Read(ref current).Visual;
        public void DrawInner(SKCanvas canvas, SKRect rect, WidgetFrame frame)
        {
            lock(renderGate){if(!removed)DrawInnerLocked(canvas,rect,frame);}
        }
        private void DrawInnerLocked(SKCanvas canvas, SKRect rect, WidgetFrame frame)
        {
            var visual=GetVisual();
            if(!string.IsNullOrEmpty(visual.Status) || !string.IsNullOrEmpty(visual.Title))
            {
                LiveWindowDefaults.DrawInnerText(canvas,rect,frame,visual);
                return;
            }
            if(rect.Width<=2 || rect.Height<=2)return;
            string value=visual.PercentText??"";
            numberPaint.Typeface=WidgetKit.Typeface(TextWeight.SemiBold);
            numberPaint.Color=frame.Theme.TextColor.WithAlpha(frame.Alpha);
            numberPaint.TextSize=rect.Height*0.46f;
            float measured=numberPaint.MeasureText(value);
            if(measured>rect.Width*0.95f)numberPaint.TextSize*=rect.Width*0.95f/measured;
            var metrics=numberPaint.FontMetrics;
            canvas.DrawText(value,rect.MidX,rect.MidY-(metrics.Ascent+metrics.Descent)/2,numberPaint);
        }
        public void OnRemoved()
        {
            page.Dispose();
            lock(renderGate){if(removed)return;removed=true;numberPaint.Dispose();}
        }
        public void OnHostEnabledChanged(bool enabled) { /* Island time tools remain available. */ }
    }
}
