using System.Reflection;

namespace JNotes.Client.Routing;

/// <summary>
/// The assemblies <c>Routes.razor</c>'s router scans for pages. Registered separately on each side (the browser registers
/// the Client assembly, the server's static SSR registers Web's) so a link from the app to a static page such as
/// <c>/login</c> is unknown to the router and gets a full browser load.
/// </summary>
public sealed record RouteAssemblies(Assembly AppAssembly, IReadOnlyList<Assembly> AdditionalAssemblies);
