namespace BetterPosters;

/// <summary>
/// Why no poster could be made for a title ("no TMDb or IMDb id in Jellyfin's metadata", "btttr.cc has no poster"...).
/// </summary>
public sealed class MissReason
{
    /// <summary>
    /// Gets the reason, or null when none was given.
    /// </summary>
    public string? Why { get; private set; }

    /// <summary>
    /// Sets the reason (the first one given is kept: it's the real cause, later ones follow from it).
    /// </summary>
    /// <param name="why">The reason.</param>
    public void Set(string why) => Why ??= why;

    /// <summary>
    /// Forgets the reason, to replace it with a fuller one.
    /// </summary>
    public void Clear() => Why = null;
}
