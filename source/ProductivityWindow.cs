using System.Globalization;
using NotchPeninsula.Plugins;

namespace CalendarPlanner;

internal sealed class ProductivityWindow:HostSurface
{
    private readonly CalendarPlugin plugin;
    private ProductivityStore Store=>plugin.Tools;
    private int tab,page;
    private string feedback="";
    private string? inputTitle;
    private long lastAlarmClockSecond=-1;
    protected override bool NeedsPeriodicRedraw=>inputTitle!=null || tab==1 && Store.Timer.Running;
    public override void Tick()
    {
        base.Tick();
        if(!Closed && tab==2 && inputTitle==null && (alarm==null || alarmPage==0))
        {
            long second=DateTimeOffset.Now.ToUnixTimeSeconds()/(alarm==null?1:60);
            if(second!=lastAlarmClockSecond){lastAlarmClockSecond=second;Window.RequestRedraw();}
        }
    }
    private TextEditBuffer input=new();
    private readonly TextEditorView inputView=new(true);
    private int maxInput=4000;
    private Action<string>? accept;
    private Action? confirmation;
    private string confirmText="";
    private AlarmItem? alarm;
    private int alarmPage,alarmDragColumn=-1;
    private float alarmDragY;
    private bool alarmIsNew;
    private bool TimerInput=>inputTitle=="倒计时时长 HH:mm:ss";
    internal static string RepeatLabel(AlarmItem a)=>a.Repeat switch
    {
        AlarmRepeat.Once=>"单次",AlarmRepeat.Daily=>"每天",AlarmRepeat.WeeklyCustom=>"每周 · 自定义",
        AlarmRepeat.LegalWorkdays=>"法定工作日",AlarmRepeat.LegalHolidays=>"法定节假日",
        AlarmRepeat.Weekdays=>"周一至周五（旧版）",AlarmRepeat.Weekends=>"周末（旧版）",_=>"未知"
    };
    private static readonly AlarmRepeat[] RepeatOptions=[AlarmRepeat.Once,AlarmRepeat.Daily,AlarmRepeat.WeeklyCustom,AlarmRepeat.LegalWorkdays,AlarmRepeat.LegalHolidays];
    private static readonly int[] Durations=[1,5,10,15,20,30],Intervals=[5,10,15,20,25,30],Counts=[0,1,3,5,10];
    public ProductivityWindow(IPluginHost host,CalendarPlugin plugin,int tab,string? id=null):base(host,"便签 · 计时器 · 闹钟",660,540)
    {
        this.plugin=plugin;this.tab=tab;
        if(tab==0 && id!=null){var note=Store.Notes.FirstOrDefault(n=>n.Id==id);if(note!=null)EditNote(note);else if(id=="new")EditNote(new());}
        if(tab==1 && id?.StartsWith("timer-input:")==true)
        {
            string initial=id[12..];
            Input("倒计时时长 HH:mm:ss",initial,8,text=>Start(TimerSelection.Parse(text)));
        }
        if(tab==2 && id!=null)EditAlarm(Store.Alarms.FirstOrDefault(a=>a.Id==id));
        Attach();
    }
    protected override void Error(string message)=>feedback=message;
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        if(inputTitle!=null)DrawInput(ui);
        else if(alarm!=null)DrawAlarm(ui);
        else
        {
            ui.Text("便签与时间工具",24,36,21);
            string[] titles=["便签","计时器","闹钟"];
            for(int i=0;i<3;i++){int index=i;ui.Button(new(24+i*208,59,220+i*208,99),titles[i],()=>{tab=index;page=0;feedback="";},tab==i);}
            if(tab==0)DrawNotes(ui);else if(tab==1)DrawTimer(ui);else DrawAlarms(ui);
        }
        ui.Text(feedback.Length>0?feedback:Store.Error,24,520,11,true,610);
        if(confirmation!=null)
        {
            ui.Card(new(60,165,600,358),true);ui.Text(confirmText,84,210,17,false,492);
            ui.Button(new(84,284,318,334),"确认",()=>{var action=confirmation;confirmation=null;action?.Invoke();});
            ui.Button(new(332,284,576,334),"取消",()=>confirmation=null);
            ui.Actions.RemoveRange(0,ui.Actions.Count-2);
        }
    }
    private void Confirm(string text,Action action){confirmText=text;confirmation=action;}
    private void EditAlarm(AlarmItem? item)
    {
        alarmIsNew=item==null;alarmPage=0;
        var soon=DateTime.Now.AddMinutes(1);
        alarm=item??new AlarmItem{Hour=soon.Hour,Minute=soon.Minute,FirstDate=soon.Date};
    }
    private void DrawNotes(HostCanvas ui)
    {
        var notes=Store.Notes;page=Math.Clamp(page,0,Math.Max(0,(notes.Length-1)/3));
        for(int i=0;i<Math.Min(3,notes.Length-page*3);i++)
        {
            var note=notes[page*3+i];float y=116+i*104;ui.Card(new(24,y,636,y+94));
            ui.Lines(note.Text,38,y+23,440,2);
            ui.Text(note.Updated.ToLocalTime().ToString("MM-dd HH:mm")+(note.Pinned?" · 已置顶":""),38,y+79,11,true);
            ui.Button(new(510,y+8,624,y+39),"编辑",()=>EditNote(note));
            ui.Button(new(400,y+55,504,y+86),note.Pinned?"取消置顶":"置顶",()=>Store.SaveNote(note with{Pinned=!note.Pinned}));
            ui.Button(new(514,y+55,624,y+86),"删除",()=>Confirm("删除这条便签？",()=>Store.DeleteNote(note.Id)));
        }
        if(notes.Length==0)ui.Text("写下要记住的事。便签不会自动提醒。",24,157,15,true);
        ui.Text($"共 {notes.Length} 条 · 第 {page+1} 页",24,456,12,true);
        ui.Button(new(370,432,494,469),"上一页",()=>page=Math.Max(0,page-1));
        ui.Button(new(506,432,636,469),"下一页",()=>{if((page+1)*3<notes.Length)page++;});
        ui.Button(new(24,474,300,508),"＋ 添加便签",()=>EditNote(new()),true);
        ui.Button(new(314,474,636,508),"返回岛内日历",()=>{Dispose();plugin.Toggle();});
    }
    private void EditNote(StickyNote note)=>Input("便签",note.Text,4000,text=>{Store.SaveNote(note with{Text=text.Trim()});feedback="便签已保存。";});
    private void DrawTimer(HostCanvas ui)
    {
        var timer=Store.Timer;
        ui.Text(ProductivityStore.FormatRemaining(timer,DateTimeOffset.UtcNow),145,208,48,false,440);
        ui.Text(timer.Running?"倒计时进行中":timer.Completed?"计时已结束":timer.RemainingSeconds<timer.TotalSeconds?"已暂停":"准备开始",260,247,14,true);
        ui.Text("快捷开始",24,293,13,true);
        int[] minutes=[5,10,25,45];
        for(int i=0;i<4;i++){int seconds=minutes[i]*60;ui.Button(new(24+i*156,308,168+i*156,348),minutes[i]+" 分钟",()=>Start(seconds));}
        ui.Button(new(24,364,636,404),"自定义分钟数（支持小数，最多5999分钟）",()=>Input("分钟数","25",10,text=>
        {if(!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)||!double.IsFinite(n)||n<=0||n>TimerSelection.MaxSeconds/60d)throw new ArgumentException("请输入大于0、最多99小时59分59秒的分钟数。");Start((int)Math.Max(1,Math.Round(n*60)));}));
        ui.Button(new(24,424,220,468),timer.Running?"暂停":"开始 / 继续",()=>
        {
            if(timer.Running)Store.PauseTimer(DateTimeOffset.UtcNow);
            else if(timer.Completed||timer.RemainingSeconds<=0)Start(timer.TotalSeconds);
            else Store.ResumeTimer(DateTimeOffset.UtcNow);
        },true);
        ui.Button(new(234,424,430,468),"重置",()=>Confirm("停止当前计时并恢复原时长？",Store.ResetTimer));
        ui.Button(new(444,424,636,468),"查看闹钟",()=>{tab=2;page=0;});
        ui.Text("运行中的计时包含睡眠／关机时间，重启后恢复。",24,494,12,true);
    }
    private void Start(int seconds)
    {
        if(Store.Timer.Running)Confirm("替换正在运行的倒计时？",()=>Store.StartTimer(seconds,DateTimeOffset.UtcNow));
        else Store.StartTimer(seconds,DateTimeOffset.UtcNow);
    }
    private void DrawAlarms(HostCanvas ui)
    {
        var items=Store.Alarms;page=Math.Clamp(page,0,Math.Max(0,(items.Length-1)/3));
        ui.Text("当前时间  "+DateTime.Now.ToString("HH:mm:ss"),24,142,23);
        for(int i=0;i<Math.Min(3,items.Length-page*3);i++)
        {
            var a=items[page*3+i];float y=159+i*83;ui.Card(new(24,y,636,y+75));
            ui.Text($"{a.Hour:00}:{a.Minute:00}",38,y+36,31,a.Enabled==false);
            ui.Text(a.Title+" · "+RepeatLabel(a),194,y+31,14,false,320);
            ui.Text(a.Enabled?(a.Next(DateTime.Now)?.ToString("M月d日 HH:mm 响铃")??(a.Repeat==AlarmRepeat.Once?"已过期":"待公布调休安排")):"已关闭",194,y+54,11,true,300);
            ui.Button(new(504,y+12,624,y+61),a.Enabled?"● 已开启":"○ 已关闭",()=>Store.SaveAlarm(a with{Enabled=!a.Enabled},DateTime.Now),a.Enabled);
            ui.Actions.Add((new(24,y,499,y+75),()=>EditAlarm(a)));
        }
        if(items.Length==0)ui.Text("所有闹钟已关闭 · 点击下方的＋新建闹钟",24,222,15,true);
        ui.Text($"共 {items.Length} 个 · 第 {page+1} 页",24,451,12,true);
        ui.Button(new(370,426,494,462),"上一页",()=>page=Math.Max(0,page-1));ui.Button(new(506,426,636,462),"下一页",()=>{if((page+1)*3<items.Length)page++;});
        ui.Button(new(24,473,636,508),"＋ 新建闹钟",()=>EditAlarm(null),true);
    }
    private void DrawAlarm(HostCanvas ui)
    {
        var a=alarm!;
        ui.Text(alarmPage switch{0=>alarmIsNew?"新建闹钟":"编辑闹钟",1=>"响铃日期",2=>"重复方式",3=>"闹钟铃声",4=>"再响间隔",_=>"响铃时长"},24,39,21);
        ui.Button(new(526,11,636,50),alarmPage==0?"取消":"返回",()=>{if(alarmPage==0)alarm=null;else alarmPage=0;});
        if(alarmPage==0)DrawAlarmMain(ui,a);
        else if(alarmPage==1)DrawAlarmDate(ui,a);
        else if(alarmPage==2)DrawAlarmRepeat(ui,a);
        else if(alarmPage==3)DrawAlarmSound(ui);
        else if(alarmPage==4)DrawAlarmSnooze(ui,a);
        else DrawAlarmDuration(ui,a);
    }
    private static string NextLabel(AlarmItem a)
    {
        if(a.Repeat is AlarmRepeat.LegalWorkdays or AlarmRepeat.LegalHolidays && !OfficialDays.HasSchedule(DateTime.Now.Year))return "本年调休安排待公布";
        var effective=a.DateExplicit?a:a with{FirstDate=DateTime.Now.Date};
        var next=(effective with{Enabled=true}).Next(DateTime.Now);
        if(next==null)return a.Repeat==AlarmRepeat.Once?"日期已过，请调整响铃日期":"未来调休安排待公布";
        var delta=next.Value-DateTime.Now;int days=delta.Days,hours=delta.Hours,minutes=delta.Minutes;
        return $"预计 {next:yyyy年M月d日 HH:mm} 响铃 · 约 {days} 天 {hours} 小时 {minutes} 分钟后";
    }
    private void DrawAlarmMain(HostCanvas ui,AlarmItem a)
    {
        ui.Button(new(310,11,510,50),"名称："+a.Title,()=>Input("闹钟名称",a.Title,120,text=>alarm=alarm! with{Title=text.Trim()}));
        ui.Text(NextLabel(a),24,76,12,true,610);
        ui.Text("时",180,103,13,true);ui.Text("分",475,103,13,true);
        for(int i=0;i<2;i++)
        {
            int column=i,value=i==0?a.Hour:a.Minute,limit=i==0?24:60;float x=i==0?80:364;
            ui.Button(new(x,108,x+214,137),"▲",()=>StepTime(column,1));
            ui.Text(((value+limit-1)%limit).ToString("00"),x+94,164,16,true);
            ui.Card(new(x,170,x+214,216),true);
            ui.Text(value.ToString("00"),x+84,205,32);
            ui.Text(((value+1)%limit).ToString("00"),x+94,237,16,true);
            ui.Button(new(x,242,x+214,267),"▼",()=>StepTime(column,-1));
        }
        void Row(string label,string value,float y,Action action)
        {ui.Button(new(24,y,636,y+36),label+"   ·   "+value+"  ›",action);}
        Row("重复",RepeatLabel(a),274,()=>alarmPage=2);
        Row("响铃日期",a.DateExplicit?a.FirstDate.ToString("yyyy-MM-dd"):"自动选择下一次",312,()=>alarmPage=1);
        Row("铃声",SoundLabel(),350,()=>alarmPage=3);
        Row("响铃时长",a.RingDurationMinutes+" 分钟",388,()=>alarmPage=5);
        Row("再响间隔",a.SnoozeIntervalMinutes+" 分钟，"+a.SnoozeCount+" 次",426,()=>alarmPage=4);
        ui.Button(new(24,471,alarmIsNew?328:222,508),"✓ 保存闹钟",()=>{Store.SaveAlarm(alarm!,DateTime.Now);alarm=null;feedback="闹钟已保存。";},true);
        if(alarmIsNew)ui.Button(new(340,471,636,508),"取消",()=>alarm=null);
        else
        {
            ui.Button(new(234,471,426,508),a.Enabled?"已启用":"已关闭",()=>alarm=alarm! with{Enabled=!alarm.Enabled});
            ui.Button(new(438,471,636,508),"删除",()=>Confirm("删除这个闹钟？",()=>{Store.DeleteAlarm(a.Id);alarm=null;}));
        }
    }
    private string SoundLabel()=>plugin.SoundSelection(SoundKind.Alarm) switch
    {SoundChoice.SystemHint=>"系统提示",SoundChoice.SystemAlert=>"系统警报",_=>"自定义 · "+plugin.CustomSoundName(SoundKind.Alarm)};
    private void StepTime(int column,int delta)
    {var a=alarm!;alarm=column==0?a with{Hour=(a.Hour+delta+24)%24}:a with{Minute=(a.Minute+delta+60)%60};}
    private void DrawAlarmRepeat(HostCanvas ui,AlarmItem a)
    {
        ui.Text("选择一次、每天、每周或按官方调休安排响铃。",24,76,12,true);
        for(int i=0;i<RepeatOptions.Length;i++)
        {
            var repeat=RepeatOptions[i];float y=88+i*54;
            ui.Button(new(24,y,636,y+46),RepeatLabel(a with{Repeat=repeat})+(a.Repeat==repeat?"  ✓":""),()=>alarm=alarm! with{Repeat=repeat,WeekMask=repeat==AlarmRepeat.WeeklyCustom&&alarm.Repeat==AlarmRepeat.Weekends?96:alarm.WeekMask},a.Repeat==repeat);
        }
        if(a.Repeat==AlarmRepeat.WeeklyCustom || a.Repeat==AlarmRepeat.Weekdays || a.Repeat==AlarmRepeat.Weekends)
        {
            ui.Text("每周哪些天响铃（可多选）",24,384,13,true);
            for(int i=0;i<7;i++)
            {
                int bit=1<<i;int mask=a.Repeat switch{AlarmRepeat.Weekdays=>31,AlarmRepeat.Weekends=>96,_=>a.WeekMask};
                ui.Button(new(24+i*88,398,104+i*88,438),"周"+"一二三四五六日"[i],()=>
                {int next=mask^bit;if(next!=0)alarm=alarm! with{Repeat=AlarmRepeat.WeeklyCustom,WeekMask=next};},(mask&bit)!=0);
            }
        }
        if(a.Repeat is AlarmRepeat.LegalHolidays or AlarmRepeat.LegalWorkdays)
            ui.Text("按国务院公告处理调休；当前内置 2026、2027 年。",24,457,12,true);
        ui.Button(new(24,473,636,508),"完成",()=>alarmPage=0,true);
    }
    private void DrawAlarmDate(HostCanvas ui,AlarmItem a)
    {
        ui.Text("拖动年份、月份、日期；点击箭头可逐项调整。",24,75,12,true);
        int[] values=[a.FirstDate.Year,a.FirstDate.Month,a.FirstDate.Day];string[] titles=["年","月","日"];
        for(int i=0;i<3;i++)
        {
            int col=i,value=values[i];float x=24+i*208;
            ui.Text(titles[i],x+85,111,15,true);
            ui.Button(new(x,120,x+196,157),"▲",()=>StepDate(col,1));
            ui.Text(DateNeighbor(a.FirstDate,col,-1).ToString(i==0?"yyyy":i==1?"MM":"dd"),x+77,191,17,true);
            ui.Card(new(x,200,x+196,253),true);ui.Text(value.ToString(i==0?"0000":"00"),x+55,239,32);
            ui.Text(DateNeighbor(a.FirstDate,col,1).ToString(i==0?"yyyy":i==1?"MM":"dd"),x+77,286,17,true);
            ui.Button(new(x,297,x+196,335),"▼",()=>StepDate(col,-1));
        }
        ui.Text("所选："+a.FirstDate.ToString("yyyy年M月d日 dddd",CultureInfo.GetCultureInfo("zh-CN")),24,369,16);
        ui.Text(NextLabel(a),24,397,12,true,600);
        ui.Button(new(24,427,316,469),"恢复自动下次",()=>alarm=alarm! with{DateExplicit=false});
        ui.Button(new(328,427,636,469),"选择今天",()=>alarm=alarm! with{FirstDate=DateTime.Today,DateExplicit=true});
        ui.Button(new(24,473,636,508),"完成",()=>alarmPage=0,true);
    }
    private static DateTime DateNeighbor(DateTime day,int column,int delta)
    {return column switch{0=>new(Math.Clamp(day.Year+delta,1,9999),1,1),1=>new(2000,(day.Month+delta+11)%12+1,1),_=>new(2000,1,(day.Day-1+delta+DateTime.DaysInMonth(day.Year,day.Month))%DateTime.DaysInMonth(day.Year,day.Month)+1)};}
    private void StepDate(int column,int delta)
    {
        var a=alarm!;var date=a.FirstDate;
        if(column==0){int year=Math.Clamp(date.Year+delta,1,9999);date=new(year,date.Month,Math.Min(date.Day,DateTime.DaysInMonth(year,date.Month)));}
        else if(column==1){int month=(date.Month-1+delta%12+12)%12+1;date=new(date.Year,month,Math.Min(date.Day,DateTime.DaysInMonth(date.Year,month)));}
        else {int day=(date.Day-1+delta%DateTime.DaysInMonth(date.Year,date.Month)+DateTime.DaysInMonth(date.Year,date.Month))%DateTime.DaysInMonth(date.Year,date.Month)+1;date=new(date.Year,date.Month,day);}
        alarm=a with{FirstDate=date,DateExplicit=true};
    }
    private void DrawAlarmSound(HostCanvas ui)
    {
        ui.Text("与设置页的闹钟与计时器提示音共用。",24,76,13,true);
        SoundChoice[] choices=[SoundChoice.SystemHint,SoundChoice.SystemAlert,SoundChoice.Custom];
        string[] labels=["系统提示","系统警报","自定义音频"];
        for(int i=0;i<3;i++)
        {
            var choice=choices[i];ui.Button(new(24,96+i*68,636,154+i*68),labels[i]+(plugin.SoundSelection(SoundKind.Alarm)==choice?"  ✓":""),()=>plugin.SetSoundChoice(SoundKind.Alarm,choice),plugin.SoundSelection(SoundKind.Alarm)==choice);
        }
        ui.Text("已导入："+(plugin.CustomSoundName(SoundKind.Alarm) is {Length:>0} name?name:"暂无音频"),24,340,12,true);
        ui.Button(new(24,359,636,412),"导入自定义铃声（打开共用提示音设置）",()=>plugin.ImportSoundFromWindow(SoundKind.Alarm),true);
        ui.Button(new(24,426,316,466),"试听",()=>plugin.PreviewSound(SoundKind.Alarm));
        ui.Button(new(328,426,636,466),"停止试听",plugin.StopSound);
        ui.Button(new(24,473,636,508),"完成",()=>alarmPage=0,true);
    }
    private void DrawAlarmSnooze(HostCanvas ui,AlarmItem a)
    {
        ui.Text("响铃间隔时间（分钟）",24,94,16);
        for(int i=0;i<Intervals.Length;i++)
        {int v=Intervals[i];ui.Button(new(24+i*103,114,119+i*103,163),v.ToString(),()=>alarm=alarm! with{SnoozeIntervalMinutes=v},a.SnoozeIntervalMinutes==v);}
        ui.Text("重复响铃次数",24,231,16);
        for(int i=0;i<Counts.Length;i++)
        {int v=Counts[i];ui.Button(new(24+i*124,252,140+i*124,301),v.ToString(),()=>alarm=alarm! with{SnoozeCount=v},a.SnoozeCount==v);}
        ui.Text(a.SnoozeCount==0?"关闭再响。":"首响之后，每隔 "+a.SnoozeIntervalMinutes+" 分钟再响，最多 "+a.SnoozeCount+" 次。",24,360,13,true);
        ui.Button(new(24,473,636,508),"完成",()=>alarmPage=0,true);
    }
    private void DrawAlarmDuration(HostCanvas ui,AlarmItem a)
    {
        ui.Text("闹钟铃声持续响起的时间",24,79,14,true);
        for(int i=0;i<Durations.Length;i++)
        {
            int minutes=Durations[i],col=i%3,row=i/3;float x=24+col*208,y=109+row*90;
            ui.Button(new(x,y,x+196,y+76),minutes+" 分钟"+(a.RingDurationMinutes==minutes?"  ✓":""),()=>alarm=alarm! with{RingDurationMinutes=minutes},a.RingDurationMinutes==minutes);
        }
        ui.Text("关闭提醒窗口可提前停止播放。",24,354,12,true);
        ui.Button(new(24,473,636,508),"完成",()=>alarmPage=0,true);
    }
    private void Input(string title,string value,int max,Action<string> action)
    {inputTitle=title;input.Reset(value);maxInput=max;accept=action;feedback="";}
    private void DrawInput(HostCanvas ui)
    {
        ui.Text("填写"+inputTitle,24,38,21);ui.Text("点击定位、拖动选择；方向键移动光标，Ctrl+A/C/V 全选/复制/粘贴。",24,73,12,true);
        ui.Card(new(24,96,636,365),true);inputView.Draw(ui,new(40,108,620,354),input);
        ui.Text(TimerInput?"只输入数字和冒号：HH:mm:ss，例如 00:10:00；范围 00:00:01～99:59:59。":
            $"{input.Value.Length}/{maxInput} 字符 · 可保留并编辑已有内容",24,396,12,true);
        ui.Button(new(24,437,164,481),"保存",Accept,true);ui.Button(new(180,437,320,481),"取消",()=>{inputTitle=null;accept=null;feedback="";});
        ui.Button(new(336,437,476,481),"清空",()=>input.Reset(""));ui.Button(new(492,437,636,481),"粘贴",()=>Insert(ClipboardText.GetText()));
    }
    private void Insert(string text)
    {
        if(TimerInput)
        {
            if(text.Length==6&&text.All(char.IsAsciiDigit))text=text[..2]+":"+text[2..4]+":"+text[4..];
            if(!TimerCharacters(text)||!TimerCharacters(input.Value[..input.Start]+text+input.Value[input.End..]))
                throw new ArgumentException("只能输入数字和冒号，格式 HH:mm:ss。");
        }
        TextEditorKeys.Insert(input,text,maxInput,inputTitle=="便签");
    }
    private static bool TimerCharacters(string text)=>text.Length<=8&&text.Count(ch=>ch==':')<=2&&text.All(ch=>char.IsAsciiDigit(ch)||ch==':');
    protected override void Key(char ch)
    {
        if(inputTitle==null||confirmation!=null)return;
        if(ch=='\r' && inputTitle!="便签"){Accept();return;}
        if(TimerInput)
        {
            if(ch=='\u0016'){Insert(ClipboardText.GetText());return;}
            if(!char.IsControl(ch) && !TimerCharacters(input.Value[..input.Start]+ch+input.Value[input.End..]))
                throw new ArgumentException("只能输入数字和冒号，格式 HH:mm:ss。");
        }
        TextEditorKeys.Character(input,ch,maxInput,inputTitle=="便签");
    }
    protected override bool MouseDown(float x,float y)
    {
        if(inputTitle!=null)return inputView.Down(x,y,input);
        alarmDragColumn=-1;
        if(alarm==null||confirmation!=null)return false;
        if(alarmPage==0 && y is >=140 and <=240)
        {alarmDragColumn=x is >=80 and <=294?0:x is >=364 and <=578?1:-1;}
        else if(alarmPage==1 && y is >=165 and <=290)
        {for(int i=0;i<3;i++)if(x>=24+i*208 && x<=220+i*208){alarmDragColumn=i;break;}}
        alarmDragY=y;return alarmDragColumn>=0;
    }
    protected override void MouseMove(float x,float y)
    {
        if(inputTitle!=null){inputView.Move(x,y,input);return;}
        if(alarmDragColumn<0||alarm==null)return;
        int steps=(int)((alarmDragY-y)/24);
        if(steps==0)return;
        if(alarmPage==0)
        {
            var a=alarm;alarm=alarmDragColumn==0?a with{Hour=(a.Hour+steps%24+24)%24}:a with{Minute=(a.Minute+steps%60+60)%60};
        }
        else if(alarmPage==1)StepDate(alarmDragColumn,steps);
        alarmDragY-=steps*24;
    }
    protected override void MouseUp(float x,float y)
    {if(inputTitle!=null)inputView.Up(x,y,input);alarmDragColumn=-1;}
    protected override bool NativeKey(int key,bool ctrl,bool shift)
    {
        if(inputTitle==null)return false;
        if(TimerInput&&ctrl&&key==0x56){Insert(ClipboardText.GetText());return true;}
        return TextEditorKeys.Command(input,key,ctrl,shift,maxInput,inputTitle=="便签");
    }
    private void Accept(){accept?.Invoke(input.Value);inputTitle=null;accept=null;}
}
internal sealed class ToolRingingWindow:HostSurface
{
    private readonly string title,body;private readonly Action open;
    private readonly Action beep,onStop;
    private readonly long started=Environment.TickCount64;private long lastSound;
    private readonly int ringDurationMinutes;private bool soundStopped;
    public ToolRingingWindow(IPluginHost host,string title,string body,Action open,Action? beep=null,Action? onStop=null,int ringDurationMinutes=1):base(host,"计时 / 闹钟提醒",460,240)
    {this.title=title;this.body=body;this.open=open;this.beep=beep??(()=>NativeSound.Alert());this.onStop=onStop??(()=>{});this.ringDurationMinutes=ringDurationMinutes;Attach();}
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        ui.Text(title,24,45,21,false,410);ui.Lines(body,24,82,410,3);
        ui.Text($"提示音持续 {ringDurationMinutes} 分钟，关闭窗口即停止。",24,161,12,true,410);
        ui.Button(new(24,184,222,224),"停止并查看",()=>{Dispose();open();},true);ui.Button(new(234,184,436,224),"停止",Dispose);
    }
    public override void Tick()
    {
        base.Tick();var now=Environment.TickCount64;
        if(!Closed && now-started<(long)ringDurationMinutes*60000 && now-lastSound>=2000){lastSound=now;beep();}
        else if(!Closed && !soundStopped && now-started>=(long)ringDurationMinutes*60000){soundStopped=true;onStop();}
    }
    protected override void OnDisposed(){if(!soundStopped){soundStopped=true;onStop();}}
}
