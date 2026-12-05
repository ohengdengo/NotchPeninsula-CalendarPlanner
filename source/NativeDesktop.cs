using System.Runtime.InteropServices;

namespace CalendarPlanner;

internal static class ClipboardText
{
    private const uint UnicodeText=13,Moveable=2;
    private static string testValue="";
    internal static string GetText()
    {
        if(!OperatingSystem.IsWindows())return testValue;
        Open();
        try
        {
            var handle=GetClipboardData(UnicodeText);
            if(handle==IntPtr.Zero)return "";
            var pointer=GlobalLock(handle);
            if(pointer==IntPtr.Zero)return "";
            try{return Marshal.PtrToStringUni(pointer)??"";}
            finally{GlobalUnlock(handle);}
        }
        finally{CloseClipboard();}
    }
    internal static void SetText(string value)
    {
        if(!OperatingSystem.IsWindows()){testValue=value;return;}
        var bytes=System.Text.Encoding.Unicode.GetBytes(value+'\0');
        var handle=GlobalAlloc(Moveable,(nuint)bytes.Length);
        if(handle==IntPtr.Zero)throw new InvalidOperationException("剪贴板内存分配失败。");
        try
        {
            var pointer=GlobalLock(handle);
            if(pointer==IntPtr.Zero)throw new InvalidOperationException("剪贴板内存锁定失败。");
            try{Marshal.Copy(bytes,0,pointer,bytes.Length);}finally{GlobalUnlock(handle);}
            Open();
            try
            {
                if(!EmptyClipboard()||SetClipboardData(UnicodeText,handle)==IntPtr.Zero)
                    throw new InvalidOperationException("无法写入剪贴板。");
                handle=IntPtr.Zero; // ownership now belongs to Windows
            }
            finally{CloseClipboard();}
        }
        finally{if(handle!=IntPtr.Zero)GlobalFree(handle);}
    }
    private static void Open()
    {
        for(int i=0;i<5;i++)
        {
            if(OpenClipboard(IntPtr.Zero))return;
            Thread.Sleep(10);
        }
        throw new InvalidOperationException("剪贴板正被其他程序占用。");
    }
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format,IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags,nuint bytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}

internal static class NativeSound
{
    internal static void Alert(){if(OperatingSystem.IsWindows())MessageBeep(0x30);}
    internal static void Hint(){if(OperatingSystem.IsWindows())MessageBeep(0x40);}
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
}
