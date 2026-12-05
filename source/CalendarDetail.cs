using NotchPeninsula.Plugins;
using SkiaSharp;
namespace CalendarPlanner;

// Foreground only: the island supplies background material, animation, DPI and theme.
internal sealed partial class CalendarDetail(CalendarPlugin plugin) : IDetailPage,IDisposable
{
    private const float BaseW=560,BaseH=530;
    // 宿主详情页高度硬上限 480。逻辑画布 530 高若按 1:1 映射，底部 50px 永远被裁；
    // 字号放大又把 scale 推大，可见逻辑高度 480/scale 更小，底部越放越挡。
    // 因此缩放只由宿主可用高度决定、恒 <=1（内容完整映射进 rect），字号另走 TextSize。
    private const float HostCapH=480f;
    // 宽度设置仍生效，但不得超过逻辑画布宽度；宽高共用这一比例，永不被宿主裁切。
    // 宽度设置只在缩小方向生效；放大被宿主 480 高度硬顶钳住，避免等比放大后底部被裁。
    private float FitScale=>Math.Min(HostCapH/BaseH,Math.Min(plugin.DetailWidth,BaseW)/BaseW);
    // 真正的字号：直接改变绘制用的 TextSize，字体是矢量重绘、不会因位图放大而发虚。
    private float FontFactor=>1f+plugin.DetailFont.SizeOffset*0.05f;
    // 头部态只画到页签栏底(125)+余量。画布(W×H)恒为完整尺寸，头部态靠宿主 rect 裁切，
    // 而不是缩放画布——这样展开/收起时文字大小恒定、内容锚定左上，动画平滑不跳。
    private const float HeadH=134;
    private float W=>BaseW;
    private float H=>BaseH;
    // 宽高共用同一比例尺：绘制端 scale=min(rect.Width/BaseW,rect.Height/BaseH)，尺寸端同乘它，
    // 内容完整放进宿主 rect（不再被裁），tab 行与收起高度用同一比例、动画不越过页签栏。
    private float Scale=>FitScale;
    private float TargetH=>(expanded?BaseH:HeadH)*Scale;
    private bool expanded;   // false=头部态（未点选），true=已展开页签或设置
    private bool headManuallyCollapsed;  // 点空白手动收起：停在头部态，不再触发自动收起的二次动画
    private bool requestDetailResize;
    private readonly object gate=new();
    private DateTime selected=DateTime.Today;
    private DateTime month=new(DateTime.Today.Year,DateTime.Today.Month,1);
    private int section,page,settingsSection;
    private int timeMode,timerSeconds=600,worldPage;
    private int? pendingTimerSeconds;
    private bool addingCity;
    private int dragColumn=-1;
    private float dragY;
    private bool settingsOpen;
    private record Hit(SKRect Bounds,string Action);
    private record Frame(SKRect Rect,float Scale,Hit[] Hits);
    private Frame? drawn;
    private long cacheVersion=-1;
    private DateTime cacheMonth,cacheSelected,cacheToday;
    private DateTime labelMonth,festivalDate;
    private CalendarMonthCell[] monthCells=[];
    private HashSet<DateTime> markedDays=[];
    private (DateTime Date,string Name)[] festivals=[];
    private string todayLunar="",selectedSummary="";
    private Occurrence[] monthAgenda=[],dayAgenda=[],future=[];
    private (CalendarEntry Entry,string Caption)[] important=[];
    private string upcoming="";
    public float MeasureWidth()=>BaseW*Scale;
    public float MeasureHeight()=>TargetH;
    // 头部态按设置延迟自动收起；已展开页签/设置、以及点击空白手动收起后不再触发第二次动画。
    public TimeSpan AutoCollapseDelay=>expanded||headManuallyCollapsed?TimeSpan.FromMilliseconds(-1):plugin.HeadCollapseDelay;
    private void Refresh(DateTime today)
    {
        long version=plugin.Store.ContentVersion;
        if(cacheVersion==version && cacheMonth==month && cacheSelected==selected && cacheToday==today)return;
        if(labelMonth!=month)
        {
            var firstDay=month.AddDays(-(((int)month.DayOfWeek+6)%7));
            var cells=new List<CalendarMonthCell>(42);
            for(int i=0;i<42 && firstDay<=DateTime.MaxValue.Date.AddDays(-i);i++)
            {
                var date=firstDay.AddDays(i);
                var term=SolarTerms.On(date);var festival=Lunar.Festival(date);
                cells.Add(new(date,festival.Length>0?festival:term.Length>0?term:Lunar.Text(date),
                    festival.Length>0?0xfff5a569u:term.Length>0?0xff64b9f0u:0));
            }
            monthCells=cells.ToArray();labelMonth=month;
        }
        var entries=plugin.Store.Entries;var first=month.AddDays(-(((int)month.DayOfWeek+6)%7));
        monthAgenda=CalendarRules.Agenda(entries,first,CalendarBounds.AddDays(first,42).AddTicks(-1));
        markedDays=monthCells.Where(cell=>monthAgenda.Any(o=>o.Start.Date<=cell.Date && o.End.Date>=cell.Date))
            .Select(cell=>cell.Date).ToHashSet();
        dayAgenda=CalendarRules.Agenda(entries,selected,CalendarBounds.AddDays(selected,1).AddTicks(-1));
        future=CalendarRules.Agenda(entries,today,CalendarBounds.AddDays(today,30).AddTicks(-1));
        futureRows=future.Select(o=>(o.Entry,o.Start.ToString("MM-dd ")+o.TimeLabel)).ToArray();
        important=entries.Where(e=>e.Important).Select(e=>(Entry:e,Next:CalendarRules.Between(e,today,CalendarBounds.AddDays(today,400)).FirstOrDefault()))
            .OrderBy(x=>x.Next?.Start??DateTime.MaxValue)
            .Select(x=>(x.Entry,x.Next is {} o?$"{o.Start:MM-dd} · {(o.Start.Date-today).Days} 天后":"已过去 · "+x.Entry.Start.ToString("yyyy-MM-dd"))).ToArray();
        selectedSummary=selected.ToString("M月d日")+" · 农历"+Lunar.Text(selected)+" · "+
            string.Join(" · ",new[]{Lunar.Festival(selected),SolarTerms.On(selected)}.Where(s=>s.Length>0))+" 的安排";
        cacheVersion=version;cacheMonth=month;cacheSelected=selected;cacheToday=today;
    }
    private void RefreshHeader(DateTime today)
    {
        if(festivalDate==today)return;
        festivals=Festivals.Upcoming(today).Select(f=>(f.Date,f.Name)).ToArray();
        var nextFestival=Festivals.Upcoming(today,120).FirstOrDefault();
        var nextTerm=SolarTerms.On(today);
        if(nextTerm.Length==0)nextTerm=SolarTerms.Upcoming(CalendarBounds.AddDays(today,1),20);
        todayLunar="农历 "+Lunar.Text(today)+"  "+string.Join(" · ",new[]{Lunar.Festival(today),SolarTerms.On(today)}.Where(s=>s.Length>0));
        upcoming=(nextFestival.Name?.Length>0?$"近期节日 {nextFestival.Name} {nextFestival.Date:MM-dd}":"近期暂无节日")+
            (nextTerm.Length>0?"  ·  节气 "+nextTerm:"");
        festivalDate=today;
    }
    public void Draw(SKCanvas c,SKRect r,WidgetFrame f)
    {
        lock(gate)
        {
            if(disposed)return;
            var options=plugin.Performance;
            if(options.Enabled)DrawOptimized(c,r,f,options);
            else
            {
                if(lastPerformance!=null)
                {
                    dataLoader.Cancel();inlineBuilder=null;lastPerformance=null;
                    // Optimized tabs publish partial, tab-specific arrays. The
                    // legacy path must rebuild its complete data after a switch.
                    cacheVersion=-1;labelMonth=festivalDate=default;
                }
                dataFailed=false;plugin.RefreshDetailBrief();DrawLocked(c,r,f);
            }
        }
    }
    private void DrawLocked(SKCanvas c,SKRect r,WidgetFrame f,bool prepared=false)
    {
        // 尺寸端宽高已同乘 FitScale（<=1），这里按宽度换算即可保证 530 逻辑高度
        // 完整落进宿主 480 的 rect；头部态 rect 更矮只是裁切下半部分，字号同样不跳。
        float scale=r.Width/W;
        if(scale<=0 || !float.IsFinite(scale)){Volatile.Write(ref drawn,null);return;}
        float textScale=FontFactor;
        var hits=new List<Hit>();var paint=detailPaint??=new SKPaint{IsAntialias=true};
        var font=plugin.DetailFont;var grade=font.WeightIndex;
        paint.Typeface=WidgetKit.Typeface(grade==2?TextWeight.Bold:grade==1?(TextWeight)1:TextWeight.Normal);
        void Text(string value,float x,float y,float size=13,bool muted=false,float width=510,SKColor? color=null,SKColor? decoration=null,bool alert=false)
        {
            paint.TextSize=Math.Max(6f,size*textScale);paint.Color=color??(muted?ThemeText.Secondary(f.Theme,f.Alpha):f.Theme.TextColor.WithAlpha(f.Alpha));
            while(value.Length>1 && paint.MeasureText(value)>width)value=value[..^2]+"…";c.DrawText(value,x,y,paint);
            if(decoration is {} line)WeatherAppearance.Decorate(c,paint,value,x,y,line,f.Alpha,alert);
        }
        void CenterText(string value,float center,float y,float size=13,SKColor? color=null)
        {paint.TextSize=Math.Max(6f,size*textScale);Text(value,center-paint.MeasureText(value)/2,y,size,false,510,color);}
        void Fill(SKRect rect,bool active=false)
        {paint.Color=active?new SKColor(70,125,205,f.Alpha):f.Theme.TextColor.WithAlpha((byte)(18*f.Alpha/255));c.DrawRoundRect(rect,8,8,paint);}
        void Button(SKRect rect,string label,string action,bool active=false,float font=13)
        {Fill(rect,active);Text(label,rect.Left+(font<13?7:12),rect.MidY+5,font,false,rect.Width-(font<13?14:20),active?SKColors.White:null);hits.Add(new(rect,action));}
        c.Save();
        try
        {
            c.ClipRect(r);c.Translate(r.Left,r.Top);c.Scale(scale);
            var today=DateTime.Today;
            // 头部农历/节日是轻量纯计算，首帧就要显示，不能等点开页签。
            // 页签数据仍严格按需：只有被点开的 section 才由 PrepareData 加载。
            RefreshHeader(today);
            if(!prepared)
            {
                dataLoading=false;festivalComplete=true;
                if(!settingsOpen && section<=3)Refresh(today);
            }
            if(settingsOpen)
            {
                Text("设置",24,37,21);
                Button(new(395,12,462,44),"返回","settings-back");
                Button(new(470,12,536,44),"关闭","close");
                string[] settingsTabs=["岛上显示","启动消息","定时提醒","提示音","实况窗","性能","字体"];
                for(int i=0;i<settingsTabs.Length;i++)Button(new(24+i*73,89,93+i*73,125),settingsTabs[i],"settings-tab:"+i,settingsSection==i,11);
                if(settingsSection==0)
                {
                    Text("岛上显示内容与顺序",24,157,16);
                    Text("开启所需内容，用箭头调整从左到右的顺序。",24,178,11,true);
                    var display=plugin.IslandDisplay;
                    for(int i=0;i<display.Order.Count;i++)
                    {
                        var part=display.Order[i];float y=190+i*61;
                        Fill(new(24,y,536,y+55));
                        Text(part switch{IslandPart.Time=>"时间",IslandPart.Date=>"日期",IslandPart.Weekday=>"星期",_=>"图标"},38,y+32,15);
                        var field=IslandDisplaySettings.Field(part);
                        Button(new(178,y+8,266,y+47),display.Visible(part)?"显示":"隐藏","island-field:"+(int)field,display.Visible(part));
                        if(part==IslandPart.Time)
                            Button(new(276,y+8,390,y+47),display.Has(IslandFields.Seconds)?"秒数：开":"秒数：关","island-field:"+(int)IslandFields.Seconds,display.Has(IslandFields.Seconds),11);
                        else if(part==IslandPart.Weekday)
                            Button(new(276,y+8,390,y+47),display.Has(IslandFields.FullWeekday)?"样式：星期几":"样式：周几","island-field:"+(int)IslandFields.FullWeekday,display.Has(IslandFields.FullWeekday),11);
                        Button(new(400,y+8,460,y+47),"↑","island-move:"+(int)part+":-1");
                        Button(new(470,y+8,524,y+47),"↓","island-move:"+(int)part+":1");
                    }
                    Text("当前排列："+display.Preview(DateTime.Now),24,455,13,false,510);
                    Text($"详情页宽度 {MathF.Round(MeasureWidth())} px（按宿主高度等比适配）",24,480,11,true);
                    Text("未点选时自动收起",24,500,11);
                    int[] collapses=[0,2,3,5];
                    for(int i=0;i<collapses.Length;i++)
                    {
                        int value=collapses[i];
                        Button(new(150+i*94,485,238+i*94,517),value==0?"关闭":value+" 秒","head-collapse:"+value,plugin.HeadCollapseDelay.TotalSeconds==value,11);
                    }
                }
                else if(settingsSection==1)
                {
                    Text("启动时的日历消息",24,159,15);
                    Text("持续时间",24,187,13,true);
                    int[] seconds=[0,4,8,12,20,30,60];
                    for(int i=0;i<seconds.Length;i++)
                    {
                        int value=seconds[i],col=i%4,row=i/4;
                        Button(new(24+col*130,196+row*37,144+col*130,229+row*37),
                            value==0?"关闭":value+" 秒","duration:"+value,plugin.StartupDurationSeconds==value);
                    }
                    Text("显示内容（日历项至少保留一项）",24,299,13,true);
                    var fields=new[]{(StartupFields.Date,"日期"),(StartupFields.Lunar,"农历"),(StartupFields.SolarTerm,"节气"),
                        (StartupFields.Festival,"近期节日"),(StartupFields.Agenda,"今日日程"),
                        (StartupFields.Weather,"天气"),(StartupFields.Saying,"一言")};
                    for(int i=0;i<fields.Length;i++)
                    {
                        var(field,label)=fields[i];int col=i%3,row=i/3;
                        Button(new(24+col*174,307+row*38,186+col*174,339+row*38),
                            (plugin.StartupDisplayFields.HasFlag(field)?"✓ ":"○ ")+label,"field:"+(int)field,plugin.StartupDisplayFields.HasFlag(field));
                    }
                    Text("天气和一言需要各自插件与宿主 MSP 接入。",24,424,11,true);
                    Button(new(24,442,536,481),"预览启动消息","preview",true);
                }
                else if(settingsSection==2)
                {
                    Text("三条提醒各自设置时间、标题和正文。",24,157,13,true);
                    for(int i=0;i<3;i++)
                    {
                        var kind=(DailyCueKind)i;float y=174+i*94;
                        Fill(new(24,y,536,y+82));
                        Text(DailyCues.Label(kind),38,y+25,16);
                        Button(new(187,y+7,309,y+43),DailyCues.TimeText(plugin.CueMinute(kind)),"cue-time:"+i);
                        Button(new(318,y+7,415,y+43),plugin.CueEnabled(kind)?"已开启":"已关闭","cue-toggle:"+i,plugin.CueEnabled(kind));
                        Button(new(424,y+7,524,y+43),"预览","cue-preview:"+i);
                        Text("内容："+plugin.CueContent(kind).Body,38,y+66,11,true,373);
                        Button(new(424,y+47,524,y+78),"编辑内容","cue-content:"+i);
                    }
                    Text("按当天日期去重；睡眠或关机期间不会唤醒电脑。",24,478,11,true);
                }
                else if(settingsSection==3)
                {
                    Text("日程、重要日与闹钟可分别选择提示音。",24,158,13,true);
                    for(int i=0;i<2;i++)
                    {
                        var kind=(SoundKind)i;float y=180+i*139;
                        Text(kind==SoundKind.Schedule?"日程与重要日":"闹钟与计时器",24,y,16);
                        var choice=plugin.SoundSelection(kind);
                        Button(new(24,y+15,184,y+52),"系统提示","sound-select:"+i+":0",choice==SoundChoice.SystemHint);
                        Button(new(198,y+15,358,y+52),"系统警报","sound-select:"+i+":1",choice==SoundChoice.SystemAlert);
                        Button(new(372,y+15,536,y+52),"自定义","sound-select:"+i+":2",choice==SoundChoice.Custom);
                        Button(new(24,y+63,270,y+101),"导入 WAV / MP3","sound-import:"+i);
                        Button(new(282,y+63,536,y+101),"试听","sound-preview:"+i);
                        Text(plugin.CustomSoundName(kind).Length>0?"已导入："+plugin.CustomSoundName(kind):"尚未导入自定义音频",24,y+118,11,true);
                    }
                    Text("拖入或粘贴路径；声音最长 30 秒，闹铃在停止后结束。",24,487,11,true);
                }
                else if(settingsSection==4)
                {
                    Text("实况窗显示在主岛左侧；提醒与计时不受显示开关影响。",24,158,13,true);
                    string[] labels=["倒计时 · 运行与暂停时显示","秒表 · 运行与暂停时显示","闹钟 · 按下方时间提前显示","世界时钟 · 自选城市一起显示"];
                    for(int i=0;i<labels.Length;i++)
                    {
                        float y=170+i*60;var feature=(LiveTimeFeature)i;
                        Fill(new(24,y,536,y+57));Text(labels[i],38,y+34,15);
                        Button(new(414,y+9,524,y+48),plugin.LiveEnabled(feature)?"已开启":"已关闭","live-toggle:"+i,plugin.LiveEnabled(feature),11);
                    }
                    int lead=(int)plugin.AlarmLiveLead.TotalMinutes;
                    Text("闹钟提前显示",24,443,13);
                    Button(new(190,417,224,452),"−","live-lead:hour:-1");
                    Text($"{lead/60:00} 时",231,442,12);
                    Button(new(291,417,327,452),"＋","live-lead:hour:1");
                    Button(new(340,417,374,452),"−","live-lead:minute:-1");
                    Text($"{lead%60:00} 分",380,442,12);
                    Button(new(488,417,524,452),"＋","live-lead:minute:1");
                    Text("实况窗只显示数字",24,487,14);
                    Button(new(414,465,524,501),plugin.LiveNumbersOnly?"已开启":"已关闭","live-numbers-only",plugin.LiveNumbersOnly,11);
                }
                else if(settingsSection==5)
                {
                    Text("性能优化",24,159,17);
                    var labels=new[]{("优化总开关","出现兼容性问题时可关闭"),("后台准备当前页","打开月历只准备当前月；切换页面再计算"),
                        ("静态页面缓存","复用已绘制内容，减少逐帧计算与分配"),("按需刷新","空闲时跳过重复查询，复用数据快照"),
                        ("减少动态效果","展开稳定后更新内容；秒表约 15 帧/秒")};
                    for(int i=0;i<labels.Length;i++)
                    {
                        float y=176+i*65;var feature=(PerformanceFeature)i;
                        Fill(new(24,y,536,y+59));Text(labels[i].Item1,38,y+23,14);
                        Text(labels[i].Item2,38,y+45,10,true,360);
                        Button(new(430,y+10,524,y+48),plugin.Performance.Selected(feature)?"已开启":"已关闭","performance:"+i,plugin.Performance.Selected(feature),11);
                    }
                    if(plugin.Status.Length==0)Text("各项默认开启 · 岛体展开动画由宿主控制",24,519,10,true);
                }
                else
                {
                    Text("字体大小与粗细",24,155,16);
                    Text("折叠态每字段单独调整；展开态统一调整，字号真实放大、页面等比适配不被裁。",24,174,11,true);
                    var foldParts=new[]{("时间",IslandPart.Time),("日期",IslandPart.Date),("星期",IslandPart.Weekday)};
                    for(int i=0;i<foldParts.Length;i++)
                    {
                        var(name,part)=foldParts[i];float y=188+i*50;var ff=plugin.FoldFont(part);
                        Fill(new(24,y,536,y+44));Text(name,38,y+29,14);
                        Button(new(120,y+6,160,y+38),"−","fold-font:"+i+":-1",false,16);
                        Text($"{(ff.SizeOffset>=0?"+":"")}{ff.SizeOffset}",182,y+29,12);
                        Button(new(232,y+6,272,y+38),"＋","fold-font:"+i+":1",false,16);
                        Button(new(300,y+6,470,y+38),"粗细："+ff.GradeLabel,"fold-grade:"+i,false,12);
                    }
                    float fy=352;var df=plugin.DetailFont;
                    Text("展开态全局字体",24,fy,13);
                    Button(new(150,fy-4,190,fy+28),"−","detail-font:-1",false,15);
                    Text($"{(df.SizeOffset>=0?"+":"")}{df.SizeOffset}",208,fy+22,12);
                    Button(new(244,fy-4,284,fy+28),"＋","detail-font:1",false,15);
                    Button(new(310,fy-4,470,fy+28),"粗细："+df.GradeLabel,"detail-grade",false,12);
                    Text($"详情页宽度 {MathF.Round(MeasureWidth())} px · 等比适配、完整显示",24,392,11,true);
                    Text("日期等次级文字配色",24,414,13);
                    var tones=new[]{("自动",BackdropTone.Auto),("液态玻璃",BackdropTone.Glass),("黑底",BackdropTone.DarkOpaque),("白底",BackdropTone.LightOpaque)};
                    for(int i=0;i<tones.Length;i++)
                    {
                        var(label,tone)=tones[i];bool active=plugin.BackdropTone==tone;
                        string shown=active&&tone==BackdropTone.Auto
                            ?"自动("+ThemeText.Resolve(BackdropTone.Auto,f.Theme).ToString().Replace("Opaque","")+")":label;
                        Button(new(24+i*130,424,144+i*130,456),shown,"backdrop-tone:"+i,active,11);
                    }
                    Text("自动：玻璃跟随主文字色；实体/亚克力按底色深浅切换。",24,466,10,true,510);
                    Button(new(24,484,536,516),"恢复默认","font-reset",false,12);
                }
                if(plugin.Status.Length>0)Text(plugin.Status,24,516,10,true);
            }
            else
            {
            CalendarIcon.Draw(c,new(24,12,46,34),f.Alpha);
            var brief=plugin.DetailBrief;
            string dateLabel=today.ToString("M月d日")+"  星期"+"日一二三四五六"[(int)today.DayOfWeek];
            Text(dateLabel,52,34,21);
            float weatherX=52+paint.MeasureText(dateLabel)+12;
            if(brief.Weather.Length>0 && weatherX<370)
                Text(WeatherAppearance.DisplayWeather(brief.Weather),weatherX,34,12,false,380-weatherX,null,WeatherAppearance.DecorationColor(brief.Weather),WeatherAppearance.HasAlert(brief.Weather));
            Button(new(395,12,462,44),"设置","open-settings");
            Button(new(470,12,536,44),"关闭","close");
            Text(todayLunar.Length>0?todayLunar:"正在准备日历信息…",24,58,12,true);
            Text(upcoming.Length>0?upcoming:"近期暂无内置节日",24,79,11,true,brief.Saying.Length>0?250:510);
            if(brief.Saying.Length>0)
                Text(brief.Saying,290,79,11,false,246,null,WeatherAppearance.SayingLine);
            string[] tabs=["月历","近期日程","重要日","节日","便签","时间工具"];
            for(int i=0;i<tabs.Length;i++)Button(new(24+i*85,93,104+i*85,125),tabs[i],"tab:"+i,expanded&&section==i,12);
            if(expanded)
            {
            // 上部空白命中：放在按钮之后，HitTest 取首个，按钮仍优先；点头部空白处取消选中回头部态。
            hits.Add(new(new(0,0,BaseW,130),"collapse-head"));
            if(dataFailed)
            {
                Text("当前页准备失败",24,172,17);
                Text("可以重试，或到性能设置调整兼容选项。",24,201,12,true);
                Button(new(24,225,130,261),"重试","data-retry",true);
            }
            else if(section==0)
            {
                Text(month.ToString("yyyy年 M月"),24,154,16);
                Button(new(354,134,404,166),"‹","prev");Button(new(412,134,478,166),"今天","today");Button(new(486,134,536,166),"›","next");
                for(int i=0;i<7;i++)Text("一二三四五六日"[i].ToString(),48+i*73,184,11,true);
                for(int i=0;i<monthCells.Length;i++)
                {
                    var item=monthCells[i];var date=item.Date;var cell=new SKRect(24+(i%7)*73,193+(i/7)*32,91+(i%7)*73,223+(i/7)*32);
                    if(date==selected)Fill(cell,true);else if(date==today)Fill(cell);
                    Text(date.Day.ToString(),cell.Left+9,cell.Top+13,12,date.Month!=month.Month,color:date==selected?SKColors.White:null);
                    Text(item.Label,cell.Left+8,cell.Top+26,8.5f,true,55,date==selected?SKColors.White:item.Accent==0?null:WeatherAppearance.ReadableAccent(new SKColor(item.Accent),f.Theme.TextColor));
                    if(markedDays.Contains(date)){paint.Color=new SKColor(90,185,240,f.Alpha);c.DrawCircle(cell.Right-8,cell.Top+9,2,paint);}
                    hits.Add(new(cell,"day:"+date.ToString("yyyy-MM-dd")));
                }
                Text(selectedSummary,24,404,14);
                if(dayAgenda.Length==0)Text(dataLoading?"正在准备当前月与选中日期…":"当天暂无安排，点击下方添加。",24,434,12,true);
                else
                {
                    page=Math.Clamp(page,0,(dayAgenda.Length-1)/2);
                    if(dayAgenda.Length>2)
                    {Button(new(354,390,438,416),"上页","page-prev");Button(new(448,390,536,416),"下页","page-next");}
                    for(int i=0;i<Math.Min(2,dayAgenda.Length-page*2);i++)
                    {var a=dayAgenda[page*2+i];Text(a.TimeLabel+"  "+a.Entry.Title,24,436+i*22,12,false,510);hits.Add(new(new(24,419+i*22,536,441+i*22),"edit:"+a.Entry.Id));}
                }
            }
            else if(section<=2)
            {
                var rows=section==1?futureRows:important;
                if(!dataLoading)page=Math.Clamp(page,0,Math.Max(0,(rows.Length-1)/5));
                Text(section==1?"未来 30 天的安排":"生日、纪念日与倒数日",24,151,13,true);
                for(int i=0;i<Math.Min(5,rows.Length-page*5);i++)
                {
                    var row=rows[page*5+i];float y=167+i*51;var card=new SKRect(24,y,536,y+45);Fill(card);
                    Text(row.Entry.Title,38,y+19,14,false,480);Text(row.Caption,38,y+37,11,true,480);hits.Add(new(card,"edit:"+row.Entry.Id));
                }
                if(rows.Length==0)Text(dataLoading?"正在准备当前页…":"还没有安排，可以从下方添加。",24,208,14,true);
                Text($"共 {rows.Length} 项 · 第 {page+1} 页",24,451,11,true);
                Button(new(354,429,438,462),"上页","page-prev");Button(new(448,429,536,462),"下页","page-next");
            }
            else if(section==3)
            {
                if(!dataLoading)page=Math.Clamp(page,0,Math.Max(0,(festivals.Length-1)/5));
                Text("未来一年的节日与纪念日 · 点击跳转到当天",24,151,13,true);
                for(int i=0;i<Math.Min(5,festivals.Length-page*5);i++)
                {
                    var item=festivals[page*5+i];float y=167+i*51;var card=new SKRect(24,y,536,y+45);Fill(card);
                    Text(item.Name,38,y+20,14,false,465);
                    Text($"{item.Date:yyyy-MM-dd} · 农历{Lunar.Text(item.Date)}"+(SolarTerms.On(item.Date) is {} term && term.Length>0?" · "+term:""),38,y+38,10,true,465);
                    hits.Add(new(card,"festival-day:"+item.Date.ToString("yyyy-MM-dd")));
                }
                Text(dataLoading?"正在准备节日列表…":festivalComplete?$"共 {festivals.Length} 天 · 第 {page+1} 页":$"按页加载 · 第 {page+1} 页",24,451,11,true);
                Button(new(354,429,438,462),"上页","page-prev");Button(new(448,429,536,462),"下页","page-next");
            }
            else if(section==4)
            {
                var notes=plugin.Tools.View.Notes;page=Math.Clamp(page,0,Math.Max(0,(notes.Length-1)/4));
                Text("随手记录 · 点击卡片编辑",24,152,13,true);
                for(int i=0;i<Math.Min(4,notes.Length-page*4);i++)
                {
                    var note=notes[page*4+i];float y=168+i*62;var card=new SKRect(24,y,536,y+54);Fill(card);
                    Text(note.Text.Replace("\r","").Replace("\n","  "),38,y+23,14,false,480);
                    Text((note.Pinned?"置顶 · ":"")+note.Updated.ToLocalTime().ToString("MM-dd HH:mm"),38,y+43,11,true);
                    hits.Add(new(card,"note:"+note.Id));
                }
                if(notes.Length==0)Text("还没有便签，写下要记住的事吧。",24,207,14,true);
                Text($"共 {notes.Length} 条 · 第 {page+1} 页",24,451,11,true);
                Button(new(354,429,438,462),"上页","page-prev");Button(new(448,429,536,462),"下页","page-next");
            }
            else if(section==5)
            {
                string[] modes=["倒计时","秒表","世界时钟","闹钟"];
                for(int i=0;i<4;i++)Button(new(24+i*130,139,144+i*130,173),modes[i],"time-mode:"+i,timeMode==i,12);
                if(timeMode==0)
                {
                    var timer=plugin.Tools.Timer;
                    bool active=timer.Running||(!timer.Completed&&timer.RemainingSeconds<timer.TotalSeconds);
                    Text(timer.Running?"正在倒计时":active?"倒计时已暂停":timer.Completed?"上次计时已结束":"选择时长 · 蓝色区域可上下拖动",24,195,14,true);
                    if(active)
                    {
                        Fill(new(24,210,536,377),true);
                        CenterText(ProductivityStore.FormatRemaining(timer,DateTimeOffset.UtcNow),280,305,49,SKColors.White);
                        CenterText($"总时长 {TimerSelection.Text(timer.TotalSeconds)}",280,350,13,SKColors.White);
                    }
                    else
                    {
                        string[] names=["时","分","秒"];
                        for(int i=0;i<3;i++)
                        {
                            float x=24+i*174;int n=i;
                            Button(new(x,210,x+164,242),"▲","timer-step:"+n+":1");
                            Fill(new(x,248,x+164,307),true);
                            int value=i==0?timerSeconds/3600:i==1?timerSeconds/60%60:timerSeconds%60;
                            Text(value.ToString("00"),x+48,290,34,false,90,SKColors.White);
                            Button(new(x,312,x+164,344),"▼","timer-step:"+n+":-1");
                            Text(names[i],x+76,361,11,true);
                        }
                        int[] presets=[1,3,5,10,15,30];
                        for(int i=0;i<6;i++)
                        {
                            int m=presets[i];float x=24+i*86;
                            Button(new(x,373,x+78,409),m+"分","timer-preset:"+m*60,false,11);
                        }
                    }
                    if(active)
                    {
                        Button(new(24,426,270,468),timer.Running?"暂停":"继续","timer-control",true);
                        Button(new(282,426,536,468),"结束","timer-end");
                    }
                    else Button(new(24,426,536,468),"开始倒计时","timer-selected",true);
                }
                else if(timeMode==1)
                {
                    var watch=plugin.Tools.View.Stopwatch;var elapsed=watch.Elapsed(DateTimeOffset.UtcNow);
                    if(plugin.Performance.ReduceMotion)elapsed=TimeSpan.FromMilliseconds((long)(elapsed.TotalMilliseconds/67)*67);
                    var center=new SKPoint(280,255);
                    paint.Style=SKPaintStyle.Stroke;
                    for(int i=0;i<60;i++)
                    {
                        double a=(i*6-90)*Math.PI/180;float dx=(float)Math.Cos(a),dy=(float)Math.Sin(a);
                        paint.Color=ThemeText.Secondary(f.Theme,f.Alpha);paint.StrokeWidth=i%5==0?2:1;
                        c.DrawLine(center.X+dx*(i%5==0?62:67),center.Y+dy*(i%5==0?62:67),center.X+dx*73,center.Y+dy*73,paint);
                    }
                    double hand=(elapsed.TotalSeconds%60*6-90)*Math.PI/180;
                    paint.Color=new SKColor(255,94,48,f.Alpha);paint.StrokeWidth=3;
                    c.DrawLine(center.X,center.Y,center.X+(float)Math.Cos(hand)*55,center.Y+(float)Math.Sin(hand)*55,paint);
                    paint.Style=SKPaintStyle.Fill;c.DrawCircle(center,4,paint);
                    Text(StopwatchState.Format(elapsed.TotalSeconds),142,355,32);
                    Text($"已记录 {watch.Laps.Length} 次",24,377,11,true);
                    for(int i=0;i<Math.Min(2,watch.Laps.Length);i++)
                    {
                        int idx=watch.Laps.Length-1-i;
                        var split=watch.Laps[idx]-(idx==0?0:watch.Laps[idx-1]);
                        Text($"第 {idx+1} 次   +{StopwatchState.Format(split)}    总计 {StopwatchState.Format(watch.Laps[idx])}",24,396+i*19,12,false,490);
                    }
                    Button(new(24,426,184,468),watch.Running?"暂停":"开始 / 继续","stopwatch-toggle",true);
                    Button(new(194,426,354,468),"计次","stopwatch-lap");
                    Button(new(364,426,536,468),"归零","stopwatch-reset");
                }
                else if(timeMode==2)
                {
                    var ids=plugin.Tools.View.WorldClockIds;worldPage=Math.Clamp(worldPage,0,Math.Max(0,(ids.Length-1)/4));
                    var now=DateTimeOffset.Now;
                    Text("本地时间  "+now.ToString("HH:mm:ss"),24,196,20);
                    for(int i=0;i<Math.Min(4,ids.Length-worldPage*4);i++)
                    {
                        string id=ids[worldPage*4+i];var city=WorldClocks.Find(id)!;var clock=WorldClocks.Time(id,now);
                        float y=211+i*55;Fill(new(24,y,536,y+49));
                        Text(city.Name,38,y+27,16);Text(clock.ToString("HH:mm"),278,y+29,22);
                        int offset=(int)Math.Round((clock.Offset-now.Offset).TotalHours);
                        Text((clock.Date==now.Date?"今天":clock.Date>now.Date?"明天":"昨天")+" · "+(offset==0?"本地时区":$"{(offset>0?"快":"慢")}{Math.Abs(offset)}小时"),145,y+27,11,true,130);
                        Button(new(454,y+8,524,y+41),"移除","world-remove:"+id,false,11);
                    }
                    if(ids.Length==0)Text("还没有添加城市。",38,263,14,true);
                    Button(new(320,439,417,469),"上一页","world-prev",false,11);
                    Button(new(427,439,524,469),"下一页","world-next",false,11);
                }
                else
                {
                    var alarms=plugin.Tools.View.Alarms;page=Math.Clamp(page,0,Math.Max(0,(alarms.Length-1)/4));
                    Text("当前时间  "+DateTime.Now.ToString("HH:mm:ss"),24,198,19);
                    for(int i=0;i<Math.Min(4,alarms.Length-page*4);i++)
                    {
                        var alarm=alarms[page*4+i];float y=211+i*55;
                        Fill(new(24,y,536,y+49));
                        Text($"{alarm.Hour:00}:{alarm.Minute:00}",38,y+29,23,muted:!alarm.Enabled);
                        Text(alarm.Title+" · "+ProductivityWindow.RepeatLabel(alarm),157,y+19,12,false,290);
                        Text(alarm.Enabled?(alarm.Next(DateTime.Now)?.ToString("M月d日 HH:mm")??(alarm.Repeat==AlarmRepeat.Once?"已过期":"待公布调休安排")):"已关闭",157,y+38,10,true,290);
                        hits.Add(new(new(24,y,450,y+49),"alarm:"+alarm.Id));
                        Button(new(457,y+8,524,y+41),alarm.Enabled?"开":"关","alarm-toggle:"+alarm.Id,alarm.Enabled,11);
                    }
                    if(alarms.Length==0)Text("还没有闹钟，点击下方添加。",38,260,14,true);
                    Button(new(320,439,417,469),"上一页","page-prev",false,11);
                    Button(new(427,439,524,469),"下一页","page-next",false,11);
                }
            }
            if(section<4)
            {Button(new(24,480,184,516),"＋ 日程","add");Button(new(194,480,354,516),"＋ 重要日","important");Button(new(364,480,536,516),"管理与备份","manage");}
            else if(section==4)
            {Button(new(24,480,270,516),"＋ 便签","note:new");Button(new(282,480,536,516),"管理便签","notes");}
            else if(section==5)
            {
                if(timeMode==0)
                {Button(new(24,480,270,516),"点击输入","timer-input");Button(new(282,480,536,516),"管理闹钟","alarms");}
                else if(timeMode==1)Button(new(24,480,536,516),"秒表计次可在此页查看最近两次", "stopwatch-info");
                else if(timeMode==2)Button(new(24,480,536,516),"＋ 添加城市","world-choose",true);
                else Button(new(24,480,536,516),"＋ 新建闹钟","alarm:new",true);
            }
            if(section==5 && addingCity)
            {
                Fill(new(40,156,520,471),true);Text("选择城市",60,190,18);
                var available=WorldClocks.Cities.Where(city=>!plugin.Tools.View.WorldClockIds.Contains(city.Id)).ToArray();
                for(int i=0;i<available.Length && i<12;i++)
                {int col=i%3,row=i/3;float x=60+col*150,y=204+row*55;Button(new(x,y,x+140,y+47),available[i].Name,"world-add:"+available[i].Id);}
                Button(new(60,428,500,463),"取消","world-cancel");
                hits.RemoveRange(0,hits.Count-(Math.Min(available.Length,12)+1));
            }
            if(section==5 && pendingTimerSeconds is {} pending)
            {
                Fill(new(55,235,505,376),true);
                Text("替换正在运行的倒计时？",74,275,17);
                Text("新时长 "+TimerSelection.Text(pending),74,303,12,true);
                Button(new(74,320,275,362),"确认替换","timer-confirm",true);
                Button(new(285,320,486,362),"取消","timer-cancel");
                hits.RemoveRange(0,hits.Count-2);
            }
            if(plugin.Status.Length>0)Text("存在提醒/数据异常，请打开管理查看",24,474,10,true);
            }
            }
        }
        finally{c.Restore();}
        Volatile.Write(ref drawn,f.Alpha>=250?new(r,scale,hits.ToArray()):null);
    }
    public WidgetHit HitTest(float x,float y,SKRect r)
    {
        var frame=Volatile.Read(ref drawn);if(frame==null || frame.Rect!=r || !float.IsFinite(x)||!float.IsFinite(y))return WidgetHit.None;
        // 宿主传来的 x/y 是相对 rect 左上角的本地坐标；绘制时逻辑原点也已锚定到 rect 左上角，
        // 故这里只需除以 scale，不能再减 r.Left/r.Top（否则真机上 Left≠0 时全部命中失效）。
        float lx=x/frame.Scale,ly=y/frame.Scale;
        return frame.Hits.FirstOrDefault(h=>h.Bounds.Contains(lx,ly)) is {} hit?new(hit.Action):WidgetHit.None;
    }
    private bool TryPickerPoint(float x,float y,out float lx,out float ly)
    {
        lx=ly=0;var frame=Volatile.Read(ref drawn);
        if(frame==null||!float.IsFinite(x)||!float.IsFinite(y))return false;
        lx=x/frame.Scale;
        ly=y/frame.Scale;
        return true;
    }
    public void OnMouseDown(float x,float y)
    {
        lock(gate)
        {
            dragColumn=-1;
            if(settingsOpen||section!=5||timeMode!=0||pendingTimerSeconds!=null||addingCity)return;
            var timer=plugin.Tools.Timer;
            if(timer.Running||(!timer.Completed&&timer.RemainingSeconds<timer.TotalSeconds))return;
            if(!TryPickerPoint(x,y,out var lx,out var ly)||ly is <248 or >307)return;
            for(int i=0;i<3;i++)if(lx>=24+i*174&&lx<=188+i*174)
            {dragColumn=i;dragY=ly;break;}
        }
    }
    public void OnMouseMove(float x,float y)
    {
        bool changed=false;
        lock(gate)
        {
            if(dragColumn<0||!TryPickerPoint(x,y,out _,out var ly))return;
            int steps=(int)((dragY-ly)/24);
            if(steps==0)return;
            timerSeconds=TimerSelection.Change(timerSeconds,dragColumn,steps);pageRevision++;
            dragY-=steps*24;changed=true;
        }
        if(changed)plugin.Changed();
    }
    public void OnMouseUp(float x,float y){lock(gate)dragColumn=-1;}
    public void OnMouseLeave(){lock(gate)dragColumn=-1;}
    public void OnAction(string? action,float x,float y)
    {
        // Never call layout/host code with the page state lock held.
        DateTime date;
        lock(gate)
        {
            pageRevision++;
            if(action=="data-retry"){requestedKey=null;dataFailed=false;dataLoader.Cancel();}
            else if(action=="collapse-head"){expanded=false;settingsOpen=false;headManuallyCollapsed=true;requestDetailResize=true;}
            else if(action=="open-settings"){settingsOpen=true;settingsSection=0;expanded=true;headManuallyCollapsed=false;requestDetailResize=true;}
            // 设置返回必须回到未选中任何页签的头部态，而不是留在进设置前的月历/其他页签。
            else if(action=="settings-back"){settingsOpen=false;expanded=false;headManuallyCollapsed=true;section=0;page=0;requestDetailResize=true;}
            else if(action=="close")settingsOpen=false;
            else if(action?.StartsWith("settings-tab:")==true && int.TryParse(action[13..],out int settingsTab) && settingsTab is >=0 and <=6)settingsSection=settingsTab;
            else if(action=="prev" && month>new DateTime(1,1,1)){month=month.AddMonths(-1);page=0;}
            else if(action=="next" && month<new DateTime(9999,12,1)){month=month.AddMonths(1);page=0;}
            else if(action=="today"){selected=DateTime.Today;month=new(selected.Year,selected.Month,1);page=0;}
            else if(action?.StartsWith("day:")==true && DateTime.TryParse(action[4..],out var d)){selected=d;page=0;}
            else if(action?.StartsWith("festival-day:")==true && DateTime.TryParse(action[13..],out var f)){selected=f;month=new(f.Year,f.Month,1);section=0;page=0;}
            else if(action?.StartsWith("tab:")==true && int.TryParse(action[4..],out int tab) && tab is >=0 and <=5){section=tab;page=0;expanded=true;headManuallyCollapsed=false;requestDetailResize=true;}
            else if(action=="page-prev")page=Math.Max(0,page-1);
            else if(action=="page-next")page++;
            else if(action?.StartsWith("time-mode:")==true && int.TryParse(action[10..],out int mode) && mode is >=0 and <=3){timeMode=mode;page=0;addingCity=false;pendingTimerSeconds=null;}
            else if(action?.StartsWith("timer-step:")==true)
            {
                var parts=action[11..].Split(':');
                if(parts.Length==2 && int.TryParse(parts[0],out int column) && column is >=0 and <=2 && int.TryParse(parts[1],out int delta) && delta is -1 or 1)
                    timerSeconds=TimerSelection.Change(timerSeconds,column,delta);
            }
            else if(action=="world-prev")worldPage=Math.Max(0,worldPage-1);
            else if(action=="world-next")worldPage++;
            else if(action=="world-choose")addingCity=true;
            else if(action=="world-cancel")addingCity=false;
            else if(action=="timer-cancel")pendingTimerSeconds=null;
            date=selected;
        }
        bool resize;lock(gate){resize=requestDetailResize;requestDetailResize=false;}
        if(resize)plugin.InvalidateDetailSize();
        if(action?.StartsWith("performance:")==true && int.TryParse(action[12..],out int performance) && performance is >=0 and <=4)
            plugin.TogglePerformance((PerformanceFeature)performance);
        else if(action=="close")plugin.CloseDetail();
        else if(action?.StartsWith("edit:")==true)plugin.Open(date,action[5..]);
        else if(action=="add")plugin.Open(date,createImportant:false);
        else if(action=="important")plugin.Open(date,createImportant:true);
        else if(action=="manage")plugin.Open(date);
        else if(action=="notes")plugin.OpenTools(0);
        else if(action?.StartsWith("note:")==true)plugin.OpenTools(0,action[5..]);
        else if(action=="timer")plugin.OpenTools(1);
        else if(action=="alarms")plugin.OpenTools(2);
        else if(action?.StartsWith("alarm:")==true)plugin.OpenTools(2,action[6..]);
        else if(action?.StartsWith("alarm-toggle:")==true)
        {try{var a=plugin.Tools.Alarms.FirstOrDefault(a=>a.Id==action[13..]);if(a!=null)plugin.Tools.SaveAlarm(a with{Enabled=!a.Enabled},DateTime.Now);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="timer-input")plugin.OpenTimerInput(timerSeconds);
        else if(action=="timer-selected")StartCountdown(timerSeconds);
        else if(action?.StartsWith("timer-preset:")==true && int.TryParse(action[13..],out int preset) && preset is >0 and <=1800)StartCountdown(preset);
        else if(action=="timer-confirm")
        {
            int? pending;lock(gate){pending=pendingTimerSeconds;pendingTimerSeconds=null;}
            if(pending is {} seconds)try{plugin.Tools.StartTimer(seconds,DateTimeOffset.UtcNow);}catch(Exception ex){plugin.ReportError(ex.Message);}
        }
        else if(action=="timer-control")
        {
            try
            {
                var timer=plugin.Tools.Timer;var now=DateTimeOffset.UtcNow;
                if(timer.Running)plugin.Tools.PauseTimer(now);
                else if(!timer.Completed && timer.RemainingSeconds>0 && timer.RemainingSeconds<timer.TotalSeconds)plugin.Tools.ResumeTimer(now);
                else StartCountdown(timerSeconds);
            }
            catch(Exception ex){plugin.ReportError(ex.Message);}
        }
        else if(action=="timer-end")
        {try{plugin.Tools.ResetTimer();}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="stopwatch-toggle")
        {try{if(plugin.Tools.Stopwatch.Running)plugin.Tools.PauseStopwatch(DateTimeOffset.UtcNow);else plugin.Tools.StartStopwatch(DateTimeOffset.UtcNow);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="stopwatch-reset")
        {try{plugin.Tools.ResetStopwatch();}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="stopwatch-lap")
        {try{plugin.Tools.LapStopwatch(DateTimeOffset.UtcNow);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("world-add:")==true)
        {try{plugin.Tools.AddWorldClock(action[10..]);lock(gate)addingCity=false;}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("world-remove:")==true)
        {try{plugin.Tools.RemoveWorldClock(action[13..]);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("head-collapse:")==true && int.TryParse(action[14..],out int collapseSeconds))
        {try{plugin.SetHeadCollapseSeconds(collapseSeconds);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("duration:")==true && int.TryParse(action[9..],out int seconds))
        {try{plugin.SetStartupDuration(seconds);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("field:")==true && int.TryParse(action[6..],out int field))
        {try{plugin.ToggleStartupField((StartupFields)field);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("island-field:")==true && int.TryParse(action[13..],out int islandField))
        {try{plugin.ToggleIslandField((IslandFields)islandField);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="live-numbers-only")plugin.SetLiveNumbersOnly(!plugin.LiveNumbersOnly);
        else if(action?.StartsWith("live-toggle:")==true && int.TryParse(action[12..],out int liveFeature) && liveFeature is >=0 and <=3)
        {try{var feature=(LiveTimeFeature)liveFeature;plugin.SetLiveEnabled(feature,!plugin.LiveEnabled(feature));}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("live-lead:")==true)
        {
            var parts=action[10..].Split(':');
            if(parts.Length==2 && parts[0] is "hour" or "minute" && int.TryParse(parts[1],out int delta) && delta is -1 or 1)
            {
                try{int step=parts[0]=="hour"?60:1;int next=Math.Clamp((int)plugin.AlarmLiveLead.TotalMinutes+step*delta,1,5999);
                    plugin.SetAlarmLiveLead(TimeSpan.FromMinutes(next));}catch(Exception ex){plugin.ReportError(ex.Message);}
            }
        }
        else if(action?.StartsWith("island-move:")==true)
        {
            var parts=action[12..].Split(':');
            if(parts.Length==2 && int.TryParse(parts[0],out int part) && int.TryParse(parts[1],out int direction))
            {try{plugin.MoveIslandPart((IslandPart)part,direction);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        }
        else if(action?.StartsWith("fold-font:")==true)
        {
            var parts=action[10..].Split(':');
            if(parts.Length==2 && int.TryParse(parts[0],out int idx) && idx is >=0 and <=2 && int.TryParse(parts[1],out int delta))
            {try{plugin.AdjustFoldFontSize((IslandPart)idx,delta);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        }
        else if(action?.StartsWith("fold-grade:")==true && int.TryParse(action[11..],out int gradeIdx) && gradeIdx is >=0 and <=2)
        {try{plugin.CycleFoldFontGrade((IslandPart)gradeIdx);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("detail-font:")==true && int.TryParse(action[12..],out int detailDelta))
        {try{plugin.AdjustDetailFontSize(detailDelta);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="detail-grade")
        {try{plugin.CycleDetailFontGrade();}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("backdrop-tone:")==true && int.TryParse(action[14..],out int toneIdx) && toneIdx is >=0 and <=3)
        {try{plugin.SetBackdropTone((BackdropTone)toneIdx);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action=="font-reset")
        {try{plugin.ResetFonts();}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("cue-toggle:")==true && int.TryParse(action[11..],out int cueToggle) && cueToggle is >=0 and <=2)
        {try{var kind=(DailyCueKind)cueToggle;plugin.SetCueEnabled(kind,!plugin.CueEnabled(kind));}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("cue-time:")==true && int.TryParse(action[9..],out int cueTime) && cueTime is >=0 and <=2)
            plugin.EditCueTime((DailyCueKind)cueTime);
        else if(action?.StartsWith("cue-content:")==true && int.TryParse(action[12..],out int cueContent) && cueContent is >=0 and <=2)
            plugin.EditCueContent((DailyCueKind)cueContent);
        else if(action?.StartsWith("cue-preview:")==true && int.TryParse(action[12..],out int cuePreview) && cuePreview is >=0 and <=2)
        {try{plugin.PreviewCue((DailyCueKind)cuePreview);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        else if(action?.StartsWith("sound-select:")==true)
        {
            var values=action[13..].Split(':');
            if(values.Length==2 && int.TryParse(values[0],out int k) && k is >=0 and <=1 && int.TryParse(values[1],out int v) && v is >=0 and <=2)
            {try{plugin.SetSoundChoice((SoundKind)k,(SoundChoice)v);}catch(Exception ex){plugin.ReportError(ex.Message);}}
        }
        else if(action?.StartsWith("sound-import:")==true && int.TryParse(action[13..],out int soundImport) && soundImport is >=0 and <=1)
            plugin.ImportSoundFromWindow((SoundKind)soundImport);
        else if(action?.StartsWith("sound-preview:")==true && int.TryParse(action[14..],out int soundPreview) && soundPreview is >=0 and <=1)
            plugin.PreviewSound((SoundKind)soundPreview);
        else if(action=="preview")
        {try{plugin.PreviewStartupBrief();}catch(Exception ex){plugin.ReportError(ex.Message);}}
        if(action?.StartsWith("detail-width:")==true)
        {
            if(action=="detail-width:reset")plugin.SetDetailWidth(560);
            else if(int.TryParse(action[13..],out int delta) && delta is -40 or 40)plugin.SetDetailWidth(plugin.DetailWidth+delta);
        }
        plugin.Changed();
    }
    private void StartCountdown(int seconds)
    {
        if(seconds<1 || seconds>TimerSelection.MaxSeconds){plugin.ReportError("请选择至少 1 秒的倒计时时长。");return;}
        try
        {
            if(plugin.Tools.Timer.Running)lock(gate)pendingTimerSeconds=seconds;
            else plugin.Tools.StartTimer(seconds,DateTimeOffset.UtcNow);
        }
        catch(Exception ex){plugin.ReportError(ex.Message);}
    }
}
