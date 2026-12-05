namespace CalendarPlanner;

[Flags]
public enum StartupFields { None=0, Date=1, Lunar=2, SolarTerm=4, Festival=8, Agenda=16,
    Weather=32, Saying=64, Calendar=31, All=127 }

// The same content is used by the startup island notice and its preview.
public static class CalendarBrief
{
    public static (string Title,string Calendar,string Weather,string Saying) BuildNotice(DateTime date,CalendarEntry[] entries,
        StartupFields fields,string weather,string saying)
    {
        var(title,body)=Build(date,entries,fields);
        return(title,body,fields.HasFlag(StartupFields.Weather)?weather:"",
            fields.HasFlag(StartupFields.Saying)?saying:"");
    }

    public static (string Title, string Body) Build(DateTime date, CalendarEntry[] entries,StartupFields fields=StartupFields.All)
    {
        date=date.Date;
        fields &= StartupFields.All;
        var title=fields.HasFlag(StartupFields.Date)?$"{date:M月d日} 星期{"日一二三四五六"[(int)date.DayOfWeek]}":"日历速览";
        var parts=new List<string>();
        if(fields.HasFlag(StartupFields.Festival))
        {
            var festival=Festivals.FirstUpcoming(date,120);
            if(festival.Name?.Length>0)parts.Add(festival.Date==date?festival.Name:festival.Name+$" {festival.Date:MM-dd}");
        }
        if(fields.HasFlag(StartupFields.Lunar))parts.Add("农历"+Lunar.Text(date));
        if(fields.HasFlag(StartupFields.SolarTerm))
        {
            string term=SolarTerms.On(date);
            if(term.Length==0)term=SolarTerms.Upcoming(CalendarBounds.AddDays(date,1),20);
            if(term.Length>0)parts.Add(term);
        }
        if(fields.HasFlag(StartupFields.Agenda))
        {
            var agenda=CalendarRules.Agenda(entries,date,CalendarBounds.AddDays(date,1).AddTicks(-1));
            parts.Add($"今日{agenda.Length}项日程");
        }
        // The host renders a single body line; title and fields are chosen independently.
        return (title,string.Join(" · ",parts));
    }
}
