using System.Globalization;

namespace CalendarPlanner;

public enum IslandPart { Time, Date, Weekday, Icon }

[Flags]
public enum IslandFields { None=0, Time=1, Seconds=2, Date=4, Weekday=8, FullWeekday=16, Icon=32 }

public sealed record IslandDisplaySettings
{
    private static readonly IslandPart[] DefaultOrder=[IslandPart.Time,IslandPart.Date,IslandPart.Weekday,IslandPart.Icon];
    private const IslandFields Primary=IslandFields.Time|IslandFields.Date|IslandFields.Weekday|IslandFields.Icon;
    private const IslandFields All=Primary|IslandFields.Seconds|IslandFields.FullWeekday;
    public static IslandDisplaySettings Default=>new(DefaultOrder,IslandFields.Time|IslandFields.Date|IslandFields.Weekday);
    public IReadOnlyList<IslandPart> Order { get; }
    public IslandFields Fields { get; }
    private IslandDisplaySettings(IslandPart[] order,IslandFields fields)
    {Order=Array.AsReadOnly((IslandPart[])order.Clone());Fields=fields;}
    public bool Has(IslandFields field)=>Fields.HasFlag(field);
    public bool Visible(IslandPart part)=>Has(Field(part));
    public static IslandFields Field(IslandPart part)=>part switch
    {IslandPart.Time=>IslandFields.Time,IslandPart.Date=>IslandFields.Date,IslandPart.Weekday=>IslandFields.Weekday,IslandPart.Icon=>IslandFields.Icon,_=>throw new ArgumentOutOfRangeException(nameof(part))};
    public static IslandDisplaySettings Load(string? orderText,string? fieldsText,bool legacyIcon)
    {
        IslandFields fields;
        if(fieldsText is null or "")fields=Default.Fields|(legacyIcon?IslandFields.Icon:IslandFields.None);
        else if(!int.TryParse(fieldsText,NumberStyles.Integer,CultureInfo.InvariantCulture,out int bits) ||
                (bits & ~(int)All)!=0 || ((IslandFields)bits&Primary)==0)
            fields=Default.Fields|(legacyIcon?IslandFields.Icon:IslandFields.None);
        else fields=(IslandFields)bits;
        var parts=orderText?.Split(',',StringSplitOptions.TrimEntries);
        if(parts?.Length!=4 || parts.Any(p=>!Enum.TryParse<IslandPart>(p,out _)))
            return new(DefaultOrder,fields);
        var order=parts.Select(Enum.Parse<IslandPart>).ToArray();
        return order.Distinct().Count()==4 && order.All(Enum.IsDefined)?new(order,fields):new(DefaultOrder,fields);
    }
    public string PersistedOrder=>string.Join(',',Order);
    public string PersistedFields=>((int)Fields).ToString(CultureInfo.InvariantCulture);
    public IslandDisplaySettings Toggle(IslandFields field)
    {
        if(!Enum.IsDefined(field) || field==IslandFields.None || (field & (field-1))!=0 || (field & All)==0)
            throw new ArgumentOutOfRangeException(nameof(field));
        IslandFields next=Fields^field;
        if((next&Primary)==0)throw new ArgumentException("岛上至少保留一项显示内容。");
        return new(Order.ToArray(),next);
    }
    public IslandDisplaySettings Move(IslandPart part,int direction)
    {
        if(!Enum.IsDefined(part) || direction is not (-1 or 1))throw new ArgumentOutOfRangeException(nameof(part));
        int old=Order.ToList().IndexOf(part),newIndex=old+direction;
        if(newIndex<0 || newIndex>=Order.Count)return this;
        var reordered=Order.ToArray();
        (reordered[old],reordered[newIndex])=(reordered[newIndex],reordered[old]);
        return new(reordered,Fields);
    }
    public string Text(IslandPart part,DateTime now)=>part switch
    {
        IslandPart.Time=>now.ToString(Has(IslandFields.Seconds)?"HH:mm:ss":"HH:mm",CultureInfo.InvariantCulture),
        IslandPart.Date=>now.ToString("M月d日",CultureInfo.InvariantCulture),
        IslandPart.Weekday=>(Has(IslandFields.FullWeekday)?"星期":"周")+"日一二三四五六"[(int)now.DayOfWeek],
        IslandPart.Icon=>"[图标]",
        _=>throw new ArgumentOutOfRangeException(nameof(part))
    };
    public string Preview(DateTime now)=>string.Join("  ",Order.Where(Visible).Select(p=>Text(p,now)));
}

// 字体档位与字号偏移：折叠态每个字段、展开态全局各持一份。
// 刻意不引用宿主 TextWeight —— CoreChecks 工程只编译本文件、不带宿主 API，引用会编译失败。
// 绘制处按 WeightIndex 自行映射到宿主 TextWeight（0=Normal,1=SemiBold,2=Bold）。
public enum FontGrade { Normal=0, SemiBold=1, Bold=2 }

public sealed record FontScale(int SizeOffset, FontGrade Grade)
{
    public const int MinOffset=-4, MaxOffset=8;
    public const float FoldBaseSize=14.5f;
    // 折叠态默认 Bold：与宿主原生时钟一致，解决日期/星期偏细的反馈。
    public static readonly FontScale FoldDefault=new(0,FontGrade.Bold);
    // 展开态默认维持原样（常规、无偏移），用户可自行放大。
    public static readonly FontScale DetailDefault=new(0,FontGrade.Normal);
    public int Offset=>Math.Clamp(SizeOffset,MinOffset,MaxOffset);
    public int WeightIndex=>(int)Grade;
    public float FoldSize=>FoldBaseSize+Offset;
    public float Apply(float size)=>Math.Max(6f,size+Offset);
    public FontScale StepSize(int delta)=>new(Math.Clamp(Offset+delta,MinOffset,MaxOffset),Grade);
    public FontScale NextGrade()=>new(Offset,Grade switch{FontGrade.Normal=>FontGrade.SemiBold,FontGrade.SemiBold=>FontGrade.Bold,_=>FontGrade.Normal});
    public string GradeLabel=>Grade switch{FontGrade.Normal=>"常规",FontGrade.SemiBold=>"中等",_=>"粗体"};
    public string Persist=>Offset.ToString(CultureInfo.InvariantCulture)+":"+WeightIndex.ToString(CultureInfo.InvariantCulture);
    public static FontScale Load(string? value,FontScale fallback)
    {
        if(string.IsNullOrEmpty(value))return fallback;
        var parts=value.Split(':');
        if(parts.Length==2 && int.TryParse(parts[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out int o) &&
           int.TryParse(parts[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int g) &&
           o is >=MinOffset and <=MaxOffset && g is >=0 and <=2)
            return new(o,(FontGrade)g);
        return fallback;
    }
}
