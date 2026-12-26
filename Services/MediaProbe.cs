using System.Diagnostics;
using System.Text.Json;
using Jellyfin.Plugin.DuplicateFinder.Models;

namespace Jellyfin.Plugin.DuplicateFinder.Services;

public sealed class MediaProbe
{
    public async Task EnrichAsync(MediaFileRecord record, string ffprobePath, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(ffprobePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("-v"); start.ArgumentList.Add("quiet");
        start.ArgumentList.Add("-print_format"); start.ArgumentList.Add("json");
        start.ArgumentList.Add("-show_format"); start.ArgumentList.Add("-show_streams");
        start.ArgumentList.Add(record.FullPath);
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0) return;
            using var json = JsonDocument.Parse(await outputTask);
            var root = json.RootElement;
            if (root.TryGetProperty("format", out var format))
            {
                record.Container = GetString(format, "format_name") ?? record.Container;
                if (double.TryParse(GetString(format, "duration"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var duration)) record.DurationSeconds = (long)duration;
                record.VideoBitrate = GetString(format, "bit_rate");
            }
            if (!root.TryGetProperty("streams", out var streams)) return;
            foreach (var stream in streams.EnumerateArray())
            {
                var type = GetString(stream, "codec_type");
                var codec = GetString(stream, "codec_name");
                var tags = stream.TryGetProperty("tags", out var t) ? t : default;
                var language = GetString(tags, "language");
                var title = GetString(tags, "title");
                if (type == "video" && record.VideoCodec is null)
                {
                    record.VideoCodec = codec;
                    record.Width = GetInt(stream, "width"); record.Height = GetInt(stream, "height");
                    record.DynamicRange = GetString(stream, "color_transfer");
                    var rate = GetString(stream, "avg_frame_rate");
                    if (rate?.Contains('/') == true)
                    {
                        var parts = rate.Split('/');
                        if (double.TryParse(parts[0], out var n) && double.TryParse(parts[1], out var d) && d != 0) record.FrameRate = n / d;
                    }
                }
                else if (type == "audio")
                    record.AudioTracks.Add(new AudioTrackInfo { Language = language, Codec = codec, Channels = GetString(stream, "channels"), ChannelLayout = GetString(stream, "channel_layout"), Title = title });
                else if (type == "subtitle")
                    record.SubtitleTracks.Add(new SubtitleTrackInfo { Language = language, Codec = codec, Title = title });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or JsonException or IOException)
        {
            // ffprobe is optional. File-level scan remains usable if it is missing or the file is unsupported.
        }
    }

    private static string? GetString(JsonElement element, string property) => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) ? value.ToString() : null;
    private static int? GetInt(JsonElement element, string property) => int.TryParse(GetString(element, property), out var value) ? value : null;
}
