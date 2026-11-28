using JNotes.Core.Users;

namespace JNotes.Tests.Users;

public class RecentAuthenticationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Is_fresh_just_after_sign_in()
    {
        Assert.True(RecentAuthentication.IsFresh(Now, Now));
        Assert.True(RecentAuthentication.IsFresh(Now - RecentAuthentication.MaxAge, Now));
    }

    [Fact]
    public void Is_not_fresh_after_MaxAge() =>
        Assert.False(RecentAuthentication.IsFresh(Now - RecentAuthentication.MaxAge - TimeSpan.FromSeconds(1), Now));

    [Fact]
    public void Is_not_fresh_when_unknown() => Assert.False(RecentAuthentication.IsFresh(null, Now));

    [Fact]
    public void Is_not_fresh_when_far_in_the_future() =>
        Assert.False(RecentAuthentication.IsFresh(Now + TimeSpan.FromHours(1), Now));
}
