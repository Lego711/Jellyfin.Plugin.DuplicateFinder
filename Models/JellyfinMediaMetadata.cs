namespace Jellyfin.Plugin.DuplicateFinder.Models;

/// <summary>Metadata copied from a Jellyfin library item; contains no media content.</summary>
public sealed class JellyfinMediaMetadata
{
    public string FullPath { get; set; } = string.Empty;
    public string? ItemId { get; set; }
    public string? Name { get; set; }
    public string? MediaKind { get; set; }
    public string? ExternalId { get; set; }
    public int? ProductionYear { get; set; }
    public string? SeriesName { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
}
