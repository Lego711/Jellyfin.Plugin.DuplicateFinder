using System.Globalization;
using Jellyfin.Plugin.DuplicateFinder.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.DuplicateFinder;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer) => Instance = this;

    public static Plugin? Instance { get; private set; }
    public override string Name => "Duplicate Finder";
    public override Guid Id => Guid.Parse("d7a4c18e-3c72-4d15-9c2b-8a61e5f04b93");

    public IEnumerable<PluginPageInfo> GetPages()
    {
        var ns = GetType().Namespace;
        yield return new PluginPageInfo
        {
            Name = "DuplicateFinder",
            EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.Web.configPage.html", ns),
            EnableInMainMenu = true,
            MenuSection = "server",
            MenuIcon = "search"
        };
        yield return new PluginPageInfo
        {
            Name = "duplicateFinder.js",
            EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.Configuration.Web.duplicateFinder.js", ns)
        };
    }
}
