namespace CalendarPlanner;

internal readonly record struct CalendarPageKey(DateTime Today,DateTime Month,DateTime Selected,int Section,long Version,int Page=0);
internal sealed record CalendarMonthCell(DateTime Date,string Label,uint Accent=0);
internal sealed record CalendarHeader(DateTime Day,string Lunar,string Upcoming);
internal sealed record CalendarPageFailure(CalendarPageKey Key,string Message);
internal sealed record CalendarPageData(
    CalendarPageKey Key,CalendarHeader Header,CalendarMonthCell[] Cells,HashSet<DateTime> Marked,
    Occurrence[] DayAgenda,(CalendarEntry Entry,string Caption)[] Rows,
    (DateTime Date,string Name)[] Festivals,string SelectedSummary,bool FestivalComplete=true);

// Used only by the page's one background worker. Each tab requests its own data.
internal sealed class CalendarPageBuilder
{
    private CalendarHeader? header;
    private DateTime cellMonth,festivalDay;
    private CalendarMonthCell[] cells=[];
    private readonly List<(DateTime Date,string Name)> festivals=[];
    private int festivalScanned;
    private DateTime agendaMonth;
    private long agendaVersion=-1;
    private Occurrence[] monthAgenda=[];
    private HashSet<DateTime> monthMarked=[];

    internal CalendarPageData Build(CalendarPageKey key,CalendarEntry[] entries,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if(header?.Day!=key.Today)
        {
            var festival=Festivals.FirstUpcoming(key.Today,120);
            string term=SolarTerms.On(key.Today);
            if(term.Length==0)term=SolarTerms.Upcoming(CalendarBounds.AddDays(key.Today,1),20);
            string lunar="农历 "+Lunar.Text(key.Today)+"  "+
                string.Join(" · ",new[]{Lunar.Festival(key.Today),SolarTerms.On(key.Today)}.Where(s=>s.Length>0));
            string upcoming=(festival.Name?.Length>0?$"近期节日 {festival.Name} {festival.Date:MM-dd}":"近期暂无节日")+
                (term.Length>0?"  ·  节气 "+term:"");
            header=new(key.Today,lunar,upcoming);
        }
        CalendarMonthCell[] visibleCells=[];
        var marked=new HashSet<DateTime>();
        Occurrence[] dayAgenda=[];
        (CalendarEntry Entry,string Caption)[] rows=[];
        (DateTime Date,string Name)[] visibleFestivals=[];
        string summary="";
        if(key.Section==0)
        {
            if(cellMonth!=key.Month)
            {
                var first=FirstCell(key.Month);
                var result=new List<CalendarMonthCell>(42);
                for(int i=0;i<42 && first<=DateTime.MaxValue.Date.AddDays(-i);i++)
                {
                    stop.ThrowIfCancellationRequested();
                    var date=first.AddDays(i);
                    string festival=Lunar.Festival(date),term=SolarTerms.On(date);
                    result.Add(new(date,festival.Length>0?festival:term.Length>0?term:Lunar.Text(date),
                        festival.Length>0?0xfff5a569u:term.Length>0?0xff64b9f0u:0));
                }
                cells=result.ToArray();cellMonth=key.Month;
            }
            visibleCells=cells;
            if(agendaMonth!=key.Month || agendaVersion!=key.Version)
            {
                var agenda=CalendarRules.Agenda(entries,FirstCell(key.Month),
                    CalendarBounds.AddDays(FirstCell(key.Month),42).AddTicks(-1),stop);
                // Once every visible day is marked, further events cannot add a marker.
                foreach(var occurrence in agenda)
                {
                    stop.ThrowIfCancellationRequested();
                    if(marked.Count==cells.Length)break;
                    var start=occurrence.Start.Date>cells[0].Date?occurrence.Start.Date:cells[0].Date;
                    var end=occurrence.End.Date<cells[^1].Date?occurrence.End.Date:cells[^1].Date;
                    for(var day=start;day<=end;day=day.AddDays(1))
                    {
                        marked.Add(day);
                        if(day==DateTime.MaxValue.Date)break;
                    }
                }
                monthAgenda=agenda;monthMarked=marked;agendaMonth=key.Month;agendaVersion=key.Version;
            }
            marked=monthMarked;
            var until=CalendarBounds.AddDays(key.Selected,1).AddTicks(-1);
            dayAgenda=key.Selected>=cells[0].Date && key.Selected<=cells[^1].Date?
                monthAgenda.Where(o=>o.Start<=until && o.End>=key.Selected).ToArray():
                CalendarRules.Agenda(entries,key.Selected,until,stop);
            summary=key.Selected.ToString("M月d日")+" · 农历"+Lunar.Text(key.Selected)+" · "+
                string.Join(" · ",new[]{Lunar.Festival(key.Selected),SolarTerms.On(key.Selected)}.Where(s=>s.Length>0))+" 的安排";
        }
        else if(key.Section==1)
            rows=CalendarRules.Agenda(entries,key.Today,CalendarBounds.AddDays(key.Today,30).AddTicks(-1),stop)
                .Select(o=>(o.Entry,o.Start.ToString("MM-dd ")+o.TimeLabel)).ToArray();
        else if(key.Section==2)
        {
            var important=new List<(CalendarEntry Entry,Occurrence? Next)>();
            foreach(var entry in entries)
            {
                stop.ThrowIfCancellationRequested();
                if(entry.Important)important.Add((entry,CalendarRules.Between(entry,key.Today,CalendarBounds.AddDays(key.Today,400),stop).FirstOrDefault()));
            }
            rows=important.OrderBy(x=>x.Next?.Start??DateTime.MaxValue)
                .Select(x=>(x.Entry,x.Next is {} o?$"{o.Start:MM-dd} · {(o.Start.Date-key.Today).Days} 天后":"已过去 · "+x.Entry.Start.ToString("yyyy-MM-dd"))).ToArray();
        }
        else if(key.Section==3)
        {
            if(festivalDay!=key.Today)
            {
                festivals.Clear();festivalScanned=0;festivalDay=key.Today;
            }
            int needed=(key.Page+1)*5+1;
            while(festivals.Count<needed && festivalScanned<366)
            {
                stop.ThrowIfCancellationRequested();
                var date=CalendarBounds.AddDays(key.Today,festivalScanned++);
                string name=Festivals.On(date);
                if(name.Length>0)festivals.Add((date,name));
                if(date==DateTime.MaxValue.Date){festivalScanned=366;break;}
            }
            visibleFestivals=festivals.ToArray();
        }
        stop.ThrowIfCancellationRequested();
        return new(key,header!,visibleCells,marked,dayAgenda,rows,visibleFestivals,summary,festivalScanned>=366);
    }

    internal static DateTime FirstCell(DateTime month)
    {
        int days=((int)month.DayOfWeek+6)%7;
        return month.Ticks<days*TimeSpan.TicksPerDay?DateTime.MinValue.Date:month.AddDays(-days);
    }
}

// Latest request wins. Never wait for this worker from the render or input thread.
internal sealed class CalendarPageLoader(Action changed,Action<Exception> failed) : IDisposable
{
    private readonly object gate=new();
    private readonly CalendarPageBuilder builder=new();
    private readonly Dictionary<CalendarPageKey,CalendarPageData> cache=[];
    private readonly Queue<CalendarPageKey> order=[];
    private (CalendarPageKey Key,Func<CalendarEntry[]> Entries)? pending;
    private CancellationTokenSource? active;
    private CalendarPageData? current;
    private CalendarPageFailure? failure;
    private bool running,disposed;
    internal CalendarPageData? Current=>Volatile.Read(ref current);
    internal CalendarPageFailure? Failure=>Volatile.Read(ref failure);

    internal void Cancel()
    {
        lock(gate)
        {
            pending=null;active?.Cancel();Volatile.Write(ref failure,null);
        }
    }

    internal void Request(CalendarPageKey key,Func<CalendarEntry[]> entries)
    {
        lock(gate)
        {
            if(disposed)return;
            active?.Cancel();
            Volatile.Write(ref failure,null);
            if(cache.TryGetValue(key,out var value))
            {
                pending=null;Volatile.Write(ref current,value);return;
            }
            pending=(key,entries);
            if(running)return;
            running=true;
            _=Task.Run(Run);
        }
    }
    private void Run()
    {
        while(true)
        {
            (CalendarPageKey Key,Func<CalendarEntry[]> Entries) job;
            CancellationTokenSource stop;
            lock(gate)
            {
                if(disposed || pending is null){running=false;return;}
                job=pending.Value;pending=null;active=stop=new();
            }
            try
            {
                var result=builder.Build(job.Key,job.Entries(),stop.Token);
                lock(gate)
                {
                    if(disposed || stop.IsCancellationRequested)continue;
                    if(!cache.ContainsKey(job.Key))order.Enqueue(job.Key);
                    cache[job.Key]=result;
                    while(order.Count>6)cache.Remove(order.Dequeue());
                    Volatile.Write(ref current,result);
                }
                changed();
            }
            catch(OperationCanceledException){}
            catch(Exception ex)
            {
                lock(gate)
                {
                    if(disposed || stop.IsCancellationRequested)continue;
                    Volatile.Write(ref failure,new(job.Key,ex.Message));
                }
                failed(ex);changed();
            }
            finally
            {
                lock(gate){if(ReferenceEquals(active,stop))active=null;}
                stop.Dispose();
            }
        }
    }
    public void Dispose()
    {
        lock(gate)
        {
            disposed=true;pending=null;active?.Cancel();cache.Clear();order.Clear();
            Volatile.Write(ref current,null);
            Volatile.Write(ref failure,null);
        }
    }
}
