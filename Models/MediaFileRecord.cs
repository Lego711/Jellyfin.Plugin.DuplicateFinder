namespace Jellyfin.Plugin.DuplicateFinder.Models;

public sealed class MediaFileRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string NormalizedTitle { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime LastWriteUtc { get; set; }
    public string Container { get; set; } = string.Empty;
    public string? VideoCodec { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? FrameRate { get; set; }
    public long? DurationSeconds { get; set; }
    public string? VideoBitrate { get; set; }
    public string? DynamicRange { get; set; }
    public List<AudioTrackInfo> AudioTracks { get; set; } = [];
    public List<SubtitleTrackInfo> SubtitleTracks { get; set; } = [];
    public string? Sha256 { get; set; }
    public string? ExternalId { get; set; }
    public string? JellyfinItemId { get; set; }
    public string? JellyfinName { get; set; }
    public int? ProductionYear { get; set; }
    public string? SeriesName { get; set; }
    public int? SeasonNumber { get; set; }
    public int? EpisodeNumber { get; set; }
    public string MediaKind { get; set; } = "Unknown";
}

public sealed class AudioTrackInfo
{
    public string? Language { get; set; }
    public string? Codec { get; set; }
    public string? Channels { get; set; }
    public string? ChannelLayout { get; set; }
    public string? Title { get; set; }
}

public sealed class SubtitleTrackInfo
{
    public string? Language { get; set; }
    public string? Codec { get; set; }
    public string? Title { get; set; }
}

public sealed class DuplicateGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayTitle { get; set; } = string.Empty;
    public string MatchType { get; set; } = string.Empty;
    public string Confidence { get; set; } = "Review";
    public string Explanation { get; set; } = string.Empty;
    public int MatchScorePercent { get; set; }
    public List<MediaFileRecord> Files { get; set; } = [];
    public long TotalSizeBytes => Files.Sum(x => x.SizeBytes);
}

public sealed class ScanSummary
{
    public DateTime StartedUtc { get; set; }
    public DateTime FinishedUtc { get; set; }
    public int FilesScanned { get; set; }
    public int GroupsFound { get; set; }
    public long BytesScanned { get; set; }
    public string Status { get; set; } = "Completed";
    public string? Error { get; set; }
}
