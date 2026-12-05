using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CalendarPlanner;

// Uses the audio assemblies shipped by the host. Custom files are copied to
// the plugin's own data directory and never loaded from a temporary drop path.
internal sealed class ReminderAudio(Func<SoundKind,(SoundChoice Choice,string? Path)> getChoice) : IDisposable
{
    private readonly CancellationTokenSource cancellation=new();
    private readonly object gate=new();
    private CancellationTokenSource? current;
    private int playing;
    public static void ValidateFile(string file)
    {
        if(Path.GetExtension(file).ToLowerInvariant() is not (".wav" or ".mp3"))
            throw new ArgumentException("请选择 WAV 或 MP3 音频文件。");
        if(!File.Exists(file))throw new FileNotFoundException("音频文件不存在。",file);
        if(new FileInfo(file).Length is <=0 or >15_000_000)throw new ArgumentException("音频文件必须小于 15 MB。");
        using var reader=OpenReader(file);
        if(reader.TotalTime.TotalSeconds is <=0 or >30)
            throw new ArgumentException("提示音时长须为 0～30 秒。");
        if(reader.WaveFormat.Channels is <1 or >2)
            throw new ArgumentException("请使用单声道或双声道音频。");
    }
    private static WaveStream OpenReader(string file)=>Path.GetExtension(file).Equals(".wav",StringComparison.OrdinalIgnoreCase)
        ? new WaveFileReader(file):new MediaFoundationReader(file);
    public static string Import(string file,string directory,SoundKind kind)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        ValidateFile(file);
        Directory.CreateDirectory(directory);
        string ext=Path.GetExtension(file).ToLowerInvariant();
        string target=Path.Combine(directory,kind.ToString().ToLowerInvariant()+ext);
        string temp=Path.Combine(directory,"upload-"+Guid.NewGuid().ToString("N")+ext);
        try
        {
            File.Copy(file,temp);
            ValidateFile(temp);
            File.Move(temp,target,true);
            return target;
        }
        finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
    }
    public void Play(SoundKind kind)
    {
        if(cancellation.IsCancellationRequested || Interlocked.CompareExchange(ref playing,1,0)!=0)return;
        CancellationTokenSource run;
        lock(gate){current=run=CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);}
        _=Task.Run(() =>
        {
            try
            {
                var(choice,path)=getChoice(kind);
                if(choice!=SoundChoice.Custom || path==null || !File.Exists(path))
                {
                    if(choice==SoundChoice.SystemAlert || choice==SoundChoice.Custom && kind==SoundKind.Alarm)NativeSound.Alert();
                    else NativeSound.Hint();
                    return;
                }
                using var reader=OpenReader(path);
                using var output=new WasapiOut(AudioClientShareMode.Shared,useEventSync:false,latency:120);
                output.Init(reader);
                using var stopped=new ManualResetEventSlim(false);
                EventHandler<StoppedEventArgs> handler=(_,_)=>{try{stopped.Set();}catch(ObjectDisposedException){}};
                output.PlaybackStopped+=handler;
                try
                {
                    output.Play();
                    stopped.Wait(TimeSpan.FromMilliseconds(Math.Min(31_000,reader.TotalTime.TotalMilliseconds+1_500)),run.Token);
                }
                finally
                {
                    output.PlaybackStopped-=handler;
                    try{output.Stop();}catch{}
                }
            }
            catch(OperationCanceledException){}
            catch(Exception){try{NativeSound.Alert();}catch{}}
            finally
            {
                lock(gate){if(ReferenceEquals(current,run))current=null;}
                run.Dispose();Interlocked.Exchange(ref playing,0);
            }
        });
    }
    public void Stop(){lock(gate){try{current?.Cancel();}catch(ObjectDisposedException){}}}
    public void Dispose(){cancellation.Cancel();Stop();}
}
