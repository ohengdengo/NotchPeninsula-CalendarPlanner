using System.Text.Json;
using Msp.Core;

namespace CalendarPlanner;

/// <summary>只在启动通知启用时运行一次的 MSP 消费端；退出即停止节点，不增加常驻查询。</summary>
internal static class StartupMspClient
{
    private const string Peer="notchpeninsula";
    private const string WeatherTool="notchpeninsula_com_zzjjack_weather_startup_notice";
    private const string SayingTool="notchpeninsula_com_zzjjack_onesaying_startup_notice";

    internal static async Task<(string Weather,string Saying)> ReadAsync(CancellationToken stop,bool selectWeather,bool selectSaying)
    {
        // 没装的提供方绝不查询，也不因等待它而延后日历启动通知。
        bool needWeather=false,needSaying=false;
        try
        {
            foreach(var entry in NotchPeninsula.Plugins.PluginManager.Instance.Entries)
            {
                if(entry.State==NotchPeninsula.Plugins.PluginState.Failed)continue;
                var name=Path.GetFileName(entry.DllPath);
                if(selectWeather && (entry.Id=="com.zzjjack.weather" || name.Equals("Weather.dll",StringComparison.OrdinalIgnoreCase)))needWeather=true;
                if(selectSaying && (entry.Id=="com.zzjjack.onesaying" || name.Equals("OneSaying.dll",StringComparison.OrdinalIgnoreCase)))needSaying=true;
            }
        }
        catch { return ("",""); }
        if(!needWeather && !needSaying)return ("","");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var token=timeout.Token;
        var preset=new Preset("LOCAL_SOFTWARE",
            new HashSet<string>{"directory"},new HashSet<string>{"directory"},
            new HashSet<string>{"tcp"},new HashSet<string>{"msp/request-reply"},
            "tcp",new HashSet<string>{"req","rep"},"eager");
        MspNode? node=null;
        string weather="",saying="";
        try
        {
            // 与宿主使用同一个本机发现目录；临时唯一节点避免热重载时同名冲突。
            node=new MspNode("calendar-startup-"+Guid.NewGuid().ToString("N"),preset,"~/.msp/nodes");
            node.Start();
            await node.EnsureConnectedAsync(Peer,token).ConfigureAwait(false);
            while(!token.IsCancellationRequested && ((needWeather && weather.Length==0) || (needSaying && saying.Length==0)))
            {
                var w=!needWeather || weather.Length>0?Task.FromResult((JsonElement?)null):Fetch(node,WeatherTool,token);
                var s=!needSaying || saying.Length>0?Task.FromResult((JsonElement?)null):Fetch(node,SayingTool,token);
                await Task.WhenAll(w,s).ConfigureAwait(false);
                if(w.Result is { } wd)
                {
                    var text=Clean(Property(wd,"text"),12);
                    if(Ready(wd) && text.Length>0)
                    {
                        var city=Clean(Property(wd,"city"),8);
                        weather=(city.Length>0?city+" ":"")+text;
                        if(wd.TryGetProperty("alerts",out var alerts) && alerts.ValueKind==JsonValueKind.Array)
                        {
                            var items=alerts.EnumerateArray().Where(a=>a.ValueKind==JsonValueKind.Object)
                                .Select(a=>new{Title=Clean(Property(a,"title"),28),Level=Clean(Property(a,"level"),16),
                                    Type=Clean(Property(a,"type"),16)})
                                .OrderByDescending(a=>WeatherAppearance.AlertRank(a.Level+" "+a.Title)).ToArray();
                            if(items.Length>0)
                            {
                                var alert=items[0];
                                string label=alert.Title.Length>0?alert.Title:alert.Type.Length>0?alert.Type:"天气预警";
                                if(alert.Level.Length>0 && !label.Contains(alert.Level,StringComparison.OrdinalIgnoreCase))label+=" "+alert.Level;
                                string severity=WeatherAppearance.AlertRank(alert.Level+" "+alert.Title) switch
                                {4=>"红色预警",3=>"橙色预警",2=>"黄色预警",1=>"蓝色预警",_=>"天气预警"};
                                weather=severity+" "+label+(items.Length>1?$" 等{items.Length}条预警":"")+" · "+weather;
                            }
                        }
                    }
                }
                if(s.Result is { } sd && Ready(sd))
                {
                    var text=Clean(Property(sd,"text"),24);
                    if(text.Length>0)
                    {
                        var source=Clean(Property(sd,"source"),8);
                        saying=text+(source.Length>0?" · "+source:"");
                    }
                }
                if((needWeather && weather.Length==0) || (needSaying && saying.Length==0))
                    await Task.Delay(350,token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException) { /* 超时：保留已拿到的部分；卸载时调用方不再发通知 */ }
        catch { /* MSP 未启动、插件未装或网络握手失败：日历自己的通知仍可显示 */ }
        finally { try { node?.Stop(); } catch { } }
        return (weather,saying);
    }

    private static async Task<JsonElement?> Fetch(MspNode node,string tool,CancellationToken token)
    {
        try
        {
            var result=await node.CallAsync(Peer,tool,new {},1.5,token).ConfigureAwait(false);
            return result.IsError?null:result.Structured;
        }
        catch { return null; }
    }
    private static bool Ready(JsonElement value)
        => value.ValueKind==JsonValueKind.Object && value.TryGetProperty("ready",out var p) && p.ValueKind==JsonValueKind.True;
    private static string Property(JsonElement value,string name)
        => value.ValueKind==JsonValueKind.Object && value.TryGetProperty(name,out var p) && p.ValueKind==JsonValueKind.String
            ?p.GetString()??"":"";
    private static string Clean(string text,int limit)
    {
        text=string.Concat(text.Select(c=>char.IsWhiteSpace(c)?' ':c)).Trim();
        return text.Length>limit?text[..limit]+"…":text;
    }
}
