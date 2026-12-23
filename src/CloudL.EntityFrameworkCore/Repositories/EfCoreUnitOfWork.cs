using CloudL.Domain.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CloudL.EntityFrameworkCore.Repositories;

/// <summary>
/// 基于 EF Core 的工作单元实现。
/// 通过 <see cref="FrameworkDbContext"/> 提交，因此审计字段、乐观锁与领域事件分发对
/// <c>SaveChanges</c> / <c>SaveChangesAsync</c> 两条路径都生效。
/// </summary>
public class EfCoreUnitOfWork : IUnitOfWork
{
    private readonly FrameworkDbContext _dbContext;

    public EfCoreUnitOfWork(FrameworkDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => _dbContext.SaveChangesAsync(cancellationToken);

    /// <inheritdoc />
    public Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        return ExecuteInTransactionAsync(
            async token =>
            {
                await operation(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        // 已经处在事务中（嵌套调用）→ 直接执行，提交或回滚交给最外层决定
        if (_dbContext.Database.CurrentTransaction is not null)
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }

        // 必须走执行策略：启用 EnableRetryOnFailure 时，手动事务不放进策略会在运行时抛异常
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        // 延迟范围在策略之外：策略只负责重放数据库事务，不能把提交之后的领域事件分发也一起重放。
        var deferral = _dbContext.BeginDomainEventDeferral();
        TResult result;

        try
        {
            result = await strategy.ExecuteAsync(async () =>
            {
                try
                {
                    await using var transaction = await _dbContext.Database
                        .BeginTransactionAsync(cancellationToken)
                        .ConfigureAwait(false);

                    try
                    {
                        var operationResult = await operation(cancellationToken).ConfigureAwait(false);

                        // 收尾：把操作里没有显式提交的变更一起落库
                        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        return operationResult;
                    }
                    catch
                    {
                        try
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch (InvalidOperationException)
                        {
                            // 提交阶段失败时事务可能已经结束；此时回滚会抛"事务已完成"。
                            // 原始异常才是要向上抛的那个，因此这里不覆盖它。
                        }

                        throw;
                    }
                }
                catch
                {
                    // 这一次尝试失败，策略可能重试。清空本次已攒下的事件，别让重试带上已回滚的事件。
                    _dbContext.DiscardDeferredDomainEvents();
                    throw;
                }
            }).ConfigureAwait(false);
        }
        catch
        {
            // 覆盖 BeginTransaction 在进入内层 try 前就失败等场景。
            _dbContext.DiscardDeferredDomainEvents();
            throw;
        }
        finally
        {
            // 关键：先结束延迟范围，再分发事件。否则处理器内部触发的 SaveChanges 会把新事件
            // 塞回延迟队列，而队列此刻已被取走 —— 那些事件会被静默丢弃。
            deferral.Dispose();
        }

        // 事务已提交且已离开执行策略：处理器即使抛瞬时异常，也不会导致已提交的事务被整个重放。
        await _dbContext.FlushDeferredDomainEventsAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }
}
