namespace JNotes.Tests.TestDoubles;

/// <summary>The real clock plus a movable offset, so backoff windows can be crossed without waiting (file mtimes stay real).</summary>
internal sealed class TestTimeProvider : TimeProvider
{
    private TimeSpan _offset;
    private DateTimeOffset? _frozenAt;

    public override DateTimeOffset GetUtcNow() => (_frozenAt ?? DateTimeOffset.UtcNow) + _offset;

    /// <summary>Stops the clock at <paramref name="at"/> (still moved by <see cref="Advance"/>), so a test can use an exact tick count.</summary>
    public void Freeze(DateTimeOffset at) => _frozenAt = at;

    public void Advance(TimeSpan by) => _offset += by;
}
