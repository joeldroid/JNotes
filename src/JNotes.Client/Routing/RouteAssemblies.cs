using System.Reflection;

namespace JNotes.Client.Routing;

/// <summary>
/// The assemblies <c>Routes.razor</c>'s router scans for pages. Registered separately by each render mode (the browser
/// registers the Client assembly, the Server circuit registers Web's) so a link to a page owned by the other mode is
/// unknown to the router and gets a full browser load into the right host instead of rendering in the wrong one.
/// </summary>
public sealed record RouteAssemblies(Assembly AppAssembly, IReadOnlyList<Assembly> AdditionalAssemblies);
