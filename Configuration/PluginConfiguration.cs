using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DuplicateFinder.Configuration;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public string[] ScanPaths { get; set; } = [];
    public bool ScanMovies { get; set; } = true;
    public bool ScanSeriesEpisodes { get; set; } = true;
    public bool EnableSha256 { get; set; }
    public bool UseFilenameMatching { get; set; } = true;
    public bool UseFileSizeAsHint { get; set; } = true;
    public string FfprobePath { get; set; } = "ffprobe";
    public int MinimumNameSimilarityPercent { get; set; } = 90;
}
