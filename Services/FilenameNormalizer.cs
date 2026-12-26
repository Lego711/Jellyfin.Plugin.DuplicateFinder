using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.DuplicateFinder.Services;

public static partial class FilenameNormalizer
{
    private static readonly string[] Noise = ["2160p", "1080p", "720p", "480p", "bluray", "blu-ray", "web-dl", "webdl", "webrip", "hdtv", "hdr", "uhd", "remux", "x264", "x265", "h264", "h265", "hevc", "av1", "proper", "repack", "extended", "german", "english", "multi", "dts", "truehd", " atmos ", "aac", "ac3", "eac3"];

    public static string Normalize(string fileName)
    {
        var value = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        value = Regex.Replace(value, @"\[[^\]]*\]|\([^)]*\)", " ");
        foreach (var token in Noise)
            value = Regex.Replace(value, $@"(?<![a-z0-9]){Regex.Escape(token.Trim())}(?![a-z0-9])", " ", RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"\b(s\d{1,2}e\d{1,3}|\d{1,2}x\d{1,3})\b.*$", " ", RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"[._-]+", " ");
        value = Regex.Replace(value, @"\b(19|20)\d{2}\b", " ");
        value = Regex.Replace(value, @"\b\d{3,4}p\b", " ");
        return Regex.Replace(value, @"\s+", " ").Trim();
    }
}
