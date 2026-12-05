using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal sealed class HostCanvas : IDisposable
{
    private readonly SKCanvas canvas;
    public SKCanvas Raw=>canvas;
    private readonly SKPaint paint=new(){IsAntialias=true,Typeface=WidgetKit.Typeface()};
    public readonly List<(SKRect Rect,Action Action)> Actions=[];
    public HostCanvas(SKCanvas canvas){this.canvas=canvas;}
    public void Text(string value,float x,float y,float size=13,bool muted=false,float width=600)
    {
        paint.Color=muted?new(165,178,197):new(237,241,247);paint.TextSize=size;
        while(value.Length>1 && paint.MeasureText(value)>width)value=value[..^2]+"…";
        canvas.DrawText(value,x,y,paint);
    }
    public void Card(SKRect r,bool active=false)
    {paint.Color=active?new(52,92,148):new(255,255,255,14);canvas.DrawRoundRect(r,10,10,paint);}
    public void Button(SKRect r,string title,Action action,bool active=false)
    {Card(r,active);Text(title,r.Left+12,r.MidY+5,13,false,r.Width-24);Actions.Add((r,action));}
    public void Lines(string value,float x,float y,float width,int lines=3)
    {
        paint.TextSize=13;var rows=new List<string>();string row="";
        foreach(var ch in value)
        {
            if(ch=='\r')continue;
            if(ch=='\n'){rows.Add(row);row="";continue;}
            if(paint.MeasureText(row+ch)>width){rows.Add(row);row="";}row+=ch;
        }
        rows.Add(row);
        foreach(var text in rows.TakeLast(lines)){Text(text,x,y,13,false,width);y+=21;}
    }
    public void Dispose()=>paint.Dispose();
}
internal abstract class HostSurface : IDisposable
{
    private static readonly Dictionary<IntPtr,HostSurface> live=[];
    protected readonly IPluginWindow Window;
    private readonly string windowTitle;
    private (SKRect Rect,Action Action)[] hits=[];
    private long painted=Environment.TickCount64;
    private bool mouseHandled;
    private IntPtr handle;
    protected long PaintAge=>Environment.TickCount64-painted;
    public bool Closed{get;private set;}
    protected HostSurface(IPluginHost host,string title,int width,int height)
    {windowTitle=title;Window=host.CreateWindow(title,width,height);}
    protected void Attach()
    {
        handle=HostWindowFocus.Find(windowTitle);
        if(handle!=IntPtr.Zero)live[handle]=this;
        Window.SetDraw((canvas,w,h)=>
        {
            if(Closed)return;painted=Environment.TickCount64;
            using var ui=new HostCanvas(canvas);Draw(ui,w,h);hits=ui.Actions.ToArray();
        });
        Window.SetMouse((x,y)=>
        {
            HostWindowFocus.OnMouseDown(windowTitle);
            mouseHandled=MouseDown(x,y);
            if(mouseHandled && handle!=IntPtr.Zero)HostWindowFocus.Capture(handle);
            Window.RequestRedraw();
        },(x,y)=>{if(mouseHandled){MouseMove(x,y);Window.RequestRedraw();}},(x,y)=>
        {
            if(Closed)return;
            try
            {
                if(mouseHandled)MouseUp(x,y);
                else {var hit=hits.FirstOrDefault(h=>h.Rect.Contains(x,y));hit.Action?.Invoke();}
            }
            catch(Exception ex){Error(ex.Message);}
            finally{if(mouseHandled)HostWindowFocus.Release();mouseHandled=false;Window.RequestRedraw();}
        });
        Window.SetKey(ch=>{if(Closed)return;try{Key(ch);}catch(Exception ex){Error(ex.Message);}Window.RequestRedraw();});
    }
    protected abstract void Draw(HostCanvas ui,int w,int h);
    protected virtual void Key(char ch){}
    protected virtual bool MouseDown(float x,float y)=>false;
    protected virtual void MouseMove(float x,float y){}
    protected virtual void MouseUp(float x,float y){}
    protected virtual bool NativeKey(int key,bool ctrl,bool shift)=>false;
    internal static bool DispatchNativeKey(IntPtr hwnd,int key,bool ctrl,bool shift)
    {
        if(!live.TryGetValue(hwnd,out var surface)||surface.Closed)return false;
        try{if(!surface.NativeKey(key,ctrl,shift))return false;}
        catch(Exception ex){surface.Error(ex.Message);}
        surface.Window.RequestRedraw();return true;
    }
    protected virtual void Error(string message){}
    protected virtual bool NeedsPeriodicRedraw=>false;
    public virtual void Tick()
    {
        if(Closed)return;
        // The host API has no close event. Check its HWND without repainting a
        // static window merely to keep a heartbeat alive.
        if(handle!=IntPtr.Zero)
        {
            if(!HostWindowFocus.IsAlive(handle)){Dispose();return;}
            if(NeedsPeriodicRedraw)Window.RequestRedraw();
        }
        else
        {
            // Test/dummy hosts do not create an HWND; keep the old fallback.
            if(Environment.TickCount64-painted>5000){Dispose();return;}
            Window.RequestRedraw();
        }
    }
    public void Dispose()
    {
        if(Closed)return;Closed=true;hits=[];
        if(handle!=IntPtr.Zero && live.TryGetValue(handle,out var existing) && ReferenceEquals(existing,this))live.Remove(handle);
        OnDisposed();
        Window.SetDraw(null);Window.SetMouse(null,null,null);Window.SetKey(null);
        Window.SetFilesDrop(null);Window.SetDragHover(null,null,null);Window.Close();
    }
    protected virtual void OnDisposed(){}
}
internal static class HostWindowFocus
{
    // IPluginWindow does not expose HWND or a Focus method. The host creates
    // NPSPluginWindow on this thread; a click on it is an allowed focus request.
    public static IntPtr Find(string title)
    {
        if(!OperatingSystem.IsWindows())return IntPtr.Zero;
        IntPtr target=IntPtr.Zero;
        EnumThreadWindows(GetCurrentThreadId(),(hwnd,_)=>
        {
            var className=new StringBuilder(64);var caption=new StringBuilder(256);
            if(GetClassName(hwnd,className,className.Capacity)>0 && className.ToString()=="NPSPluginWindow" &&
               GetWindowText(hwnd,caption,caption.Capacity)>0 && caption.ToString()==title)
            {target=hwnd;return false;}
            return true;
        },IntPtr.Zero);
        return target;
    }
    public static void OnMouseDown(string title)
    {
        var target=Find(title);
        if(target==IntPtr.Zero)return;
        SetForegroundWindow(target);
        SetFocus(target);
    }
    public static void Capture(IntPtr hwnd){if(OperatingSystem.IsWindows())SetCapture(hwnd);}
    public static void Release(){if(OperatingSystem.IsWindows())ReleaseCapture();}
    public static bool IsAlive(IntPtr hwnd)=>OperatingSystem.IsWindows() && IsWindow(hwnd);
    private delegate bool EnumWindowProc(IntPtr hwnd,IntPtr value);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint threadId,EnumWindowProc callback,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="GetClassNameW")] private static extern int GetClassName(IntPtr hwnd,StringBuilder result,int capacity);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="GetWindowTextW")] private static extern int GetWindowText(IntPtr hwnd,StringBuilder result,int capacity);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
}
internal sealed class HostNotice : HostSurface
{
    private readonly string title,body;private readonly Action open;
    public HostNotice(IPluginHost host,string title,string body,Action open):base(host,"日程提醒",460,220)
    {this.title=title;this.body=body;this.open=open;Attach();}
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        ui.Text("日程提醒",24,34,13,true);ui.Text(title,24,70,19,false,w-48);ui.Lines(body,24,105,w-48,2);
        ui.Button(new(24,164,222,202),"查看日程",()=>{open();Dispose();},true);
        ui.Button(new(234,164,436,202),"知道了",Dispose);
    }
}
internal sealed class PlannerWindow : HostSurface
{
    private readonly CalendarPlugin plugin;
    private DateTime selected;
    private int listMode,page;
    private CalendarEntry? draft;
    private (long Version,DateTime Selected,DateTime Today,int Mode)? listKey;
    private (CalendarEntry Entry,string When)[] listRows=[];
    private bool deleteConfirm,discardConfirm;
    private string feedback="";
    private string? editing;
    protected override bool NeedsPeriodicRedraw=>editing!=null;
    private TextEditBuffer input=new();
    private readonly TextEditorView inputView=new(true);
    private Action<string>? acceptInput;
    private DateTime? picker;
    private DateTime pickerMonth;
    private bool pickingEnd;
    internal static readonly string[] RepeatNames=["不重复","每天","周一至周五","每周","每月","每年（公历）","每年（农历）"];
    internal static readonly string[] ReminderNames=["不提醒","岛内通知","岛内通知＋提示音","宿主弹窗＋提示音"];
    public PlannerWindow(IPluginHost host,CalendarPlugin plugin,DateTime date,string? id,bool? important):base(host,"日历日程",660,540)
    {
        this.plugin=plugin;selected=date.Date;
        if(id!=null)draft=plugin.Store.Entries.FirstOrDefault(e=>e.Id==id);
        if(important.HasValue)Create(important.Value);
        Attach();
    }
    private void Create(bool important)
    {draft=new(){Important=important,AllDay=important,Start=selected.AddHours(9),End=selected.AddHours(10),AdvanceMinutes=important?0:10,
        Reminder=important?ReminderMode.IslandSound:ReminderMode.Island};feedback="";}
    protected override void Error(string message){feedback=message;}
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        if(editing!=null){DrawInput(ui);return;}
        if(picker!=null){DrawPicker(ui);return;}
        if(draft!=null)DrawEditor(ui);else DrawList(ui);
        ui.Text(feedback.Length>0?feedback:plugin.Store.Error.Length>0?plugin.Store.Error:plugin.Status,24,519,11,true,610);
    }
    private void DrawList(HostCanvas ui)
    {
        ui.Text("日历日程",24,36,21);ui.Text(selected.ToString("yyyy年M月d日")+"  农历 "+Lunar.Text(selected),24,65,13,true);
        ui.Button(new(410,39,470,73),"‹",()=>{selected=selected.AddDays(-1);page=0;});
        ui.Button(new(478,39,556,73),"今天",()=>{selected=DateTime.Today;page=0;});
        ui.Button(new(564,39,636,73),"›",()=>{selected=selected.AddDays(1);page=0;});
        string[] modes=["当天","未来30天","重要日","全部日程"];
        for(int i=0;i<4;i++){int mode=i;ui.Button(new(24+i*156,89,172+i*156,124),modes[i],()=>{listMode=mode;page=0;},listMode==i);}
        var key=(plugin.Store.ContentVersion,selected,DateTime.Today,listMode);
        if(!plugin.Performance.Adaptive || listKey!=key)
        {
            var entries=plugin.Store.ReadEntries();
            listRows=listMode<2?
                CalendarRules.Agenda(entries,listMode==0?selected:DateTime.Today,(listMode==0?selected.AddDays(1):DateTime.Today.AddDays(30)).AddTicks(-1)).Select(o=>(o.Entry,o.Start.ToString("MM-dd ")+o.TimeLabel)).ToArray():
                entries.Where(e=>listMode==2?e.Important:!e.Important).OrderBy(e=>e.Start).Select(e=>(e,Describe(e))).ToArray();
            listKey=key;
        }
        var rows=listRows;
        page=Math.Clamp(page,0,Math.Max(0,(rows.Length-1)/5));
        for(int i=0;i<Math.Min(5,rows.Length-page*5);i++)
        {
            var row=rows[page*5+i];float y=140+i*57;
            ui.Card(new(24,y,636,y+50));ui.Text(row.Entry.Title,38,y+21,14,false,370);ui.Text(row.When,38,y+41,11,true,470);
            ui.Button(new(536,y+8,624,y+42),"编辑",()=>{draft=row.Entry;feedback="";});
        }
        if(rows.Length==0)ui.Text("暂无安排，点击下方添加。",40,182,15,true);
        ui.Text($"共 {rows.Length} 项 · 第 {page+1} 页",24,451,12,true);
        ui.Button(new(442,426,534,462),"上一页",()=>page=Math.Max(0,page-1));
        ui.Button(new(544,426,636,462),"下一页",()=>{if((page+1)*5<rows.Length)page++;});
        ui.Button(new(24,473,160,507),"＋ 日程",()=>Create(false),true);
        ui.Button(new(170,473,310,507),"＋ 重要日",()=>Create(true),true);
        ui.Button(new(320,473,456,507),"导出备份",Export);
        ui.Button(new(466,473,636,507),"测试提醒",()=>{plugin.TestReminder();feedback="已发送测试通知。";});
    }
    private string Describe(CalendarEntry e)
    {
        if(!e.Important)return e.Start.ToString("yyyy-MM-dd HH:mm")+" · "+RepeatNames[(int)e.Repeat];
        var next=CalendarRules.Between(e,DateTime.Today,DateTime.Today.AddDays(400)).FirstOrDefault();
        return next==null?"已过去 · "+e.Start.ToString("yyyy-MM-dd"):$"{next.Start:MM-dd} · {(next.Start.Date-DateTime.Today).Days} 天后 · {RepeatNames[(int)e.Repeat]}";
    }
    private void Export()
    {
        var dir=Path.Combine(plugin.Store.DirectoryPath,"backups");Directory.CreateDirectory(dir);
        var target=Path.Combine(dir,$"calendar-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");plugin.Store.Export(target);plugin.Tools.Export(target.Replace(".json","-tools.json"));
        feedback="已备份到数据目录的 backups 文件夹，路径已复制。";
        try{ClipboardText.SetText(target);}catch{feedback="已备份到 %LOCALAPPDATA%\\NotchPeninsula\\CalendarPlanner\\backups";}
    }
    private void DrawEditor(HostCanvas ui)
    {
        var d=draft!;
        ui.Text((plugin.Store.Entries.Any(e=>e.Id==d.Id)?"编辑":"新建")+(d.Important?"重要日":"日程"),24,36,21);
        ui.Button(new(490,17,608,52),"返回列表",()=>{discardConfirm=true;deleteConfirm=false;});
        void Field(string label,string value,int y,Action click)
        {ui.Text(label,24,y+25,12,true,85);ui.Button(new(120,y,636,y+40),value.Length>0?value:"点击填写",click);}
        Field("标题",d.Title,67,()=>Input("标题",d.Title,v=>draft=draft! with{Title=v.Trim()}));
        Field(d.Important?"说明":"地点",d.Important?d.Notes:d.Place,114,()=>Input(d.Important?"说明":"地点",d.Important?d.Notes:d.Place,v=>draft=d.Important?draft! with{Notes=v}:draft! with{Place=v}));
        Field(d.Important?"日期":"开始",d.Start.ToString(d.AllDay || d.Important?"yyyy-MM-dd":"yyyy-MM-dd HH:mm")+"  "+Lunar.Text(d.Start),161,()=>Pick(false));
        if(!d.Important)Field("结束",d.End.ToString(d.AllDay?"yyyy-MM-dd":"yyyy-MM-dd HH:mm"),208,()=>Pick(true));
        else {ui.Text("农历重复以所选日期对应的农历月日为准。",120,232,12,true);}
        ui.Text("重复",24,280,12,true);ui.Button(new(120,255,440,295),RepeatNames[(int)d.Repeat],()=>draft=draft! with{Repeat=(RepeatRule)(((int)draft!.Repeat+1)%(d.Important?7:6))});
        if(!d.Important)ui.Button(new(454,255,636,295),d.AllDay?"全天：开":"全天：关",()=>draft=draft! with{AllDay=!draft.AllDay},d.AllDay);
        Field("提醒方式",ReminderNames[(int)d.Reminder],302,()=>draft=draft! with{Reminder=(ReminderMode)(((int)draft!.Reminder+1)%4)});
        Field("提前",d.AdvanceMinutes+" 分钟",349,()=>Input("提前分钟",d.AdvanceMinutes.ToString(),v=>{if(!int.TryParse(v,out int n)||n<0||n>10080)throw new ArgumentException("请输入 0～10080 分钟。");draft=draft! with{AdvanceMinutes=n};}));
        if(!d.Important)Field("说明",d.Notes,396,()=>Input("说明",d.Notes,v=>draft=draft! with{Notes=v}));
        else ui.Text("全天和重要日按 09:00 提醒；时间跟随系统时区。",24,419,12,true);
        ui.Button(new(24,454,194,494),"保存",Save,true);
        ui.Button(new(208,454,378,494),"删除整个系列",()=>{deleteConfirm=true;discardConfirm=false;});
        ui.Text("点选项切换 · 点输入框编辑",398,480,11,true,238);
        if(deleteConfirm || discardConfirm)
        {
            ui.Card(new(70,171,590,360),true);ui.Text(deleteConfirm?"确认删除这项及其重复安排？":"放弃未保存的修改？",94,214,18,false,470);
            ui.Button(new(94,282,318,332),"确认",()=>{if(deleteConfirm)plugin.Store.Delete(d.Id);draft=null;deleteConfirm=false;discardConfirm=false;plugin.Changed();});
            ui.Button(new(332,282,566,332),"继续编辑",()=>{deleteConfirm=false;discardConfirm=false;});
            // Underlying controls are not clickable through a confirmation surface.
            ui.Actions.RemoveRange(0,ui.Actions.Count-2);
        }
    }
    private void Save()
    {
        var d=draft!;bool whole=d.AllDay||d.Important;var start=whole?d.Start.Date:d.Start;
        var end=d.Important?start:whole?d.End.Date.AddDays(1).AddTicks(-1):d.End;
        plugin.Store.Save(d with{Start=start,End=end,AllDay=whole});draft=null;feedback="已保存。";plugin.Changed();
    }
    private void Input(string name,string value,Action<string> accept)
    {editing=name;input.Reset(value);acceptInput=accept;feedback="";}
    private void DrawInput(HostCanvas ui)
    {
        ui.Text("填写"+editing,24,38,21);ui.Text("点击定位、拖动选择；方向键移动光标，Ctrl+A/C/V 全选/复制/粘贴。",24,70,12,true);
        ui.Card(new(24,96,636,365),true);inputView.Draw(ui,new(40,108,620,354),input);
        ui.Text($"{input.Value.Length}/{Maximum} 字符 · 可保留并编辑已有内容",24,396,12,true);
        ui.Button(new(24,437,164,481),"确定",Accept,true);
        ui.Button(new(180,437,320,481),"取消",()=>{editing=null;acceptInput=null;feedback="";});
        ui.Button(new(336,437,476,481),"清空",()=>input.Reset(""));
        ui.Button(new(492,437,636,481),"粘贴",Paste);
        ui.Text(feedback,24,516,12,true,610);
    }
    private int Maximum=>editing switch{"标题"=>120,"地点"=>200,"说明"=>4000,"提前分钟"=>5,_=>20};
    private void Insert(string value)
    {
        TextEditorKeys.Insert(input,value,Maximum,editing=="说明");
    }
    private void Paste(){Insert(ClipboardText.GetText());}
    protected override void Key(char ch)
    {
        if(editing==null)return;
        if(ch=='\r' && editing!="说明"){Accept();return;}
        TextEditorKeys.Character(input,ch,Maximum,editing=="说明");
    }
    protected override bool MouseDown(float x,float y)=>editing!=null && inputView.Down(x,y,input);
    protected override void MouseMove(float x,float y)=>inputView.Move(x,y,input);
    protected override void MouseUp(float x,float y)=>inputView.Up(x,y,input);
    protected override bool NativeKey(int key,bool ctrl,bool shift)=>editing!=null && TextEditorKeys.Command(input,key,ctrl,shift,Maximum,editing=="说明");
    private void Accept(){acceptInput?.Invoke(input.Value);editing=null;acceptInput=null;feedback="";}
    private void Pick(bool end)
    {pickingEnd=end;picker=end?draft!.End:draft!.Start;pickerMonth=new(picker.Value.Year,picker.Value.Month,1);}
    private void DrawPicker(HostCanvas ui)
    {
        var d=picker!.Value;
        ui.Text(pickingEnd?"选择结束时间":"选择日期与时间",24,36,21);
        ui.Button(new(24,59,94,97),"‹ 年",()=>ShiftMonth(-12));ui.Button(new(104,59,174,97),"‹ 月",()=>ShiftMonth(-1));
        ui.Button(new(184,59,436,97),pickerMonth.ToString("yyyy年 M月"),()=>Input("年份",pickerMonth.Year.ToString(),v=>{if(!int.TryParse(v,out int y)||y<1||y>9999)throw new ArgumentException("年份范围 1～9999。");pickerMonth=new(y,pickerMonth.Month,1);}));
        ui.Button(new(446,59,536,97),"月 ›",()=>ShiftMonth(1));ui.Button(new(546,59,636,97),"年 ›",()=>ShiftMonth(12));
        for(int i=0;i<7;i++)ui.Text("一二三四五六日"[i].ToString(),53+i*88,126,12,true);
        var first=pickerMonth.AddDays(-(((int)pickerMonth.DayOfWeek+6)%7));
        for(int i=0;i<42;i++)
        {
            if(first>DateTime.MaxValue.Date.AddDays(-i))break;
            var day=first.AddDays(i);float x=24+(i%7)*88,y=139+(i/7)*43;
            ui.Button(new(x,y,x+80,y+38),day.Day.ToString(),()=>picker=day+d.TimeOfDay,day==d.Date);
        }
        if(!draft!.AllDay && !draft.Important)
        {
            ui.Text("时间",24,429,13,true);
            ui.Button(new(92,405,154,441),"−",()=>picker=picker!.Value.AddHours(-1));
            ui.Button(new(164,405,294,441),d.ToString("HH:mm"),()=>Input("时分",d.ToString("HH:mm"),v=>{if(!TimeSpan.TryParseExact(v,"hh\\:mm",CultureInfo.InvariantCulture,out var t)||t.TotalDays>=1)throw new ArgumentException("格式为 HH:mm，例如 09:30。");picker=picker!.Value.Date+t;}));
            ui.Button(new(304,405,366,441),"＋时",()=>picker=picker!.Value.AddHours(1));
            ui.Button(new(376,405,466,441),"−分",()=>picker=picker!.Value.AddMinutes(-1));
            ui.Button(new(476,405,566,441),"＋分",()=>picker=picker!.Value.AddMinutes(1));
        }
        else ui.Text("农历 "+Lunar.Text(d)+" · 提醒基准 09:00",24,430,13,true);
        ui.Button(new(24,462,320,502),"确定 "+d.ToString("MM-dd"),()=>
        {
            if(pickingEnd)draft=draft! with{End=d};else
            {var old=draft!;draft=old with{Start=d,End=old.Important?d:old.End<d?d.AddHours(1):old.End};}
            picker=null;
        },true);
        ui.Button(new(334,462,636,502),"取消",()=>picker=null);
        ui.Text(feedback,24,525,11,true);
    }
    private void ShiftMonth(int n){if((n<0 && pickerMonth.Year==1 && pickerMonth.Month<=-n)||(n>0 && pickerMonth.Year==9999 && pickerMonth.Month>12-n))return;pickerMonth=pickerMonth.AddMonths(n);}
}
