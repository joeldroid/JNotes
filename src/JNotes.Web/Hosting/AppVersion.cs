using System.Reflection;

namespace JNotes.Web.Hosting;

/// <summary>
/// The product version: the GitHub Release tag in a released image (the Dockerfile's <c>JNOTES_VERSION</c>), otherwise
/// <c>Directory.Build.props</c>' <c>0.0.0-dev</c>.
/// </summary>
internal static class AppVersion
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
