using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using BetterPosters.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace BetterPosters;

/// <summary>
/// The main plugin.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// The plugin display name.
    /// </summary>
    public const string PluginName = "Lumière";

    /// <summary>
    /// The name before the rename (still honoured where a library has it ticked as an image fetcher).
    /// </summary>
    public const string OldPluginName = "Better Posters (Local Quality Fix)";

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Instance of the <see cref="IApplicationPaths"/> interface.</param>
    /// <param name="xmlSerializer">Instance of the <see cref="IXmlSerializer"/> interface.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        RemoveOldNameCopies(applicationPaths.PluginsPath);
    }

    /// <inheritdoc />
    public override string Name => PluginName;

    /// <inheritdoc />
    /// FORK CHANGE: new GUID so this installs alongside (not on top of) the
    /// original Better Posters plugin — keeps this a separate, clearly-labeled
    /// install rather than silently replacing the upstream one in place.
    public override Guid Id => Guid.Parse("066ff97a-0628-4d1d-b256-840f1e25f8df");

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <summary>
    /// Copies of this plugin installed under its old name ("Better Posters (Local Quality Fix)") are never
    /// cleaned up by Jellyfin: it only removes older versions with the same name, but switches versions on and
    /// off by ID. Both stay installed and keep swapping each other out on every restart. Marking the old copy
    /// "Deleted" in its meta.json makes Jellyfin remove it on the next start.
    /// </summary>
    /// <param name="pluginsPath">Jellyfin's plugins folder.</param>
    private void RemoveOldNameCopies(string pluginsPath)
    {
        try
        {
            var own = Path.GetFullPath(Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty);
            if (string.IsNullOrEmpty(pluginsPath) || !Directory.Exists(pluginsPath))
            {
                return;
            }

            foreach (var dir in Directory.EnumerateDirectories(pluginsPath))
            {
                try
                {
                    if (string.Equals(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar), own.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var meta = Path.Combine(dir, "meta.json");
                    if (!File.Exists(meta) || JsonNode.Parse(File.ReadAllText(meta)) is not JsonObject json)
                    {
                        continue;
                    }

                    var name = json["name"]?.GetValue<string>();
                    var status = json["status"]?.ToString();
                    if (!Guid.TryParse(json["guid"]?.GetValue<string>(), out var guid) || guid != Id
                        || string.Equals(name, PluginName, StringComparison.Ordinal)
                        || string.Equals(status, "Deleted", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    json["status"] = "Deleted";
                    File.WriteAllText(meta, json.ToJsonString());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
                {
                    // one unreadable folder doesn't stop the rest
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // never stop the plugin from loading over this
        }
    }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.configPage.html", GetType().Namespace)
            }
        ];
    }
}
