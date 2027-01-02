using CloudL.Domain.DomainEvents;
using CloudL.Domain.Entities;
using CloudL.EntityFrameworkCore;
using CloudL.EntityFrameworkCore.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 事务执行策略与领域事件的边界：重试只能覆盖数据库事务本身，不能把提交后的处理器调用也重放；
/// 保存失败但尚未提交时，实体上的领域事件不能丢。
/// </summary>
public class TransactionRetryTests
{
    [Fact]
    public async Task SaveWithoutEvents_ShouldStillInvokeDispatchOverride()
    {
        var options = new DbContextOptionsBuilder<DispatchProbeContext>()
            .UseSqlite("DataSource=:memory:").Options;
        await using var context = new DispatchProbeContext(options);
        await context.SaveChangesAsync();
        Assert.Equal(0, context.DispatchedCount);
    }

    private sealed class DispatchProbeContext(DbContextOptions<DispatchProbeContext> options)
        : FrameworkDbContext(options)
    {
        public int? DispatchedCount { get; private set; }

        protected override Task DispatchDomainEventsAsync(
            IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken)
        {
            DispatchedCount = domainEvents.Count;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task EventHandlerTransientFailure_ShouldNotReplayCommittedTransaction()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<RetryDbContext>()
            .UseSqlite(connection)
            .ReplaceService<IExecutionStrategyFactory, SimulatedRetryStrategyFactory>()
            .Options;

        var events = new ThrowOnceDispatcher(new SimulatedTransientException("handler transient"));
        await using var context = new RetryDbContext(options, events);
        await context.Database.EnsureCreatedAsync();
        var unitOfWork = new EfCoreUnitOfWork(context);

        var orderId = Guid.NewGuid();
        var attempts = 0;

        var exception = await Assert.ThrowsAsync<SimulatedTransientException>(() =>
            unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                attempts++;
                if (attempts > 1)
                    throw new InvalidOperationException("已提交的事务被重放了");

                context.RetryOrders.Add(new RetryOrder(orderId, "once"));
                await unitOfWork.SaveChangesAsync(ct);
            }));

        Assert.Equal("handler transient", exception.Message);
        Assert.Equal(1, attempts);
        Assert.Equal(1, await context.RetryOrders.CountAsync());
        Assert.Equal(1, events.Attempts);
    }

    [Fact]
    public async Task SaveChangesTransientFailure_ShouldKeepDomainEventForRetry()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var interceptor = new TransientOnceInterceptor();
        var options = new DbContextOptionsBuilder<RetryDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .ReplaceService<IExecutionStrategyFactory, SimulatedRetryStrategyFactory>()
            .Options;

        var events = new RecordingDispatcher();
        await using var context = new RetryDbContext(options, events);
        await context.Database.EnsureCreatedAsync();
        var unitOfWork = new EfCoreUnitOfWork(context);

        var orderId = Guid.NewGuid();
        var order = new RetryOrder(orderId, "retry");
        var attempts = 0;

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            attempts++;
            if (attempts == 1)
            {
                // 第一次 SaveChanges 在写入前失败；策略回滚事务后重试整个委托。
                // 第二次不再 Add，但实体与它的事件仍在变更跟踪器里。
                context.RetryOrders.Add(order);
            }

            await unitOfWork.SaveChangesAsync(ct);
        });

        Assert.Equal(2, attempts);
        Assert.Equal(1, await context.RetryOrders.CountAsync());
        Assert.Single(events.Dispatched);
        Assert.Equal(orderId, ((RetryOrderTouched)events.Dispatched[0]).OrderId);
    }

    private sealed class SimulatedRetryStrategyFactory(ExecutionStrategyDependencies dependencies)
        : IExecutionStrategyFactory
    {
        public IExecutionStrategy Create() => new SimulatedRetryStrategy(dependencies);
    }

    private sealed class SimulatedRetryStrategy(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, maxRetryCount: 3, maxRetryDelay: TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) =>
            exception is SimulatedTransientException;
    }

    private sealed class TransientOnceInterceptor : SaveChangesInterceptor
    {
        private int _remainingFailures = 1;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (_remainingFailures-- > 0)
                throw new SimulatedTransientException("save transient");

            return ValueTask.FromResult(result);
        }
    }

    private sealed class ThrowOnceDispatcher(SimulatedTransientException exception) : IDomainEventDispatcher
    {
        public int Attempts { get; private set; }

        public Task DispatchAsync(
            IEnumerable<IDomainEvent> domainEvents,
            CancellationToken cancellationToken = default)
        {
            Attempts++;
            throw exception;
        }
    }

    private sealed class RecordingDispatcher : IDomainEventDispatcher
    {
        public List<IDomainEvent> Dispatched { get; } = [];

        public Task DispatchAsync(
            IEnumerable<IDomainEvent> domainEvents,
            CancellationToken cancellationToken = default)
        {
            Dispatched.AddRange(domainEvents);
            return Task.CompletedTask;
        }
    }
}

internal sealed class RetryDbContext : FrameworkDbContext
{
    public RetryDbContext(DbContextOptions<RetryDbContext> options, IDomainEventDispatcher? dispatcher = null)
        : base(options, dispatcher)
    {
    }

    public DbSet<RetryOrder> RetryOrders => Set<RetryOrder>();
}

internal sealed class RetryOrder : Entity<Guid>
{
    private RetryOrder()
    {
    }

    public RetryOrder(Guid id, string name)
        : base(id)
    {
        Name = name;
        AddDomainEvent(new RetryOrderTouched(id));
    }

    public string Name { get; private set; } = string.Empty;
}

internal sealed record RetryOrderTouched(Guid OrderId) : IDomainEvent
{
    public DateTimeOffset OccurredAt { get; } = DateTimeOffset.UtcNow;
}

internal sealed class SimulatedTransientException(string message) : Exception(message);
