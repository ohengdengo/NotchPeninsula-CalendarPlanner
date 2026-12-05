namespace CalendarPlanner;

internal enum PerformanceFeature { Enabled, BackgroundData, PageCache, AdaptiveRefresh, ReducedMotion }

internal sealed record PerformanceOptions(
    bool Enabled=true, bool BackgroundData=true, bool PageCache=true,
    bool AdaptiveRefresh=true, bool ReducedMotion=true)
{
    internal bool Background => Enabled && BackgroundData;
    internal bool Cache => Enabled && PageCache;
    internal bool Adaptive => Enabled && AdaptiveRefresh;
    internal bool ReduceMotion => Enabled && ReducedMotion;
    internal bool Selected(PerformanceFeature feature) => feature switch
    {
        PerformanceFeature.Enabled=>Enabled,
        PerformanceFeature.BackgroundData=>BackgroundData,
        PerformanceFeature.PageCache=>PageCache,
        PerformanceFeature.AdaptiveRefresh=>AdaptiveRefresh,
        _=>ReducedMotion
    };
    internal PerformanceOptions Toggle(PerformanceFeature feature) => feature switch
    {
        PerformanceFeature.Enabled=>this with {Enabled=!Enabled},
        PerformanceFeature.BackgroundData=>this with {BackgroundData=!BackgroundData},
        PerformanceFeature.PageCache=>this with {PageCache=!PageCache},
        PerformanceFeature.AdaptiveRefresh=>this with {AdaptiveRefresh=!AdaptiveRefresh},
        PerformanceFeature.ReducedMotion=>this with {ReducedMotion=!ReducedMotion},
        _=>throw new ArgumentOutOfRangeException(nameof(feature))
    };
    internal static string Key(PerformanceFeature feature)=>"performance-"+feature.ToString().ToLowerInvariant();
}
