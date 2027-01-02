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

    // 主表与用户索引作为一个整体更新，包括跨用户覆盖和最后一个 Token 的移除。
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TokenEntry> _tokens = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, HashSet<string>> _tokensByUser = new();

    private readonly TimeProvider _timeProvider;
    private readonly ILogger<InMemoryRefreshTokenStore> _logger;

    private DateTimeOffset _nextSweep;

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
    internal int TrackedTokenCount { get { lock (_gate) return _tokens.Count; } }

    /// <summary>诊断用：当前按用户索引中的用户数。</summary>
    internal int TrackedUserCount { get { lock (_gate) return _tokensByUser.Count; } }

    /// <inheritdoc />
    public Task StoreAsync(
        string refreshToken,
        Guid userId,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_tokens.TryGetValue(refreshToken, out var previous) && previous.UserId != userId)
                RemoveFromUserIndex(previous.UserId, refreshToken);

            _tokens[refreshToken] = new TokenEntry(userId, expiresAt);
            if (!_tokensByUser.TryGetValue(userId, out var tokens))
                _tokensByUser[userId] = tokens = new HashSet<string>(StringComparer.Ordinal);
            tokens.Add(refreshToken);
            SweepExpiredIfDue(now);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<Guid?> ConsumeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return Task.FromResult<Guid?>(null);

        TokenEntry entry;
        lock (_gate)
        {
            if (!RemoveToken(refreshToken, out entry))
                return Task.FromResult<Guid?>(null);
        }

        return Task.FromResult(entry.ExpiresAt > _timeProvider.GetUtcNow()
            ? entry.UserId
            : (Guid?)null);
    }

    /// <inheritdoc />
    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            lock (_gate)
                RemoveToken(refreshToken, out _);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var revoked = 0;
        lock (_gate)
        {
            if (!_tokensByUser.Remove(userId, out var userTokens))
                return Task.CompletedTask;

            foreach (var token in userTokens)
            {
                if (_tokens.TryGetValue(token, out var entry) && entry.UserId == userId)
                {
                    _tokens.Remove(token);
                    revoked++;
                }
            }
        }

        if (revoked > 0)
        {
            _logger.LogInformation("已撤销用户 {UserId} 的 {Count} 个 Refresh Token", userId, revoked);
        }

        return Task.CompletedTask;
    }

    // 以下方法均由持有 _gate 的调用方执行。
    private void SweepExpiredIfDue(DateTimeOffset now)
    {
        if (now < _nextSweep)
            return;

        _nextSweep = now.Add(SweepInterval);
        // .NET Core 3.0 起 Dictionary.Remove 不会使枚举器失效。
        foreach (var pair in _tokens)
        {
            if (pair.Value.ExpiresAt <= now)
                RemoveToken(pair.Key, out _);
        }
    }

    private bool RemoveToken(string refreshToken, out TokenEntry entry)
    {
        if (!_tokens.Remove(refreshToken, out entry))
            return false;
        RemoveFromUserIndex(entry.UserId, refreshToken);
        return true;
    }

    private void RemoveFromUserIndex(Guid userId, string refreshToken)
    {
        var tokens = _tokensByUser[userId];
        tokens.Remove(refreshToken);
        if (tokens.Count == 0)
            _tokensByUser.Remove(userId);
    }

    private readonly record struct TokenEntry(Guid UserId, DateTimeOffset ExpiresAt);
}
