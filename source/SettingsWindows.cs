using System.Globalization;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal sealed class CueTimeWindow:HostSurface
{
    protected override bool NeedsPeriodicRedraw=>true;
    private readonly CalendarPlugin plugin;
    private readonly DailyCueKind kind;
    private readonly TextEditBuffer value;
    private readonly TextEditorView view=new(size:20);
    private string feedback="";
    public CueTimeWindow(IPluginHost host,CalendarPlugin plugin,DailyCueKind kind):base(host,"设置提醒时间",470,250)
    {this.plugin=plugin;this.kind=kind;value=new(DailyCues.TimeText(plugin.CueMinute(kind)));Attach();}
    protected override void Error(string message)=>feedback=message;
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        ui.Text(DailyCues.Label(kind)+"的时间",24,44,20);
        ui.Text("光标可移动、全选或局部修改；24 小时制 HH:mm。",24,74,12,true);
        ui.Card(new(24,91,446,144),true);view.Draw(ui,new(40,98,432,138),value);
        ui.Text(feedback,24,167,12,true);
        ui.Button(new(24,185,224,229),"保存",Save,true);
        ui.Button(new(236,185,446,229),"取消",Dispose);
    }
    protected override void Key(char ch)
    {
        if(ch=='\r'){Save();return;}
        if(char.IsDigit(ch)||ch==':'||ch is '\u0001' or '\u0003' or '\u0016' or '\u0018' or '\b')
            TextEditorKeys.Character(value,ch,5,false);
    }
    protected override bool MouseDown(float x,float y)=>view.Down(x,y,value);
    protected override void MouseMove(float x,float y)=>view.Move(x,y,value);
    protected override void MouseUp(float x,float y)=>view.Up(x,y,value);
    protected override bool NativeKey(int key,bool ctrl,bool shift)=>TextEditorKeys.Command(value,key,ctrl,shift,5,false);
    private void Save()
    {
        try{plugin.SetCueMinute(kind,DailyCues.ParseMinute(value.Value));Dispose();}
        catch(Exception ex){feedback=ex.Message;Window.RequestRedraw();}
    }
}

internal sealed class CueContentWindow:HostSurface
{
    protected override bool NeedsPeriodicRedraw=>true;
    private readonly CalendarPlugin plugin;
    private readonly DailyCueKind kind;
    private readonly TextEditBuffer title,body;
    private readonly TextEditorView titleView=new(size:15),bodyView=new(size:14);
    private bool editingTitle=true;
    private string feedback="";
    public CueContentWindow(IPluginHost host,CalendarPlugin plugin,DailyCueKind kind):base(host,"编辑定时提醒内容",630,450)
    {
        this.plugin=plugin;this.kind=kind;
        var current=plugin.CueContent(kind);title=new(current.Title);body=new(current.Body);
        Attach();
    }
    protected override void Error(string message)=>feedback=message;
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        ui.Text("编辑"+DailyCues.Label(kind)+"的消息",24,40,20);
        ui.Text("可用：{时间} {日期} {农历} {节日} {节气} {日程} {下一项}",24,68,12,true,590);
        ui.Text("点击定位、拖动选择；方向键移动，Ctrl+A/C/V 全选/复制/粘贴。",24,91,12,true,590);
        var titleRect=new SKRect(24,108,606,165);
        var bodyRect=new SKRect(24,177,606,246);
        ui.Card(titleRect,editingTitle);ui.Text("标题"+(editingTitle?" · 正在编辑":""),38,129,11,true);
        titleView.Draw(ui,new(38,131,590,162),title,editingTitle);
        ui.Card(bodyRect,!editingTitle);ui.Text("正文"+(!editingTitle?" · 正在编辑":""),38,198,11,true);
        bodyView.Draw(ui,new(38,202,590,243),body,!editingTitle);
        ui.Text("当前效果",24,272,12,true);
        try
        {
            var preview=DailyCues.Brief(kind,DateTime.Now,plugin.Store.Entries,title.Value,body.Value);
            ui.Text(preview.Title,24,298,15,false,580);
            ui.Text(preview.Body,24,324,12,true,580);
        }
        catch(ArgumentException ex){ui.Text(ex.Message,24,302,12,true,580);}
        ui.Text(feedback.Length>0?feedback:"标题最多80字，正文最多240字；留空正文只显示标题。",24,359,11,true,580);
        ui.Button(new(24,383,154,429),"保存",Save,true);
        ui.Button(new(166,383,306,429),"恢复默认",()=>{title.Reset(DailyCues.DefaultTitle(kind));body.Reset(DailyCues.DefaultBody(kind));feedback="";});
        ui.Button(new(318,383,462,429),"预览弹窗",Preview);
        ui.Button(new(474,383,606,429),"取消",Dispose);
    }
    protected override void Key(char ch)
    {
        if(ch=='\r'){Save();return;}
        try{TextEditorKeys.Character(Current,ch,editingTitle?80:240,false);feedback="";}
        catch(ArgumentException ex){feedback=ex.Message;}
    }
    private TextEditBuffer Current=>editingTitle?title:body;
    protected override bool MouseDown(float x,float y)
    {
        if(x>=24 && x<=606 && y>=108 && y<=165){editingTitle=true;return titleView.Down(Math.Clamp(x,38,589),Math.Clamp(y,131,161),title);}
        if(x>=24 && x<=606 && y>=177 && y<=246){editingTitle=false;return bodyView.Down(Math.Clamp(x,38,589),Math.Clamp(y,202,242),body);}
        return false;
    }
    protected override void MouseMove(float x,float y){if(editingTitle)titleView.Move(x,y,title);else bodyView.Move(x,y,body);}
    protected override void MouseUp(float x,float y){if(editingTitle)titleView.Up(x,y,title);else bodyView.Up(x,y,body);}
    protected override bool NativeKey(int key,bool ctrl,bool shift)=>TextEditorKeys.Command(Current,key,ctrl,shift,editingTitle?80:240,false);
    private void Save()
    {
        try{plugin.SetCueContent(kind,title.Value,body.Value);Dispose();}
        catch(Exception ex){feedback=ex.Message;Window.RequestRedraw();}
    }
    private void Preview()
    {
        try{plugin.PreviewCue(kind,title.Value,body.Value);feedback="已按当前内容发送预览。";}
        catch(Exception ex){feedback=ex.Message;}
        Window.RequestRedraw();
    }
}

internal sealed class SoundImportWindow:HostSurface
{
    protected override bool NeedsPeriodicRedraw=>true;
    private readonly CalendarPlugin plugin;
    private readonly SoundKind kind;
    private readonly TextEditBuffer path=new();
    private readonly TextEditorView view=new(size:13);
    private string feedback="";
    public SoundImportWindow(IPluginHost host,CalendarPlugin plugin,SoundKind kind):base(host,"导入自定义提示音",520,290)
    {
        this.plugin=plugin;this.kind=kind;Attach();
        Window.SetFilesDrop(files=>
        {
            if(Closed || files.Length==0)return;
            path.Reset(files[0]);Import();Window.RequestRedraw();
        });
    }
    protected override void Error(string message)=>feedback=message;
    protected override void Draw(HostCanvas ui,int w,int h)
    {
        ui.Text("导入"+(kind==SoundKind.Alarm?"闹钟":"日程")+"提示音",24,42,20);
        ui.Text("把本机 WAV / MP3 拖进此窗口，或粘贴文件完整路径。",24,72,12,true);
        ui.Text("文件将复制到插件数据目录；最大 15 MB、最长 30 秒。",24,94,12,true);
        ui.Card(new(24,112,496,184),true);view.Draw(ui,new(38,122,482,177),path);
        if(path.Value.Length==0)ui.Text("在此输入路径，或按 Ctrl+V 粘贴",42,147,13,true);
        ui.Text(feedback,24,213,12,true,470);
        ui.Button(new(24,230,166,274),"导入",Import,true);
        ui.Button(new(178,230,320,274),"粘贴",()=>{TextEditorKeys.Insert(path,ClipboardText.GetText(),2048,false);Window.RequestRedraw();});
        ui.Button(new(332,230,496,274),"关闭",Dispose);
    }
    protected override void Key(char ch)
    {
        if(ch=='\r'){Import();return;}
        TextEditorKeys.Character(path,ch,2048,false);
    }
    protected override bool MouseDown(float x,float y)=>view.Down(x,y,path);
    protected override void MouseMove(float x,float y)=>view.Move(x,y,path);
    protected override void MouseUp(float x,float y)=>view.Up(x,y,path);
    protected override bool NativeKey(int key,bool ctrl,bool shift)=>TextEditorKeys.Command(path,key,ctrl,shift,2048,false);
    private void Import()
    {
        try{plugin.ImportSound(kind,path.Value.Trim().Trim('"'));feedback="导入成功，已选为自定义提示音。";}
        catch(Exception ex){feedback="导入失败："+ex.Message;}
        Window.RequestRedraw();
    }
}
