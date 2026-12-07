using JNotes.Core;
using JNotes.Core.Agents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JNotes.Tests.Agents;

public class McpOptionsTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("false", false)]
    [InlineData("1", false)]
    [InlineData("yes", false)]
    [InlineData("on", false)]
    [InlineData("nonsense", false)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("True", true)]
    [InlineData(" true ", true)]
    public void ParseEnabled_turns_on_only_for_true_in_any_casing(string? value, bool expected)
    {
        Assert.Equal(expected, McpOptions.ParseEnabled(value));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AddJNotesCore_reads_MCP_ENABLED(string? value, bool expectedEnabled)
    {
        var values = new Dictionary<string, string?>();
        if (value is not null)
        {
            values["MCP_ENABLED"] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJNotesCore(configuration);

        using var provider = services.BuildServiceProvider();

        Assert.Equal(expectedEnabled, provider.GetRequiredService<IOptions<McpOptions>>().Value.Enabled);
    }
}
