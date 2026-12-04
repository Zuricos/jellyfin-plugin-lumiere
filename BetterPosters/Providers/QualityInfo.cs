using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Model.Entities;

namespace BetterPosters.Providers;

/// <summary>
/// What a file really is, read from Jellyfin's own scan of it (the same data as "Media Info"):
/// resolution, HDR kind, Dolby Vision, Dolby audio.
/// </summary>
/// <param name="Resolution">"4K", "1440p", "1080p", "720p" or "SD".</param>
/// <param name="Hdr">"HDR10+", "HDR", "HLG" or null (not shown when the file is Dolby Vision).</param>
/// <param name="DolbyVision">Whether the video is Dolby Vision.</param>
/// <param name="DolbyAudio">"ATMOS", "TRUEHD", "DIGITAL+", "DIGITAL" or null (null when the best track is DTS).</param>
public sealed record QualityInfo(string? Resolution, string? Hdr, bool DolbyVision, string? DolbyAudio)
{
    /// <summary>
    /// Gets a short text that changes whenever the badge would look different (used to skip unchanged posters).
    /// </summary>
    public string Key => string.Join('|', Resolution ?? "-", Hdr ?? "-", DolbyVision ? "dv" : "-", DolbyAudio ?? "-") + (ThreeD ? "|3d" : string.Empty) + (Imax ? "|imax" : string.Empty)
        + (Dts is null ? string.Empty : "|" + Dts) + (Channels is null ? string.Empty : "|ch" + Channels) + (Edition is null ? string.Empty : "|ed:" + Edition);

    /// <summary>
    /// Gets the DTS kind when the best audio track is DTS: "DTS:X", "DTS-HD MA" or "DTS".
    /// </summary>
    public string? Dts { get; init; }

    /// <summary>
    /// Gets the best audio track's channels: "7.1", "5.1", "2.0"...
    /// </summary>
    public string? Channels { get; init; }

    /// <summary>
    /// Gets the edition from the file name ("EXTENDED EDITION", "DIRECTOR'S CUT"), or null.
    /// </summary>
    public string? Edition { get; init; }

    /// <summary>
    /// Gets a value indicating whether it's an IMAX version ("IMAX" in the file, folder or version name).
    /// </summary>
    public bool Imax { get; init; }

    /// <summary>
    /// Gets a value indicating whether the file is 3D (Jellyfin's "3D format", from the file name or set by hand).
    /// </summary>
    public bool ThreeD { get; init; }

    /// <summary>
    /// Gets the audio languages (upper-case two-letter codes, in stream order).
    /// </summary>
    public IReadOnlyList<string> Audio { get; init; } = [];

    /// <summary>
    /// Gets the subtitle languages (upper-case two-letter codes, embedded and external).
    /// </summary>
    public IReadOnlyList<string> Subtitles { get; init; } = [];

    /// <summary>
    /// Gets a value indicating whether there is anything to draw.
    /// </summary>
    public bool HasAnything => Resolution is not null || Hdr is not null || DolbyVision || DolbyAudio is not null || ThreeD || Imax || Dts is not null || Channels is not null || Edition is not null;

    /// <summary>
    /// This quality with only the extras the settings have on (channels, edition).
    /// </summary>
    /// <param name="config">The settings.</param>
    /// <returns>The quality to draw.</returns>
    public QualityInfo For(BetterPosters.Configuration.PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return this with
        {
            Channels = config.ChannelsShown() switch
            {
                BetterPosters.Configuration.ChannelsMode.Always => Channels,
                BetterPosters.Configuration.ChannelsMode.OnlyOther when DolbyAudio is null && Dts is null => Channels,
                _ => null
            },
            Edition = config.EnableEdition ? Edition : null
        };
    }

    /// <summary>
    /// Reads the quality from an item's streams (the highest-resolution video stream, every audio stream).
    /// </summary>
    /// <param name="streams">The item's media streams.</param>
    /// <returns>The quality, or null when there is no video stream.</returns>
    public static QualityInfo? FromStreams(IReadOnlyList<MediaStream> streams) => FromStreams(streams, null);

    // rangeOf: tests supply the range type directly (Jellyfin works it out from the stream's colour fields)
    internal static QualityInfo? FromStreams(IReadOnlyList<MediaStream> streams, Func<MediaStream, VideoRangeType>? rangeOf)
    {
        ArgumentNullException.ThrowIfNull(streams);
        rangeOf ??= s => s.VideoRangeType;

        var video = streams
            .Where(s => s.Type == MediaStreamType.Video && !s.IsExternal)
            .OrderByDescending(s => (long)(s.Width ?? 0) * (s.Height ?? 0))
            .FirstOrDefault();
        if (video is null)
        {
            return null;
        }

        var resolution = GetResolution(video.Width ?? 0, video.Height ?? 0);
        var range = rangeOf(video);
        var dolbyVision = IsDolbyVision(range);
        var hdr = dolbyVision ? null : GetHdr(video, range);

        // the best audio track decides the one audio badge: Atmos > DTS:X > DTS-HD MA > TrueHD > DTS > DD+ > DD
        string? audio = null, dts = null;
        MediaStream? best = null;
        var bestRank = 0;
        var audioTracks = streams.Where(s => s.Type == MediaStreamType.Audio).ToList();
        foreach (var a in audioTracks)
        {
            var (rank, dolby, dtsKind) = AudioKind(a);
            if (rank > bestRank)
            {
                (bestRank, audio, dts, best) = (rank, dolby, dtsKind, a);
            }
        }

        best ??= audioTracks.OrderByDescending(a => a.Channels ?? 0).FirstOrDefault();

        return new QualityInfo(resolution, hdr, dolbyVision, audio)
        {
            Dts = dts,
            Channels = ChannelsLabel(best?.Channels),
            Audio = LanguageLine.Of(streams, MediaStreamType.Audio),
            Subtitles = LanguageLine.Of(streams, MediaStreamType.Subtitle)
        };
    }

    /// <summary>
    /// Picks the better of two qualities (higher resolution first, then HDR / Dolby Vision, then Dolby audio).
    /// </summary>
    /// <param name="a">One quality.</param>
    /// <param name="b">The other.</param>
    /// <returns>The better one.</returns>
    public static QualityInfo? Best(QualityInfo? a, QualityInfo? b)
    {
        if (a is null)
        {
            return b;
        }

        if (b is null)
        {
            return a;
        }

        return Score(b) > Score(a) ? b : a;
    }

    /// <summary>
    /// The resolution label for a frame size. Uses either edge, so letterboxed / cropped films still count
    /// (a 3840x1600 film is 4K, a 1920x800 film is 1080p).
    /// </summary>
    /// <param name="width">Frame width.</param>
    /// <param name="height">Frame height.</param>
    /// <returns>The label, or null for an unknown size.</returns>
    public static string? GetResolution(int width, int height)
    {
        if (width >= 3200 || height >= 2000)
        {
            return "4K";
        }

        if (width >= 2200 || height >= 1300)
        {
            return "1440p";
        }

        if (width >= 1800 || height >= 1000)
        {
            return "1080p";
        }

        if (width >= 1200 || height >= 700)
        {
            return "720p";
        }

        return width > 0 || height > 0 ? "SD" : null;
    }

    /// <summary>
    /// "7.1" for 8 channels, "5.1" for 6, "2.0" for 2, "1.0" for 1; null when unknown.
    /// </summary>
    /// <param name="channels">The channel count.</param>
    /// <returns>The label.</returns>
    public static string? ChannelsLabel(int? channels) => channels switch
    {
        null or <= 0 => null,
        1 => "1.0",
        2 => "2.0",
        3 => "2.1",
        > 3 => (channels.Value - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".1"
    };

    // how good an audio track is, and its badge: Dolby ("ATMOS", "TRUEHD", "DIGITAL+", "DIGITAL") or DTS
    private static (int Rank, string? Dolby, string? Dts) AudioKind(MediaStream a)
    {
        var text = string.Join(' ', a.Profile, a.DisplayTitle, a.Title, a.Codec).ToUpperInvariant();
        var codec = (a.Codec ?? string.Empty).ToLowerInvariant();
        if (text.Contains("ATMOS", StringComparison.Ordinal) || text.Contains("JOC", StringComparison.Ordinal))
        {
            return (60, "ATMOS", null);
        }

        if (codec.StartsWith("dts", StringComparison.Ordinal) || text.Contains("DTS", StringComparison.Ordinal))
        {
            // ffmpeg's profiles: "DTS-HD MA + DTS:X", "DTS-HD MA", "DTS-HD HRA", "DTS Express", "DTS"
            if (text.Contains("DTS:X", StringComparison.Ordinal) || text.Contains("DTS-X", StringComparison.Ordinal) || text.Contains("DTSX", StringComparison.Ordinal))
            {
                return (50, null, "DTS:X");
            }

            if (text.Contains("HD MA", StringComparison.Ordinal) || text.Contains("HD-MA", StringComparison.Ordinal) || text.Contains("MASTER AUDIO", StringComparison.Ordinal))
            {
                return (40, null, "DTS-HD MA");
            }

            return (25, null, "DTS");
        }

        return codec switch
        {
            "truehd" or "mlp" => (30, "TRUEHD", null),
            "eac3" => (20, "DIGITAL+", null),
            "ac3" => (10, "DIGITAL", null),
            _ => (0, null, null)
        };
    }

    private static bool IsDolbyVision(VideoRangeType type) => type is VideoRangeType.DOVI
        or VideoRangeType.DOVIWithEL
        or VideoRangeType.DOVIWithELHDR10Plus
        or VideoRangeType.DOVIWithHDR10
        or VideoRangeType.DOVIWithHDR10Plus
        or VideoRangeType.DOVIWithHLG
        or VideoRangeType.DOVIWithSDR;

    private static string? GetHdr(MediaStream video, VideoRangeType range)
    {
        switch (range)
        {
            case VideoRangeType.HDR10Plus:
                return "HDR10+";
            case VideoRangeType.HDR10:
                return "HDR";
            case VideoRangeType.HLG:
                return "HLG";
            case VideoRangeType.SDR:
                return null;
        }

        return video.VideoRange == VideoRange.HDR ? "HDR" : null;
    }

    private static int Score(QualityInfo q)
    {
        var res = q.Resolution switch
        {
            "4K" => 50,
            "1440p" => 40,
            "1080p" => 30,
            "720p" => 20,
            "SD" => 10,
            _ => 0
        };
        var audio = q.DolbyAudio switch
        {
            "ATMOS" => 6,
            "TRUEHD" => 3,
            "DIGITAL+" => 2,
            "DIGITAL" => 1,
            _ => q.Dts switch { "DTS:X" => 5, "DTS-HD MA" => 4, "DTS" => 2, _ => 0 }
        };
        return (res * 100) + ((q.DolbyVision ? 4 : q.Hdr is not null ? 3 : 0) * 10) + audio;
    }
}
