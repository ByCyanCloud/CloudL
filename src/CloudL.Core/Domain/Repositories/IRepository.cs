using System.Linq.Expressions;
using CloudL.Domain.Entities;

namespace CloudL.Domain.Repositories;

/// <summary>
/// 通用仓储接口，定义基础 CRUD 与分页查询能力。
/// </summary>
/// <remarks>
/// 本接口统一的是<strong>能力名</strong>，不是跨 ORM 完全一致的运行时行为。EF Core 实现使用变更跟踪
/// （写操作暂存，由 <c>SaveChangesAsync</c> 提交；本接口的 SqlSugar 实现则立即执行 SQL，
/// <c>SaveChangesAsync</c> 固定返回 0）。需要多步写入同生共死时，请始终显式使用
/// <see cref="IUnitOfWork.ExecuteInTransactionAsync(Func{CancellationToken, Task}, CancellationToken)"/>；
/// 切换 ORM 前请核对 CONTRACT.md 的语义差异。
/// </remarks>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TKey">主键类型。</typeparam>
public interface IRepository<TEntity, TKey>
    where TEntity : Entity<TKey>
    where TKey : notnull
{
    /// <summary>根据主键获取实体（EF 为跟踪查询；SqlSugar 无变更跟踪，返回新实例）。</summary>
    Task<TEntity?> GetByIdAsync(TKey id, CancellationToken cancellationToken = default);

    /// <summary>按条件查询多个实体（EF 为无跟踪查询；SqlSugar 不维护跟踪状态）。</summary>
    Task<IReadOnlyList<TEntity>> FindAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default);

    /// <summary>按条件查询单个实体；多条匹配时抛异常（EF 为无跟踪查询）。</summary>
    Task<TEntity?> FindSingleAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按条件查询单个实体，用于后续更新（EF 为跟踪查询；SqlSugar 与普通查询一致）。
    /// <para><strong>不保证数据库行级锁</strong>：EF 实现不会发出 <c>SELECT ... FOR UPDATE</c>，并发保护依赖 <c>RowVersion</c>。</para>
    /// </summary>
    Task<TEntity?> FindSingleForUpdateAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default);

    /// <summary>判断是否存在满足条件的实体。</summary>
    Task<bool> ExistsAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default);

    /// <summary>新增实体。EF 暂存待 <c>SaveChangesAsync</c> 提交；SqlSugar 立即执行 SQL。</summary>
    Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>批量新增。EF 暂存待提交；SqlSugar 立即执行 SQL。</summary>
    Task AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    /// <summary>更新实体，并使用实体的 <c>RowVersion</c> 做乐观锁检测。EF 暂存待提交；SqlSugar 立即执行 SQL。</summary>
    Task UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>删除实体。EF 暂存待提交；SqlSugar 立即执行 SQL。</summary>
    Task DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// 根据主键删除。EF 先加载实体再删除（可收集其实体上已有的领域事件）；
    /// SqlSugar 直接按键删除、<strong>不收集领域事件</strong>，依赖删除事件时请用 <see cref="DeleteAsync"/>。
    /// </summary>
    Task DeleteByIdAsync(TKey id, CancellationToken cancellationToken = default);

    /// <summary>统计条数。</summary>
    Task<int> CountAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 分页查询；<paramref name="pageIndex"/> 从 1 开始，<paramref name="pageSize"/> 限 1 到 100，
    /// 非法值在访问数据库前抛 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    Task<PagedResult<TEntity>> GetPagedAsync(
        int pageIndex,
        int pageSize,
        Expression<Func<TEntity, bool>>? predicate = null,
        Expression<Func<TEntity, object>>? orderBy = null,
        bool descending = true,
        CancellationToken cancellationToken = default);
}
