using System.Reflection;

namespace JNotes.ApiTests;

/// <summary>
/// The browser assemblies must never pull Core, EF Core, Npgsql or YamlDotNet into the browser: the client is untrusted,
/// and none of those can run there anyway.
/// </summary>
public class ArchitectureTests
{
    private static readonly string[] Forbidden = ["JNotes.Core", "Microsoft.EntityFrameworkCore", "Npgsql", "YamlDotNet", "ModelContextProtocol"];

    [Theory]
    [InlineData(typeof(JNotes.Client.ClientServiceCollectionExtensions))]
    [InlineData(typeof(Note))]
    [InlineData(typeof(MarkdownRenderer))]
    public void Browser_assemblies_do_not_reference_server_only_assemblies(Type anchor) =>
        AssertNoReference(anchor.Assembly, Forbidden);

    /// <summary>The MCP SDK belongs to Web alone (the endpoint and its tools): Core stays free of it too.</summary>
    [Theory]
    [InlineData(typeof(JNotes.Core.Agents.McpOptions))]
    [InlineData(typeof(JNotes.Client.ClientServiceCollectionExtensions))]
    [InlineData(typeof(Note))]
    [InlineData(typeof(MarkdownRenderer))]
    public void Only_the_Web_project_references_the_MCP_SDK(Type anchor) =>
        AssertNoReference(anchor.Assembly, ["ModelContextProtocol"]);

    /// <summary>The UI is our own components (JNotes.Client/Components); neither host takes a component library back.</summary>
    [Theory]
    [InlineData(typeof(JNotes.Client.ClientServiceCollectionExtensions))]
    [InlineData(typeof(Program))]
    public void The_apps_do_not_reference_MudBlazor(Type anchor) => AssertNoReference(anchor.Assembly, ["MudBlazor"]);

    private static void AssertNoReference(Assembly root, string[] forbidden)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { root.GetName().Name! };
        var queue = new Queue<Assembly>([root]);
        var offenders = new List<string>();

        while (queue.Count > 0)
        {
            var assembly = queue.Dequeue();
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                var name = reference.Name!;
                if (!seen.Add(name))
                {
                    continue;
                }

                if (forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal)))
                {
                    offenders.Add($"{assembly.GetName().Name} -> {name}");
                    continue;
                }

                // Follow only our own and Microsoft's libraries; the BCL's closure can't reach the banned ones.
                if (name.StartsWith("System", StringComparison.Ordinal) || name is "netstandard" or "mscorlib")
                {
                    continue;
                }

                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch (FileNotFoundException)
                {
                    // Not loadable here (a platform-specific reference) — nothing to follow.
                }
            }
        }

        Assert.True(offenders.Count == 0, "Forbidden references: " + string.Join(", ", offenders));
    }
}
