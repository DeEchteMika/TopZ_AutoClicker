using System.Reflection;

namespace TopZ_AutoClicker.Core;

public static class AppInfo
{
    public static Version Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    /// <summary>"v1.0.0"</summary>
    public static string VersionText => $"v{Version.Major}.{Version.Minor}.{Version.Build}";

    public const string RepositoryUrl = "https://github.com/DeEchteMika/TopZ_AutoClicker";
}
