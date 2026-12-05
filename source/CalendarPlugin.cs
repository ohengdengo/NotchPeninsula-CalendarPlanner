using System.IO;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

public sealed class CalendarPlugin : INotchPlugin, IDisposable
{
    public string Id => "calendar-planner";
    public string DisplayName => "日历日程 · 重要日 · 便签 · 闹钟计时器";
    // The host displays INotchPlugin.Version. Read the assembly version generated
    // from CalendarPlanner.csproj so it cannot drift from the packaged DLL.
    public string Version => typeof(CalendarPlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author => "恒灯";
    internal const string WidgetId="calendar-planner.calendar";
    private IPluginHost? host;
    private Action? notifyDetailSize;
    private int detailWidth=560;
    internal int DetailWidth=>Volatile.Read(ref detailWidth);
    private int headCollapseSeconds=3;
    internal TimeSpan HeadCollapseDelay=>headCollapseSeconds<=0?TimeSpan.FromMilliseconds(-1):TimeSpan.FromSeconds(headCollapseSeconds);
    internal void SetHeadCollapseSeconds(int seconds)
    {
        if(seconds is not (0 or 2 or 3 or 5 or 8))return;
        Volatile.Write(ref headCollapseSeconds,seconds);
        host?.SetSetting("head-collapse-seconds",seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Changed();
    }
    internal void SetDetailWidth(int value)
    {
        value=Math.Clamp(value,480,960);
        if(value==DetailWidth)return;
        host?.SetSetting("detail-width",value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Volatile.Write(ref detailWidth,value);
        InvalidateDetailSize();
        Changed();
    }
    internal void InvalidateDetailSize()
    {
        try{notifyDetailSize?.Invoke();}
        catch(MissingMethodException){notifyDetailSize=null;}
    }
    private CalendarStore? store;
    private ProductivityStore? tools;
    internal ProductivityStore Tools=>tools!;
    private LiveTimeWindows? liveWindows;
    private CalendarWidget? widget;
    private PerformanceOptions performance=new();
    private long renderRevision;
    internal PerformanceOptions Performance=>Volatile.Read(ref performance);
    internal long RenderRevision=>Interlocked.Read(ref renderRevision);
    private readonly int[] liveFlags=[1,1,1,0];
    private int alarmLeadMinutes=60;
    private int liveNumbersOnly;
    internal bool LiveNumbersOnly=>Volatile.Read(ref liveNumbersOnly)!=0;
    private PlannerUi? ui;
    private IDisposable? timer;
    private int running, disposed;
    private DateTime lastDay, lastTick;
    private DateTime nextReminder=DateTime.MinValue;
    private int startupDurationSeconds=8;
    private int startupFields=(int)StartupFields.All;
    private bool startupPending=true;
    private readonly CancellationTokenSource startupMspCancellation=new();
    private IDetailPage? openingStartupPage;
    private sealed record BriefSnapshot(string Weather,string Saying);
    private BriefSnapshot detailBrief=new("","");
    private long detailBriefRefreshAfter;
    private int detailBriefReading;
    internal (string Weather,string Saying) DetailBrief
    {
        get
        {
            var snapshot=Volatile.Read(ref detailBrief);
            return (snapshot.Weather,snapshot.Saying);
        }
    }
    internal void RefreshDetailBrief()
    {
        if(Volatile.Read(ref disposed)!=0 || !NotchPeninsula.MspNotchBridge.IsEnabled ||
           DateTime.UtcNow.Ticks<Interlocked.Read(ref detailBriefRefreshAfter) ||
           Interlocked.CompareExchange(ref detailBriefReading,1,0)!=0)return;
        var stop=startupMspCancellation.Token;
        _=Task.Run(async()=>
        {
            try
            {
                var additions=await StartupMspClient.ReadAsync(stop,true,true).ConfigureAwait(false);
                if(Volatile.Read(ref disposed)!=0)return;
                Volatile.Write(ref detailBrief,new(additions.Weather,additions.Saying));
                int minutes=additions.Weather.Length>0 || additions.Saying.Length>0?5:1;
                Interlocked.Exchange(ref detailBriefRefreshAfter,DateTime.UtcNow.AddMinutes(minutes).Ticks);
                host?.RequestRedraw();
            }
            finally{Volatile.Write(ref detailBriefReading,0);}
        });
    }
    private IslandDisplaySettings islandDisplay=IslandDisplaySettings.Default;
    // 折叠态各字段字体 + 展开态全局字体（不可变 record，用 Volatile 整体替换）。
    private FontScale foldTimeFont=FontScale.FoldDefault,foldDateFont=FontScale.FoldDefault,foldWeekdayFont=FontScale.FoldDefault;
    private FontScale detailFont=FontScale.DetailDefault;
    private int backdropTone=(int)BackdropTone.Auto;
    internal BackdropTone BackdropTone=>(BackdropTone)Volatile.Read(ref backdropTone);
    internal FontScale FoldFont(IslandPart part)=>part switch
    {
        IslandPart.Time=>Volatile.Read(ref foldTimeFont),
        IslandPart.Date=>Volatile.Read(ref foldDateFont),
        IslandPart.Weekday=>Volatile.Read(ref foldWeekdayFont),
        _=>FontScale.FoldDefault
    };
    internal FontScale DetailFont=>Volatile.Read(ref detailFont);
    private long lastIslandTick;
    private readonly int[] cueMinutes=[480,1200,0];
    private readonly int[] cueEnabled=new int[3];
    private readonly string[] cueLast=["","",""];
    private readonly string[] cueTitles=[DailyCues.DefaultTitle(DailyCueKind.Morning),DailyCues.DefaultTitle(DailyCueKind.Evening),DailyCues.DefaultTitle(DailyCueKind.Midnight)];
    private readonly string[] cueBodies=[DailyCues.DefaultBody(DailyCueKind.Morning),DailyCues.DefaultBody(DailyCueKind.Evening),DailyCues.DefaultBody(DailyCueKind.Midnight)];
    private readonly int[] soundChoices=[0,1];
    private readonly string[] customAudio=["",""];
    private ReminderAudio? audio;
    internal int StartupDurationSeconds=>Volatile.Read(ref startupDurationSeconds);
    internal StartupFields StartupDisplayFields=> (StartupFields)Volatile.Read(ref startupFields);
    internal IslandDisplaySettings IslandDisplay=>Volatile.Read(ref islandDisplay);
    internal bool IslandIconVisible=>IslandDisplay.Has(IslandFields.Icon);
    internal bool CueEnabled(DailyCueKind kind)=>Volatile.Read(ref cueEnabled[(int)kind])!=0;
    internal int CueMinute(DailyCueKind kind)=>Volatile.Read(ref cueMinutes[(int)kind]);
    internal (string Title,string Body) CueContent(DailyCueKind kind)=>(Volatile.Read(ref cueTitles[(int)kind]),Volatile.Read(ref cueBodies[(int)kind]));
    internal SoundChoice SoundSelection(SoundKind kind)=>(SoundChoice)Volatile.Read(ref soundChoices[(int)kind]);
    internal string CustomSoundName(SoundKind kind)=>Path.GetFileName(Volatile.Read(ref customAudio[(int)kind]));
    internal bool LiveEnabled(LiveTimeFeature feature)=>Volatile.Read(ref liveFlags[(int)feature])!=0;
    internal TimeSpan AlarmLiveLead=>TimeSpan.FromMinutes(Volatile.Read(ref alarmLeadMinutes));
    internal string Status {get;private set;}="";
    internal CalendarStore Store => store!;
    public void Initialize(IPluginHost host)
    {
        this.host=host;
        notifyDetailSize=DetailSizing.Bind(host);
        if(int.TryParse(host.GetSetting("detail-width","560"),out int savedWidth))detailWidth=Math.Clamp(savedWidth,480,960);
        if(int.TryParse(host.GetSetting("head-collapse-seconds","3"),out int savedCollapse) && savedCollapse is 0 or 2 or 3 or 5 or 8)
            Volatile.Write(ref headCollapseSeconds,savedCollapse);
        var options=new PerformanceOptions();
        foreach(var feature in Enum.GetValues<PerformanceFeature>())
            if(host.GetSetting(PerformanceOptions.Key(feature),"1")=="0")options=options.Toggle(feature);
        Volatile.Write(ref performance,options);
        if(options.Background)CalendarDetail.PrepareRenderer();
        if(int.TryParse(host.GetSetting("startup-toast-seconds","8"),out var seconds) &&
           seconds is 0 or 4 or 8 or 12 or 20 or 30 or 60)
            Volatile.Write(ref startupDurationSeconds,seconds);
        var savedFields=host.GetSetting("startup-toast-fields","127");
        bool migrated=host.GetSetting("startup-msp-fields-migrated","0")=="1";
        if(int.TryParse(savedFields,out var fields) && fields is >0 and <=127 && (fields & 31)!=0)
        {
            // 老版本只有五个日历字段。迁移时保留原选择，给新增的两项默认开启一次。
            if(fields<=31 && !migrated)
            {
                fields|=(int)(StartupFields.Weather|StartupFields.Saying);
                host.SetSetting("startup-toast-fields",fields.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            Volatile.Write(ref startupFields,fields);
        }
        if(!migrated)host.SetSetting("startup-msp-fields-migrated","1");
        Volatile.Write(ref islandDisplay,IslandDisplaySettings.Load(
            host.GetSetting("island-display-order",""),host.GetSetting("island-display-fields",""),
            host.GetSetting("island-icon-visible","0")=="1"));
        Volatile.Write(ref foldTimeFont,FontScale.Load(host.GetSetting("font-island-time",""),FontScale.FoldDefault));
        Volatile.Write(ref foldDateFont,FontScale.Load(host.GetSetting("font-island-date",""),FontScale.FoldDefault));
        Volatile.Write(ref foldWeekdayFont,FontScale.Load(host.GetSetting("font-island-weekday",""),FontScale.FoldDefault));
        Volatile.Write(ref detailFont,FontScale.Load(host.GetSetting("font-detail",""),FontScale.DetailDefault));
        if(int.TryParse(host.GetSetting("backdrop-tone","0"),out int tone) && tone is >=0 and <=3)
            Volatile.Write(ref backdropTone,tone);
        ThemeText.BindTone(()=>BackdropTone);
        foreach(var kind in DailyCues.Kinds)
        {
            int i=(int)kind;string key=kind.ToString().ToLowerInvariant();
            if(int.TryParse(host.GetSetting("cue-"+key+"-minute",DailyCues.DefaultMinute(kind).ToString()),out int minute) && minute is >=0 and <1440)
                cueMinutes[i]=minute;
            cueEnabled[i]=host.GetSetting("cue-"+key+"-enabled","0")=="1"?1:0;
            cueLast[i]=host.GetSetting("cue-"+key+"-last","");
            var title=host.GetSetting("cue-"+key+"-title",DailyCues.DefaultTitle(kind));
            var body=host.GetSetting("cue-"+key+"-body",DailyCues.DefaultBody(kind));
            try{DailyCues.ValidateContent(title,body);cueTitles[i]=title;cueBodies[i]=body;}catch(ArgumentException){}
        }
        store=new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NotchPeninsula","CalendarPlanner","calendar.json"));
        tools=new(Path.Combine(store.DirectoryPath,"tools.json"));
        store.OptimizationsEnabled=tools.OptimizationsEnabled=Performance.Adaptive;
        Volatile.Write(ref liveNumbersOnly,host.GetSetting("live-numbers-only","0")=="1"?1:0);
        if(int.TryParse(host.GetSetting("live-alarm-lead-minutes","60"),out int alarmMinutes) && alarmMinutes is >=1 and <=5999)
            Volatile.Write(ref alarmLeadMinutes,alarmMinutes);
        foreach(var feature in Enum.GetValues<LiveTimeFeature>())
        {
            string key="live-"+feature.ToString().ToLowerInvariant()+"-enabled";
            liveFlags[(int)feature]=host.GetSetting(key,liveFlags[(int)feature]==1?"1":"0")=="1"?1:0;
        }
        foreach(var kind in new[]{SoundKind.Schedule,SoundKind.Alarm})
        {
            int i=(int)kind;string key=kind.ToString().ToLowerInvariant();
            if(int.TryParse(host.GetSetting("sound-"+key+"-choice",i.ToString()),out int choice) && choice is >=0 and <=2)
                soundChoices[i]=choice;
            var name=host.GetSetting("sound-"+key+"-file","");
            if(name==key+".wav" || name==key+".mp3")
                customAudio[i]=Path.Combine(store.DirectoryPath,"sounds",name);
        }
        audio=new(kind=>(SoundSelection(kind),Volatile.Read(ref customAudio[(int)kind])));
        host.RegisterUninstallDirectory(store.DirectoryPath);
        ui=new(this,host);
        widget=new CalendarWidget(this);host.RegisterWidget(widget);
        liveWindows=new LiveTimeWindows(host,tools,LiveEnabled,()=>AlarmLiveLead,SetAlarmLiveLead,ReportError,()=>LiveNumbersOnly,()=>Performance.Adaptive,()=>Performance.Cache);
        try{liveWindows.Sync(DateTimeOffset.Now);}catch(Exception ex){Status="实况窗初始化失败："+ex.Message;}
        lastDay=DateTime.Today;
        lastIslandTick=ClockTick(DateTime.Now,IslandDisplay);
        timer=host.ScheduleRefresh(TimeSpan.FromSeconds(1),Tick);
        Status=store.Error;
    }
    private void Tick()
    {
        if(Volatile.Read(ref disposed)!=0 || Interlocked.Exchange(ref running,1)!=0)return;
        try
        {
            var now=DateTime.Now;
            if(now<lastTick)nextReminder=DateTime.MinValue;
            lastTick=now;
            bool redraw=false;
            if(now.Date!=lastDay){lastDay=now.Date;host?.InvalidateWidgetLayout();redraw=true;}
            var layoutTick=ClockTick(now,IslandDisplay);
            if(layoutTick!=lastIslandTick){lastIslandTick=layoutTick;host?.InvalidateWidgetLayout();redraw=true;}
            if(now>=nextReminder)
            {
                bool delivered=false;
                var tool=Tools.HasActiveAlerts?Tools.Due(DateTimeOffset.Now).FirstOrDefault():null;
                if(tool!=null && Tools.IsCurrent(tool))
                {
                    ui?.ToolReminder(tool.Title,tool.Body,tool.AlarmId,tool.RingDurationMinutes);
                    Tools.MarkFired(tool,DateTimeOffset.Now);nextReminder=now.AddSeconds(10);delivered=true;
                }
                var due=tool==null && Store.HasReminders?Store.Due(now).FirstOrDefault():null;
                if(due!=null && Store.IsCurrent(due))
                {
                    string title=(now-due.Due>TimeSpan.FromMinutes(1)?"补提醒 · ":"")+due.Entry.Title;
                    string body=$"{due.Start:MM-dd} {due.TimeLabel}"+(due.Entry.Place.Length>0?" · "+due.Entry.Place:"");
                    if(due.Entry.Reminder==ReminderMode.PopupSound) ui?.Reminder(title,body,due.Entry.Id);
                    else
                    {
                        host?.PostReminder(new(){Source="日历日程",Title=title,Body=body,IconPath=CalendarIcon.DataUri,Duration=TimeSpan.FromSeconds(8),OnClick=()=>Open(due.Start.Date,due.Entry.Id)});
                        if(due.Entry.Reminder==ReminderMode.IslandSound)ui?.Sound();
                    }
                    Store.MarkFired(due,now);
                    nextReminder=now.AddSeconds(10);
                    delivered=true;
                }
                // A due reminder has priority over the one-time startup brief.
                if(!delivered && (CueEnabled(DailyCueKind.Morning) || CueEnabled(DailyCueKind.Evening) || CueEnabled(DailyCueKind.Midnight)) &&
                    DailyCues.Due(now,CueEnabled,CueMinute,kind=>Volatile.Read(ref cueLast[(int)kind])) is {} cue)
                {
                    var templates=CueContent(cue);
                    var(title,body)=DailyCues.Brief(cue,now,Store.Entries,templates.Title,templates.Body);
                    host?.PostReminder(new(){Source="日历日程",Title=title,Body=body,IconPath=CalendarIcon.DataUri,
                        Duration=TimeSpan.FromSeconds(8),OnClick=()=>host?.OpenDetailPage(WidgetId)});
                    string stamp=now.ToString("yyyyMMdd");
                    host?.SetSetting("cue-"+cue.ToString().ToLowerInvariant()+"-last",stamp);
                    Volatile.Write(ref cueLast[(int)cue],stamp);
                    nextReminder=now.AddSeconds(10);delivered=true;
                }
                if(startupPending && !delivered)
                {
                    if(StartupDurationSeconds>0)BeginStartupBrief();
                    startupPending=false;
                }
            }
            string errors=Store.Error.Length==0?Tools.Error:Tools.Error.Length==0?Store.Error:Store.Error+" · "+Tools.Error;
            if(Status!=errors){Status=errors;redraw=true;}
            try{liveWindows?.Sync(DateTimeOffset.Now);}catch(Exception ex){Status="实况窗更新失败："+ex.Message;}
            if(redraw)host?.RequestRedraw();
        }
        catch(Exception ex){Status="提醒或保存失败："+ex.Message;nextReminder=DateTime.Now.AddSeconds(30);}
        finally {Volatile.Write(ref running,0);}
    }
    internal void OpenTools(int tab,string? id=null)
    {if(Volatile.Read(ref disposed)!=0)return;host?.CloseDetailPage();ui?.OpenTools(tab,id);}
    internal void OpenTimerInput(int seconds)=>OpenTools(1,"timer-input:"+TimerSelection.Text(seconds));
    internal void CloseDetail()=>host?.CloseDetailPage();
    internal void ReportError(string message)=>Status=message;
    internal void Toggle() {if(Volatile.Read(ref disposed)==0)host?.ToggleDetailPage(WidgetId);}
    internal void Open(DateTime? date=null,string? id=null,bool? createImportant=null)
    {
        if(Volatile.Read(ref disposed)!=0)return;
        host?.CloseDetailPage();ui?.Open(date??DateTime.Today,id,createImportant);
    }
    internal void Changed()
    {
        if(Volatile.Read(ref disposed)!=0)return;
        Interlocked.Increment(ref renderRevision);host?.RequestRedraw();
    }
    internal void TogglePerformance(PerformanceFeature feature)
    {
        var next=Performance.Toggle(feature);
        host?.SetSetting(PerformanceOptions.Key(feature),next.Selected(feature)?"1":"0");
        Volatile.Write(ref performance,next);
        Store.OptimizationsEnabled=Tools.OptimizationsEnabled=next.Adaptive;
        Changed();
    }
    private static long ClockTick(DateTime now,IslandDisplaySettings options)=>options.Has(IslandFields.Time)
        ?now.Ticks/(options.Has(IslandFields.Seconds)?TimeSpan.TicksPerSecond:TimeSpan.TicksPerMinute):0;
    private void SaveIslandDisplay(IslandDisplaySettings next)
    {
        host?.SetSetting("island-display-fields",next.PersistedFields);
        host?.SetSetting("island-display-order",next.PersistedOrder);
        host?.SetSetting("island-icon-visible",next.Has(IslandFields.Icon)?"1":"0");
        Volatile.Write(ref islandDisplay,next);
        lastIslandTick=ClockTick(DateTime.Now,next);
        host?.InvalidateWidgetLayout();Changed();
    }
    internal void ToggleIslandField(IslandFields field)=>SaveIslandDisplay(IslandDisplay.Toggle(field));
    internal void MoveIslandPart(IslandPart part,int direction)=>SaveIslandDisplay(IslandDisplay.Move(part,direction));
    private static string FoldFontKey(IslandPart part)=>part switch
    {
        IslandPart.Time=>"font-island-time",IslandPart.Date=>"font-island-date",
        IslandPart.Weekday=>"font-island-weekday",_=>"font-island-icon"
    };
    internal void SetFoldFont(IslandPart part,FontScale value)
    {
        if(part is not (IslandPart.Time or IslandPart.Date or IslandPart.Weekday))return;
        switch(part)
        {
            case IslandPart.Time:Volatile.Write(ref foldTimeFont,value);break;
            case IslandPart.Date:Volatile.Write(ref foldDateFont,value);break;
            default:Volatile.Write(ref foldWeekdayFont,value);break;
        }
        host?.SetSetting(FoldFontKey(part),value.Persist);
        host?.InvalidateWidgetLayout();  // 字号变化 → 折叠态宽度自适应
        Changed();
    }
    internal void AdjustFoldFontSize(IslandPart part,int delta)=>SetFoldFont(part,FoldFont(part).StepSize(delta));
    internal void CycleFoldFontGrade(IslandPart part)=>SetFoldFont(part,FoldFont(part).NextGrade());
    internal void SetDetailFont(FontScale value)
    {
        Volatile.Write(ref detailFont,value);
        host?.SetSetting("font-detail",value.Persist);
        InvalidateDetailSize();  // 字号靠画布 scale 放大：不重测 rect，scale 不变、改了也看不出来
        Changed();
    }
    internal void AdjustDetailFontSize(int delta)=>SetDetailFont(DetailFont.StepSize(delta));
    internal void CycleDetailFontGrade()=>SetDetailFont(DetailFont.NextGrade());
    internal void SetBackdropTone(BackdropTone tone)
    {
        if(tone is <BackdropTone.Auto or >BackdropTone.LightOpaque)return;
        Volatile.Write(ref backdropTone,(int)tone);
        host?.SetSetting("backdrop-tone",((int)tone).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Changed();
    }
    internal void ResetFonts()
    {
        SetFoldFont(IslandPart.Time,FontScale.FoldDefault);
        SetFoldFont(IslandPart.Date,FontScale.FoldDefault);
        SetFoldFont(IslandPart.Weekday,FontScale.FoldDefault);
        SetDetailFont(FontScale.DetailDefault);
        SetBackdropTone(BackdropTone.Auto);
    }
    internal void SetIslandIcon(bool visible)
    {
        if(IslandIconVisible!=visible)ToggleIslandField(IslandFields.Icon);
    }
    internal void SetLiveEnabled(LiveTimeFeature feature,bool enabled)
    {
        if(!Enum.IsDefined(feature))throw new ArgumentOutOfRangeException(nameof(feature));
        host?.SetSetting("live-"+feature.ToString().ToLowerInvariant()+"-enabled",enabled?"1":"0");
        Volatile.Write(ref liveFlags[(int)feature],enabled?1:0);
        try{liveWindows?.Sync(DateTimeOffset.Now);}catch(Exception ex){Status="实况窗切换失败："+ex.Message;}
        Changed();
    }
    internal void SetLiveNumbersOnly(bool enabled)
    {
        host?.SetSetting("live-numbers-only",enabled?"1":"0");
        Volatile.Write(ref liveNumbersOnly,enabled?1:0);
        liveWindows?.Sync(DateTimeOffset.Now);
        Changed();
    }
    internal void SetAlarmLiveLead(TimeSpan lead)
    {
        if(lead.TotalMinutes!=Math.Truncate(lead.TotalMinutes) || lead.TotalMinutes is <1 or >5999)
            throw new ArgumentOutOfRangeException(nameof(lead));
        int minutes=(int)lead.TotalMinutes;
        host?.SetSetting("live-alarm-lead-minutes",minutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Volatile.Write(ref alarmLeadMinutes,minutes);
        try{liveWindows?.Sync(DateTimeOffset.Now);}catch(Exception ex){Status="闹钟实况设置失败："+ex.Message;}
        Changed();
    }
    internal void SetCueEnabled(DailyCueKind kind,bool enabled)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        host?.SetSetting("cue-"+kind.ToString().ToLowerInvariant()+"-enabled",enabled?"1":"0");
        Volatile.Write(ref cueEnabled[(int)kind],enabled?1:0);Changed();
    }
    internal void SetCueMinute(DailyCueKind kind,int minute)
    {
        if(!Enum.IsDefined(kind)||minute is <0 or >=1440)throw new ArgumentOutOfRangeException(nameof(minute));
        host?.SetSetting("cue-"+kind.ToString().ToLowerInvariant()+"-minute",minute.ToString());
        Volatile.Write(ref cueMinutes[(int)kind],minute);Changed();
    }
    internal void SetCueContent(DailyCueKind kind,string title,string body)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        DailyCues.ValidateContent(title,body);
        string key="cue-"+kind.ToString().ToLowerInvariant();
        host?.SetSetting(key+"-body",body);
        host?.SetSetting(key+"-title",title);
        Volatile.Write(ref cueBodies[(int)kind],body);
        Volatile.Write(ref cueTitles[(int)kind],title);
        Changed();
    }
    internal void PreviewCue(DailyCueKind kind)
    {
        var templates=CueContent(kind);
        PreviewCue(kind,templates.Title,templates.Body);
    }
    internal void PreviewCue(DailyCueKind kind,string titleTemplate,string bodyTemplate)
    {
        var(title,body)=DailyCues.Brief(kind,DateTime.Now,Store.Entries,titleTemplate,bodyTemplate);
        host?.PostReminder(new(){Source="日历日程",Title=title,Body=body,IconPath=CalendarIcon.DataUri,
            Duration=TimeSpan.FromSeconds(8),OnClick=()=>host?.OpenDetailPage(WidgetId)});
    }
    internal void SetSoundChoice(SoundKind kind,SoundChoice choice)
    {
        if(!Enum.IsDefined(kind)||!Enum.IsDefined(choice))throw new ArgumentOutOfRangeException(nameof(choice));
        if(choice==SoundChoice.Custom && !File.Exists(Volatile.Read(ref customAudio[(int)kind])))
            throw new ArgumentException("请先导入 WAV 或 MP3 音频。");
        host?.SetSetting("sound-"+kind.ToString().ToLowerInvariant()+"-choice",((int)choice).ToString());
        Volatile.Write(ref soundChoices[(int)kind],(int)choice);Changed();
    }
    internal void ImportSound(SoundKind kind,string path)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        string target=ReminderAudio.Import(path,Path.Combine(Store.DirectoryPath,"sounds"),kind);
        string name=Path.GetFileName(target);
        host?.SetSetting("sound-"+kind.ToString().ToLowerInvariant()+"-file",name);
        Volatile.Write(ref customAudio[(int)kind],target);
        SetSoundChoice(kind,SoundChoice.Custom);
    }
    internal void PlaySound(SoundKind kind)=>audio?.Play(kind);
    internal void StopSound()=>audio?.Stop();
    internal void PreviewSound(SoundKind kind)=>PlaySound(kind);
    internal void ImportSoundFromWindow(SoundKind kind)=>ui?.OpenSoundImport(kind);
    internal void EditCueTime(DailyCueKind kind)=>ui?.OpenCueTime(kind);
    internal void EditCueContent(DailyCueKind kind)=>ui?.OpenCueContent(kind);
    internal void SetStartupDuration(int seconds)
    {
        if(seconds is not (0 or 4 or 8 or 12 or 20 or 30 or 60))throw new ArgumentOutOfRangeException(nameof(seconds));
        host?.SetSetting("startup-toast-seconds",seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Volatile.Write(ref startupDurationSeconds,seconds);
        Changed();
    }
    internal void PreviewStartupBrief()=>BeginStartupBrief(preview:true);
    internal void ToggleStartupField(StartupFields field)
    {
        if(field is not (StartupFields.Date or StartupFields.Lunar or StartupFields.SolarTerm or StartupFields.Festival or StartupFields.Agenda or StartupFields.Weather or StartupFields.Saying))
            throw new ArgumentOutOfRangeException(nameof(field));
        var next=StartupDisplayFields ^ field;
        if((next & StartupFields.Calendar)==StartupFields.None)throw new ArgumentException("请至少保留一项日历内容。");
        host?.SetSetting("startup-toast-fields",((int)next).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Volatile.Write(ref startupFields,(int)next);
        Changed();
    }
    // Read available providers once and show a single island notice.
    private void BeginStartupBrief(bool preview=false)
    {
        var stop=startupMspCancellation.Token;
        var fields=StartupDisplayFields;
        _=Task.Run(async()=>
        {
            (string Weather,string Saying) additions=("","");
            if(NotchPeninsula.MspNotchBridge.IsEnabled &&
               (fields.HasFlag(StartupFields.Weather) || fields.HasFlag(StartupFields.Saying)))
                additions=await StartupMspClient.ReadAsync(stop,
                    fields.HasFlag(StartupFields.Weather),fields.HasFlag(StartupFields.Saying)).ConfigureAwait(false);
            if(Volatile.Read(ref disposed)==0)
            {
                if(fields.HasFlag(StartupFields.Weather) && fields.HasFlag(StartupFields.Saying))
                {
                    Volatile.Write(ref detailBrief,new(additions.Weather,additions.Saying));
                    if(additions.Weather.Length>0 || additions.Saying.Length>0)
                        Interlocked.Exchange(ref detailBriefRefreshAfter,DateTime.UtcNow.AddMinutes(5).Ticks);
                }
                PostStartupBrief(DateTime.Now,additions.Weather,additions.Saying,preview);
            }
        });
    }
    private void PostStartupBrief(DateTime now,string weather="",string saying="",bool preview=false)
    {
        if(host is null || Volatile.Read(ref disposed)!=0 || (StartupDurationSeconds==0 && !preview))return;
        var content=CalendarBrief.BuildNotice(now,Store.Entries,StartupDisplayFields,weather,saying);
        int seconds=Math.Max(StartupDurationSeconds,4);
        var page=new StartupNoticePage(content,seconds,()=>host?.OpenDetailPage(WidgetId));
        Volatile.Write(ref openingStartupPage,page);
        try{host.OpenDetailPage(WidgetId);}
        finally{Volatile.Write(ref openingStartupPage,null);}
        _=CloseStartupPageLater(page,seconds,startupMspCancellation.Token);
    }
    private async Task CloseStartupPageLater(IDetailPage page,int seconds,CancellationToken stop)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds),stop).ConfigureAwait(false);
            // Only close the notice that we opened; never close a page the user opened later.
            if(Volatile.Read(ref disposed)==0 &&
               ReferenceEquals(NotchPeninsula.Plugins.PluginManager.Instance.Host.ActiveDetailPage,page))
                host?.CloseDetailPage();
        }
        catch(OperationCanceledException){}
    }
    internal void TestReminder()=>host?.PostReminder(new(){Source="日历日程",Title="提醒测试",Body="灵动岛日程提醒接口已调用。",IconPath=CalendarIcon.DataUri,Duration=TimeSpan.FromSeconds(6)});
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        startupMspCancellation.Cancel();
        startupMspCancellation.Dispose();
        timer?.Dispose();
        audio?.Dispose();
        // Avoid tearing down UI while the scheduler is dispatching a reminder.
        SpinWait.SpinUntil(()=>Volatile.Read(ref running)==0,2000);
        liveWindows?.Dispose();
        widget?.Dispose();
        ui?.Dispose();host=null;
    }
    private sealed class CalendarWidget : IAutoWidthWidget,IDisposable
    {
        private readonly CalendarPlugin plugin;
        private readonly CalendarDetail detail;
        private SKPaint? paint;
        private sealed record Segment(IslandPart Part,string Text,float Width,float Size,TextWeight Weight);
        private sealed record LayoutState(IslandDisplaySettings Options,long Clock,DateTime Day,nint NormalFont,nint BoldFont,
            FontScale TimeFont,FontScale DateFont,FontScale WeekdayFont,Box Box,Segment[] Segments);
        private LayoutState? layout;
        public CalendarWidget(CalendarPlugin p){plugin=p;detail=new CalendarDetail(p);}
        public string Id=>WidgetId;
        public string DisplayName=>"日历与日程";
        public IDetailPage DetailPage
        {
            get
            {
                if(Volatile.Read(ref plugin.openingStartupPage) is {} notice)return notice;
                detail.OnOpening();
                return detail;
            }
        }
        public bool WidthVaries=>true;
        // 字重档位 → 宿主 TextWeight。SemiBold 用数值兼容旧桩（生产宿主有该枚举）。
        private static TextWeight Weight(int index)=>index switch{1=>(TextWeight)1,2=>TextWeight.Bold,_=>TextWeight.Normal};
        private (float Size,TextWeight Weight) Typography(IslandPart part)
        {
            var font=plugin.FoldFont(part);
            return (font.FoldSize,Weight(font.WeightIndex));
        }
        private LayoutState CurrentLayout()
        {
            var options=plugin.IslandDisplay;var now=DateTime.Now;
            long clock=ClockTick(now,options);
            nint normal=WidgetKit.Typeface().Handle,bold=WidgetKit.Typeface(TextWeight.Bold).Handle;
            var timeFont=plugin.FoldFont(IslandPart.Time);var dateFont=plugin.FoldFont(IslandPart.Date);var weekdayFont=plugin.FoldFont(IslandPart.Weekday);
            if(layout is {} current && ReferenceEquals(current.Options,options) && current.Clock==clock &&
               current.Day==now.Date && current.NormalFont==normal && current.BoldFont==bold &&
               current.TimeFont==timeFont && current.DateFont==dateFont && current.WeekdayFont==weekdayFont)return current;
            var segments=new List<Segment>(4);var boxes=new List<Box>(4);
            using var measure=new SKPaint{IsAntialias=true};
            foreach(var part in options.Order)
            {
                if(!options.Visible(part))continue;
                if(part==IslandPart.Icon)
                {
                    boxes.Add(WidgetKit.Icon(17));segments.Add(new(part,"",17,0,TextWeight.Normal));
                }
                else
                {
                    var style=Typography(part);string value=options.Text(part,now);
                    measure.Typeface=WidgetKit.Typeface(style.Weight);measure.TextSize=style.Size;
                    boxes.Add(WidgetKit.Text(value,style.Size,style.Weight));
                    segments.Add(new(part,value,measure.MeasureText(value),style.Size,style.Weight));
                }
            }
            return layout=new(options,clock,now.Date,normal,bold,timeFont,dateFont,weekdayFont,WidgetKit.Row(5,boxes.ToArray()),segments.ToArray());
        }
        public Box Layout(float availableHeight)
        {
            if(plugin.Performance.Adaptive)return CurrentLayout().Box;
            var options=plugin.IslandDisplay;var now=DateTime.Now;
            return WidgetKit.Row(5,options.Order.Where(options.Visible).Select(part=>
                part==IslandPart.Icon?(Box)WidgetKit.Icon(17):WidgetKit.Text(options.Text(part,now),Typography(part).Size,Typography(part).Weight)).ToArray());
        }
        public void Draw(SKCanvas c,SKRect r,WidgetFrame f)
        {
            var p=paint??=new SKPaint{IsAntialias=true};
            if(plugin.Performance.Adaptive)
            {
                var current=CurrentLayout();var content=WidgetKit.ContentRect(r);float x0=content.Left;
                foreach(var segment in current.Segments)
                {
                    if(segment.Part==IslandPart.Icon)
                        CalendarIcon.Draw(c,new(x0,content.MidY-8+f.TextOffsetY,x0+16,content.MidY+8+f.TextOffsetY),f.Alpha);
                    else
                    {
                        p.Typeface=WidgetKit.Typeface(segment.Weight);p.TextSize=segment.Size;
                        p.Color=segment.Part==IslandPart.Time?f.Theme.TextColor.WithAlpha(f.Alpha):ThemeText.Secondary(f.Theme,f.Alpha);
                        c.DrawText(segment.Text,x0,content.MidY+5+f.TextOffsetY,p);
                    }
                    x0+=segment.Width+5;
                }
                return;
            }
            var area=WidgetKit.ContentRect(r);var options=plugin.IslandDisplay;var now=DateTime.Now;
            float x=area.Left;bool first=true;
            foreach(var part in options.Order.Where(options.Visible))
            {
                if(!first)x+=5;first=false;
                if(part==IslandPart.Icon)
                {
                    CalendarIcon.Draw(c,new(x,area.MidY-8+f.TextOffsetY,x+16,area.MidY+8+f.TextOffsetY),f.Alpha);
                    x+=17;
                }
                else
                {
                    string value=options.Text(part,now);
                    var style=Typography(part);
                    p.Typeface=WidgetKit.Typeface(style.Weight);
                    p.TextSize=style.Size;
                    p.Color=part==IslandPart.Time?f.Theme.TextColor.WithAlpha(f.Alpha):ThemeText.Secondary(f.Theme,f.Alpha);
                    c.DrawText(value,x,area.MidY+5+f.TextOffsetY,p);
                    x+=p.MeasureText(value);
                }
            }
        }
        public WidgetHit HitTest(float x,float y,SKRect r)=>new SKRect(0,0,r.Width,r.Height).Contains(x,y)?new("open"):WidgetHit.None;
        public void OnLeftClick(string? action,float x,float y)=>plugin.Toggle();
        public bool AcceptsRightClick=>false;
        public void OnRightClick()=>plugin.Toggle();
        public void OnActivate(IPluginHost host){}
        public void OnDeactivate()=>Dispose();
        public void Dispose(){detail.Dispose();paint?.Dispose();paint=null;layout=null;}
    }
}
