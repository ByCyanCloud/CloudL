using System.Collections.Concurrent;
using System.Linq.Expressions;
using CloudL.Domain.DomainEvents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CloudL.Application.DomainEvents;

/// <summary>
/// 领域事件分发器：按事件的具体类型解析已注册的 <see cref="IDomainEventHandler{TDomainEvent}"/> 并逐个执行。
/// 处理器需在 DI 中注册（可用 <c>AddDomainEventHandler&lt;TEvent, THandler&gt;()</c>）。
/// </summary>
public class DomainEventDispatcher : IDomainEventDispatcher
{
    private static readonly ConcurrentDictionary<Type, HandlerInvoker> HandlerInvokers = new();

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DomainEventDispatcher> _logger;
    private readonly DomainEventDispatchOptions _options;

    public DomainEventDispatcher(
        IServiceProvider serviceProvider,
        ILogger<DomainEventDispatcher> logger)
        : this(serviceProvider, logger, new DomainEventDispatchOptions())
    {
    }

    /// <summary>DI 激活使用的构造：可注入自定义 <see cref="DomainEventDispatchOptions"/>。</summary>
    [ActivatorUtilitiesConstructor]
    public DomainEventDispatcher(
        IServiceProvider serviceProvider,
        ILogger<DomainEventDispatcher> logger,
        DomainEventDispatchOptions options)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(options);

        _serviceProvider = serviceProvider;
        _logger = logger;
        _options = options;
    }

    /// <inheritdoc />
    public async Task DispatchAsync(
        IEnumerable<IDomainEvent> domainEvents,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);

        List<Exception>? failures = null;

        foreach (var domainEvent in domainEvents)
        {
            var eventType = domainEvent.GetType();
            var invoker = HandlerInvokers.GetOrAdd(eventType, static type => CreateInvoker(type));

            var handledCount = 0;
            foreach (var handler in _serviceProvider.GetServices(invoker.HandlerType))
            {
                if (handler is null)
                    continue;

                try
                {
                    if (invoker.Invoke(handler, domainEvent, cancellationToken) is Task task)
                        await task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception) when (_options.ContinueOnHandlerException)
                {
                    _logger.LogError(
                        exception,
                        "领域事件处理器执行失败（继续处理其余处理器）: {EventType} → {HandlerType}",
                        eventType.Name,
                        handler.GetType().Name);
                    (failures ??= []).Add(exception);
                }

                handledCount++;
            }

            if (handledCount == 0 && _logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "领域事件无处理器: {EventType} @ {OccurredAt}",
                    eventType.Name, domainEvent.OccurredAt);
            }
            else if (handledCount > 0 && _logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation(
                    "领域事件已分发: {EventType} → {HandlerCount} 个处理器",
                    eventType.Name, handledCount);
            }
        }

        if (failures is { Count: > 0 })
        {
            throw new AggregateException(
                "一个或多个领域事件处理器执行失败；其余处理器已继续执行。",
                failures);
        }
    }

    private static HandlerInvoker CreateInvoker(Type eventType)
    {
        var handlerType = typeof(IDomainEventHandler<>).MakeGenericType(eventType);
        var handleMethod = handlerType.GetMethod("HandleAsync")!;

        var handlerParameter = Expression.Parameter(typeof(object), "handler");
        var eventParameter = Expression.Parameter(typeof(IDomainEvent), "domainEvent");
        var cancellationTokenParameter = Expression.Parameter(typeof(CancellationToken), "cancellationToken");

        var body = Expression.Call(
            Expression.Convert(handlerParameter, handlerType),
            handleMethod,
            Expression.Convert(eventParameter, eventType),
            cancellationTokenParameter);

        var invoke = Expression.Lambda<Func<object, IDomainEvent, CancellationToken, Task>>(
                Expression.Convert(body, typeof(Task)),
                handlerParameter,
                eventParameter,
                cancellationTokenParameter)
            .Compile();

        return new HandlerInvoker(handlerType, invoke);
    }

    private sealed class HandlerInvoker
    {
        public HandlerInvoker(
            Type handlerType,
            Func<object, IDomainEvent, CancellationToken, Task> invoke)
        {
            HandlerType = handlerType;
            Invoke = invoke;
        }

        public Type HandlerType { get; }

        public Func<object, IDomainEvent, CancellationToken, Task> Invoke { get; }
    }
}
