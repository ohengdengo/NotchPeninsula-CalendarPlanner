using System.Globalization;

namespace CalendarPlanner;

// UTF-16 offsets are always snapped to text-element boundaries.
internal sealed class TextEditBuffer
{
    public string Value { get; private set; }
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public int Start => Math.Min(Caret,Anchor);
    public int End => Math.Max(Caret,Anchor);
    public bool HasSelection => Caret!=Anchor;
    public string Selection => Value[Start..End];
    public TextEditBuffer(string value=""){Value=value;Caret=Anchor=value.Length;}
    public void Reset(string value){Value=value;Caret=Anchor=value.Length;}
    private int[] Boundaries => [0,..StringInfo.ParseCombiningCharacters(Value),Value.Length];
    public int Snap(int index)
    {
        index=Math.Clamp(index,0,Value.Length);int result=0;
        foreach(int i in Boundaries){if(i>index)break;result=i;}
        return result;
    }
    public void SetCaret(int index,bool extend=false)
    {Caret=Snap(index);if(!extend)Anchor=Caret;}
    public void Select(int anchor,int caret){Anchor=Snap(anchor);Caret=Snap(caret);}
    public void SelectAll(){Anchor=0;Caret=Value.Length;}
    public void MoveLeft(bool extend=false)
    {
        if(HasSelection && !extend){SetCaret(Start);return;}
        int previous=0;foreach(int i in Boundaries){if(i>=Caret)break;previous=i;}
        SetCaret(previous,extend);
    }
    public void MoveRight(bool extend=false)
    {
        if(HasSelection && !extend){SetCaret(End);return;}
        int next=Value.Length;foreach(int i in Boundaries){if(i>Caret){next=i;break;}}
        SetCaret(next,extend);
    }
    public void Home(bool extend=false)
    {int i=Caret==0?-1:Value.LastIndexOf('\n',Caret-1);SetCaret(i+1,extend);}
    public void EndLine(bool extend=false)
    {int i=Value.IndexOf('\n',Caret);SetCaret(i<0?Value.Length:i,extend);}
    public void ReplaceSelection(string text,int max)
    {
        string next=Value[..Start]+text+Value[End..];
        if(next.Length>max)throw new ArgumentException($"最多 {max} 个字符。");
        int position=Start+text.Length;Value=next;Caret=Anchor=position;
    }
    public void Backspace()
    {if(!HasSelection)MoveLeft(true);if(HasSelection)ReplaceSelection("",int.MaxValue);}
    public void Delete()
    {if(!HasSelection)MoveRight(true);if(HasSelection)ReplaceSelection("",int.MaxValue);}
}
