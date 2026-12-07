using JNotes.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace JNotes.Core.Agents;

/// <inheritdoc cref="IApiTokenRepository"/>
/// <remarks>Singleton over the singleton <see cref="IDbContextFactory{TContext}"/>.</remarks>
public sealed class PostgresApiTokenRepository : IApiTokenRepository
{
    private readonly IDbContextFactory<JNotesDbContext> _dbContextFactory;

    public PostgresApiTokenRepository(IDbContextFactory<JNotesDbContext> dbContextFactory) =>
        _dbContextFactory = dbContextFactory;

    public async Task<bool> TryAddAsync(ApiToken token, int maxTokensPerUser, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var scopeName = token.Scope.ToString();
        var userKey = token.UserId.ToString();
        // A per-user advisory lock for the length of the transaction, so two concurrent creates can't both read "9 tokens"
        // and both insert. The count and the insert are still one statement.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({userKey}, 0))", cancellationToken);
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ApiTokens" ("Id","UserId","Name","TokenHash","Scope","CreatedAt","LastUsedAt","ExpiresAt")
            SELECT {token.Id}, {token.UserId}, {token.Name}, {token.TokenHash}, {scopeName}, {token.CreatedAt}, {token.LastUsedAt}, {token.ExpiresAt}
            WHERE (SELECT COUNT(*) FROM "ApiTokens" WHERE "UserId" = {token.UserId}) < {maxTokensPerUser}
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return inserted > 0;
    }

    public async Task<IReadOnlyList<ApiToken>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        return await db.ApiTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid tokenId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var deleted = await db.ApiTokens
            .Where(t => t.UserId == userId && t.Id == tokenId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    public async Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        await db.ApiTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<ApiTokenWithUser?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var row = await (from t in db.ApiTokens.AsNoTracking()
                         join u in db.Users.AsNoTracking() on t.UserId equals u.Id
                         where t.TokenHash == tokenHash
                         select new { Token = t, User = u })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : new ApiTokenWithUser(row.Token, row.User);
    }

    public async Task SetLastUsedAsync(Guid tokenId, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        await db.ApiTokens
            .Where(t => t.Id == tokenId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedAt, at), cancellationToken);
    }
}
