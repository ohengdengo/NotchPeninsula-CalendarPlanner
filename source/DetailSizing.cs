using NotchPeninsula.Plugins;
namespace CalendarPlanner;

internal static class DetailSizing
{
    // Resolve once against the runtime interface. No hard reference to a new
    // member in the old 2.2 host and no reflection in the rendering loop.
    internal static Action? Bind(IPluginHost host)
    {
        var method=typeof(IPluginHost).GetMethod("InvalidateDetailPageSize",Type.EmptyTypes);
        if(method==null)return null;
        try{return method.CreateDelegate<Action>(host);}
        catch(ArgumentException){return null;}
        catch(MemberAccessException){return null;}
    }
}
