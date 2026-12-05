using CalendarPlanner;
using NotchPeninsula.Plugins;
using SkiaSharp;
using System.Reflection;

class Program
{
 static int count;static void Check(bool v,string label){if(!v)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
 static void WaitReady(CalendarDetail page,SKCanvas canvas,SKRect rect,WidgetFrame frame)
 {
     var watch=System.Diagnostics.Stopwatch.StartNew();
     while(true)
     {
         page.Draw(canvas,rect,frame);
         bool loading=(bool)typeof(CalendarDetail).GetField("dataLoading",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(page)!;
         if(!loading)return;
         if(watch.Elapsed.TotalSeconds>10)throw new Exception("calendar data did not become ready");
         Thread.Sleep(10);
     }
 }
 static void PerformanceChecks()
 {
     Directory.CreateDirectory("qa");
     var p=new CalendarPlugin{Performance=new()};
     Check(Enum.GetValues<PerformanceFeature>().All(p.Performance.Selected),"all performance optimizations enabled by default");
     using var bitmap=new SKBitmap(560,530);using var canvas=new SKCanvas(bitmap);
     var rect=new SKRect(0,0,560,530);var frame=new WidgetFrame(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false);
     using var detail=new CalendarDetail(p);detail.OnOpening();
     detail.Draw(canvas,new(0,0,280,265),frame with{Alpha=180});
     var loader=(CalendarPageLoader)typeof(CalendarDetail).GetField("dataLoader",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!;
     Check(loader.Current==null,"head-only state loads no calendar data");
     detail.OnAction("tab:0",0,0);
     WaitReady(detail,canvas,rect,frame);
     Check(loader.Current is {Key.Section:0,Cells.Length:42,Rows.Length:0,Festivals.Length:0},"opening month loads only month and selected day");
     detail.OnAction("tab:1",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current is {Key.Section:1,Cells.Length:0,Festivals.Length:0},"opening upcoming loads only that tab, calendar cells not loaded");
     detail.OnAction("tab:3",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current is {Key.Section:3,Cells.Length:0,Rows.Length:0},"opening festivals loads only that tab, no calendar or rows");
     detail.OnAction("tab:0",0,0);WaitReady(detail,canvas,rect,frame);
     detail.Draw(canvas,rect,frame);
     Check(detail.HitTest(45,110,rect).Action=="tab:0","optimized cached month preserves tab hit targets");
     var pictureField=typeof(CalendarDetail).GetField("picture",BindingFlags.NonPublic|BindingFlags.Instance)!;
     var picture=pictureField.GetValue(detail);
     long allocated=GC.GetAllocatedBytesForCurrentThread();
     for(int i=0;i<300;i++)detail.Draw(canvas,rect,frame);
     Check(GC.GetAllocatedBytesForCurrentThread()-allocated<300*256,"cached static drawing avoids per-frame lists and strings");
     Check(ReferenceEquals(picture,pictureField.GetValue(detail)),"static page reuses recorded picture");
     var imageField=typeof(CalendarDetail).GetField("staticImage",BindingFlags.NonPublic|BindingFlags.Instance)!;
     var foreground=imageField.GetValue(detail);
     Check(foreground is SKImage {Width:560,Height:530},"static foreground image matches host render density");
     detail.Draw(canvas,rect,frame);
     Check(ReferenceEquals(foreground,imageField.GetValue(detail)),"static page reuses its foreground image");
     detail.Draw(canvas,rect,frame with{Theme=frame.Theme with{TextColor=SKColors.Yellow}});
     Check(!ReferenceEquals(foreground,imageField.GetValue(detail)),"host text theme invalidates foreground cache");
     detail.Draw(canvas,rect,frame);
     var cellsField=typeof(CalendarDetail).GetField("monthCells",BindingFlags.NonPublic|BindingFlags.Instance)!;
     var cellsBefore=cellsField.GetValue(detail);
     detail.OnAction("day:"+DateTime.Today.AddDays(DateTime.Today.Day==1?1:-1).ToString("yyyy-MM-dd"),0,0);
     detail.Draw(canvas,rect,frame);
     Check(ReferenceEquals(cellsBefore,cellsField.GetValue(detail)),"same-month selection retains calendar grid while day loads");
     detail.OnAction("day:"+DateTime.Today.ToString("yyyy-MM-dd"),0,0);detail.Draw(canvas,rect,frame);
     Check(ReferenceEquals(cellsBefore,cellsField.GetValue(detail)),"rapid same-month selections retain grid");
     WaitReady(detail,canvas,rect,frame);
     detail.OnAction("next",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current!.Key.Month.Month==DateTime.Today.AddMonths(1).Month,"month navigation publishes requested month");
     Check(!ReferenceEquals(picture,pictureField.GetValue(detail)),"month change invalidates picture");
     detail.OnAction("tab:1",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current is {Key.Section:1,Cells.Length:0,Festivals.Length:0},"agenda tab avoids month and festival work");
     detail.OnAction("tab:3",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current!.Festivals.Length==6 && !loader.Current.FestivalComplete,"festival tab initially loads first page and lookahead");
     var firstFestival=loader.Current.Festivals[0];
     detail.OnAction("page-next",0,0);WaitReady(detail,canvas,rect,frame);
     Check(loader.Current!.Key.Page==1 && loader.Current.Festivals.Length==11,"festival page navigation loads additional rows on demand");
     Check(loader.Current.Festivals[0]==firstFestival,"festival incremental loading preserves earlier results");
     p.TogglePerformance(PerformanceFeature.Enabled);detail.Draw(canvas,rect,frame);
     var restored=(Array)typeof(CalendarDetail).GetField("festivals",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!;
     Check(restored.Length>11,"compatibility switch rebuilds complete legacy festival data");
     p.TogglePerformance(PerformanceFeature.Enabled);WaitReady(detail,canvas,rect,frame);
     detail.OnAction("tab:0",0,0);WaitReady(detail,canvas,rect,frame);
     p.Store.Save(new(){Title="新安排",Start=DateTime.Today.AddHours(9),End=DateTime.Today.AddHours(10)});
     WaitReady(detail,canvas,rect,frame);
     Check(loader.Current!.Key.Version==p.Store.Version && loader.Current.DayAgenda.Any(o=>o.Entry.Title=="新安排"),"store version invalidates async data");
     detail.OnAction("open-settings",0,0);detail.OnAction("settings-tab:5",0,0);detail.Draw(canvas,rect,frame);
     Check(detail.HitTest(470,390,rect).Action=="performance:3","performance settings have separate adaptive switch");
     detail.OnAction("performance:3",0,0);Check(!p.Performance.Adaptive && p.Performance.Background,"one performance toggle leaves others enabled");
     detail.OnAction("performance:3",0,0);canvas.Clear(new SKColor(48,48,48));detail.Draw(canvas,rect,frame);
     using(var image=SKImage.FromBitmap(bitmap))using(var png=image.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/performance-settings.png"))png.SaveTo(file);
     detail.OnAction("performance:0",0,0);detail.Draw(canvas,rect,frame);
     Check(!p.Performance.Enabled && detail.HitTest(470,200,rect).Action=="performance:0","master switch supports synchronous compatibility mode");
     detail.OnAction("performance:0",0,0);detail.OnAction("settings-back",0,0);WaitReady(detail,canvas,rect,frame);
     Check(detail.HitTest(45,110,rect).IsHit,"returning from compatibility mode restores optimized page");
     foreach(var feature in new[]{PerformanceFeature.BackgroundData,PerformanceFeature.PageCache,PerformanceFeature.ReducedMotion})
     {
         p.TogglePerformance(feature);detail.OnAction("today",0,0);WaitReady(detail,canvas,rect,frame);
         Check(detail.HitTest(45,110,rect).IsHit,"independent switch remains usable: "+feature);
         p.TogglePerformance(feature);detail.OnAction("today",0,0);WaitReady(detail,canvas,rect,frame);
     }
     p.TogglePerformance(PerformanceFeature.BackgroundData);detail.OnAction("tab:0",0,0);WaitReady(detail,canvas,rect,frame);
     var synchronous=(CalendarPageData)typeof(CalendarDetail).GetField("appliedData",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!;
     Check(synchronous is {Cells.Length:42,Rows.Length:0,Festivals.Length:0},"synchronous option still loads only visible month");
     p.TogglePerformance(PerformanceFeature.BackgroundData);WaitReady(detail,canvas,rect,frame);
     using var entered=new ManualResetEventSlim();using var release=new ManualResetEventSlim();
     int failed=0,changed=0;
     using var pending=new CalendarPageLoader(()=>Interlocked.Increment(ref changed),_=>Interlocked.Increment(ref failed));
     var key=new CalendarPageKey(DateTime.Today,new(DateTime.Today.Year,DateTime.Today.Month,1),DateTime.Today,0,0);
     pending.Request(key,()=>{entered.Set();release.Wait();return [];});
     Check(entered.Wait(5000),"background request started");
     var latest=key with{Month=key.Month.AddMonths(1)};pending.Request(latest,()=>[]);release.Set();
     Check(SpinWait.SpinUntil(()=>pending.Current?.Key==latest,5000),"rapid navigation discards obsolete request");
     Check(failed==0 && changed==1,"cancelled work does not publish stale data or report errors");
     using var failureSignal=new ManualResetEventSlim();
     using var failureLoader=new CalendarPageLoader(()=>failureSignal.Set(),_=>{});
     failureLoader.Request(key,()=>throw new IOException("test read failure"));
     Check(failureSignal.Wait(5000) && failureLoader.Failure?.Key==key,"worker failure publishes a non-looping error state");
     failureSignal.Reset();failureLoader.Request(key,()=>[]);
     Check(failureSignal.Wait(5000) && failureLoader.Failure==null && failureLoader.Current?.Key==key,"failed page can be explicitly retried");
     using var cancelEntered=new ManualResetEventSlim();using var cancelRelease=new ManualResetEventSlim();
     using var cancelLoader=new CalendarPageLoader(()=>{},_=>throw new Exception("cancelled job reported an error"));
     cancelLoader.Request(key,()=>{cancelEntered.Set();cancelRelease.Wait();return [];});
     Check(cancelEntered.Wait(5000),"cancellable worker entered");cancelLoader.Cancel();cancelRelease.Set();
     // A second request waits behind the cancelled job, proving no stale publish.
     cancelLoader.Request(latest,()=>[]);
     Check(SpinWait.SpinUntil(()=>cancelLoader.Current?.Key==latest,5000),"cancelled worker yields to new visible page");
     pending.Dispose();Check(pending.Current==null,"disposal clears pending page data");
     Console.WriteLine($"{count} PERFORMANCE CHECKS PASSED");Directory.Delete(p.Root,true);
 }
 static void Benchmark(string[] args)
 {
     var p=new CalendarPlugin();
     if(args.Contains("--optimized"))p.Performance=new();
     var entries=Enumerable.Range(0,1000).Select(i=>new CalendarEntry
     {
         Title="测试日程 "+i,Start=DateTime.Today.AddDays(-60+i%120).AddHours(9),
         End=DateTime.Today.AddDays(-60+i%120).AddHours(10),Important=i%20==0,
         Repeat=i%100==0?RepeatRule.LunarYearly:i%5==0?RepeatRule.Daily:RepeatRule.None
     }).ToList();
     File.WriteAllText(Path.Combine(p.Root,"stress.json"),System.Text.Json.JsonSerializer.Serialize(new CalendarState{Entries=entries}));
     var frame=new WidgetFrame(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false);
     using var bitmap=new SKBitmap(560,530);using var canvas=new SKCanvas(bitmap);
     var rect=new SKRect(0,0,560,530);
     var report=new List<object>();
     void Measure(string label,CalendarDetail page,int count)
     {
         var samples=new double[count];long allocated=GC.GetAllocatedBytesForCurrentThread();
         for(int i=0;i<count;i++)
         {
             long start=System.Diagnostics.Stopwatch.GetTimestamp();page.Draw(canvas,rect,frame);
             samples[i]=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
         }
         long bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
         Array.Sort(samples);
         report.Add(new {label,count,meanMs=samples.Average(),p95Ms=samples[(int)((count-1)*.95)],maxMs=samples[^1],bytesPerDraw=bytes/count});
     }
     using var cold=new CalendarDetail(p);Measure("empty-first-draw",cold,1);WaitReady(cold,canvas,rect,frame);
     using var steady=new CalendarDetail(p);WaitReady(steady,canvas,rect,frame);Measure("empty-steady",steady,500);
     p.Store=new CalendarStore(Path.Combine(p.Root,"stress.json"));
     using var busy=new CalendarDetail(p);Measure("1000-events-first-draw",busy,1);
     var readyWatch=System.Diagnostics.Stopwatch.StartNew();WaitReady(busy,canvas,rect,frame);
     report.Add(new {label="1000-events-content-ready",elapsedMs=readyWatch.Elapsed.TotalMilliseconds});
     Measure("1000-events-steady",busy,500);
     busy.OnAction("tab:1",0,0);WaitReady(busy,canvas,rect,frame);Measure("1000-events-agenda",busy,500);
     busy.OnAction("tab:2",0,0);WaitReady(busy,canvas,rect,frame);Measure("1000-events-important",busy,500);
     busy.OnAction("tab:3",0,0);WaitReady(busy,canvas,rect,frame);Measure("festivals-steady",busy,500);
     string output=args.FirstOrDefault(a=>a.EndsWith(".json"))??"qa/performance.json";
     Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
     File.WriteAllText(output,System.Text.Json.JsonSerializer.Serialize(report,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
     Console.WriteLine(File.ReadAllText(output));Directory.Delete(p.Root,true);
 }
 static void Main(string[] args){
 if(args.Contains("--benchmark")){Benchmark(args);return;}
 if(args.Contains("--performance-checks")){PerformanceChecks();return;}
 Directory.CreateDirectory("qa");var p=new CalendarPlugin();var host=DispatchProxy.Create<IPluginHost,HostProxy>();
 var edit=new TextEditBuffer("早安 世界");edit.MoveLeft();edit.ReplaceSelection("，",80);
 Check(edit.Value=="早安 世，界","typing at caret keeps existing text");
 edit.SelectAll();Check(edit.Selection==edit.Value,"Ctrl+A selects original text without deleting it");
 TextEditorKeys.Command(edit,0x43,true,false,80,false);Check(ClipboardText.GetText()==edit.Value,"Ctrl+C copies selected text");
 edit.SetCaret(edit.Value.Length);TextEditorKeys.Command(edit,0x25,false,true,80,false);
 Check(edit.Selection=="界","Shift+Left selects adjacent text");
 TextEditorKeys.Command(edit,0x56,true,false,80,false);Check(edit.Value=="早安 世，早安 世，界","Ctrl+V replaces only selected text");
 var emoji=new TextEditBuffer("A👋B");emoji.MoveLeft();emoji.Backspace();Check(emoji.Value=="AB","backspace preserves UTF-16 text elements");
 var w=new ProductivityWindow(host,p,0);var win=HostProxy.Last!;win.Paint();Check(win.down!=null&&win.key!=null,"host window registers mouse focus and character callbacks");win.Click(80,490);win.Type("中文便签");win.Click(80,460);
 Check(p.Tools.Notes.Single().Text=="中文便签","note input saves via host callbacks");win.Click(440,190);Check(p.Tools.Notes.Single().Pinned,"pin via host button");win.Save("notes.png");
 win.Click(560,190);win.Click(80,490);Check(p.Tools.Notes.Length==1,"confirmation blocks underlying add");win.Click(400,310);Check(p.Tools.Notes.Length==1,"cancel delete preserves note");
 win.Click(300,80);win.Click(80,325);Check(p.Tools.Timer.Running&&p.Tools.Timer.TotalSeconds==300,"preset timer starts");
 win.Click(100,446);Check(!p.Tools.Timer.Running,"timer pauses");win.Click(100,446);Check(p.Tools.Timer.Running,"timer resumes");
 win.Click(240,325);Check(p.Tools.Timer.TotalSeconds==300,"replace running timer requires confirmation");win.Click(180,310);Check(p.Tools.Timer.TotalSeconds==600,"replace confirmation commits");win.Save("timer.png");
 win.Click(320,446);win.Click(180,310);Check(!p.Tools.Timer.Running&&p.Tools.Timer.RemainingSeconds==600,"reset confirmation");
 win.Click(400,380);win.Type("\u00010");win.Click(80,460);Check(!p.Tools.Timer.Running,"invalid duration cannot start");win.Type("\u00010.1");win.Click(80,460);Check(p.Tools.Timer.TotalSeconds==6,"decimal minutes accepted");
 win.Click(550,80);win.Click(160,490);win.Save("alarm-editor.png");win.Click(400,30);win.Type("\u0001喝水");win.Click(80,460);
 win.Drag(180,195,180,171);win.Click(300,292);win.Click(100,166);win.Click(100,489);win.Click(100,443);
 win.Click(160,143);win.Click(100,489);Check(p.Tools.Alarms.Length==0,"sound and snooze pages preserve unsaved alarm draft");
 win.Click(100,292);win.Click(100,160);win.Click(100,489);win.Click(80,490);
 Check(p.Tools.Alarms.Single().Title=="喝水"&&p.Tools.Alarms.Single().Repeat==AlarmRepeat.Daily,"alarm name wheel and repeat saved");win.Save("alarms.png");
 win.Click(585,190);Check(!p.Tools.Alarms.Single().Enabled,"alarm toggle off");win.Click(585,190);Check(p.Tools.Alarms.Single().Enabled,"alarm toggle on");
 win.Click(100,190);win.Click(100,330);win.Save("alarm-date.png");win.Drag(80,226,80,202);win.Click(100,489);Check(p.Tools.Alarms.Single().FirstDate.Year>=DateTime.Now.Year,"date wheel changes ring date in draft");
 win.Click(100,489);Check(p.Tools.Alarms.Single().DateExplicit,"date wheel selection saved");
 win.Click(100,190);win.Click(100,292);win.Click(100,220);win.Click(70,418);win.Click(580,418);win.Click(100,489);
 win.Click(100,404);win.Click(500,225);win.Click(100,489);
 win.Click(100,443);win.Click(250,139);win.Click(430,275);win.Click(100,489);
 win.Click(100,370);win.Click(100,123);win.Click(100,390);Check(p.LastSoundImport==SoundKind.Alarm,"alarm editor routes import through shared sound settings");win.Click(100,489);win.Click(80,490);
 Check(p.Tools.Alarms.Single() is {Repeat:AlarmRepeat.WeeklyCustom,RingDurationMinutes:30,SnoozeIntervalMinutes:15,SnoozeCount:5} && p.SoundSelection(SoundKind.Alarm)==SoundChoice.SystemHint,"weekly repeat, ring length and snooze choices saved");
 win.Click(100,190);win.Click(500,490);win.Click(400,310);Check(p.Tools.Alarms.Length==1,"alarm delete cancel");win.Click(500,490);win.Click(180,310);Check(p.Tools.Alarms.Length==0,"alarm delete confirm");
 var planner=new PlannerWindow(host,p,new DateTime(2026,11,5),null,false);var plannerUi=HostProxy.Last!;
 plannerUi.Click(180,87);plannerUi.Type("中文日程");plannerUi.Click(80,458);
 plannerUi.Click(180,369);plannerUi.Type("\u000125");plannerUi.Click(80,458);
 plannerUi.Click(78,474);Check(p.Store.Entries.Single().Title=="中文日程"&&p.Store.Entries.Single().AdvanceMinutes==25,"schedule title and advance minutes accept typed characters");planner.Dispose();
 var detail=new CalendarDetail(p);var rect=new SKRect(0,0,560,530);var frame=new WidgetFrame(new(SKColors.White,SKColors.Gray,SKColors.Black,1,24),255,0,null,false);
 float fit=480f/530f;
 Check(MathF.Abs(detail.MeasureHeight()-134f*fit)<0.01f && detail.AutoCollapseDelay>TimeSpan.Zero,"head-only state is short and auto-collapses");
 using(var headBitmap=new SKBitmap(560,134))using(var headCanvas=new SKCanvas(headBitmap))
 {
     var headRect=new SKRect(0,0,560,134);detail.Draw(headCanvas,headRect,frame);
     Check(detail.HitTest(66,109,headRect).Action=="tab:0","head-only still shows clickable tabs");
     var lunarField=typeof(CalendarDetail).GetField("todayLunar",BindingFlags.NonPublic|BindingFlags.Instance)!;
     Check(((string)lunarField.GetValue(detail)!).Length>0,"head frame shows lunar data without opening a tab");
     var shade=typeof(CalendarDetail).GetField("drawn",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!;
     float headScale=(float)shade.GetType().GetProperty("Scale")!.GetValue(shade)!;
     Check(MathF.Abs(headScale-1f)<0.001f,"head frame uses full font scale");
 }
 // 动画中间态：逻辑已展开但宿主 rect 高度仍在 134→530 过渡，字号缩放必须恒定=1（不随动画缩成最小）
 detail.OnAction("tab:0",0,0);
 using(var midBitmap=new SKBitmap(560,200))using(var midCanvas=new SKCanvas(midBitmap))
 {
     var midRect=new SKRect(0,0,560,200);detail.Draw(midCanvas,midRect,frame);
     var mid=typeof(CalendarDetail).GetField("drawn",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!;
     float midScale=(float)mid.GetType().GetProperty("Scale")!.GetValue(mid)!;
     Check(MathF.Abs(midScale-1f)<0.001f,"expand animation keeps font scale constant, no pop from tiny");
 }
 // 重开复位：上次展开过日历(0)，重新打开应回到未选中头部态
 detail.OnAction("tab:2",0,0);
 Check((int)typeof(CalendarDetail).GetField("section",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)==2,"tab selects its section before reopen");
 detail.OnOpening();
 Check(MathF.Abs(detail.MeasureHeight()-134f*fit)<0.01f && !(bool)typeof(CalendarDetail).GetField("expanded",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!,"reopen resets to head-only, previous tab not carried over");
 detail.OnAction("tab:0",0,0);
 Check(MathF.Abs(detail.MeasureHeight()-480f)<0.01f && detail.AutoCollapseDelay<TimeSpan.Zero,"tab expands detail to host cap 480 and disables auto collapse");
 detail.OnAction("collapse-head",0,0);
 Check(MathF.Abs(detail.MeasureHeight()-134f*fit)<0.01f && detail.AutoCollapseDelay<TimeSpan.Zero,"collapse-head returns to head-only state without a second auto-collapse animation");
 detail.OnAction("tab:0",0,0);
 // 真机回归：宿主详情页 rect.Left≠0（岛体水平偏移），且传给 HitTest 的是相对 rect 左上的本地坐标。
 // 命中换算只按本地坐标 /scale，不能再减 rect.Left，否则所有点击落到屏幕外、按键全失效。
 using(var offsetBitmap=new SKBitmap(560,530))using(var offsetCanvas=new SKCanvas(offsetBitmap))
 {
     var offsetRect=new SKRect(260,0,820,530);
     detail.Draw(offsetCanvas,offsetRect,frame);
     Check(detail.HitTest(66,109,offsetRect).Action=="tab:0","nonzero-left rect: hit test uses host-local coordinates (no double Left offset)");
     Check(detail.HitTest(500,25,offsetRect).Action=="close","nonzero-left rect: header button hit stays accurate");
     // 恢复 drawn 缓存到标准 rect，避免影响后续基于 rect 的命中断言
     detail.Draw(offsetCanvas,rect,frame);
 }
 Check(WeatherAppearance.Color("北京 晴 23°",SKColors.White)!=WeatherAppearance.Color("北京 小雨 23°",SKColors.White),"weather colors distinguish sun and rain");
 Check(WeatherAppearance.Color("⚠ 暴雨红色预警 · 北京 小雨",SKColors.White)==new SKColor(255,115,115),"red warning takes priority over condition");
 Check(WeatherAppearance.Color("黄色预警 大风 · 北京 小雨",SKColors.White)==new SKColor(250,220,105),"icon-free yellow warning preserves warning color");
 Check(WeatherAppearance.Color("北京 未知",SKColors.White)==SKColors.White,"unknown condition follows host text color");
 Check(ThemeText.Secondary(SKColors.Black)==new SKColor(55,55,55),"secondary text is fixed RGB 55 on light backdrop");
 Check(ThemeText.Secondary(SKColors.White)==new SKColor(55,55,55),"secondary text is fixed RGB 55 on dark backdrop");
 static double Luma(SKColor c){static double L(byte b){double v=b/255d;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}return .2126*L(c.Red)+.7152*L(c.Green)+.0722*L(c.Blue);}
 foreach(string sample in new[]{"北京 晴","北京 小雨","北京 雪","北京 雷雨","北京 阴","红色预警 暴雨","黄色预警 大风","蓝色预警 寒潮"})
 {
     var light=WeatherAppearance.Color(sample,SKColors.Black);var dark=WeatherAppearance.Color(sample,SKColors.White);
     Check(1.05/(Luma(light)+.05)>=4.5 && (Luma(dark)+.05)/.05>=4.5,"weather contrast on white and black: "+sample);
 }
 Check(1.05/(Luma(WeatherAppearance.Saying(SKColors.Black))+.05)>=4.5 && (Luma(WeatherAppearance.Saying(SKColors.White))+.05)/.05>=4.5,"saying contrast follows backdrop polarity");
 Check(ThemeText.IslandSecondary==new SKColor(55,55,55),"collapsed date/weekday uses fixed RGB 55 on both backdrops");
 Check(WeatherAppearance.SayingLine==new SKColor(190,145,75),"saying underline has fixed warm color");
 Check(!WeatherAppearance.HasAlert("北京 雷雨 23°") && WeatherAppearance.HasAlert("黄色预警 大风 · 北京 小雨 23°"),"only warnings receive borders");
 Check(WeatherAppearance.DisplayWeather("黄色预警 大风 · 北京 小雨 23°")=="北京 小雨 23° · 黄色预警 大风","weather and alert both retained with weather first");
 foreach(var pair in new[]{("红色预警",new SKColor(255,115,115)),("橙色预警",new SKColor(255,175,90)),("黄色预警",new SKColor(250,220,105)),("蓝色预警",new SKColor(125,190,255))})
     Check(WeatherAppearance.DecorationColor(pair.Item1+" 大风 · 北京 晴")==pair.Item2,"fixed warning border: "+pair.Item1);
 using(var lineBitmap=new SKBitmap(140,60))using(var lineCanvas=new SKCanvas(lineBitmap))using(var linePaint=new SKPaint{Typeface=WidgetKit.Typeface(),TextSize=18,Color=SKColors.White})
 {
     lineCanvas.Clear(SKColors.Transparent);
     WeatherAppearance.Decorate(lineCanvas,linePaint,"天气",10,30,SKColors.Red,255,false);
     Check(lineBitmap.GetPixel(20,34).Alpha>0 && lineBitmap.GetPixel(7,20).Alpha==0,"ordinary weather draws underline only");
     lineCanvas.Clear(SKColors.Transparent);
     WeatherAppearance.Decorate(lineCanvas,linePaint,"天气",10,30,SKColors.Red,255,true);
     Check(lineBitmap.GetPixel(7,25).Alpha>0 && linePaint.Color==SKColors.White && linePaint.Style==SKPaintStyle.Fill,"warning draws border and restores shared paint");
 }
 var sizing=DetailSizing.Bind(host);
 Check((sizing!=null)==(typeof(IPluginHost).GetMethod("InvalidateDetailPageSize")!=null),"size invalidation binds only on supported host API");
 sizing?.Invoke();
 Check(((HostProxy)(object)host).ResizeRequests==(sizing==null?0:1),"supported host receives one explicit resize notification");
 detail.OnAction("detail-width:40",0,0);
 // 宿主详情页高度硬上限 480：宽度放大不可能等比生效（否则高度必被裁），只能缩不能放。
 Check(MathF.Abs(detail.MeasureWidth()-560f*fit)<0.01f && MathF.Abs(detail.MeasureHeight()-480f)<0.01f,"expanded fits host 480 cap, no bottom clipping");
 detail.OnAction("collapse-head",0,0);
 Check(MathF.Abs(detail.MeasureHeight()-134f*fit)<0.01f,"head height uses the same fit scale as drawing (no tab row overflow)");
 detail.OnAction("tab:0",0,0);
 detail.OnAction("detail-width:-40",0,0);detail.OnAction("detail-width:-40",0,0);detail.OnAction("detail-width:-40",0,0);
 System.Console.WriteLine($"DEBUG2 w={p.DetailWidth} mw={detail.MeasureWidth()} mh={detail.MeasureHeight()}");Check(MathF.Abs(detail.MeasureWidth()-480f)<0.01f,"width below host cap takes effect proportionally");
 detail.OnAction("detail-width:reset",0,0);Check(MathF.Abs(detail.MeasureWidth()-560f*fit)<0.01f,"detail width resets");
 var longNotice=new StartupNoticePage(("11月17日 星期二","农历十月",new string('晴',60),"一言"),8,()=>{});
 Check(longNotice.MeasureWidth()>520 && longNotice.MeasureWidth()<=900,"long startup content uses bounded dynamic width");
 bool noticeOpened=false;
 var notice=new StartupNoticePage(("11月7日 星期六","农历九月廿九 · 今日0项日程","北京 晴 23°","今日也要开心"),8,()=>noticeOpened=true);
 Check(notice.MeasureWidth()==520 && notice.MeasureHeight()==103 && notice.AutoCollapseDelay==TimeSpan.FromSeconds(8),"startup notice has shared date/weather heading and three rows and configured duration");
 using(var splashBitmap=new SKBitmap(520,103))using(var splashCanvas=new SKCanvas(splashBitmap))
 {
     splashCanvas.Clear(SKColors.Black);notice.Draw(splashCanvas,new SKRect(0,0,520,103),frame);
     using var image=SKImage.FromBitmap(splashBitmap);using var data=image.Encode(SKEncodedImageFormat.Png,100);
     using var file=File.Create("qa/startup-notice.png");data.SaveTo(file);
 }
 foreach(bool light in new[]{false,true})
 {
     var foreground=light?SKColors.Black:SKColors.White;var background=light?SKColors.White:new SKColor(22,26,33);
     var themeFrame=frame with{Theme=new(foreground,ThemeText.Secondary(foreground),background,1,24)};
     using var preview=new SKBitmap(560,660);using var previewCanvas=new SKCanvas(preview);previewCanvas.Clear(background);
     detail.Draw(previewCanvas,new(0,0,560,530),themeFrame);
     previewCanvas.Translate(20,545);notice.Draw(previewCanvas,new(0,0,520,103),themeFrame);
     using var previewImage=SKImage.FromBitmap(preview);using var png=previewImage.Encode(SKEncodedImageFormat.Png,100);
     using var output=File.Create("qa/theme-"+(light?"light":"dark")+".png");png.SaveTo(output);
 }
 foreach(bool light in new[]{false,true})
 {
     var warning=new StartupNoticePage(("11月17日 星期二","农历十月初九","黄色预警 大风 · 北京 小雨 23°","今日也要开心"),8,()=>{});
     var foreground=light?SKColors.Black:SKColors.White;
     using var bitmapWarning=new SKBitmap((int)warning.MeasureWidth(),(int)warning.MeasureHeight());using var canvasWarning=new SKCanvas(bitmapWarning);
     canvasWarning.Clear(light?SKColors.White:new SKColor(22,26,33));
     warning.Draw(canvasWarning,new(0,0,bitmapWarning.Width,bitmapWarning.Height),frame with{Theme=new(foreground,ThemeText.Secondary(foreground),SKColors.Transparent,1,24)});
     using var imgWarning=SKImage.FromBitmap(bitmapWarning);using var pngWarning=imgWarning.Encode(SKEncodedImageFormat.Png,100);
     using var fileWarning=File.Create("qa/warning-"+(light?"light":"dark")+".png");pngWarning.SaveTo(fileWarning);
 }
 notice.OnAction(notice.HitTest(260,70,new SKRect(0,0,520,103)).Action,260,70);
 Check(noticeOpened,"startup notice opens calendar when clicked");
 Check(CalendarIcon.DataUri.StartsWith("data:image/png;base64,")&&Convert.FromBase64String(CalendarIcon.DataUri.Split(',')[1]).Length>1000,"embedded icon can be passed to host reminder API");
 var tone=Path.Combine(p.Root,"tone.wav");using(var file=File.Create(tone))using(var bw=new BinaryWriter(file))
 {bw.Write("RIFF"u8);bw.Write(36+4000);bw.Write("WAVE"u8);bw.Write("fmt "u8);bw.Write(16);bw.Write((short)1);bw.Write((short)1);bw.Write(8000);bw.Write(16000);bw.Write((short)2);bw.Write((short)16);bw.Write("data"u8);bw.Write(4000);bw.Write(new byte[4000]);}
 ReminderAudio.ValidateFile(tone);Check(true,"valid WAV accepted for custom sound");
 var copied=ReminderAudio.Import(tone,Path.Combine(p.Root,"sounds"),SoundKind.Schedule);Check(Path.GetFileName(copied)=="schedule.wav"&&File.ReadAllBytes(tone).SequenceEqual(File.ReadAllBytes(copied)),"custom audio copied and verified in plugin data directory");
 bool rejected=false;try{ReminderAudio.ValidateFile(Path.Combine(p.Root,"wrong.txt"));}catch(ArgumentException){rejected=true;}Check(rejected,"unsupported audio extension rejected");
 using var bitmap=new SKBitmap(560,530);using var c=new SKCanvas(bitmap);
 for(int i=0;i<6;i++){detail.OnAction("tab:"+i,0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(30+i*85,110,rect).Action=="tab:"+i,"expanded tab "+i);}
 detail.OnAction("tab:3",0,0);c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var image=SKImage.FromBitmap(bitmap))using(var data=image.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/festivals.png"))data.SaveTo(file);var festival=detail.HitTest(50,181,rect);Check(festival.Action?.StartsWith("festival-day:")==true,"festival list clickable");detail.OnAction(festival.Action,0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(40,110,rect).Action=="tab:0","festival jump opens month");
 detail.OnAction("tab:4",0,0);detail.Draw(c,rect,frame);var hit=detail.HitTest(50,490,rect);Check(hit.Action=="note:new","expanded add note hit");detail.OnAction(hit.Action,0,0);Check(p.Last==(0,"new"),"expanded add note routes to tool window");
 detail.OnAction("tab:5",0,0);detail.Draw(c,rect,frame);detail.OnAction("timer-control",0,0);Check(!p.Tools.Timer.Running,"expanded timer pause");
 detail.Draw(c,rect,frame);Check(detail.HitTest(310,441,rect).Action=="timer-end","active countdown end control hit");
 detail.OnAction("timer-end",0,0);c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/countdown-idle.png"))data.SaveTo(file);Check(detail.HitTest(68,229,rect).Action=="timer-step:0:1","expanded timer hour arrow hit");
 detail.OnMouseDown(280,280);detail.OnMouseMove(280,256);detail.OnMouseUp(280,256);detail.OnAction("timer-step:1:-1",0,0);
 detail.Draw(c,new SKRect(0,0,280,265),frame);int beforeDrag=(int)typeof(CalendarDetail).GetField("timerSeconds",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(detail)!;
 detail.OnMouseDown(140,139);detail.OnMouseMove(140,127);detail.OnMouseUp(140,127);
 Check(((int)typeof(CalendarDetail).GetField("timerSeconds",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(detail)!) == beforeDrag+60,"scaled island drag adjusts same minute column");detail.OnAction("timer-step:1:-1",0,0);
 detail.OnAction("timer-step:2:1",0,0);detail.OnAction("timer-selected",0,0);Check(p.Tools.Timer.TotalSeconds==601,"island picker drag and arrows adjust columns");
 c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/countdown-running.png"))data.SaveTo(file);Check(detail.HitTest(280,272,rect).Action==null,"active countdown replaces picker area");
 detail.OnAction("timer-control",0,0);Check(!p.Tools.Timer.Running,"active countdown pauses in place");detail.OnAction("timer-control",0,0);Check(p.Tools.Timer.Running,"paused countdown continues in place");
 detail.OnAction("timer-end",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(55,390,rect).Action=="timer-preset:60","preset shares island picker page");
 detail.OnAction("timer-preset:180",0,0);Check(p.Tools.Timer.TotalSeconds==180,"island preset starts immediately");
 detail.OnAction("timer-input",0,0);Check(p.Last==(1,"timer-input:00:10:01"),"expanded click-input route includes selected time");
 detail.OnAction("time-mode:1",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(60,442,rect).Action=="stopwatch-toggle","stopwatch start hit");
 detail.OnAction("stopwatch-toggle",0,0);Check(p.Tools.Stopwatch.Running,"expanded stopwatch starts");detail.OnAction("stopwatch-lap",0,0);Check(p.Tools.Stopwatch.Laps.Length==1,"expanded stopwatch records lap");detail.OnAction("stopwatch-toggle",0,0);Check(!p.Tools.Stopwatch.Running&&p.Tools.Stopwatch.Laps.Length==1,"expanded stopwatch pauses and keeps lap");c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/stopwatch-laps.png"))data.SaveTo(file);
 detail.OnAction("time-mode:2",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(70,495,rect).Action=="world-choose","world clock add hit");
 detail.OnAction("world-choose",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(80,225,rect).Action?.StartsWith("world-add:")==true,"world city picker hit");
 detail.OnAction("world-add:Asia/Tokyo",0,0);Check(p.Tools.WorldClockIds.Contains("Asia/Tokyo"),"expanded world clock adds city");
 detail.OnAction("world-remove:Asia/Tokyo",0,0);Check(!p.Tools.WorldClockIds.Contains("Asia/Tokyo"),"expanded world clock removes city");
 p.Tools.SaveAlarm(new(){Title="岛内闹钟",Hour=12},DateTime.Now);
 detail.OnAction("time-mode:3",0,0);detail.Draw(c,rect,frame);
 Check(detail.HitTest(440,156,rect).Action=="time-mode:3"&&detail.HitTest(200,490,rect).Action=="alarm:new","expanded alarm tab and create entry visible");
 detail.OnAction("alarm:new",0,0);Check(p.Last==(2,"new"),"expanded alarm add opens editor");
 var islandAlarm=p.Tools.Alarms.Single();detail.OnAction("alarm-toggle:"+islandAlarm.Id,0,0);
 Check(!p.Tools.Alarms.Single().Enabled,"expanded alarm toggle persists");
 var typed=new ProductivityWindow(host,p,1,"timer-input:00:10:00");var typedUi=HostProxy.Last!;
 typedUi.Type("x");Check(((TextEditBuffer)typeof(ProductivityWindow).GetField("input",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(typed)!).Value=="00:10:00","timer text rejects nonnumeric input");
 typedUi.Type("\u000100:60:00");typedUi.Click(80,455);Check(p.Tools.Timer.TotalSeconds==180,"timer text rejects minute overflow");
 ClipboardText.SetText("000203");typedUi.Type("\u0001\u0016");typedUi.Click(80,455);typedUi.Click(150,310);
 Check(p.Tools.Timer.TotalSeconds==123,"click-input keyboard duration with HH:mm:ss");typed.Dispose();
 c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/expanded.png"))data.SaveTo(file);
 detail.OnAction("open-settings",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(405,26,rect).Action=="settings-back","settings opens as separate page");
 Check(detail.HitTest(210,217,rect).Action=="island-field:1","island time toggle hit");
 Check(detail.HitTest(310,217,rect).Action=="island-field:2","island seconds toggle hit");detail.OnAction("island-field:2",0,0);Check(p.IslandDisplay.Has(IslandFields.Seconds),"island seconds toggle updates");
 Check(detail.HitTest(490,217,rect).Action=="island-move:0:1","island reorder hit");detail.OnAction("island-move:0:1",0,0);Check(p.IslandDisplay.Order[1]==IslandPart.Time,"island time moved down");
 detail.Draw(c,rect,frame);Check(detail.HitTest(310,339,rect).Action=="island-field:16","full weekday style toggle hit");detail.OnAction("island-field:16",0,0);Check(p.IslandDisplay.Text(IslandPart.Weekday,new DateTime(2026,11,5))=="星期四","weekday style uses 星期四 instead of week number");
 detail.Draw(c,rect,frame);Check(detail.HitTest(210,400,rect).Action=="island-field:32","island icon toggle integrated");detail.OnAction("island-field:32",0,0);Check(p.IslandIconVisible,"island icon toggle updates");
 c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/island-settings.png"))data.SaveTo(file);
 Check(detail.HitTest(196,501,rect).Action=="head-collapse:0","head collapse off option hit");
 Check(detail.HitTest(290,501,rect).Action=="head-collapse:2","head collapse 2s option hit");
 detail.OnAction("head-collapse:5",0,0);Check(p.HeadCollapseSeconds==5,"head collapse duration updates");
 Check(detail.HitTest(384,501,rect).Action=="head-collapse:3","head collapse 3s option hit");
 detail.Draw(c,rect,frame);
 // 字体：折叠态默认统一粗体，字重/字号可调，展开态全局字体，恢复默认
 Check(FontScale.FoldDefault.Grade==FontGrade.Bold && FontScale.FoldDefault.SizeOffset==0,"fold font defaults to bold 14.5");
 Check(FontScale.DetailDefault.Grade==FontGrade.Normal && FontScale.DetailDefault.SizeOffset==0,"detail font defaults to unchanged normal");
 Check(FontScale.Load("3:2",FontScale.DetailDefault)==new FontScale(3,FontGrade.Bold),"font scale round-trips through persistence");
 Check(FontScale.Load("99:9",FontScale.DetailDefault)==FontScale.DetailDefault,"invalid font scale falls back");
 Check(new FontScale(8,FontGrade.Bold).StepSize(1)==new FontScale(8,FontGrade.Bold),"font size clamps at upper bound");
 Check(new FontScale(-4,FontGrade.Bold).StepSize(-1)==new FontScale(-4,FontGrade.Bold),"font size clamps at lower bound");
 Check(new FontScale(0,FontGrade.Normal).NextGrade()==new FontScale(0,FontGrade.SemiBold),"grade cycles normal to semibold");
 Check(new FontScale(0,FontGrade.Bold).NextGrade()==new FontScale(0,FontGrade.Normal),"grade cycles bold back to normal");
 detail.OnAction("settings-tab:6",0,0);detail.Draw(c,rect,frame);
 Check(detail.HitTest(250,210,rect).Action=="fold-font:0:1","fold time font increase hit");
 Check(detail.HitTest(360,210,rect).Action=="fold-grade:0","fold time grade hit");
 Check(detail.HitTest(170,364,rect).Action=="detail-font:-1","detail font decrease hit");
 Check(detail.HitTest(360,364,rect).Action=="detail-grade","detail grade hit");
 detail.OnAction("fold-font:0:1",0,0);Check(p.FoldFont(IslandPart.Time).SizeOffset==1,"fold time font size increased");
 Check(p.FoldFont(IslandPart.Date).SizeOffset==0,"fold date font unchanged by time adjustment");
 detail.OnAction("fold-grade:2",0,0);Check(p.FoldFont(IslandPart.Weekday).Grade==FontGrade.Normal,"fold weekday grade cycled bold to normal");
 int resizeBefore=p.DetailResizeCount;
 detail.OnAction("detail-font:2",0,0);Check(p.DetailFont.SizeOffset==2,"detail global font size increased");
 Check(p.DetailResizeCount>resizeBefore,"font change remeasures detail rect immediately (live, no reopen needed)");
 Check(MathF.Abs(detail.MeasureWidth()-560f*fit)<0.01f,"font size no longer inflates the page (crisp, no clipping)");
 float fontFactor=1f+p.DetailFont.SizeOffset*0.05f;
 using(var fBitmap=new SKBitmap(560,530))using(var fCanvas=new SKCanvas(fBitmap))
 {
     detail.OnAction("settings-tab:6",0,0);detail.Draw(fCanvas,rect,frame);
     var ff=(float)typeof(CalendarDetail).GetMethod("get_FontFactor",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(detail,null)!;
     Check(MathF.Abs(ff-fontFactor)<0.001f,"detail font size applies to TextSize, not to page scale");
 }
 Check(MathF.Abs(detail.MeasureHeight()-480f)<0.01f,"detail height stays within host cap regardless of font size");
 // 宿主真实尺寸(507x480)：底部"恢复默认"按钮必须完整落在 rect 内且命中准确（不被裁）
 using(var hostBitmap=new SKBitmap(507,480))using(var hostCanvas=new SKCanvas(hostBitmap))
 {
     var hostRect=new SKRect(0,0,507,480);detail.Draw(hostCanvas,hostRect,frame);
     Check(detail.HitTest(280,455,hostRect).Action=="font-reset","host-sized 480 rect keeps bottom reset button fully visible");
 }
 detail.OnAction("detail-grade",0,0);Check(p.DetailFont.Grade==FontGrade.SemiBold,"detail grade cycled");
 // 设置返回必须回到未选中头部态：不留在进设置前的月历页签，也不再触发第二次自动收起动画
 detail.OnAction("tab:3",0,0);Check((int)typeof(CalendarDetail).GetField("section",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)==3,"tab 3 selected before settings");
 detail.OnAction("open-settings",0,0);detail.OnAction("settings-back",0,0);
 Check(!(bool)typeof(CalendarDetail).GetField("expanded",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!
    && !(bool)typeof(CalendarDetail).GetField("settingsOpen",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(detail)!
    && MathF.Abs(detail.MeasureHeight()-134f*fit)<0.01f,"settings back returns to unselected head state, not the previous tab");
 Check(detail.AutoCollapseDelay<TimeSpan.Zero,"settings back does not restart a second auto-collapse animation");
 detail.OnAction("open-settings",0,0);detail.OnAction("settings-tab:6",0,0);
 c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var imgF=SKImage.FromBitmap(bitmap))using(var dataF=imgF.Encode(SKEncodedImageFormat.Png,100))using(var fileF=File.Create("qa/font-settings.png"))dataF.SaveTo(fileF);
 // 次级文字配色三方案：玻璃维持深灰，实体/亚克力黑底转浅灰、白底深灰，手动可覆盖
 var glassTheme=new RenderTheme(SKColors.Black,SKColors.Gray,SKColors.Transparent,1,24);
 var darkTheme=new RenderTheme(SKColors.White,SKColors.Gray,new SKColor(22,26,33),1,24);
 var lightTheme=new RenderTheme(SKColors.Black,SKColors.Gray,SKColors.White,1,24);
 Check(ThemeText.Resolve(BackdropTone.Auto,glassTheme)==BackdropTone.Glass,"auto detects glass from transparent backdrop");
 Check(ThemeText.Resolve(BackdropTone.Auto,darkTheme)==BackdropTone.DarkOpaque,"auto detects opaque dark backdrop");
 Check(ThemeText.Resolve(BackdropTone.Auto,lightTheme)==BackdropTone.LightOpaque,"auto detects opaque light backdrop");
 Check(ThemeText.Secondary(glassTheme,255)==new SKColor(55,55,55),"glass with black host text uses dark gray 55");
 var glassWhite=new RenderTheme(SKColors.White,SKColors.Gray,SKColors.Transparent,1,24);
 Check(ThemeText.Secondary(glassWhite,255)==new SKColor(200,200,200),"glass with white host text uses light gray 200 (gray backdrop visible)");
 Check(ThemeText.Secondary(lightTheme,255)==new SKColor(55,55,55),"opaque light keeps dark gray 55");
 Check(ThemeText.Secondary(darkTheme,255)==new SKColor(200,200,200),"opaque dark uses light gray 200");
 Check(detail.HitTest(80,440,rect).Action=="backdrop-tone:0","auto tone button hit");
 Check(detail.HitTest(210,440,rect).Action=="backdrop-tone:1","glass tone button hit");
 Check(detail.HitTest(340,440,rect).Action=="backdrop-tone:2","dark tone button hit");
 Check(detail.HitTest(470,440,rect).Action=="backdrop-tone:3","light tone button hit");
 detail.OnAction("backdrop-tone:2",0,0);Check(p.BackdropTone==BackdropTone.DarkOpaque,"manual dark tone selected");
 // 手动方案覆盖自动识别：即使背景是玻璃，强制深色也返回浅灰
 ThemeText.BindTone(()=>p.BackdropTone);
 Check(ThemeText.Secondary(glassTheme,255)==new SKColor(200,200,200),"manual dark overrides glass detection");
 ThemeText.BindTone(()=>BackdropTone.Auto);
 detail.OnAction("font-reset",0,0);Check(p.FoldFont(IslandPart.Time)==FontScale.FoldDefault && p.DetailFont==FontScale.DetailDefault,"font reset restores defaults");
 detail.OnAction("settings-tab:1",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(40,210,rect).Action=="duration:0","startup duration option hit");detail.OnAction("duration:20",0,0);Check(p.StartupDurationSeconds==20,"startup duration updates");Check(detail.HitTest(40,320,rect).Action=="field:1","startup field option hit");detail.OnAction("field:1",0,0);Check(!p.StartupDisplayFields.HasFlag(StartupFields.Date),"startup field toggles");detail.Draw(c,rect,frame);Check(detail.HitTest(40,398,rect).Action=="field:64","saying field option hit");detail.OnAction("field:64",0,0);Check(!p.StartupDisplayFields.HasFlag(StartupFields.Saying),"saying field toggles");detail.Draw(c,rect,frame);Check(detail.HitTest(40,460,rect).Action=="preview","startup preview hit");detail.OnAction("preview",0,0);Check(p.Previewed,"startup preview routes");c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/startup-settings.png"))data.SaveTo(file);
 detail.OnAction("settings-tab:2",0,0);c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/daily-cues.png"))data.SaveTo(file);Check(detail.HitTest(350,200,rect).Action=="cue-toggle:0","morning toggle hit");detail.OnAction("cue-toggle:0",0,0);Check(p.CueEnabled(DailyCueKind.Morning),"morning enabled");detail.OnAction("cue-time:0",0,0);Check(p.LastCueEdit==DailyCueKind.Morning,"time edit routed");Check(detail.HitTest(450,235,rect).Action=="cue-content:0","morning content editor hit");detail.OnAction("cue-content:1",0,0);Check(p.LastCueContentEdit==DailyCueKind.Evening,"evening content editor routed separately");detail.OnAction("cue-preview:0",0,0);Check(p.CuePreviewed==DailyCueKind.Morning,"daily cue preview routed");
 detail.OnAction("settings-tab:3",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(44,215,rect).Action=="sound-select:0:0","sound option hit");detail.OnAction("sound-select:0:1",0,0);Check(p.SoundSelection(SoundKind.Schedule)==SoundChoice.SystemAlert,"schedule sound selection");detail.OnAction("sound-import:1",0,0);Check(p.LastSoundImport==SoundKind.Alarm,"alarm import routed");c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/sound-settings.png"))data.SaveTo(file);
 var small=new SKRect(0,0,280,265);detail.Draw(c,small,frame);Check(detail.HitTest(190,55,small).Action=="settings-tab:4","scaled settings hit");detail.Draw(c,small,frame with{Alpha=100});Check(!detail.HitTest(190,55,small).IsHit,"animation ignores input");Check(detail.AutoCollapseDelay.TotalMilliseconds<0,"expanded does not auto collapse");
 detail.OnAction("settings-tab:4",0,0);c.Clear(new SKColor(22,26,33));detail.Draw(c,rect,frame);
 Check(detail.HitTest(460,485,rect).Action=="live-numbers-only","numbers-only switch hit");detail.OnAction("live-numbers-only",0,0);Check(p.LiveNumbersOnly,"numbers-only switch toggles");
 Check(detail.HitTest(460,210,rect).Action=="live-toggle:0","countdown live window switch hit");
 Check(detail.HitTest(460,380,rect).Action=="live-toggle:3","world clock live window switch hit");
 detail.OnAction("live-toggle:0",0,0);Check(!p.LiveEnabled(LiveTimeFeature.Countdown),"countdown live switch independent");
 Check(p.LiveEnabled(LiveTimeFeature.Stopwatch)&&p.LiveEnabled(LiveTimeFeature.Alarm)&&!p.LiveEnabled(LiveTimeFeature.WorldClock),"other live switches keep defaults");
 detail.OnAction("live-toggle:3",0,0);Check(p.LiveEnabled(LiveTimeFeature.WorldClock),"world clock live switch can opt in");
 Check(detail.HitTest(210,435,rect).Action=="live-lead:hour:-1","alarm hour lead control hit");
 Check(detail.HitTest(504,435,rect).Action=="live-lead:minute:1","alarm minute lead control hit");
 detail.OnAction("live-lead:hour:1",0,0);detail.OnAction("live-lead:minute:1",0,0);
 Check(p.AlarmLiveLead==TimeSpan.FromMinutes(121),"alarm live lead selects hours and minutes");
 using(var img=SKImage.FromBitmap(bitmap))using(var data=img.Encode(SKEncodedImageFormat.Png,100))using(var file=File.Create("qa/live-settings.png"))data.SaveTo(file);
 detail.OnAction("settings-back",0,0);detail.Draw(c,rect,frame);Check(detail.HitTest(30,110,rect).Action=="tab:0","settings returns to calendar");
 var cueWindow=new CueTimeWindow(host,p,DailyCueKind.Morning);var cw=HostProxy.Last!;cw.Type("\u000109:35");cw.Click(80,205);Check(p.CueMinute(DailyCueKind.Morning)==575&&cueWindow.Closed,"HH:mm input selected and edited with minute precision");
 var mouseWindow=new CueTimeWindow(host,p,DailyCueKind.Morning);var mw=HostProxy.Last!;
 mw.Drag(41,112,180,112);mw.Type("10:45");mw.Click(80,205);
 Check(p.CueMinute(DailyCueKind.Morning)==645,"mouse drag selects and replaces time text");
 var contentWindow=new CueContentWindow(host,p,DailyCueKind.Evening);var contentUi=HostProxy.Last!;
 contentUi.Click(120,208);contentUi.Type("\u0001今晚：{下一项}");contentUi.Click(120,137);contentUi.Type("\u0001晚安 {时间}");contentUi.Save("cue-content-editor.png");contentUi.Click(80,405);
 Check(contentWindow.Closed&&p.CueContent(DailyCueKind.Evening).Title=="晚安 {时间}"&&p.CueContent(DailyCueKind.Evening).Body=="今晚：{下一项}","evening title and body saved independently");
 Check(p.CueContent(DailyCueKind.Morning).Title==DailyCues.DefaultTitle(DailyCueKind.Morning),"editing evening preserves morning content");
 var originalTitle=p.CueContent(DailyCueKind.Morning).Title;
 var appendWindow=new CueContentWindow(host,p,DailyCueKind.Morning);var appendUi=HostProxy.Last!;
 appendUi.Type("！");appendUi.Click(80,405);
 Check(p.CueContent(DailyCueKind.Morning).Title==originalTitle+"！","first typed character appends to existing morning message");
 var draftWindow=new CueContentWindow(host,p,DailyCueKind.Morning);var draftUi=HostProxy.Last!;draftUi.Click(80,205);draftUi.Type("\u0001试播 {日程}");draftUi.Click(380,405);Check(p.LastDraftPreview==(DailyCueKind.Morning,"试播 {日程}")&&p.CueContent(DailyCueKind.Morning).Body==DailyCues.DefaultBody(DailyCueKind.Morning),"preview uses unsaved draft without changing preference");draftUi.Click(510,405);Check(draftWindow.Closed,"cancel discards draft");
 var soundWindow=new SoundImportWindow(host,p,SoundKind.Schedule);var sw=HostProxy.Last!;sw.Drop("C:/audio/reminder.wav");Check(p.ImportedSound=="C:/audio/reminder.wav"&&p.SoundSelection(SoundKind.Schedule)==SoundChoice.Custom,"host file drop imports custom sound");soundWindow.Dispose();
 var ring=new ToolRingingWindow(host,"测试闹钟","23:59 · 提醒",()=>{});HostProxy.Last!.Paint();ring.Tick();HostProxy.Last.Click(300,205);Check(ring.Closed,"stop button closes ringing window");
 w.Dispose();Check(win.Closed&&win.Draw==null,"dispose clears host callbacks");Console.WriteLine($"{count} UI checks passed");Directory.Delete(p.Root,true);
 }
}
public class HostProxy:DispatchProxy
{
 public int ResizeRequests;
 public static FakeWindow? Last;
 protected override object? Invoke(MethodInfo? method,object?[]? args){if(method!.Name=="InvalidateDetailPageSize"){ResizeRequests++;return null;}if(method!.Name=="CreateWindow")return Last=new FakeWindow((int)args![1]!, (int)args[2]!);return method.ReturnType==typeof(void)?null:method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;}
}
public class FakeWindow(int width,int height):IPluginWindow
{
 public Action<SKCanvas,int,int>? Draw;public Action<float,float>? down;Action<float,float>? move,up;public Action<char>? key;Action<string[]>? filesDrop;public bool Closed;
 public void SetDraw(Action<SKCanvas,int,int>? draw)=>Draw=draw;public void SetMouse(Action<float,float>? down,Action<float,float>? move,Action<float,float>? up){this.down=down;this.move=move;this.up=up;}
 public void SetKey(Action<char>? key)=>this.key=key;public void SetFilesDrop(Action<string[]>? a)=>filesDrop=a;public void SetDragHover(Action<int>? a,Action<float,float>? b,Action? c){}public bool StartDragFiles(IReadOnlyList<string> p,bool allowMove=false)=>false;
 public void RequestRedraw(){}public void Close()=>Closed=true;
 public void Paint(){using var b=new SKBitmap(width,height);using var c=new SKCanvas(b);Draw?.Invoke(c,width,height);}
 public void Click(float x,float y){Paint();down?.Invoke(x,y);up?.Invoke(x,y);Paint();}public void Type(string text){foreach(char ch in text)key?.Invoke(ch);Paint();}
 public void Drag(float fromX,float fromY,float toX,float toY){Paint();down?.Invoke(fromX,fromY);move?.Invoke(toX,toY);up?.Invoke(toX,toY);Paint();}
 public void Drop(string file){filesDrop?.Invoke([file]);Paint();}
 public void Save(string name){using var b=new SKBitmap(width,height);using var c=new SKCanvas(b);c.Clear(new SKColor(22,26,33));Draw?.Invoke(c,width,height);using var image=SKImage.FromBitmap(b);using var data=image.Encode(SKEncodedImageFormat.Png,100);using var file=File.Create("qa/"+name);data.SaveTo(file);}
}
namespace NotchPeninsula.Plugins {public interface ILiveWindow{} public enum TextWeight{Normal,Bold} public static class WidgetKit{static SKTypeface? font;public static SKTypeface Typeface()=>font??=SKTypeface.FromFile(Environment.GetEnvironmentVariable("CALENDAR_TEST_FONT")??(OperatingSystem.IsWindows()?@"C:\Windows\Fonts\arial.ttf":"/usr/share/fonts/opentype/urw-base35/NimbusSans-Regular.otf"));public static SKTypeface Typeface(TextWeight weight)=>Typeface();}}
namespace System.Windows.Forms{public static class Clipboard{static string value="";public static string GetText()=>value;public static void SetText(string text)=>value=text;}}
namespace System.Media{public static class SystemSounds{public static Sound Exclamation=new(),Asterisk=new();}public class Sound{public void Play(){}}}
namespace CalendarPlanner{
 internal enum LiveTimeFeature {Countdown,Stopwatch,Alarm,WorldClock}
 internal class CalendarPlugin{
 public (string Weather,string Saying) DetailBrief=("中山市 多云 26°","关于我是谁，双枪会给出答案。 · 王者荣耀");
 public int DetailWidth=560;public void SetDetailWidth(int value){DetailWidth=Math.Clamp(value,480,960);Changed();}
 public int HeadCollapseSeconds=3;public TimeSpan HeadCollapseDelay=>HeadCollapseSeconds<=0?TimeSpan.FromMilliseconds(-1):TimeSpan.FromSeconds(HeadCollapseSeconds);public void SetHeadCollapseSeconds(int s){HeadCollapseSeconds=s;Changed();}public int DetailResizeCount;public void InvalidateDetailSize(){DetailResizeCount++;}
 public PerformanceOptions Performance=new(Enabled:false);public long RenderRevision;public void RefreshDetailBrief(){}public void TogglePerformance(PerformanceFeature f){Performance=Performance.Toggle(f);Store.OptimizationsEnabled=Tools.OptimizationsEnabled=Performance.Adaptive;Changed();}
 public string Root=Path.Combine(Path.GetTempPath(),"calendar-ui-"+Guid.NewGuid());public CalendarStore Store;public ProductivityStore Tools;public string Status="";public (int,string?) Last;public int StartupDurationSeconds=8;public StartupFields StartupDisplayFields=StartupFields.All;public bool Previewed;public IslandDisplaySettings IslandDisplay=IslandDisplaySettings.Default;public bool IslandIconVisible=>IslandDisplay.Has(IslandFields.Icon);public DailyCueKind? LastCueEdit,LastCueContentEdit,CuePreviewed;public (DailyCueKind,string)? LastDraftPreview;public SoundKind? LastSoundImport;public string ImportedSound="";
 public FontScale FoldTimeFont=FontScale.FoldDefault,FoldDateFont=FontScale.FoldDefault,FoldWeekdayFont=FontScale.FoldDefault;public FontScale DetailFont=FontScale.DetailDefault;
 public BackdropTone BackdropTone=BackdropTone.Auto;public void SetBackdropTone(BackdropTone t){BackdropTone=t;Changed();}
 public FontScale FoldFont(IslandPart p)=>p==IslandPart.Time?FoldTimeFont:p==IslandPart.Date?FoldDateFont:p==IslandPart.Weekday?FoldWeekdayFont:FontScale.FoldDefault;
 public void SetFoldFont(IslandPart p,FontScale v){if(p==IslandPart.Time)FoldTimeFont=v;else if(p==IslandPart.Date)FoldDateFont=v;else if(p==IslandPart.Weekday)FoldWeekdayFont=v;Changed();}
 public void AdjustFoldFontSize(IslandPart p,int d)=>SetFoldFont(p,FoldFont(p).StepSize(d));public void CycleFoldFontGrade(IslandPart p)=>SetFoldFont(p,FoldFont(p).NextGrade());
 public void SetDetailFont(FontScale v){DetailFont=v;InvalidateDetailSize();Changed();}public void AdjustDetailFontSize(int d)=>SetDetailFont(DetailFont.StepSize(d));public void CycleDetailFontGrade()=>SetDetailFont(DetailFont.NextGrade());
 public void ResetFonts(){FoldTimeFont=FoldDateFont=FoldWeekdayFont=FontScale.FoldDefault;DetailFont=FontScale.DetailDefault;BackdropTone=BackdropTone.Auto;Changed();}
 private readonly int[] cueMinute=[480,1200,0];private readonly bool[] cueEnabled=new bool[3];private readonly SoundChoice[] soundChoices=[SoundChoice.SystemHint,SoundChoice.SystemAlert];
 private readonly bool[] liveFlags=[true,true,true,false];public bool LiveEnabled(LiveTimeFeature k)=>liveFlags[(int)k];public void SetLiveEnabled(LiveTimeFeature k,bool on)=>liveFlags[(int)k]=on;
 public bool LiveNumbersOnly;public void SetLiveNumbersOnly(bool enabled)=>LiveNumbersOnly=enabled;
 public TimeSpan AlarmLiveLead=TimeSpan.FromHours(1);public void SetAlarmLiveLead(TimeSpan lead)=>AlarmLiveLead=lead;
 private readonly string[] cueTitles=[DailyCues.DefaultTitle(DailyCueKind.Morning),DailyCues.DefaultTitle(DailyCueKind.Evening),DailyCues.DefaultTitle(DailyCueKind.Midnight)];private readonly string[] cueBodies=[DailyCues.DefaultBody(DailyCueKind.Morning),DailyCues.DefaultBody(DailyCueKind.Evening),DailyCues.DefaultBody(DailyCueKind.Midnight)];
 public CalendarPlugin(){Directory.CreateDirectory(Root);Store=new(Path.Combine(Root,"calendar.json"));Tools=new(Path.Combine(Root,"tools.json"));}
 public void Changed(){Interlocked.Increment(ref RenderRevision);}public void TestReminder(){}public void Toggle(){}public void CloseDetail(){}public void ReportError(string error)=>Status=error;
 public void Open(DateTime d,string? id=null,bool? createImportant=null){}public void OpenTools(int tab,string? id=null)=>Last=(tab,id);
 public void OpenTimerInput(int seconds)=>OpenTools(1,"timer-input:"+TimerSelection.Text(seconds));
 public void SetStartupDuration(int n)=>StartupDurationSeconds=n;public void ToggleStartupField(StartupFields f)=>StartupDisplayFields^=f;public void PreviewStartupBrief()=>Previewed=true;
 public void SetIslandIcon(bool on){if(IslandIconVisible!=on)ToggleIslandField(IslandFields.Icon);}public void ToggleIslandField(IslandFields f)=>IslandDisplay=IslandDisplay.Toggle(f);public void MoveIslandPart(IslandPart p,int d)=>IslandDisplay=IslandDisplay.Move(p,d);public bool CueEnabled(DailyCueKind k)=>cueEnabled[(int)k];public int CueMinute(DailyCueKind k)=>cueMinute[(int)k];public void SetCueEnabled(DailyCueKind k,bool on)=>cueEnabled[(int)k]=on;public void SetCueMinute(DailyCueKind k,int n)=>cueMinute[(int)k]=n;public void EditCueTime(DailyCueKind k)=>LastCueEdit=k;public void EditCueContent(DailyCueKind k)=>LastCueContentEdit=k;public void PreviewCue(DailyCueKind k)=>CuePreviewed=k;
 public (string Title,string Body) CueContent(DailyCueKind k)=>(cueTitles[(int)k],cueBodies[(int)k]);public void SetCueContent(DailyCueKind k,string title,string body){DailyCues.ValidateContent(title,body);cueTitles[(int)k]=title;cueBodies[(int)k]=body;}public void PreviewCue(DailyCueKind k,string title,string body){DailyCues.ValidateContent(title,body);LastDraftPreview=(k,body);}
 public SoundChoice SoundSelection(SoundKind k)=>soundChoices[(int)k];public string CustomSoundName(SoundKind k)=>ImportedSound;public void SetSoundChoice(SoundKind k,SoundChoice v)=>soundChoices[(int)k]=v;public void ImportSoundFromWindow(SoundKind k)=>LastSoundImport=k;public void PreviewSound(SoundKind k){}public void StopSound(){}public void ImportSound(SoundKind k,string path){ImportedSound=path;SetSoundChoice(k,SoundChoice.Custom);}
 }
}
