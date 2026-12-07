using System.Threading.RateLimiting;
using JNotes.Core.Users;
using Microsoft.Extensions.Options;

namespace JNotes.Web.Mcp;

/// <summary>The per-token request budget of <c>/mcp</c>. The defaults are the product's numbers; a test host overrides them.</summary>
public sealed class McpRateLimitOptions
{
    /// <summary>Requests a token may make in a burst (the bucket's size).</summary>
    public int Burst { get; set; } = 60;

    /// <summary>How much of the bucket comes back every <see cref="RefillPeriod"/>: 60 a minute, sustained.</summary>
    public int RefillPerPeriod { get; set; } = 1;

    public TimeSpan RefillPeriod { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Write tool calls a token may make in a burst: a second, smaller bucket (the read budget above applies to them too).</summary>
    public int WriteBurst { get; set; } = 10;

    /// <summary>How much of the write bucket comes back every <see cref="WriteRefillPeriod"/>: 10 a minute, sustained.</summary>
    public int WriteRefillPerPeriod { get; set; } = 1;

    public TimeSpan WriteRefillPeriod { get; set; } = TimeSpan.FromSeconds(6);
}

/// <summary>
/// A token bucket per access token (60 requests per minute: a burst of 60, one back every second). <b>Only a request that
/// already authenticated as a token reaches it</b> (see <see cref="McpRateLimitMiddleware"/>), so an unauthenticated flood is
/// answered 401 before any partition exists and can't grow this state; the number of partitions is bounded by the tokens that
/// exist (<c>ApiTokenRules.MaxTokensPerUser</c> each), and the framework drops a partition once its bucket is full and idle.
/// This is the first rate limit in the app: a leaked token reads everything its owner can.
/// </summary>
internal class McpRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _limiter;

    public McpRateLimiter(IOptions<McpRateLimitOptions> options)
        : this(options.Value.Burst, options.Value.RefillPerPeriod, options.Value.RefillPeriod)
    {
    }

    protected McpRateLimiter(int burst, int refillPerPeriod, TimeSpan refillPeriod)
    {
        _limiter = PartitionedRateLimiter.Create<Guid, Guid>(tokenId =>
            RateLimitPartition.GetTokenBucketLimiter(tokenId, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = burst,
                TokensPerPeriod = refillPerPeriod,
                ReplenishmentPeriod = refillPeriod,
                AutoReplenishment = true,
                QueueLimit = 0,
            }));
    }

    /// <summary>Takes one request from <paramref name="tokenId"/>'s bucket; when it is empty, how long until one is back.</summary>
    public bool TryAcquire(Guid tokenId, out TimeSpan retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(tokenId);
        retryAfter = TimeSpan.Zero;
        if (lease.IsAcquired)
        {
            return true;
        }

        if (!lease.TryGetMetadata(MetadataName.RetryAfter, out retryAfter))
        {
            retryAfter = TimeSpan.FromSeconds(1);
        }

        return false;
    }

    public void Dispose() => _limiter.Dispose();
}

/// <summary>
/// The tighter per-token bucket for write tool calls (a burst of 10, one back every 6 seconds: 10 a minute sustained). It is
/// consulted by <see cref="NoteWriteTools"/> themselves, after the scope check, not by the middleware: the middleware would have
/// to read the JSON-RPC body to know which tool a request calls (and the body could be a batch of several calls, or a request
/// that isn't a tool call at all), while a write tool is by definition one write, however it was wrapped. A refusal is a
/// deliberate <c>isError</c> result with the delay, and every request still passes the read bucket first.
/// </summary>
internal sealed class McpWriteRateLimiter(IOptions<McpRateLimitOptions> options)
    : McpRateLimiter(options.Value.WriteBurst, options.Value.WriteRefillPerPeriod, options.Value.WriteRefillPeriod);

/// <summary>
/// Applies <see cref="McpRateLimiter"/> to <c>/mcp</c>. It must run <b>after</b> <c>UseAuthorization</c>: only there does
/// <c>HttpContext.User</c> hold the bearer principal (before it, it is just the default cookie scheme's), and a request that
/// failed to authenticate was already answered 401 and never gets here, so the token id claim is always present for a request
/// that did. A request without one is passed on untouched (the endpoint's own authorization decides) and creates no partition.
/// </summary>
internal sealed class McpRateLimitMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, McpRateLimiter limiter)
    {
        if (context.Request.Path.StartsWithSegments("/mcp")
            && Guid.TryParse(context.User.FindFirst(JNotesClaimTypes.TokenId)?.Value, out var tokenId)
            && !limiter.TryAcquire(tokenId, out var retryAfter))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            context.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                detail: "Too many requests for this access token. Slow down and retry after the delay in the Retry-After header.")
                .ExecuteAsync(context);
            return;
        }

        await next(context);
    }
}
