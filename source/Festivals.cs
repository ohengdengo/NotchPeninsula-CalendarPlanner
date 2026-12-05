namespace CalendarPlanner;

// Common nationwide dates and traditional lunar festivals. These are observances,
// not a prediction of the annually announced holiday/working-day schedule.
public static class Festivals
{
    private static readonly IReadOnlyDictionary<int,string> Solar=new Dictionary<int,string>
    {
        [101]="元旦",[207]="二七纪念日",[214]="情人节",[308]="妇女节",[312]="植树节",
        [315]="消费者权益日",[401]="愚人节",[422]="世界地球日",[424]="中国航天日",
        [501]="劳动节",[502]="劳动节",[504]="青年节",[512]="护士节",[530]="五卅纪念日",
        [601]="儿童节",[605]="世界环境日",[701]="建党纪念日",[707]="七七抗战纪念日",
        [801]="建军节",[815]="日本投降纪念日",[903]="抗战胜利纪念日",[910]="教师节",
        [918]="九一八纪念日",[930]="烈士纪念日",[1001]="国庆节",[1002]="国庆节",[1003]="国庆节",
        [1108]="记者节",[1109]="全国消防日",[1204]="国家宪法日",[1213]="国家公祭日",
        [1225]="圣诞节"
    };
    private static readonly IReadOnlyDictionary<int,string> LunarDates=new Dictionary<int,string>
    {
        [101]="春节",[115]="元宵节",[202]="龙抬头",[303]="上巳节",[505]="端午节",
        [707]="七夕节",[715]="中元节",[815]="中秋节",[909]="重阳节",
        [1001]="寒衣节",[1015]="下元节",[1208]="腊八节",[1223]="北方小年",[1224]="南方小年"
    };
    public static string On(DateTime date)
    {
        var names=new List<string>();
        if(Solar.TryGetValue(date.Month*100+date.Day,out var solar))names.Add(solar);
        var term=SolarTerms.On(date);
        if(term=="清明")names.Add("清明节");
        if(term=="秋分")names.Add("中国农民丰收节");
        if(term=="冬至")names.Add("冬至节");
        var lunar=Lunar.Parts(date);
        if(!lunar.Leap && LunarDates.TryGetValue(lunar.Month*100+lunar.Day,out var traditional))names.Add(traditional);
        if(date<DateTime.MaxValue.Date)
        {
            var next=Lunar.Parts(date.AddDays(1));
            if(!next.Leap && next.Month==1 && next.Day==1)names.Add("除夕");
        }
        return string.Join(" · ",names);
    }
    public static (DateTime Date,string Name)[] Upcoming(DateTime start,int days=366)
    {
        return Enumerable.Range(0,days).Select(i=>CalendarBounds.AddDays(start,i)).Distinct()
            .Select(date=>(Date:date,Name:On(date))).Where(x=>x.Name.Length>0).ToArray();
    }
    public static (DateTime Date,string Name) FirstUpcoming(DateTime start,int days=120)
    {
        for(int i=0;i<days;i++)
        {
            var date=CalendarBounds.AddDays(start,i);
            string name=On(date);
            if(name.Length>0)return(date,name);
            if(date==DateTime.MaxValue.Date)break;
        }
        return default;
    }
}
