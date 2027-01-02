using BenchmarkDotNet.Attributes;
using CloudL.AspNetCore.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudL.Benchmarks;

[MemoryDiagnoser]
public class RefreshTokenBenchmarks
{
    private readonly FrozenClock _clock = new();
    private readonly Guid _owner = Guid.NewGuid();
    private InMemoryRefreshTokenStore _store = null!;
    private string[] _keys = null!;
    private Guid[] _users = null!;
    private DateTimeOffset _expiry;

    [Params(100, 1000, 10000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _keys = Enumerable.Range(0, Count).Select(i => i.ToString()).ToArray();
        _users = _keys.Select(_ => Guid.NewGuid()).ToArray();
        _expiry = _clock.GetUtcNow().AddHours(1);
    }

    [IterationSetup]
    public void Reset() => _store = new(_clock, NullLogger<InMemoryRefreshTokenStore>.Instance);

    [Benchmark]
    public async Task StoreManyUsers()
    {
        for (var i = 0; i < Count; i++)
            await _store.StoreAsync(_keys[i], _users[i], _expiry);
    }

    [Benchmark]
    public async Task StoreAndConsume()
    {
        await StoreManyUsers();
        foreach (var key in _keys)
            await _store.ConsumeAsync(key);
    }

    [Benchmark]
    public async Task StoreAndRevokeOneUser()
    {
        foreach (var key in _keys)
            await _store.StoreAsync(key, _owner, _expiry);
        await _store.RevokeAllForUserAsync(_owner);
    }

    private sealed class FrozenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }
}
