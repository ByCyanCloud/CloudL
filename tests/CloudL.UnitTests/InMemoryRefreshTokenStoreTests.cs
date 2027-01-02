using CloudL.AspNetCore.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CloudL.UnitTests;

public class InMemoryRefreshTokenStoreTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task Consume_ShouldBeOneTimeAndKeepUserIndexConsistent()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        await store.StoreAsync("token-a", UserA, clock.GetUtcNow().AddMinutes(5));

        Assert.Equal(1, store.TrackedTokenCount);
        Assert.Equal(1, store.TrackedUserCount);
        Assert.Equal(UserA, await store.ConsumeAsync("token-a"));

        Assert.Null(await store.ConsumeAsync("token-a"));
        Assert.Equal(0, store.TrackedTokenCount);
        Assert.Equal(0, store.TrackedUserCount);
    }

    [Fact]
    public async Task Consume_ExpiredToken_ShouldReturnNullAndRemoveIndexes()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        await store.StoreAsync("expired", UserA, clock.GetUtcNow().AddMinutes(1));

        clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Null(await store.ConsumeAsync("expired"));
        Assert.Equal(0, store.TrackedTokenCount);
        Assert.Equal(0, store.TrackedUserCount);
    }

    [Fact]
    public async Task RevokeAllForUser_ShouldOnlyRemoveTargetUsersTokens()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        var expiresAt = clock.GetUtcNow().AddHours(1);
        await store.StoreAsync("a1", UserA, expiresAt);
        await store.StoreAsync("a2", UserA, expiresAt);
        await store.StoreAsync("b1", UserB, expiresAt);

        await store.RevokeAsync("a1");
        await store.RevokeAllForUserAsync(UserA);

        Assert.Null(await store.ConsumeAsync("a1"));
        Assert.Null(await store.ConsumeAsync("a2"));
        Assert.Equal(UserB, await store.ConsumeAsync("b1"));
        Assert.Equal(0, store.TrackedTokenCount);
        Assert.Equal(0, store.TrackedUserCount);
    }

    [Fact]
    public async Task Store_ShouldSweepExpiredTokensAtMostOncePerSweepInterval()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        var startedAt = clock.GetUtcNow();
        await store.StoreAsync("expired", UserA, startedAt.AddSeconds(10));

        // 到期但尚未到下一次清理窗口：Store 不应每次都全量扫描。
        clock.Advance(TimeSpan.FromSeconds(11));
        await store.StoreAsync("live-1", UserA, startedAt.AddHours(1));
        Assert.Equal(2, store.TrackedTokenCount);

        clock.Advance(TimeSpan.FromSeconds(20));
        await store.StoreAsync("live-2", UserA, startedAt.AddHours(2));
        Assert.Equal(2, store.TrackedTokenCount);

        Assert.Null(await store.ConsumeAsync("expired"));
        Assert.Equal(UserA, await store.ConsumeAsync("live-1"));
        Assert.Equal(UserA, await store.ConsumeAsync("live-2"));
        Assert.Equal(0, store.TrackedTokenCount);
    }

    [Fact]
    public async Task Consume_ConcurrentCalls_ShouldSucceedOnlyOnce()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        await store.StoreAsync("race", UserA, clock.GetUtcNow().AddMinutes(5));

        var attempts = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => Task.Run(() => store.ConsumeAsync("race"))));

        Assert.Equal(1, attempts.Count(userId => userId == UserA));
        Assert.Equal(31, attempts.Count(userId => userId is null));
        Assert.Equal(0, store.TrackedTokenCount);
        Assert.Equal(0, store.TrackedUserCount);
    }

    [Fact]
    public async Task RevokeAll_AfterConcurrentLastRemovalAndWrite_ShouldFindNewToken()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        var expiry = clock.GetUtcNow().AddHours(1);
        for (var i = 0; i < 1000; i++)
        {
            await store.StoreAsync("old", UserA, expiry);
            await Task.WhenAll(
                Task.Run(() => store.RevokeAsync("old")),
                Task.Run(() => store.StoreAsync("new", UserA, expiry)));

            await store.RevokeAllForUserAsync(UserA);
            Assert.Null(await store.ConsumeAsync("new"));
            Assert.Equal(0, store.TrackedUserCount);
        }
    }

    [Fact]
    public async Task ReassignToken_ConcurrentWithOldOwnerRevocation_ShouldKeepNewOwner()
    {
        var clock = new MutableTimeProvider();
        var store = CreateStore(clock);
        var expiry = clock.GetUtcNow().AddHours(1);
        for (var i = 0; i < 500; i++)
        {
            await store.StoreAsync("shared", UserA, expiry);
            await Task.WhenAll(
                Task.Run(() => store.RevokeAllForUserAsync(UserA)),
                Task.Run(() => store.StoreAsync("shared", UserB, expiry)));

            Assert.Equal(UserB, await store.ConsumeAsync("shared"));
            Assert.Equal(0, store.TrackedUserCount);
        }
    }

    private static InMemoryRefreshTokenStore CreateStore(TimeProvider timeProvider) =>
        new(timeProvider, NullLogger<InMemoryRefreshTokenStore>.Instance);
}
