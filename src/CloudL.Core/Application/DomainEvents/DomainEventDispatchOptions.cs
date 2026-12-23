namespace CloudL.Application.DomainEvents;

/// <summary>领域事件处理器执行策略。</summary>
public sealed class DomainEventDispatchOptions
{
    /// <summary>
    /// 默认 <c>false</c>：某个处理器抛异常时立即向上抛出并停止后续处理器（保持既有行为）。
    /// 设为 <c>true</c>：记录该处理器异常并继续执行其余处理器，全部完成后统一抛
    /// <see cref="AggregateException"/>；取消令牌触发的中止始终立即抛出。
    /// </summary>
    public bool ContinueOnHandlerException { get; set; }
}
