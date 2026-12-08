using System.Reflection;

namespace JNotes.Contracts;

/// <summary>
/// The product version: the GitHub Release tag in a released image (the Dockerfile's <c>JNOTES_VERSION</c>), otherwise
/// <c>Directory.Build.props</c>' <c>0.0.0-dev</c>.
/// A publish passes the version to every project, so this assembly carries it in the browser as well as on the server.
/// </summary>
public static class AppVersion
{
    private const string Development = "0.0.0-dev";

    public static string Current { get; } =
        Normalize(typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Drops the <c>+&lt;commit&gt;</c> the SDK appends in a git checkout, so the version is the release tag itself.</summary>
    public static string Normalize(string? informationalVersion)
    {
        var version = informationalVersion?.Split('+')[0];
        return string.IsNullOrWhiteSpace(version) ? Development : version;
    }
}
