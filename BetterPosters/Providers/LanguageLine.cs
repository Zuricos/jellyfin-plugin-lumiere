using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterPosters.Configuration;
using MediaBrowser.Model.Entities;

namespace BetterPosters.Providers;

/// <summary>
/// The audio and subtitle languages to draw under the quality badges: two-letter codes ("EN", "FR"), and how many
/// more there are that aren't shown ("+2").
/// </summary>
/// <param name="Audio">Audio languages to show.</param>
/// <param name="AudioMore">How many other audio languages there are.</param>
/// <param name="Subtitles">Subtitle languages to show.</param>
/// <param name="SubtitlesMore">How many other subtitle languages there are.</param>
public sealed record LanguageLine(IReadOnlyList<string> Audio, int AudioMore, IReadOnlyList<string> Subtitles, int SubtitlesMore)
{
    // shown when no languages are picked in the settings: the first few, the rest as "+N"
    private const int MaxShown = 3;

    // ISO 639-2 codes (what Jellyfin stores) to two-letter codes, including the "B" spellings (fre, ger, chi...)
    // that .NET's culture data doesn't know
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en", ["fre"] = "fr", ["fra"] = "fr", ["ger"] = "de", ["deu"] = "de", ["spa"] = "es", ["ita"] = "it",
        ["por"] = "pt", ["dut"] = "nl", ["nld"] = "nl", ["rus"] = "ru", ["jpn"] = "ja", ["kor"] = "ko", ["chi"] = "zh",
        ["zho"] = "zh", ["cmn"] = "zh", ["yue"] = "zh", ["ara"] = "ar", ["hin"] = "hi", ["tur"] = "tr", ["pol"] = "pl",
        ["swe"] = "sv", ["nor"] = "no", ["nob"] = "no", ["nno"] = "no", ["dan"] = "da", ["fin"] = "fi", ["cze"] = "cs",
        ["ces"] = "cs", ["slo"] = "sk", ["slk"] = "sk", ["hun"] = "hu", ["rum"] = "ro", ["ron"] = "ro", ["gre"] = "el",
        ["ell"] = "el", ["heb"] = "he", ["tha"] = "th", ["vie"] = "vi", ["ind"] = "id", ["may"] = "ms", ["msa"] = "ms",
        ["ukr"] = "uk", ["bul"] = "bg", ["hrv"] = "hr", ["srp"] = "sr", ["slv"] = "sl", ["est"] = "et", ["lav"] = "lv",
        ["lit"] = "lt", ["ice"] = "is", ["isl"] = "is", ["per"] = "fa", ["fas"] = "fa", ["tam"] = "ta", ["tel"] = "te",
        ["ben"] = "bn", ["urd"] = "ur", ["fil"] = "tl", ["tgl"] = "tl", ["cat"] = "ca", ["baq"] = "eu", ["eus"] = "eu",
        ["glg"] = "gl", ["wel"] = "cy", ["cym"] = "cy", ["gle"] = "ga", ["mal"] = "ml", ["kan"] = "kn", ["mar"] = "mr"
    };

    private static readonly ConcurrentDictionary<string, string?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a value indicating whether there is nothing to draw.
    /// </summary>
    public bool IsEmpty => Audio.Count == 0 && AudioMore == 0 && Subtitles.Count == 0 && SubtitlesMore == 0;

    /// <summary>
    /// Gets a short text that changes whenever the row would look different.
    /// </summary>
    public string Key => string.Join(',', Audio) + "+" + AudioMore + "/" + string.Join(',', Subtitles) + "+" + SubtitlesMore;

    /// <summary>
    /// The row for a title, as the settings ask; null when it's off or there's nothing to show.
    /// </summary>
    /// <param name="quality">The title's quality (with its languages).</param>
    /// <param name="config">The settings.</param>
    /// <returns>The row, or null.</returns>
    public static LanguageLine? For(QualityInfo? quality, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (quality is null || !config.EnableLanguageBadges)
        {
            return null;
        }

        var wanted = (config.BadgeLanguages ?? string.Empty)
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(ToTwoLetter)
            .Where(c => c is not null)
            .Select(c => c!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (audio, audioMore) = Pick(quality.Audio, wanted);
        var (subs, subsMore) = Pick(quality.Subtitles, wanted);
        var line = new LanguageLine(audio, audioMore, subs, subsMore);
        return line.IsEmpty ? null : line;
    }

    /// <summary>
    /// The languages of a list of streams, as upper-case two-letter codes, each once, in stream order.
    /// </summary>
    /// <param name="streams">The streams.</param>
    /// <param name="type">Audio or subtitle.</param>
    /// <returns>The codes.</returns>
    public static IReadOnlyList<string> Of(IEnumerable<MediaStream> streams, MediaStreamType type)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var list = new List<string>();
        foreach (var s in streams.Where(s => s.Type == type))
        {
            var code = ToTwoLetter(s.Language);
            if (code is not null && !list.Contains(code, StringComparer.Ordinal))
            {
                list.Add(code);
            }
        }

        return list;
    }

    /// <summary>
    /// A language code (ISO 639-1 or 639-2) as an upper-case two-letter code; null for unknown / undetermined.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns>The two-letter code, or null.</returns>
    public static string? ToTwoLetter(string? code)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        return Cache.GetOrAdd(code, static c =>
        {
            var main = c.Split('-', '_')[0].ToLowerInvariant();
            if (main is "und" or "zxx" or "mis" or "mul" or "qaa" or "unk")
            {
                return null;
            }

            if (main.Length == 2 && main.All(char.IsAsciiLetterLower))
            {
                return main.ToUpperInvariant();
            }

            if (Known.TryGetValue(main, out var two))
            {
                return two.ToUpperInvariant();
            }

            try
            {
                var culture = CultureInfo.GetCultures(CultureTypes.NeutralCultures)
                    .FirstOrDefault(x => string.Equals(x.ThreeLetterISOLanguageName, main, StringComparison.OrdinalIgnoreCase));
                if (culture is not null && culture.TwoLetterISOLanguageName.Length == 2)
                {
                    return culture.TwoLetterISOLanguageName.ToUpperInvariant();
                }
            }
            catch (Exception ex) when (ex is CultureNotFoundException or ArgumentException)
            {
                // no culture data on this system: fall through
            }

            return main.Length == 3 && main.All(char.IsAsciiLetterLower) ? main.ToUpperInvariant() : null;
        });
    }

    private static (IReadOnlyList<string> Shown, int More) Pick(IReadOnlyList<string> all, HashSet<string> wanted)
    {
        if (wanted.Count == 0)
        {
            return (all.Take(MaxShown).ToList(), Math.Max(0, all.Count - MaxShown));
        }

        var shown = all.Where(wanted.Contains).Take(4).ToList();
        return (shown, all.Count - shown.Count);
    }
}
