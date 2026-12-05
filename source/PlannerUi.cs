using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using NotchPeninsula.Plugins;

namespace CalendarPlanner;

// A native message loop only; no Form, WPF Window, dialog or native child control is created.
// Every visible window is created and owned by IPluginHost.CreateWindow.
internal sealed class PlannerUi : IDisposable
{
    private readonly CalendarPlugin plugin;
    private readonly IPluginHost host;
    private readonly ConcurrentQueue<Action> jobs=new();
    private readonly Thread thread;
    private PlannerWindow? manager;
    private ProductivityWindow? toolsWindow;
    private CueTimeWindow? cueTimeWindow;
    private CueContentWindow? cueContentWindow;
    private SoundImportWindow? soundImportWindow;
    private readonly List<HostSurface> reminders=[];
    private int disposed;
    private int uiThreadId;
    private const uint JobMessage=0x8001;
    public PlannerUi(CalendarPlugin plugin,IPluginHost host)
    {
        this.plugin=plugin;this.host=host;
        thread=new Thread(Run){IsBackground=true,Name="CalendarPlanner host windows"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
    }
    private void Post(Action job)
    {
        if(Volatile.Read(ref disposed)!=0)return;
        jobs.Enqueue(job);
        int id=Volatile.Read(ref uiThreadId);
        if(id!=0)PostThreadMessage((uint)id,JobMessage,0,0);
    }
    public void Open(DateTime date,string? id,bool? important)=>Post(()=>
    {
        manager?.Dispose();manager=new(host,plugin,date,id,important);
    });
    public void OpenTools(int tab,string? id=null)=>Post(()=>{toolsWindow?.Dispose();toolsWindow=new(host,plugin,tab,id);});
    public void OpenCueTime(DailyCueKind kind)=>Post(()=>{cueTimeWindow?.Dispose();cueTimeWindow=new(host,plugin,kind);});
    public void OpenCueContent(DailyCueKind kind)=>Post(()=>{cueContentWindow?.Dispose();cueContentWindow=new(host,plugin,kind);});
    public void OpenSoundImport(SoundKind kind)=>Post(()=>{soundImportWindow?.Dispose();soundImportWindow=new(host,plugin,kind);});
    public void ToolReminder(string title,string body,string? alarmId,int ringDurationMinutes=1)
        =>Deliver(()=>new ToolRingingWindow(host,title,body,()=>OpenTools(alarmId==null?1:2,alarmId),
            ()=>plugin.PlaySound(SoundKind.Alarm),plugin.StopSound,ringDurationMinutes));
    public void Sound()=>plugin.PlaySound(SoundKind.Schedule);
    public void Reminder(string title,string body,string id)
        =>Deliver(()=>{plugin.PlaySound(SoundKind.Schedule);return new HostNotice(host,title,body,()=>Open(DateTime.Today,id,null));});
    private void Deliver(Func<HostSurface> create)
    {
        var completion=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int claimed=0;
        if(Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(PlannerUi));
        Post(()=>
        {
            if(Interlocked.CompareExchange(ref claimed,1,0)!=0)return;
            try
            {
                if(reminders.Count>=3){reminders[0].Dispose();reminders.RemoveAt(0);}
                reminders.Add(create());completion.SetResult();
            }
            catch(Exception ex){completion.SetException(ex);}
        });
        if(!completion.Task.Wait(TimeSpan.FromSeconds(5)))
        {if(Interlocked.CompareExchange(ref claimed,2,0)==0)throw new TimeoutException("宿主窗口暂未响应，将稍后重试。");}
        completion.Task.GetAwaiter().GetResult();
    }
    private void Run()
    {
        // PluginWindow is a Win32 HWND, not a WinForms Control. WinForms' pump
        // calls IsDialogMessage on unknown HWNDs before TranslateMessage; the
        // resulting WM_CHAR can be swallowed. Pump the host HWND directly.
        int ole=OleInitialize(IntPtr.Zero);
        if(ole<0){plugin.ReportError("窗口初始化失败："+ole);return;}
        nuint timerId=0;
        try
        {
            timerId=SetTimer(IntPtr.Zero,0,1000,IntPtr.Zero);
            if(timerId==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            // Ensure a message queue exists before another thread posts jobs.
            PeekMessage(out _,IntPtr.Zero,0,0,0);
            Volatile.Write(ref uiThreadId,(int)GetCurrentThreadId());
            uint interval=1000;
            while(true)
            {
                int result=GetMessage(out var message,IntPtr.Zero,0,0);
                if(result<0)throw new Win32Exception(Marshal.GetLastWin32Error());
                if(result==0)break;
                if(message.Hwnd==IntPtr.Zero && (message.Message==JobMessage || message.Message==0x0113))
                {
                    if(message.Message==0x0113 && message.WParam!=timerId)continue;
                    if(Volatile.Read(ref disposed)!=0)break;
                    try
                    {
                        while(jobs.TryDequeue(out var job))
                        {try{job();}catch(Exception ex){plugin.ReportError("宿主窗口操作失败："+ex.Message);}}
                        manager?.Tick();toolsWindow?.Tick();cueTimeWindow?.Tick();cueContentWindow?.Tick();soundImportWindow?.Tick();
                        foreach(var reminder in reminders)reminder.Tick();reminders.RemoveAll(r=>r.Closed);
                        bool active=manager is {Closed:false} || toolsWindow is {Closed:false} ||
                            cueTimeWindow is {Closed:false} || cueContentWindow is {Closed:false} ||
                            soundImportWindow is {Closed:false} || reminders.Count>0;
                        uint desired=active?500u:1000u;
                        if(interval!=desired)
                        {
                            KillTimer(IntPtr.Zero,timerId);
                            timerId=SetTimer(IntPtr.Zero,0,desired,IntPtr.Zero);
                            if(timerId==0)throw new Win32Exception(Marshal.GetLastWin32Error());
                            interval=desired;
                        }
                    }
                    catch(Exception ex){plugin.ReportError("宿主窗口刷新失败："+ex.Message);}
                    continue;
                }
                if(message.Message==0x0100 && HostSurface.DispatchNativeKey(message.Hwnd,(int)message.WParam,
                    (GetKeyState(0x11)&0x8000)!=0,(GetKeyState(0x10)&0x8000)!=0))continue;
                TranslateMessage(in message);
                DispatchMessage(in message);
            }
        }
        catch(Exception ex){plugin.ReportError("宿主窗口消息循环失败："+ex.Message);}
        finally
        {
            Volatile.Write(ref uiThreadId,0);
            if(timerId!=0)KillTimer(IntPtr.Zero,timerId);
            manager?.Dispose();toolsWindow?.Dispose();cueTimeWindow?.Dispose();cueContentWindow?.Dispose();soundImportWindow?.Dispose();
            foreach(var r in reminders)r.Dispose();while(jobs.TryDequeue(out _)){}
            OleUninitialize();
        }
    }
    public void Dispose()
    {
        Interlocked.Exchange(ref disposed,1);
        int id=Volatile.Read(ref uiThreadId);
        if(id!=0)PostThreadMessage((uint)id,JobMessage,0,0);
        if(Thread.CurrentThread!=thread)thread.Join(2000);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public NativePoint Point;
        public uint Private;
    }
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("user32.dll",SetLastError=true)] private static extern nuint SetTimer(IntPtr hwnd,nuint id,uint elapsed,IntPtr callback);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",EntryPoint="PostThreadMessageW",SetLastError=true)] private static extern bool PostThreadMessage(uint threadId,uint message,nuint wParam,nint lParam);
    [DllImport("user32.dll",EntryPoint="PeekMessageW")] private static extern bool PeekMessage(out NativeMessage message,IntPtr hwnd,uint min,uint max,uint remove);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hwnd,nuint id);
    [DllImport("user32.dll",EntryPoint="GetMessageW",SetLastError=true)] private static extern int GetMessage(out NativeMessage message,IntPtr hwnd,uint min,uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(in NativeMessage message);
    [DllImport("user32.dll")] private static extern short GetKeyState(int key);
    [DllImport("user32.dll",EntryPoint="DispatchMessageW")] private static extern nint DispatchMessage(in NativeMessage message);
}
