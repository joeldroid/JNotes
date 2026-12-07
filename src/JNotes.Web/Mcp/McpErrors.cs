using System.Text.Json;
using System.Text.Json.Serialization;
using JNotes.Core.Serialization;
using ModelContextProtocol.Protocol;

namespace JNotes.Web.Mcp;

/// <summary>An expected failure a tool reports to the agent as an <c>isError</c> result with this exact (fixed, user-facing) text.</summary>
internal sealed class McpToolException(string message) : Exception(message);

/// <summary>
/// Shapes what a tool answers. Tools return a <see cref="CallToolResult"/> and never let an exception reach the SDK: it logs
/// every exception a tool throws at Error (<see cref="ModelContextProtocol.McpException"/> included) and prefixes the message, so an
/// expected condition (a note that isn't there, a bad argument) would otherwise be an Error log line. The messages here are
/// fixed text written for the agent; no exception message is ever forwarded or logged, because Core's messages can carry note
/// ids and a corrupted note's parser message can carry its content.
/// </summary>
internal static class McpErrors
{
    /// <summary>One answer for an unparseable id, an id that doesn't exist and an id the caller may not see, so ids don't leak.</summary>
    public const string NoteNotFoundMessage = "Note not found. It may not exist, or you may not have access to it.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static McpToolException NoteNotFound() => new(NoteNotFoundMessage);

    public static McpToolException InvalidArgument(string message) => new(message);

    /// <summary>A successful result: the value as camelCase JSON text, and the same JSON as structured content.</summary>
    public static CallToolResult Ok<T>(T value) => new()
    {
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(value, Json) }],
        StructuredContent = JsonSerializer.SerializeToElement(value, Json),
    };

    public static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }],
    };

    /// <summary>
    /// Runs <paramref name="body"/> and answers with its value, or with a deliberate tool error for what a read tool can hit.
    /// Anything unexpected is logged at Error with its type and the token and user ids only (never the exception object: its
    /// message may carry content) and answered generically.
    /// </summary>
    public static async Task<CallToolResult> RunAsync<T>(string tool, McpCaller caller, ILogger logger, Func<Task<T>> body)
    {
        try
        {
            return Ok(await body());
        }
        catch (McpToolException ex)
        {
            return Error(ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw; // the client went away
        }
        catch (Exception ex) when (ex is NoteNotFoundException or NoteAccessDeniedException)
        {
            return Error(NoteNotFoundMessage);
        }
        catch (NoteParseException)
        {
            return Error("This note could not be read because its file is damaged. Open it in the JNotes app.");
        }
        catch (Exception ex)
        {
            logger.LogError(
                "MCP tool {Tool} failed with {ExceptionType} for token {TokenId} (user {UserId}).",
                tool, ex.GetType().FullName, TryId(() => caller.TokenId), TryId(() => caller.UserId));
            return Error("The tool failed unexpectedly. Try again later.");
        }
    }

    private static Guid? TryId(Func<Guid> read)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
