using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal sealed partial class CalendarDetail
{
    private static int rendererPrepared;
    internal static void PrepareRenderer()
    {
        if(Interlocked.Exchange(ref rendererPrepared,1)!=0)return;
        _=Task.Run(()=>
        {
            // Compile the large drawing methods on a worker before the first click.
            // This prepares code only; it does not query dates, entries or other pages.
            foreach(string name in new[]{nameof(Draw),nameof(DrawOptimized),nameof(DrawLocked)})
            {
                var method=typeof(CalendarDetail).GetMethod(name,System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if(method!=null)
                    try{System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);}
                    catch(NotSupportedException){}
            }
        });
    }
    private readonly CalendarPageLoader dataLoader=new(()=>plugin.Changed(),
        ex=>plugin.ReportError("日历数据准备失败："+ex.Message));
    private CalendarPageKey? requestedKey,appliedKey;
    private CalendarPageData? appliedData;
    private bool dataLoading,dataFailed,disposed;
    private CalendarPageBuilder? inlineBuilder;
    private bool festivalComplete=true;
    private long pageRevision,dataRevision,stableSince;
    private float lastWidth,lastHeight;
    private SKPicture? picture;
    private SKImage? staticImage;
    private bool pictureIsShell;
    private readonly SKPaint picturePaint=new(){IsAntialias=true,FilterQuality=SKFilterQuality.Low};
    private Hit[] pictureHits=[];
    private PictureKey? pictureKey;
    private SKPaint? detailPaint;
    private PerformanceOptions? lastPerformance;
    private (CalendarEntry Entry,string Caption)[] futureRows=[];
    private readonly record struct PictureKey(long Page,long Data,long Settings,long Store,long Tools,
        long Clock,SKColor TextColor,SKColor SubTextColor,SKColor BackgroundColor,nint Font,float RasterScale,float DrawScale,string Weather,string Saying,string Status);

    internal void OnOpening()
    {
        lock(gate)
        {
            // 每次右键打开都回到未选中头部态：上次展开的页签不带到下一次。
            expanded=false;settingsOpen=false;section=0;page=0;headManuallyCollapsed=false;
            addingCity=false;pendingTimerSeconds=null;
            stableSince=Environment.TickCount64;lastWidth=lastHeight=0;
            pictureKey=null;
            Volatile.Write(ref drawn,null);
        }
        // 通知宿主按新的头部态高度重测（不在锁内调用宿主布局代码）。
        plugin.InvalidateDetailSize();
    }

    private bool Stable(SKRect rect,WidgetFrame frame)
    {
        long now=Environment.TickCount64;
        if(Math.Abs(rect.Width-lastWidth)>.5f || Math.Abs(rect.Height-lastHeight)>.5f || frame.Alpha<250)
        {
            lastWidth=rect.Width;lastHeight=rect.Height;stableSince=now;
        }
        return frame.Alpha>=250 && now-stableSince>=80;
    }

    private void PrepareData(PerformanceOptions options,bool allowWork)
    {
        var today=DateTime.Today;
        // 头部态（未点选）不准备任何页签数据：没用到的内容一律不加载。
        if(settingsOpen||!expanded)return;
        var key=new CalendarPageKey(today,month,selected,section,plugin.Store.ContentVersion,section==3?page:0);
        if(!options.Background)
        {
            // Turning off background work changes the execution thread, not the
            // amount of data requested. Hidden tabs still remain unloaded.
            if(requestedKey!=key && allowWork)
            {
                requestedKey=key;
                try{ApplyData((inlineBuilder??=new()).Build(key,plugin.Store.ReadEntries(),default));}
                catch(Exception ex){dataFailed=true;dataLoading=false;dataRevision++;plugin.ReportError("日历数据准备失败："+ex.Message);}
            }
            else if(requestedKey!=key && appliedKey!=key)
            {
                dataLoading=true;dataFailed=false;appliedKey=key;appliedData=null;dataRevision++;
            }
            return;
        }
        if(requestedKey!=key && allowWork)
        {
            requestedKey=key;
            dataLoader.Request(key,plugin.Store.ReadEntries);
        }
        if(dataLoader.Failure?.Key==key)
        {
            if(!dataFailed){dataFailed=true;dataLoading=false;dataRevision++;}
            return;
        }
        var result=dataLoader.Current;
        if(result?.Key==key && allowWork)
        {
            if(!ReferenceEquals(appliedData,result))
                ApplyData(result);
        }
        else if(appliedKey!=key || !dataLoading)
        {
            bool keepMonth=section==0 && monthCells.Length>0 && appliedKey is {Section:0} previous &&
                previous.Month==month && previous.Today==today && previous.Version==key.Version;
            if(!keepMonth){monthCells=[];markedDays=[];}
            dayAgenda=[];futureRows=[];important=[];festivals=[];
            selectedSummary=selected.ToString("M月d日")+" 的安排";
            dataLoading=true;dataFailed=false;appliedKey=key;appliedData=null;dataRevision++;
        }
    }

    private void ApplyData(CalendarPageData result)
    {
        todayLunar=result.Header.Lunar;upcoming=result.Header.Upcoming;
        monthCells=result.Cells;markedDays=result.Marked;dayAgenda=result.DayAgenda;
        futureRows=result.Rows;important=result.Rows;festivals=result.Festivals;
        festivalComplete=result.FestivalComplete;selectedSummary=result.SelectedSummary;
        appliedKey=result.Key;appliedData=result;dataLoading=dataFailed=false;dataRevision++;
    }

    private void DrawOptimized(SKCanvas canvas,SKRect rect,WidgetFrame frame,PerformanceOptions options)
    {
        if(!ReferenceEquals(options,lastPerformance))
        {
            dataLoader.Cancel();inlineBuilder=null;dataFailed=false;
            requestedKey=appliedKey=null;appliedData=null;pictureKey=null;
            lastPerformance=options;
        }
        float scale=rect.Width/W;
        if(scale<=0 || !float.IsFinite(scale)){Volatile.Write(ref drawn,null);return;}
        bool allowWork=!options.ReduceMotion || Stable(rect,frame);
        PrepareData(options,allowWork);
        if(allowWork)plugin.RefreshDetailBrief();

        if(!options.Cache)
        {
            DrawLocked(canvas,rect,frame,prepared:true);
            return;
        }

        long clock=0;
        if(!settingsOpen && section==5)
        {
            var view=plugin.Tools.View;
            if(timeMode==1 && view.Stopwatch.Running)
                clock=Environment.TickCount64/(options.ReduceMotion?67:16);
            else if(timeMode>=2 || timeMode==0 && view.Timer.Running)
                clock=DateTime.UtcNow.Ticks/TimeSpan.TicksPerSecond;
        }
        var brief=plugin.DetailBrief;
        var matrix=canvas.TotalMatrix;
        float rasterScale=MathF.Sqrt(matrix.ScaleX*matrix.ScaleX+matrix.SkewY*matrix.SkewY);
        var key=new PictureKey(pageRevision,dataRevision,plugin.RenderRevision,plugin.Store.ContentVersion,
            plugin.Tools.Version,clock,frame.Theme.TextColor,frame.Theme.SubTextColor,frame.Theme.BackgroundColor,WidgetKit.Typeface().Handle,rasterScale,scale,brief.Weather,brief.Saying,plugin.Status);
        // Reuse the last complete picture during expansion. All coordinate transforms
        // and opacity are applied at playback, so growing island sizes need no rebuild.
        if(picture==null || ((pictureKey!=key || pictureIsShell) && (allowWork || !options.ReduceMotion)))
        {
            using var recorder=new SKPictureRecorder();
            var recording=recorder.BeginRecording(new SKRect(0,0,W,H));
            pictureIsShell=!allowWork;
            if(pictureIsShell)DrawOpeningShell(recording,frame with{Alpha=255});
            else DrawLocked(recording,new(0,0,W,H),frame with{Alpha=255,TextOffsetY=0},prepared:true);
            var next=recorder.EndRecording();
            picture?.Dispose();picture=next;pictureKey=key;
            pictureHits=Volatile.Read(ref drawn)?.Hits??[];
            staticImage?.Dispose();staticImage=null;
            // A transparent foreground image avoids replaying every glyph and card
            // on every host frame. Keep one image only, at the host's real DPI.
            float density=rasterScale;
            if(clock==0 && allowWork && float.IsFinite(density) && density>0 && density<=4)
            {
                int pixelsWide=(int)Math.Ceiling(W*density),pixelsHigh=(int)Math.Ceiling(H*density);
                if((long)pixelsWide*pixelsHigh<=4_000_000)
                {
                    using var surface=SKSurface.Create(new SKImageInfo(pixelsWide,pixelsHigh,SKColorType.Bgra8888,SKAlphaType.Premul));
                    if(surface!=null)
                    {
                        surface.Canvas.Clear(SKColors.Transparent);surface.Canvas.Scale(density);
                        surface.Canvas.DrawPicture(picture);staticImage=surface.Snapshot();
                    }
                }
            }
        }
        canvas.Save();
        try
        {
            canvas.ClipRect(rect);canvas.Translate(rect.Left,rect.Top);canvas.Scale(scale);
            picturePaint.Color=SKColors.White.WithAlpha(frame.Alpha);
            if(staticImage!=null)canvas.DrawImage(staticImage,new SKRect(0,0,W,H),picturePaint);
            else canvas.DrawPicture(picture,picturePaint);
        }
        finally{canvas.Restore();}
        var previous=Volatile.Read(ref drawn);
        if(frame.Alpha<250)Volatile.Write(ref drawn,null);
        else if(previous==null || previous.Rect!=rect || previous.Scale!=scale || !ReferenceEquals(previous.Hits,pictureHits))
            Volatile.Write(ref drawn,new(rect,scale,pictureHits));
    }

    private void DrawOpeningShell(SKCanvas canvas,WidgetFrame frame)
    {
        var hits=new List<Hit>(8);
        var paint=detailPaint??=new SKPaint{IsAntialias=true};
        paint.Typeface=WidgetKit.Typeface();paint.TextSize=21;paint.Color=frame.Theme.TextColor;
        canvas.DrawText(DateTime.Today.ToString("M月d日")+"  星期"+"日一二三四五六"[(int)DateTime.Today.DayOfWeek],24,34,paint);
        void Button(SKRect rect,string label,string action,bool selected=false)
        {
            paint.Color=selected?new SKColor(70,125,205):frame.Theme.TextColor.WithAlpha(18);
            canvas.DrawRoundRect(rect,8,8,paint);paint.Color=frame.Theme.TextColor;paint.TextSize=12;
            canvas.DrawText(label,rect.Left+12,rect.MidY+5,paint);hits.Add(new(rect,action));
        }
        Button(new(395,12,462,44),"设置","open-settings");Button(new(470,12,536,44),"关闭","close");
        string[] tabs=["月历","近期日程","重要日","节日","便签","时间工具"];
        for(int i=0;i<tabs.Length;i++)Button(new(24+i*85,93,104+i*85,125),tabs[i],"tab:"+i,section==i);
        paint.TextSize=13;paint.Color=frame.Theme.SubTextColor;
        canvas.DrawText("展开后准备当前页…",24,160,paint);
        Volatile.Write(ref drawn,new(new(0,0,W,H),1,hits.ToArray()));
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            disposed=true;dataLoader.Dispose();picture?.Dispose();picture=null;
            staticImage?.Dispose();staticImage=null;
            picturePaint.Dispose();detailPaint?.Dispose();Volatile.Write(ref drawn,null);
        }
    }
}
