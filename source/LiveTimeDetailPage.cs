using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal sealed record LiveWorldRow(string Id,string Name,string Time,string Date);
internal sealed record LivePanelSnapshot(string Primary,string Secondary,string Caption,bool Running,float Progress,
    string? AlarmId=null,LiveWorldRow[]? Cities=null,string[]? SelectedCityIds=null);

// A compact, independent floating page for each live bubble. The draw path
// only reads a cached snapshot; the source store is touched on user actions.
internal sealed class LiveTimeDetailPage : IDetailPage, IDisposable
{
    private const float Width=312;
    private readonly LiveTimeFeature feature;
    private readonly ProductivityStore tools;
    private readonly Func<LivePanelSnapshot> snapshot;
    private readonly Func<TimeSpan> alarmLead;
    private readonly Action<TimeSpan> setAlarmLead;
    private readonly Action refresh;
    private readonly Action<string> report;
    private readonly object renderGate=new();
    private bool disposed;
    private readonly SKPaint paint=new(){IsAntialias=true};
    private readonly SKPaint picturePaint=new();
    private readonly Func<bool> cachePage;
    private SKPicture? picture;
    private (LivePanelSnapshot Snapshot,bool Editing,bool Selecting,int Draft,TimeSpan Lead,SKColor TextColor,SKColor BackgroundColor,SKColor Secondary,nint Font)? pictureKey;
    private bool editingLead,selectingCities;
    private int draftLeadMinutes;
    private float Height => feature switch
    {
        LiveTimeFeature.Countdown=>172,
        LiveTimeFeature.Stopwatch=>204,
        LiveTimeFeature.Alarm=>editingLead?216:184,
        _=>selectingCities?430:70+29*Math.Max(1,(snapshot().Cities?.Length??0))+40
    };

    internal LiveTimeDetailPage(LiveTimeFeature feature,ProductivityStore tools,Func<LivePanelSnapshot> snapshot,
        Func<TimeSpan> alarmLead,Action<TimeSpan> setAlarmLead,Action refresh,Action<string> report,Func<bool>? cachePage=null)
    {
        this.feature=feature;this.tools=tools;this.snapshot=snapshot;
        this.alarmLead=alarmLead;this.setAlarmLead=setAlarmLead;this.refresh=refresh;this.report=report;
        this.cachePage=cachePage??(()=>true);
    }

    public float MeasureWidth()=>Width;
    public float MeasureHeight()=>Height;
    internal LivePanelSnapshot Current=>snapshot();
    public bool ResizeWithContent=>feature is LiveTimeFeature.Alarm or LiveTimeFeature.WorldClock;
    public TimeSpan AutoCollapseDelay=>TimeSpan.Zero;

    public void Draw(SKCanvas canvas,SKRect rect,WidgetFrame frame)
    {
        lock(renderGate){if(!disposed)DrawLocked(canvas,rect,frame);}
    }
    private void DrawLocked(SKCanvas canvas,SKRect rect,WidgetFrame frame)
    {
        if(!cachePage()){DrawContent(canvas,rect,frame);return;}
        float height=Height,scale=Math.Min(1,Math.Min(rect.Width/Width,rect.Height/height));
        if(scale<=0 || !float.IsFinite(scale))return;
        var key=(snapshot(),editingLead,selectingCities,draftLeadMinutes,alarmLead(),frame.Theme.TextColor,frame.Theme.BackgroundColor,ThemeText.Secondary(frame.Theme,frame.Alpha),WidgetKit.Typeface().Handle);
        if(picture==null || pictureKey!=key)
        {
            using var recorder=new SKPictureRecorder();
            var recording=recorder.BeginRecording(new(0,0,Width,height));
            DrawContent(recording,new(0,0,Width,height),frame with{Alpha=255});
            var next=recorder.EndRecording();picture?.Dispose();picture=next;pictureKey=key;
        }
        canvas.Save();
        try
        {
            canvas.ClipRect(rect);canvas.Translate(rect.MidX,rect.MidY);
            canvas.Scale(scale);canvas.Translate(-Width/2,-height/2);
            picturePaint.Color=SKColors.White.WithAlpha(frame.Alpha);
            canvas.DrawPicture(picture,picturePaint);
        }
        finally{canvas.Restore();}
    }

    private void DrawContent(SKCanvas canvas,SKRect rect,WidgetFrame frame)
    {
        float h=Height,scale=Math.Min(1,Math.Min(rect.Width/Width,rect.Height/h));
        if(scale<=0||!float.IsFinite(scale))return;
        var data=snapshot();
        canvas.Save();
        try
        {
            canvas.ClipRect(rect);
            canvas.Translate(rect.MidX,rect.MidY);canvas.Scale(scale);canvas.Translate(-Width/2,-h/2);
            void Text(string value,float x,float y,float size=13,bool muted=false,float maxWidth=275,bool centered=false)
            {
                paint.Typeface=WidgetKit.Typeface(size>=24?TextWeight.SemiBold:TextWeight.Normal);
                paint.TextSize=size;paint.Color=muted?ThemeText.Secondary(frame.Theme,frame.Alpha):frame.Theme.TextColor.WithAlpha(frame.Alpha);
                paint.Style=SKPaintStyle.Fill;
                while(value.Length>1&&paint.MeasureText(value)>maxWidth)value=value[..^2]+"…";
                if(centered)x-=paint.MeasureText(value)/2;
                canvas.DrawText(value,x,y,paint);
            }
            void Fill(SKRect box,bool accent=false)
            {
                paint.Style=SKPaintStyle.Fill;
                paint.Color=accent?new SKColor(55,124,218,frame.Alpha):frame.Theme.TextColor.WithAlpha((byte)(23*frame.Alpha/255));
                canvas.DrawRoundRect(box,9,9,paint);
            }
            void Button(SKRect box,string label,bool accent=false)
            {Fill(box,accent);Text(label,box.MidX,box.MidY+5,12,false,box.Width-14,true);}
            void Progress(float value,float y)
            {
                Fill(new(18,y,Width-18,y+6));
                if(value>0)Fill(new(18,y,18+(Width-36)*Math.Clamp(value,0,1),y+6),true);
            }
            if(feature==LiveTimeFeature.Countdown)
            {
                Text("倒计时 · "+data.Secondary,18,27,14);
                Text(data.Primary,Width/2,85,36,false,275,true);
                Progress(data.Progress,98);
                Text(data.Caption,Width/2,126,11,true,260,true);
                Button(new(18,139,148,164),data.Running?"暂停":"继续",true);
                Button(new(164,139,294,164),"结束");
            }
            else if(feature==LiveTimeFeature.Stopwatch)
            {
                Text("秒表 · "+data.Secondary,18,27,14);
                Text(data.Primary,Width/2,87,36,false,275,true);
                Progress(data.Progress,100);
                Text(data.Caption,18,142,11,true);
                Button(new(18,161,104,194),data.Running?"暂停":"继续",true);
                Button(new(113,161,199,194),"计次");
                Button(new(208,161,294,194),"归零");
            }
            else if(feature==LiveTimeFeature.Alarm)
            {
                Text(editingLead?"闹钟 · 提前显示时间":"闹钟 · 下一次响铃",18,27,14);
                if(editingLead)
                {
                    Text("小时",81,62,11,true);Text("分钟",228,62,11,true);
                    Button(new(18,73,58,113),"−");Button(new(110,73,150,113),"＋");
                    Button(new(164,73,204,113),"−");Button(new(256,73,296,113),"＋");
                    Text((draftLeadMinutes/60).ToString("00"),84,101,24,false,48,true);
                    Text((draftLeadMinutes%60).ToString("00"),230,101,24,false,48,true);
                    Text($"响铃前 {draftLeadMinutes/60} 小时 {draftLeadMinutes%60} 分钟显示气泡",Width/2,146,11,true,280,true);
                    Button(new(18,166,148,206),"取消");Button(new(164,166,294,206),"保存",true);
                }
                else
                {
                    Text(data.Secondary,18,52,13,false,275);
                    Text(data.Primary,Width/2,99,36,false,275,true);
                    Text(data.Caption,18,122,11,true);
                    var lead=alarmLead();
                    Text($"提前 {(int)lead.TotalHours} 小时 {lead.Minutes} 分钟显示",18,143,10,true);
                    Button(new(18,152,148,178),"调整提前时间",true);
                    Button(new(164,152,294,178),"关闭此闹钟");
                }
            }
            else if(selectingCities)
            {
                Text("世界时钟 · 选择显示城市",18,27,14);
                Text($"已选择 {data.SelectedCityIds?.Length??0} 个 · 可同时显示",18,48,11,true);
                for(int i=0;i<WorldClocks.Cities.Length;i++)
                {
                    var city=WorldClocks.Cities[i];float y=60+i*27;
                    bool chosen=data.SelectedCityIds?.Contains(city.Id)==true;
                    Fill(new(18,y,294,y+24),chosen);
                    Text((chosen?"✓  ":"＋  ")+city.Name,28,y+17,12,false,250);
                }
                Button(new(18,394,294,421),"完成",true);
            }
            else
            {
                Text("世界时钟 · 已选城市",18,27,14);
                Text($"一起显示 {data.Cities?.Length??0} 个城市",18,48,11,true);
                var rows=data.Cities??[];
                for(int i=0;i<rows.Length;i++)
                {
                    float y=60+i*29;Fill(new(18,y,294,y+25));
                    Text(rows[i].Name,28,y+18,12,false,115);
                    Text(rows[i].Time,167,y+18,15,false,70);
                    Text(rows[i].Date,238,y+18,10,true,50);
                }
                if(rows.Length==0)Text("暂无城市，点下方选择",28,80,11,true);
                Button(new(18,h-37,294,h-9),"选择城市",true);
            }
        }
        finally{canvas.Restore();}
    }

    public WidgetHit HitTest(float x,float y,SKRect rect)
    {
        float h=Height;
        if(rect.Width<Width*.8f||rect.Height<h*.8f)return WidgetHit.None;
        float scale=Math.Min(1,Math.Min(rect.Width/Width,rect.Height/h));
        float lx=(x-(rect.Width-Width*scale)/2)/scale,ly=(y-(rect.Height-h*scale)/2)/scale;
        bool Inside(float a,float b,float c,float d)=>lx>=a&&lx<=c&&ly>=b&&ly<=d;
        if(feature==LiveTimeFeature.Countdown)
        {
            if(Inside(18,139,148,164))return new("timer-toggle");
            if(Inside(164,139,294,164))return new("timer-end");
        }
        else if(feature==LiveTimeFeature.Stopwatch)
        {
            if(Inside(18,161,104,194))return new("watch-toggle");
            if(Inside(113,161,199,194))return new("watch-lap");
            if(Inside(208,161,294,194))return new("watch-reset");
        }
        else if(feature==LiveTimeFeature.Alarm)
        {
            if(editingLead)
            {
                if(Inside(18,73,58,113))return new("lead-hour:-1");
                if(Inside(110,73,150,113))return new("lead-hour:1");
                if(Inside(164,73,204,113))return new("lead-minute:-1");
                if(Inside(256,73,296,113))return new("lead-minute:1");
                if(Inside(18,166,148,206))return new("lead-cancel");
                if(Inside(164,166,294,206))return new("lead-save");
            }
            else
            {
                if(Inside(18,152,148,178))return new("lead-open");
                if(Inside(164,152,294,178))return new("alarm-off");
            }
        }
        else if(selectingCities)
        {
            for(int i=0;i<WorldClocks.Cities.Length;i++)
                if(Inside(18,60+i*27,294,84+i*27))return new("city:"+WorldClocks.Cities[i].Id);
            if(Inside(18,394,294,421))return new("city-done");
        }
        else if(Inside(18,h-37,294,h-9))return new("city-open");
        return WidgetHit.None;
    }

    public void OnAction(string? action,float x,float y)
    {
        try
        {
            if(action=="lead-open") {draftLeadMinutes=(int)alarmLead().TotalMinutes;editingLead=true;return;}
            if(action=="lead-cancel") {editingLead=false;return;}
            if(action is "lead-hour:-1" or "lead-hour:1" or "lead-minute:-1" or "lead-minute:1")
            {
                int step=action.StartsWith("lead-hour:")?60:1;
                int direction=action.EndsWith(":1")?1:-1;
                draftLeadMinutes=Math.Clamp(draftLeadMinutes+step*direction,1,5999);return;
            }
            if(action=="lead-save") {editingLead=false;setAlarmLead(TimeSpan.FromMinutes(draftLeadMinutes));refresh();return;}
            if(action=="city-open") {selectingCities=true;return;}
            if(action=="city-done") {selectingCities=false;return;}
            if(action?.StartsWith("city:")==true)
            {
                string id=action[5..];if(WorldClocks.Find(id)==null)return;
                if(tools.WorldClockIds.Contains(id))tools.RemoveWorldClock(id);
                else tools.AddWorldClock(id);
                refresh();return;
            }
            var now=DateTimeOffset.Now;
            if(action=="timer-toggle")
            {if(tools.Timer.Running)tools.PauseTimer(now);else tools.ResumeTimer(now);refresh();}
            else if(action=="timer-end") {tools.ResetTimer();refresh();}
            else if(action=="watch-toggle")
            {if(tools.Stopwatch.Running)tools.PauseStopwatch(now);else tools.StartStopwatch(now);refresh();}
            else if(action=="watch-lap") {tools.LapStopwatch(now);refresh();}
            else if(action=="watch-reset") {tools.ResetStopwatch();refresh();}
            else if(action=="alarm-off" && snapshot().AlarmId is {} id)
            {
                var alarm=tools.Alarms.FirstOrDefault(a=>a.Id==id);
                if(alarm!=null) {tools.SaveAlarm(alarm with{Enabled=false},DateTime.Now);refresh();}
            }
        }
        catch(Exception ex){report(ex.Message);}
    }

    public void Dispose()
    {
        lock(renderGate)
        {
            if(disposed)return;disposed=true;
            picture?.Dispose();picture=null;picturePaint.Dispose();paint.Dispose();
        }
    }
}
