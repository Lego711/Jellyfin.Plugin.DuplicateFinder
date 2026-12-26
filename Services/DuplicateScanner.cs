using System.Security.Cryptography;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Jellyfin.Plugin.DuplicateFinder.Configuration;
using Jellyfin.Plugin.DuplicateFinder.Database;
using Jellyfin.Plugin.DuplicateFinder.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DuplicateFinder.Services;

public sealed class DuplicateScanner
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".ts", ".m2ts", ".mpg", ".mpeg", ".webm" };
    private readonly MediaProbe _probe;
    private readonly ILogger<DuplicateScanner> _logger;
    private readonly SqliteStateStore _stateStore;
    private readonly string _legacyStatePath;
    private readonly List<ScanSummary> _history = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<DuplicateGroup> _groups = [];
    private ScanSummary? _lastScan;

    private static readonly JsonSerializerOptions StateJsonOptions = new() { PropertyNameCaseInsensitive = true };
    private sealed class PersistedState
    {
        public List<DuplicateGroup> Groups { get; set; } = [];
        public ScanSummary? LastScan { get; set; }
        public List<ScanSummary> History { get; set; } = [];
    }

    public DuplicateScanner(MediaProbe probe, ILogger<DuplicateScanner> logger, IApplicationPaths applicationPaths)
    {
        _probe = probe;
        _logger = logger;
        var stateDirectory = Path.Combine(applicationPaths.DataPath, "DuplicateFinder");
        Directory.CreateDirectory(stateDirectory);
        _stateStore = new SqliteStateStore(Path.Combine(stateDirectory, "duplicatefinder.sqlite3"));
        _legacyStatePath = Path.Combine(stateDirectory, "state.json");
        LoadState();
    }
    public IReadOnlyList<DuplicateGroup> Groups => _groups;
    public ScanSummary? LastScan => _lastScan;
    public IReadOnlyList<ScanSummary> History => _history.AsReadOnly();

    public async Task<ScanSummary> ScanAsync(PluginConfiguration config, CancellationToken ct)
        => await ScanRootsAsync(config, config.ScanPaths, ct);

    public async Task<ScanSummary> ScanRootsAsync(PluginConfiguration config, IEnumerable<string> scanRoots, CancellationToken ct)
        => await ScanRootsAsync(config, scanRoots, null, ct);

    public async Task<ScanSummary> ScanRootsAsync(PluginConfiguration config, IEnumerable<string> scanRoots, IEnumerable<JellyfinMediaMetadata>? libraryMetadata, CancellationToken ct)
    {
        var metadataByPath = (libraryMetadata ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x.FullPath))
            .GroupBy(x => Path.GetFullPath(x.FullPath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        await _gate.WaitAsync(ct);
        var summary = new ScanSummary { StartedUtc = DateTime.UtcNow, Status = "Running" };
        try
        {
            var files = new List<MediaFileRecord>();
            foreach (var root in scanRoots.Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach (var path in EnumerateFilesSafe(root, ct))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(path);
                        var record = new MediaFileRecord { FullPath = info.FullName, FileName = info.Name, NormalizedTitle = FilenameNormalizer.Normalize(info.Name), SizeBytes = info.Length, LastWriteUtc = info.LastWriteTimeUtc, Container = info.Extension.TrimStart('.').ToLowerInvariant(), MediaKind = GuessKind(info.Name) };
                        if (metadataByPath.TryGetValue(info.FullName, out var metadata))
                        {
                            record.JellyfinItemId = metadata.ItemId;
                            record.JellyfinName = metadata.Name;
                            record.ExternalId = metadata.ExternalId;
                            record.ProductionYear = metadata.ProductionYear;
                            record.SeriesName = metadata.SeriesName;
                            record.SeasonNumber = metadata.SeasonNumber;
                            record.EpisodeNumber = metadata.EpisodeNumber;
                            record.MediaKind = metadata.MediaKind ?? record.MediaKind;
                            if (!string.IsNullOrWhiteSpace(metadata.Name)) record.NormalizedTitle = FilenameNormalizer.Normalize(metadata.Name);
                        }
                        await _probe.EnrichAsync(record, config.FfprobePath, ct);
                        if (config.EnableSha256) record.Sha256 = await ComputeHashAsync(path, ct);
                        files.Add(record);
                        summary.BytesScanned += info.Length;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { _logger.LogDebug(ex, "Skipping unreadable media file {Path}", path); }
                }
            }
            _groups = BuildGroups(files, config);
            summary.FilesScanned = files.Count; summary.GroupsFound = _groups.Count; summary.Status = "Completed";
        }
        catch (OperationCanceledException) { summary.Status = "Cancelled"; throw; }
        catch (Exception ex) { summary.Status = "Failed"; summary.Error = ex.Message; _logger.LogError(ex, "Duplicate scan failed"); throw; }
        finally
        {
            summary.FinishedUtc = DateTime.UtcNow;
            _lastScan = summary;
            if (summary.Status == "Completed")
            {
                _history.Insert(0, summary);
                if (_history.Count > 30) _history.RemoveRange(30, _history.Count - 30);
            }
            try { SaveState(); }
            catch (Exception ex) { _logger.LogError(ex, "Could not persist Duplicate Finder state"); }
            _gate.Release();
        }
        return summary;
    }

    private void LoadState()
    {
        try
        {
            var json = _stateStore.Load();
            // One-time backward-compatible import from releases that used state.json.
            if (string.IsNullOrWhiteSpace(json) && File.Exists(_legacyStatePath))
            {
                json = File.ReadAllText(_legacyStatePath);
                if (!string.IsNullOrWhiteSpace(json)) _stateStore.Save(json);
            }
            if (string.IsNullOrWhiteSpace(json)) return;
            var state = JsonSerializer.Deserialize<PersistedState>(json, StateJsonOptions);
            if (state is null) return;
            _groups = state.Groups ?? [];
            _lastScan = state.LastScan;
            _history.Clear();
            _history.AddRange((state.History ?? []).Take(30));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            _logger.LogWarning(ex, "Duplicate Finder state could not be loaded; starting with empty results");
        }
    }

    private void SaveState()
    {
        var state = new PersistedState
        {
            Groups = _groups,
            LastScan = _lastScan,
            History = _history.ToList()
        };
        var json = JsonSerializer.Serialize(state, StateJsonOptions);
        _stateStore.Save(json);
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, CancellationToken ct)
    {
        // Do not follow symbolic links/reparse points: they can escape the configured
        // scan root or create directory cycles.
        var pending = new Stack<string>();
        var rootIsReparsePoint = true;
        try { rootIsReparsePoint = (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        if (rootIsReparsePoint) yield break;
        pending.Push(root);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            string[] dirs = [];
            string[] files = [];
            // Materialize while inside each try block because enumeration is lazy.
            // A failure listing subdirectories must not suppress readable media files.
            try { dirs = Directory.EnumerateDirectories(dir).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            try { files = Directory.EnumerateFiles(dir).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var includeFile = false;
                try
                {
                    includeFile = (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0 &&
                        Extensions.Contains(Path.GetExtension(file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    // Ignore entries that disappear or become inaccessible during traversal.
                }
                if (includeFile) yield return file;
            }

            // Iterative traversal avoids recursive stack growth; linked directories are skipped.
            foreach (var child in dirs)
            {
                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(child);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    // Ignore inaccessible or concurrently removed directories.
                }
            }
        }
    }

    private static List<DuplicateGroup> BuildGroups(List<MediaFileRecord> files, PluginConfiguration config)
    {
        var groups = new List<DuplicateGroup>();
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Provider IDs are the strongest semantic identity, but never mix movies and episodes.
        foreach (var set in files.Where(x => !string.IsNullOrWhiteSpace(x.ExternalId))
                     .GroupBy(x => (x.MediaKind, Id: x.ExternalId!.Trim(), Episode: x.MediaKind.Equals("Episode", StringComparison.OrdinalIgnoreCase) ? $"{x.SeasonNumber?.ToString() ?? "?"}x{x.EpisodeNumber?.ToString() ?? "?"}" : string.Empty))
                     .Where(g => g.Select(x => x.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
        {
            var matches = set.Where(x => claimed.Add(x.FullPath)).ToList();
            if (matches.Count < 2) continue;
            groups.Add(new DuplicateGroup
            {
                DisplayTitle = matches[0].JellyfinName ?? matches[0].NormalizedTitle,
                MatchType = "Externe Medien-ID",
                Confidence = "Certain",
                MatchScorePercent = 100,
                Explanation = "Mehrere Dateien besitzen dieselbe externe Medien-ID (z. B. IMDb/TMDb/TVDb).",
                Files = matches
            });
        }

        // Identical content is definitive, independent of title or container.
        foreach (var set in files.Where(x => !claimed.Contains(x.FullPath) && !string.IsNullOrWhiteSpace(x.Sha256))
                     .GroupBy(x => x.Sha256, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var matches = set.Where(x => claimed.Add(x.FullPath)).ToList();
            groups.Add(new DuplicateGroup { DisplayTitle = matches[0].JellyfinName ?? matches[0].FileName, MatchType = "SHA-256", Confidence = "Certain",
                MatchScorePercent = 100, Explanation = "Alle Dateien besitzen denselben SHA-256-Hash.", Files = matches });
        }

        if (config.UseFilenameMatching)
        {
            var candidates = files.Where(x => !claimed.Contains(x.FullPath) && !string.IsNullOrWhiteSpace(x.NormalizedTitle))
                .Select(x => new { File = x, Episode = EpisodeToken(x.FileName), Initial = char.ToUpperInvariant(x.NormalizedTitle[0]) })
                .GroupBy(x => (x.File.MediaKind, x.Episode, x.Initial,
                    Series: x.File.MediaKind.Equals("Episode", StringComparison.OrdinalIgnoreCase) ? (x.File.SeriesName ?? string.Empty).ToUpperInvariant() : string.Empty,
                    Season: x.File.SeasonNumber, EpisodeNo: x.File.EpisodeNumber));

            foreach (var bucket in candidates)
            {
                var remaining = bucket.Select(x => x.File).ToList();
                while (remaining.Count > 1)
                {
                    var seed = remaining[0];
                    var scored = remaining.Skip(1).Select(x => new { File = x, Score = MatchScore(seed, x) })
                        .Where(x => x.Score >= Math.Clamp(config.MinimumNameSimilarityPercent, 70, 100))
                        .OrderByDescending(x => x.Score).ToList();
                    if (scored.Count == 0) { remaining.RemoveAt(0); continue; }
                    var matches = new List<MediaFileRecord> { seed };
                    matches.AddRange(scored.Select(x => x.File));
                    foreach (var match in matches) { remaining.Remove(match); claimed.Add(match.FullPath); }
                    var score = scored.Min(x => x.Score);
                    var exact = matches.All(x => string.Equals(x.NormalizedTitle, seed.NormalizedTitle, StringComparison.OrdinalIgnoreCase));
                    var sameSize = matches.Select(x => x.SizeBytes).Distinct().Count() == 1;
                    var sizeHint = config.UseFileSizeAsHint
                        ? (sameSize ? " Alle Dateien haben dieselbe Dateigröße." : " Die Dateigrößen unterscheiden sich; möglich sind unterschiedliche Encodes oder Versionen.")
                        : string.Empty;
                    groups.Add(new DuplicateGroup
                    {
                        DisplayTitle = seed.JellyfinName ?? seed.NormalizedTitle,
                        MatchType = exact ? "Dateiname + Medienmerkmale" : "Ähnlicher Titel + Medienmerkmale",
                        Confidence = score >= 95 ? "High" : score >= 85 ? "Review" : "Possible",
                        MatchScorePercent = score,
                        Explanation = $"Übereinstimmungsscore {score} %. Titelähnlichkeit, Laufzeit und technische Merkmale wurden gewichtet; bitte Versionen manuell vergleichen." + sizeHint,
                        Files = matches
                    });
                }
            }
        }
        return groups.OrderByDescending(g => g.TotalSizeBytes).ToList();
    }

    private static int MatchScore(MediaFileRecord left, MediaFileRecord right)
    {
        var title = NameSimilarity(left.NormalizedTitle, right.NormalizedTitle);
        var score = title * 70d;
        if (left.DurationSeconds is > 0 && right.DurationSeconds is > 0)
        {
            var delta = Math.Abs(left.DurationSeconds.Value - right.DurationSeconds.Value);
            score += delta <= 2 ? 20 : delta <= 10 ? 12 : delta <= 30 ? 5 : 0;
        }
        if (left.Width == right.Width && left.Height == right.Height && left.Width.HasValue) score += 5;
        if (!string.IsNullOrWhiteSpace(left.VideoCodec) && string.Equals(left.VideoCodec, right.VideoCodec, StringComparison.OrdinalIgnoreCase)) score += 3;
        if (left.AudioTracks.Count == right.AudioTracks.Count) score += 2;
        return (int)Math.Round(Math.Min(100, score));
    }

    private static double NameSimilarity(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase)) return 1d;
        if (left.Length == 0 || right.Length == 0) return 0d;
        // Normalized Levenshtein similarity; bounded memory is sufficient for filenames.
        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];
        for (var j = 0; j <= right.Length; j++) previous[j] = j;
        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return 1d - (double)previous[right.Length] / Math.Max(left.Length, right.Length);
    }

    private static string GuessKind(string name) => System.Text.RegularExpressions.Regex.IsMatch(name, @"(?i)(s\d{1,2}e\d{1,3}|\d{1,2}x\d{1,3})") ? "Episode" : "MovieOrEpisode";
    private static string EpisodeToken(string name) => System.Text.RegularExpressions.Regex.Match(name, @"(?i)(s\d{1,2}e\d{1,3}|\d{1,2}x\d{1,3})").Value.ToUpperInvariant();
    private static async Task<string> ComputeHashAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, ct); return Convert.ToHexString(hash);
    }
}
