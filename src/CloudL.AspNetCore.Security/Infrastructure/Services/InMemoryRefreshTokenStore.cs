using System.Collections.Concurrent;
using CloudL.Application.Contracts.IServices;
using Microsoft.Extensions.Logging;

namespace CloudL.AspNetCore.Infrastructure.Services;

/// <summary>
/// 进程内 Refresh Token 存储（默认实现）。
/// <para>适用于单实例部署与开发环境；<strong>多实例部署必须替换</strong>为共享存储（Redis / 数据库），
/// 否则负载均衡到另一实例时会判定 Token 无效。只需注册自己的 <see cref="IRefreshTokenStore"/> 即可覆盖。</para>
/// <para>Token 一次性消费（旋转），并在写入时顺带清理已过期条目，避免无界增长。</para>
/// </summary>
public sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, TokenEntry> _tokens = new(StringComparer.Ordinal);

    // 按用户归组，避免 RevokeAllForUserAsync 每次扫描全部 Token。
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, byte>> _tokensByUser = new();

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InMemoryRefreshTokenStore> _logger;

    /// <summary>上次全量过期清理的预约时间（UTC ticks）；用于把清理从每次写入降为至多每 30 秒一次。</summary>
    private long _nextSweepUtcTicks;

    public InMemoryRefreshTokenStore(
        TimeProvider timeProvider,
        ILogger<InMemoryRefreshTokenStore> logger)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>诊断用：当前跟踪的 Token 数。</summary>
    internal int TrackedTokenCount => _tokens.Count;

    /// <summary>诊断用：当前按用户索引中的用户数。</summary>
    internal int TrackedUserCount => _tokensByUser.Count;

    /// <inheritdoc />
    public Task StoreAsync(
        string refreshToken,
        Guid userId,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        // 同一个随机 Token 理论上不会重用；若调用方主动覆盖成不同用户，先移除旧用户索引。
        if (_tokens.TryGetValue(refreshToken, out var previous) && previous.UserId != userId)
            RemoveFromUserIndex(previous.UserId, refreshToken);

        _tokens[refreshToken] = new TokenEntry(userId, expiresAt);
        _tokensByUser
            .GetOrAdd(userId, static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal))
            [refreshToken] = 0;

        SweepExpiredIfDue();

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<Guid?> ConsumeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return Task.FromResult<Guid?>(null);

        if (!_tokens.TryRemove(refreshToken, out var entry))
            return Task.FromResult<Guid?>(null);

        RemoveFromUserIndex(entry.UserId, refreshToken);

        return Task.FromResult(entry.ExpiresAt > _timeProvider.GetUtcNow()
            ? entry.UserId
            : (Guid?)null);
    }

    /// <inheritdoc />
    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            if (_tokens.TryRemove(refreshToken, out var entry))
                RemoveFromUserIndex(entry.UserId, refreshToken);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (!_tokensByUser.TryRemove(userId, out var userTokens))
            return Task.CompletedTask;

        var revoked = 0;
        foreach (var token in userTokens.Keys)
        {
            if (_tokens.TryRemove(token, out var entry) && entry.UserId == userId)
                revoked++;
        }

        if (revoked > 0)
        {
            _logger.LogInformation("已撤销用户 {UserId} 的 {Count} 个 Refresh Token", userId, revoked);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 至多每 <see cref="SweepInterval"/> 清理一次过期 Token；多个并发写入只允许一个线程执行本轮扫描。
    /// </summary>
    private void SweepExpiredIfDue()
    {
        var now = _timeProvider.GetUtcNow();
        var nextSweepUtcTicks = Interlocked.Read(ref _nextSweepUtcTicks);

        if (now.UtcDateTime.Ticks < nextSweepUtcTicks)
            return;

        var newNextSweepUtcTicks = now.Add(SweepInterval).UtcDateTime.Ticks;
        if (Interlocked.CompareExchange(ref _nextSweepUtcTicks, newNextSweepUtcTicks, nextSweepUtcTicks)
            != nextSweepUtcTicks)
        {
            return;
        }

        foreach (var pair in _tokens)
        {
            if (pair.Value.ExpiresAt > now)
                continue;

            if (((ICollection<KeyValuePair<string, TokenEntry>>)_tokens).Remove(pair))
                RemoveFromUserIndex(pair.Value.UserId, pair.Key);
        }
    }

    private void RemoveFromUserIndex(Guid userId, string refreshToken)
    {
        if (!_tokensByUser.TryGetValue(userId, out var tokens))
            return;

        tokens.TryRemove(refreshToken, out _);

        if (tokens.IsEmpty)
        {
            ((ICollection<KeyValuePair<Guid, ConcurrentDictionary<string, byte>>>)_tokensByUser)
                .Remove(new KeyValuePair<Guid, ConcurrentDictionary<string, byte>>(userId, tokens));
        }
    }

    private readonly record struct TokenEntry(Guid UserId, DateTimeOffset ExpiresAt);
}
