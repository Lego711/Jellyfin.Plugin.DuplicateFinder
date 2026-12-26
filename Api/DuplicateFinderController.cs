using System.Net.Mime;
using System.Text;
using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.DuplicateFinder.Models;
using Jellyfin.Plugin.DuplicateFinder.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.DuplicateFinder.Api;

public sealed record SettingsRequest(string[]? ScanPaths, bool EnableSha256, bool UseFilenameMatching, bool UseFileSizeAsHint, int MinimumNameSimilarityPercent, string? FfprobePath);

[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("DuplicateFinder")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class DuplicateFinderController : ControllerBase
{
    private readonly DuplicateScanner _scanner;
    private readonly ILibraryManager _libraryManager;
    public DuplicateFinderController(DuplicateScanner scanner, ILibraryManager libraryManager)
    {
        _scanner = scanner;
        _libraryManager = libraryManager;
    }

    [HttpGet("Settings")]
    public ActionResult Settings()
    {
        var c = Plugin.Instance?.Configuration;
        return c is null ? StatusCode(503) : Ok(new { scanPaths = c.ScanPaths, enableSha256 = c.EnableSha256, useFilenameMatching = c.UseFilenameMatching, useFileSizeAsHint = c.UseFileSizeAsHint, minimumNameSimilarityPercent = c.MinimumNameSimilarityPercent, ffprobePath = c.FfprobePath });
    }

    [HttpPost("Settings")]
    public ActionResult SaveSettings([FromBody] SettingsRequest? request)
    {
        if (request is null) return BadRequest("Ungültige Einstellungen.");
        var plugin = Plugin.Instance;
        if (plugin is null) return StatusCode(503);

        var suppliedPaths = request.ScanPaths ?? [];
        if (suppliedPaths.Length > 30 || suppliedPaths.Any(string.IsNullOrWhiteSpace))
            return BadRequest("Maximal 30 absolute Scan-Verzeichnisse sind erlaubt.");

        string[] paths;
        try
        {
            if (suppliedPaths.Any(path => !Path.IsPathFullyQualified(path)))
                return BadRequest("Alle Scan-Pfade müssen absolut angegeben werden.");
            paths = suppliedPaths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return BadRequest("Mindestens ein Scan-Pfad ist ungültig.");
        }
        if (paths.Any(path => !Directory.Exists(path)))
            return BadRequest("Alle Scan-Pfade müssen auf existierende Verzeichnisse zeigen.");
        var config = plugin.Configuration;
        config.ScanPaths = paths;
        config.EnableSha256 = request.EnableSha256;
        config.UseFilenameMatching = request.UseFilenameMatching;
        config.UseFileSizeAsHint = request.UseFileSizeAsHint;
        config.MinimumNameSimilarityPercent = Math.Clamp(request.MinimumNameSimilarityPercent, 70, 100);
        config.FfprobePath = string.IsNullOrWhiteSpace(request.FfprobePath) ? "ffprobe" : request.FfprobePath.Trim();
        plugin.UpdateConfiguration(config);
        return Ok(new { saved = true });
    }

    [HttpGet("Status")]
    public ActionResult Status() => Ok(new { lastScan = _scanner.LastScan, groups = _scanner.Groups.Count });

    [HttpGet("History")]
    public ActionResult History() => Ok(_scanner.History);

    [HttpGet("Groups")]
    public ActionResult Groups([FromQuery] string? q = null) => Ok(_scanner.Groups.Where(g => string.IsNullOrWhiteSpace(q) || g.DisplayTitle.Contains(q, StringComparison.OrdinalIgnoreCase)));

    [HttpGet("ExportCsv")]
    [Produces("text/csv")]
    public IActionResult ExportCsv()
    {
        static string Csv(string? value)
        {
            var text = value ?? string.Empty;
            // Prevent spreadsheet formula injection while retaining readable values.
            if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        var builder = new StringBuilder();
        builder.AppendLine("Gruppe;Titel;Erkennung;Sicherheit;Dateiname;Pfad;GroesseBytes;Container;VideoCodec;Breite;Hoehe;FPS;LaufzeitSekunden;Dynamikbereich;Audio;Untertitel;SHA256");
        foreach (var group in _scanner.Groups)
        {
            foreach (var file in group.Files)
            {
                var audio = string.Join(" | ", file.AudioTracks.Select(x => string.Join(",", new[] { x.Language, x.Codec, x.ChannelLayout ?? x.Channels, x.Title }.Where(v => !string.IsNullOrWhiteSpace(v)))));
                var subtitles = string.Join(" | ", file.SubtitleTracks.Select(x => string.Join(",", new[] { x.Language, x.Codec, x.Title }.Where(v => !string.IsNullOrWhiteSpace(v)))));
                var fields = new[] { group.Id, group.DisplayTitle, group.MatchType, group.Confidence, file.FileName, file.FullPath,
                    file.SizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), file.Container, file.VideoCodec,
                    file.Width?.ToString(), file.Height?.ToString(), file.FrameRate?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    file.DurationSeconds?.ToString(), file.DynamicRange, audio, subtitles, file.Sha256 };
                builder.AppendLine(string.Join(";", fields.Select(Csv)));
            }
        }
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(builder.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", "jellyfin-duplicate-report.csv");
    }

    [HttpGet("ExportExcel")]
    [Produces("application/vnd.ms-excel")]
    public IActionResult ExportExcel()
    {
        // SpreadsheetML 2003 is an XML workbook format supported by Excel; no external package is required.
        XNamespace ss = "urn:schemas-microsoft-com:office:spreadsheet";
        XNamespace x = "urn:schemas-microsoft-com:office:excel";
        var headers = new[] { "Gruppe", "Titel", "Erkennung", "Trefferwert (%)", "Medientyp", "Dateiname", "Pfad", "Größe (Bytes)", "Container", "VideoCodec", "Breite", "Höhe", "FPS", "Laufzeit (Sekunden)", "Dynamikbereich", "Audio", "Untertitel", "SHA256", "IMDb/TMDb/TVDb", "Jellyfin-Item-ID", "Staffel", "Episode" };
        var rows = new List<XElement> { new XElement(ss + "Row", headers.Select(h => new XElement(ss + "Cell", new XElement(ss + "Data", new XAttribute(ss + "Type", "String"), h)))) };
        foreach (var group in _scanner.Groups)
        foreach (var file in group.Files)
        {
            var audio = string.Join(" | ", file.AudioTracks.Select(a => string.Join(", ", new[] { a.Language, a.Codec, a.ChannelLayout ?? a.Channels, a.Title }.Where(v => !string.IsNullOrWhiteSpace(v)))));
            var subtitles = string.Join(" | ", file.SubtitleTracks.Select(a => string.Join(", ", new[] { a.Language, a.Codec, a.Title }.Where(v => !string.IsNullOrWhiteSpace(v)))));
            object?[] values = { group.Id, group.DisplayTitle, group.MatchType, group.MatchScorePercent, file.MediaKind, file.FileName, file.FullPath, file.SizeBytes, file.Container, file.VideoCodec, file.Width, file.Height, file.FrameRate, file.DurationSeconds, file.DynamicRange, audio, subtitles, file.Sha256, file.ExternalId, file.JellyfinItemId, file.SeasonNumber, file.EpisodeNumber };
            rows.Add(new XElement(ss + "Row", values.Select(value =>
            {
                var numeric = value is byte or short or int or long or float or double or decimal;
                return new XElement(ss + "Cell", new XElement(ss + "Data", new XAttribute(ss + "Type", numeric ? "Number" : "String"), value is null ? string.Empty : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)));
            })));
        }
        var workbook = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ss + "Workbook",
                new XAttribute(XNamespace.Xmlns + "ss", ss), new XAttribute(XNamespace.Xmlns + "x", x),
                new XElement(ss + "Worksheet", new XAttribute(ss + "Name", "Duplikate"), new XElement(ss + "Table", rows))));
        using var stream = new MemoryStream();
        using (var writer = System.Xml.XmlWriter.Create(stream, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(true), Indent = true })) workbook.Save(writer);
        return File(stream.ToArray(), "application/vnd.ms-excel; charset=utf-8", "jellyfin-duplicate-report.xml");
    }

    [HttpPost("ScanLibrary")]
    public async Task<ActionResult> ScanLibrary(CancellationToken ct)
    {
        var plugin = Plugin.Instance;
        if (plugin is null) return StatusCode(503, "Plugin ist nicht initialisiert.");
        try
        {
            // Ask Jellyfin for indexed movies and episodes; scan their containing folders.
            var items = _libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = new[] { BaseItemKind.Movie, BaseItemKind.Episode }
            });
            var metadata = items
                .Where(item => !string.IsNullOrWhiteSpace(item.Path) && !Directory.Exists(item.Path))
                .Select(item => new JellyfinMediaMetadata
                {
                    FullPath = Path.GetFullPath(item.Path!),
                    ItemId = item.Id.ToString("N"),
                    Name = item.Name,
                    MediaKind = item.GetType().Name.Contains("Episode", StringComparison.OrdinalIgnoreCase) ? "Episode" : "Movie",
                    ExternalId = ReadProviderIds(item),
                    ProductionYear = ReadNullableInt(item, "ProductionYear"),
                    SeriesName = ReadNullableString(item, "SeriesName"),
                    SeasonNumber = ReadNullableInt(item, "ParentIndexNumber"),
                    EpisodeNumber = ReadNullableInt(item, "IndexNumber")
                })
                .ToArray();
            var roots = items
                .Where(item => !string.IsNullOrWhiteSpace(item.Path))
                .Select(item => Directory.Exists(item.Path) ? item.Path : Path.GetDirectoryName(item.Path))
                .Where(path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path!))
                .Cast<string>()
                .Concat(plugin.Configuration.ScanPaths)
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path.Length)
                .Aggregate(new List<string>(), (selected, path) =>
                {
                    if (!selected.Any(parent => path.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                        selected.Add(path);
                    return selected;
                })
                .ToArray();
            if (roots.Length == 0) return BadRequest("Jellyfin hat keine lokalen Film- oder Episodenpfade geliefert. Prüfe, ob die Bibliothek lokale Dateien enthält.");
            var result = await _scanner.ScanRootsAsync(plugin.Configuration, roots, metadata, ct);
            return Ok(new { result, libraryItems = items.Count, metadataMatched = metadata.Length, scanRoots = roots.Length });
        }
        catch (OperationCanceledException) { return StatusCode(499, "Scan abgebrochen."); }
        catch (Exception ex) { return Problem(ex.Message); }
    }

    private static int? ReadNullableInt(object instance, string propertyName)
    {
        var value = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance);
        return value is null ? null : Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string? ReadNullableString(object instance, string propertyName)
        => instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance)?.ToString();

    private static string? ReadProviderIds(object instance)
    {
        var value = instance.GetType().GetProperty("ProviderIds", BindingFlags.Instance | BindingFlags.Public)?.GetValue(instance);
        if (value is not IDictionary dictionary) return null;
        var preferred = new[] { "Imdb", "Tmdb", "Tvdb" };
        var ids = new List<string>();
        foreach (var key in preferred)
        {
            foreach (DictionaryEntry entry in dictionary)
            {
                if (entry.Key?.ToString()?.Equals(key, StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrWhiteSpace(entry.Value?.ToString()))
                    ids.Add(key + ":" + entry.Value);
            }
        }
        return ids.Count == 0 ? null : string.Join("|", ids);
    }

    [HttpPost("Scan")]
    public async Task<ActionResult> Scan(CancellationToken ct)
    {
        var plugin = Plugin.Instance;
        if (plugin is null) return StatusCode(503, "Plugin ist nicht initialisiert.");
        if (plugin.Configuration.ScanPaths.Length == 0) return BadRequest("Bitte zuerst mindestens einen Scan-Pfad konfigurieren.");
        try { return Ok(await _scanner.ScanAsync(plugin.Configuration, ct)); }
        catch (OperationCanceledException) { return StatusCode(499, "Scan abgebrochen."); }
        catch (Exception ex) { return Problem(ex.Message); }
    }
}
