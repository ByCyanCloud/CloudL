using System.Reflection;
using System.Collections.Concurrent;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using CloudL.Domain.DomainEvents;
using CloudL.Domain.Shared.Exceptions;
using CloudL.Application.Contracts.IServices;
using CloudL.Domain.Entities;
using CloudL.Domain.Repositories;
using CloudL.Domain.Shared.Time;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace CloudL.SqlSugar;

/// <summary>
/// 基于 SqlSugar 的通用仓储实现。
/// </summary>
/// <remarks>
/// <para>与 <c>EfCoreRepository</c> <strong>语义对齐</strong>的点：分页 <c>pageIndex</c> 为 <strong>1 基</strong>；
/// 统计总数在排序之前完成；默认按 <c>CreatedAt</c> 排序；<strong>两个方向都追加主键作为次级排序键</strong>
/// （并列值之间的顺序在 SQL 中未定义，少了它会翻页重复或漏行）。</para>
/// <para><strong>与 EF 的固有差异</strong>：SqlSugar 没有变更跟踪，因此
/// <see cref="FindSingleForUpdateAsync"/> 与普通查询一致（取出实体、修改后显式 <see cref="UpdateAsync(TEntity, CancellationToken)"/>）。</para>
/// <para><strong>领域事件</strong>：写操作<strong>成功后</strong>把实体上的事件交给 <see cref="SqlSugarUnitOfWork"/>；
/// 不在事务内则立刻分发，在事务内则等提交后分发、回滚则丢弃。</para>
/// <para><strong>乐观锁</strong>：<see cref="UpdateAsync(TEntity, CancellationToken)"/> 与
/// <see cref="UpdateAsync(TEntity, Guid, CancellationToken)"/> 都按期望令牌做条件更新，
/// 受影响行数为 0 时抛并发冲突（与 EF 的 <c>DbUpdateConcurrencyException</c> 语义对应）。
/// 无参重载的期望令牌取实体当前携带的 <see cref="Entity.RowVersion"/>；需要独立传入令牌时用带
/// <c>expectedRowVersion</c> 的重载。</para>
/// </remarks>
public class SqlSugarRepository<TEntity, TKey> : ISqlSugarRepository<TEntity, TKey>
    where TEntity : Entity<TKey>, new()
    where TKey : notnull
{
    /// <summary>SqlSugar 客户端。</summary>
    protected ISqlSugarClient Client { get; }

    /// <summary>工作单元：用于收集领域事件（未注入时事件不会分发，且事务内也不会延迟）。</summary>
    protected SqlSugarUnitOfWork? UnitOfWork { get; }

    /// <summary>当前用户：用于填充审计人字段（与 EF 侧 ApplyAuditFields 同源）。</summary>
    protected ICurrentUser? CurrentUser { get; }

    /// <summary>注入的墙上钟；手工构造未提供时回退旧静态口径。</summary>
    protected ICloudLClock Clock { get; }

    /// <summary>是否使用二进制标识列（只有达梦 Binary16 模式需要表达式删除；默认 Char36 保留实体级 Data AOP）。</summary>
    private readonly bool _usesBinaryIdentifierKeys;

    /// <summary>构造仓储（可选工作单元；DI 会自动选择可解析参数最多的构造函数）。</summary>
    public SqlSugarRepository(ISqlSugarClient client, SqlSugarUnitOfWork? unitOfWork = null)
        : this(client, unitOfWork, null, null)
    {
    }

    /// <summary>构造仓储：含当前用户，用于填充审计人字段（与 EF 侧 ApplyAuditFields 同源）。</summary>
    public SqlSugarRepository(
        ISqlSugarClient client,
        SqlSugarUnitOfWork? unitOfWork,
        ICurrentUser? currentUser)
        : this(client, unitOfWork, currentUser, null)
    {
    }

    /// <summary>构造仓储：含当前用户与注入时钟；DI 使用本构造函数。</summary>
    [ActivatorUtilitiesConstructor]
    public SqlSugarRepository(
        ISqlSugarClient client,
        SqlSugarUnitOfWork? unitOfWork,
        ICurrentUser? currentUser = null,
        ICloudLClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(client);

        Client = client;
        UnitOfWork = unitOfWork;
        CurrentUser = currentUser;
        Clock = clock ?? CloudLClock.Default;
        _usesBinaryIdentifierKeys = SqlSugarGuidStorageRegistry.UsesBinaryIdentifierKeys(client);
    }

    /// <summary>实体查询对象。</summary>
    protected ISugarQueryable<TEntity> Queryable => Client.Queryable<TEntity>();

    /// <inheritdoc />
    public virtual async Task<TEntity?> GetByIdAsync(TKey id, CancellationToken cancellationToken = default)
        => await Queryable.Where(BuildIdPredicate(id)).FirstAsync().ConfigureAwait(false);

    /// <inheritdoc />
    public virtual async Task<IReadOnlyList<TEntity>> FindAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        return await Queryable.Where(predicate).ToListAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public virtual async Task<TEntity?> FindSingleAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        return await Queryable.Where(predicate).SingleAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>SqlSugar 无变更跟踪，语义与 <see cref="FindSingleAsync"/> 相同；修改后请显式调用 <see cref="UpdateAsync(TEntity, CancellationToken)"/>。</remarks>
    public virtual Task<TEntity?> FindSingleForUpdateAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default)
        => FindSingleAsync(predicate, cancellationToken);

    /// <inheritdoc />
    public virtual async Task<bool> ExistsAsync(
        Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        return await Queryable.Where(predicate).AnyAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public virtual async Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        PrepareForInsert(entity);

        await Client.Insertable(entity).ExecuteCommandAsync().ConfigureAwait(false);

        await CollectEventsAsync(entity, cancellationToken).ConfigureAwait(false);

        return entity;
    }

    /// <inheritdoc />
    public virtual async Task AddRangeAsync(
        IEnumerable<TEntity> entities,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);

        var list = entities as ICollection<TEntity> ?? entities.ToList();

        if (list.Count == 0)
            return;

        foreach (var item in list)
        {
            PrepareForInsert(item);
        }

        await Client.Insertable(list.ToList()).ExecuteCommandAsync().ConfigureAwait(false);

        foreach (var item in list)
        {
            await CollectEventsAsync(item, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// 以实体当前携带的 <see cref="Entity.RowVersion"/> 作为期望令牌做乐观锁条件更新；
    /// 若实体不是从查询结果而来（令牌不是数据库中的原始值），会抛 <see cref="ConcurrencyConflictException"/>，
    /// 而不是静默覆盖。需要按单独拿到的期望令牌更新时用
    /// <see cref="UpdateAsync(TEntity, Guid, CancellationToken)"/>。
    /// </remarks>
    public virtual Task UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return UpdateCoreAsync(entity, entity.RowVersion, cancellationToken);
    }

    /// <summary>
    /// 按<strong>期望的乐观锁令牌</strong>更新：只有库里当前令牌等于 <paramref name="expectedRowVersion"/> 时才更新。
    /// </summary>
    /// <remarks>
    /// 适用于期望令牌来自请求参数、快照或其它独立来源的场景。无参重载已经会用实体当前携带的
    /// <see cref="Entity.RowVersion"/> 做同样的并发检测。受影响行数为 0 说明数据已被他人修改 ——
    /// 抛并发冲突并不再分发领域事件。
    /// </remarks>
    public virtual Task UpdateAsync(
        TEntity entity,
        Guid expectedRowVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return UpdateCoreAsync(entity, expectedRowVersion, cancellationToken);
    }

    private async Task UpdateCoreAsync(
        TEntity entity,
        Guid expectedRowVersion,
        CancellationToken cancellationToken)
    {
        RefreshAuditAndToken(entity);

        var affected = await Client.Updateable(entity)
            .Where(it => it.RowVersion == expectedRowVersion)
            .ExecuteCommandAsync()
            .ConfigureAwait(false);

        if (affected == 0)
        {
            throw new ConcurrencyConflictException("数据已被其他用户修改，请刷新后重试");
        }

        await CollectEventsAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 默认 <c>Char36</c> 保留 <c>Deleteable(entity)</c>，使 SqlSugar 的实体级 <c>DataExecuting</c> /
    /// <c>DataChangesExecuted</c> 回调继续触发；二进制标识列（达梦）则改用主键表达式，以便转换器绑定 16 字节参数。
    /// </remarks>
    public virtual async Task DeleteAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        var id = entity.Id;

        if (_usesBinaryIdentifierKeys)
        {
            // Deleteable(entity) 会生成内联 Guid 字面量，二进制 UUID 列无法直接比较。
            await Client.Deleteable<TEntity>().Where(BuildIdPredicate(id)).ExecuteCommandAsync().ConfigureAwait(false);
        }
        else
        {
            await Client.Deleteable(entity).ExecuteCommandAsync().ConfigureAwait(false);
        }

        await CollectEventsAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public virtual async Task DeleteByIdAsync(TKey id, CancellationToken cancellationToken = default)
        => await Client.Deleteable<TEntity>().Where(BuildIdPredicate(id)).ExecuteCommandAsync().ConfigureAwait(false);

    /// <inheritdoc />
    public virtual async Task<int> CountAsync(
        Expression<Func<TEntity, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => predicate is null
            ? await Queryable.CountAsync().ConfigureAwait(false)
            : await Queryable.Where(predicate).CountAsync().ConfigureAwait(false);

    /// <inheritdoc />
    public virtual async Task<PagedResult<TEntity>> GetPagedAsync(
        int pageIndex,
        int pageSize,
        Expression<Func<TEntity, bool>>? predicate = null,
        Expression<Func<TEntity, object>>? orderBy = null,
        bool descending = true,
        CancellationToken cancellationToken = default)
    {
        var skip = PagingGuard.GetSkip(pageIndex, pageSize);
        var query = Queryable;

        if (predicate is not null)
        {
            query = query.Where(predicate);
        }

        // 与 EF 版一致：总数在排序之前统计
        var totalCount = await query.CountAsync().ConfigureAwait(false);

        orderBy ??= entity => entity.CreatedAt;

        // 与 EF 版一致：两个方向都追加主键作为次级排序键（升序），避免并列值时翻页重复或漏行
        query = query
            .OrderBy(orderBy, descending ? OrderByType.Desc : OrderByType.Asc)
            .OrderBy(entity => entity.Id, OrderByType.Asc);

        // 与 EF 版一致：pageIndex 为 1 基
        var items = await query
            .Skip(skip)
            .Take(pageSize)
            .ToListAsync()
            .ConfigureAwait(false);

        return new PagedResult<TEntity>
        {
            Items = items,
            TotalCount = totalCount,
            PageIndex = pageIndex,
            PageSize = pageSize
        };
    }

    /// <summary>刷新审计时间与乐观锁令牌（EF 侧由 ApplyAuditFields 统一处理）。</summary>
    private void RefreshAuditAndToken(TEntity entity)
    {
        NormalizeWallClock(entity);
        EntityLifecycle.MarkModified(entity, CurrentUser?.UserId, Clock.Now());
    }

    /// <summary>把实体上待分发的领域事件交给工作单元（并清空实体上的事件，避免重复分发）。</summary>
    private async Task CollectEventsAsync(TEntity entity, CancellationToken cancellationToken)
    {
        if (UnitOfWork is null)
        {
            entity.ClearDomainEvents();
            return;
        }

        var events = entity.DomainEvents.ToArray();

        entity.ClearDomainEvents();

        await UnitOfWork.CollectAsync(events, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 插入前补齐主键：SqlSugar 不会自动生成主键，键为默认值时所有行会互相覆盖。
    /// Guid 主键由框架补齐；其它类型请在建实体时传入主键，否则给出明确错误。
    /// </summary>
    private void EnsureKey(TEntity entity)
    {
        NormalizeWallClock(entity);   // 墙上钟守卫（与 EF 侧同一意图）
        if (!EqualityComparer<TKey>.Default.Equals(entity.Id, default!))
            return;

        if (typeof(TKey) == typeof(Guid))
        {
            entity.AssignId((TKey)(object)Guid.NewGuid());
            return;
        }

        throw new InvalidOperationException(
            $"实体 {typeof(TEntity).Name} 的主键（{typeof(TKey).Name}）没有生成：SqlSugar 不会自动生成主键，" +
            "请在构造实体时传入主键，或改用 Guid 主键（框架会补齐）。");
    }

    /// <summary>
    /// 墙上钟守卫：库里不存时区，<c>Kind != Unspecified</c> 的 <c>DateTime</c> 先换算成墙上钟。
    /// 与 EF 侧 <c>FrameworkDbContext</c> 的守卫同一意图 —— 否则写 PostgreSQL 会直接抛异常（表现为 500），
    /// 写 SqlServer/Sqlite 则会静默存入口径错误的时间。属性访问器按类型编译缓存，
    /// 避免每次写入都通过 <c>PropertyInfo.GetValue</c> / <c>PropertyInfo.SetValue</c> 反射。
    /// </summary>
    private void NormalizeWallClock(TEntity entity)
    {
        var accessors = WallClockAccessors.GetOrAdd(typeof(TEntity), static type => CreateWallClockAccessors(type));

        foreach (var accessor in accessors)
        {
            if (accessor.GetValue(entity) is { } value && value.Kind != DateTimeKind.Unspecified)
            {
                accessor.SetValue(entity, Clock.ToWallClock(value));
            }
        }
    }

    private static WallClockAccessor[] CreateWallClockAccessors(Type entityType)
    {
        return entityType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => (property.PropertyType == typeof(DateTime) || property.PropertyType == typeof(DateTime?))
                               && property is { CanRead: true, CanWrite: true })
            .Select(CreateWallClockAccessor)
            .ToArray();
    }

    private static WallClockAccessor CreateWallClockAccessor(PropertyInfo property)
    {
        var getterEntity = Expression.Parameter(typeof(TEntity), "entity");
        var getter = Expression.Lambda<Func<TEntity, DateTime?>>(
            Expression.Convert(Expression.Property(getterEntity, property), typeof(DateTime?)),
            getterEntity).Compile();

        var setterEntity = Expression.Parameter(typeof(TEntity), "entity");
        var setterValue = Expression.Parameter(typeof(DateTime?), "value");
        var valueToAssign = property.PropertyType == typeof(DateTime?)
            ? (Expression)setterValue
            : Expression.Convert(setterValue, typeof(DateTime));
        var setter = Expression.Lambda<Action<TEntity, DateTime?>>(
            Expression.Assign(Expression.Property(setterEntity, property), valueToAssign),
            setterEntity,
            setterValue).Compile();

        return new WallClockAccessor(getter, setter);
    }

    private static readonly ConcurrentDictionary<Type, WallClockAccessor[]> WallClockAccessors = new();

    private sealed class WallClockAccessor(
        Func<TEntity, DateTime?> getValue,
        Action<TEntity, DateTime?> setValue)
    {
        public Func<TEntity, DateTime?> GetValue { get; } = getValue;

        public Action<TEntity, DateTime?> SetValue { get; } = setValue;
    }

    private static readonly PropertyInfo IdProperty =
        typeof(Entity<TKey>).GetProperty(nameof(Entity<TKey>.Id))!;

    private static readonly ParameterExpression IdEntityParameter =
        Expression.Parameter(typeof(TEntity), "entity");

    private static readonly Expression IdPropertyExpression =
        Expression.Property(IdEntityParameter, IdProperty);

    /// <summary>
    /// 用主键构造表达式条件。手写 <see cref="Expression.Equal(Expression, Expression)"/> 是为了支持任意 TKey
    /// （泛型参数无法直接使用 <c>==</c>），同时让 SqlSugar 按列元数据应用 Guid 转换器，而不是内联键字面量。
    /// </summary>
    private static Expression<Func<TEntity, bool>> BuildIdPredicate(TKey id)
    {
        var body = Expression.Equal(
            IdPropertyExpression,
            Expression.Constant(id, typeof(TKey)));

        return Expression.Lambda<Func<TEntity, bool>>(body, IdEntityParameter);
    }

    /// <summary>插入前准备：补齐主键，并按 EF 侧语义填充审计人字段。</summary>
    private void PrepareForInsert(TEntity entity)
    {
        EnsureKey(entity);

        EntityLifecycle.MarkCreated(entity, CurrentUser?.UserId, Clock.Now());
    }
}
