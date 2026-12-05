using System.Globalization;
using NotchPeninsula.Plugins;
using SkiaSharp;

namespace CalendarPlanner;

internal sealed class TextEditorView
{
    private SKRect rect;
    private readonly bool multiline;
    private readonly float size;
    private int dragAnchor;
    private bool dragging;
    private int topRow;
    private float horizontalOffset;
    private const float LineHeight=22;
    private List<Row> rows=[];
    private readonly record struct Row(int Start,int End,string Text);
    public TextEditorView(bool multiline=false,float size=15){this.multiline=multiline;this.size=size;}
    public bool Dragging=>dragging;
    private static float Width(SKPaint paint,string text)=>paint.MeasureText(text);
    private void Layout(TextEditBuffer edit,SKPaint paint)
    {
        rows=[];int start=0;string line="";
        for(int i=0;i<edit.Value.Length;)
        {
            string element=StringInfo.GetNextTextElement(edit.Value,i);
            if(element=="\n")
            {rows.Add(new(start,i,line));i+=element.Length;start=i;line="";continue;}
            if(multiline && line.Length>0 && Width(paint,line+element)>rect.Width-10)
            {rows.Add(new(start,i,line));start=i;line="";}
            line+=element;i+=element.Length;
        }
        rows.Add(new(start,edit.Value.Length,line));
        int caretRow=rows.FindLastIndex(r=>edit.Caret>=r.Start);
        int visible=Math.Max(1,(int)((rect.Height-5)/LineHeight));
        if(multiline)topRow=Math.Clamp(topRow,Math.Max(0,caretRow-visible+1),caretRow);
        else
        {
            float x=Width(paint,edit.Value[..edit.Caret]);float available=rect.Width-8;
            if(x<horizontalOffset)horizontalOffset=x;
            if(x-horizontalOffset>available)horizontalOffset=x-available;
            horizontalOffset=Math.Max(0,horizontalOffset);
        }
    }
    public void Draw(HostCanvas ui,SKRect area,TextEditBuffer edit,bool focused=true)
    {
        rect=area;
        using var paint=new SKPaint{IsAntialias=true,Typeface=WidgetKit.Typeface(),TextSize=size};
        Layout(edit,paint);
        var canvas=ui.Raw;
        canvas.Save();canvas.ClipRect(rect);
        int visible=Math.Max(1,(int)((rect.Height-5)/LineHeight));
        for(int j=topRow;j<Math.Min(rows.Count,topRow+visible);j++)
        {
            var row=rows[j];float x=rect.Left+4-(multiline?0:horizontalOffset);
            float y=rect.Top+size+3+(j-topRow)*LineHeight;
            if(edit.HasSelection)
            {
                int a=Math.Clamp(edit.Start,row.Start,row.End),b=Math.Clamp(edit.End,row.Start,row.End);
                if(a<b)
                {
                    float left=x+Width(paint,edit.Value[row.Start..a]);
                    float right=x+Width(paint,edit.Value[row.Start..b]);
                    paint.Color=new SKColor(82,145,226,145);
                    canvas.DrawRect(new SKRect(left,y-size-2,right,y+5),paint);
                }
            }
            paint.Color=new SKColor(237,241,247);canvas.DrawText(row.Text,x,y,paint);
            if(focused && Environment.TickCount64%1000<650 && edit.Caret>=row.Start && edit.Caret<=row.End &&
                (j==rows.Count-1 || edit.Caret<rows[j+1].Start))
            {
                float cx=x+Width(paint,edit.Value[row.Start..edit.Caret]);
                paint.Color=new SKColor(234,242,255);paint.StrokeWidth=1.5f;
                canvas.DrawLine(cx,y-size-2,cx,y+5,paint);
            }
        }
        canvas.Restore();
    }
    private int IndexAt(float x,float y,TextEditBuffer edit)
    {
        if(rows.Count==0)return edit.Caret;
        int rowIndex=Math.Clamp(topRow+(int)Math.Floor((y-rect.Top)/LineHeight),0,rows.Count-1);
        var row=rows[rowIndex];float local=x-rect.Left-4+(multiline?0:horizontalOffset);
        using var paint=new SKPaint{Typeface=WidgetKit.Typeface(),TextSize=size};
        int closest=row.Start;float prior=0;
        for(int i=row.Start;i<row.End;)
        {
            int next=i+StringInfo.GetNextTextElement(edit.Value,i).Length;
            float current=Width(paint,edit.Value[row.Start..next]);
            if(local<(prior+current)/2)return closest;
            closest=next;prior=current;i=next;
        }
        return closest;
    }
    public bool Down(float x,float y,TextEditBuffer edit)
    {
        if(!rect.Contains(x,y))return false;
        edit.SetCaret(IndexAt(x,y,edit));dragAnchor=edit.Caret;dragging=true;return true;
    }
    public void Move(float x,float y,TextEditBuffer edit)
    {if(dragging)edit.Select(dragAnchor,IndexAt(x,y,edit));}
    public void Up(float x,float y,TextEditBuffer edit)
    {if(dragging){Move(x,y,edit);dragging=false;}}
}

internal static class TextEditorKeys
{
    public static void Character(TextEditBuffer edit,char ch,int max,bool multiline)
    {
        if(ch=='\u0001'){edit.SelectAll();return;}
        if(ch=='\u0003'){if(edit.HasSelection)ClipboardText.SetText(edit.Selection);return;}
        if(ch=='\u0018'){if(edit.HasSelection){ClipboardText.SetText(edit.Selection);edit.Delete();}return;}
        if(ch=='\u0016'){Insert(edit,ClipboardText.GetText(),max,multiline);return;}
        if(ch=='\b'){edit.Backspace();return;}
        if(ch=='\r' && multiline){edit.ReplaceSelection("\n",max);return;}
        if(!char.IsControl(ch))edit.ReplaceSelection(ch.ToString(),max);
    }
    public static void Insert(TextEditBuffer edit,string text,int max,bool multiline)
    {
        text=text.Replace("\0","").Replace("\r\n","\n").Replace('\r','\n');
        if(!multiline)text=text.Replace("\n","");
        edit.ReplaceSelection(text,max);
    }
    // Virtual keys are intercepted before TranslateMessage in PlannerUi.
    public static bool Command(TextEditBuffer edit,int key,bool ctrl,bool shift,int max,bool multiline)
    {
        if(ctrl)
        {
            switch(key)
            {
                case 0x41:edit.SelectAll();return true;
                case 0x43:if(edit.HasSelection)ClipboardText.SetText(edit.Selection);return true;
                case 0x58:if(edit.HasSelection){ClipboardText.SetText(edit.Selection);edit.Delete();}return true;
                case 0x56:Insert(edit,ClipboardText.GetText(),max,multiline);return true;
            }
        }
        switch(key)
        {
            case 0x25:edit.MoveLeft(shift);return true;
            case 0x27:edit.MoveRight(shift);return true;
            case 0x24:edit.Home(shift);return true;
            case 0x23:edit.EndLine(shift);return true;
            case 0x2e:edit.Delete();return true;
        }
        return false;
    }
}
