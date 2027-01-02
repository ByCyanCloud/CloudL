using BenchmarkDotNet.Attributes;
using CloudL.Application.DomainEvents;
using CloudL.Domain.DomainEvents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudL.Benchmarks;

[MemoryDiagnoser]
public class DomainEventBenchmarks
{
    private readonly IDomainEvent[] _events = [new SampleEvent()];
    private ServiceProvider _provider = null!;
    private DomainEventDispatcher _dispatcher = null!;

    [Params(0, 1, 5, 20)]
    public int Handlers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var services = new ServiceCollection();
        for (var i = 0; i < Handlers; i++)
            services.AddSingleton<IDomainEventHandler<SampleEvent>>(new Handler());
        _provider = services.BuildServiceProvider();
        _dispatcher = new(_provider, NullLogger<DomainEventDispatcher>.Instance);
    }

    [Benchmark]
    public Task Dispatch() => _dispatcher.DispatchAsync(_events);

    [GlobalCleanup]
    public void Cleanup() => _provider.Dispose();

    private sealed class SampleEvent : IDomainEvent
    {
        public DateTimeOffset OccurredAt => DateTimeOffset.UnixEpoch;
    }

    private sealed class Handler : IDomainEventHandler<SampleEvent>
    {
        public Task HandleAsync(SampleEvent domainEvent, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
