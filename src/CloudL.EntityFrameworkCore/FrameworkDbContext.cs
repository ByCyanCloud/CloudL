using CloudL.Domain.Shared.Time;
using System.Reflection;
using CloudL.Application.Contracts.IServices;
using CloudL.Domain.DomainEvents;
using CloudL.Domain.Entities;
using CloudL.Domain.Shared.Constants;
using CloudL.Domain.Shared.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CloudL.EntityFrameworkCore;

/// <summary>
/// 框架 DbContext 基类。
/// 业务侧只需派生并声明自己的 DbSet，即可获得：
/// <list type="bullet">
///   <item>审计字段自动填充（CreatedBy / UpdatedAt / UpdatedBy）；</item>
///   <item>乐观锁令牌自动推进与并发冲突转换为 <see cref="ConcurrencyConflictException"/>；</item>
///   <item>领域事件的收集、分发与清空；</item>
///   <item>数据库字符串列默认长度约定（<strong>仅对未显式配置的属性生效</strong>）。</item>
/// </list>
/// </summary>
/// <remarks>
/// 关于领域事件的一致性：事件在 <c>SaveChanges</c> <strong>提交成功之后</strong>分发。
/// 此时数据已落库，若处理器抛异常，调用方会收到失败响应但数据已提交。
/// <para>若处于事务延迟范围（由 <c>IUnitOfWork.ExecuteInTransactionAsync</c> 开启），
/// 事件会先攒起来，等<strong>事务提交后</strong>再统一分发；事务回滚则直接丢弃 ——
/// 因此不会出现"通知已经发出去、数据却没落库"的幽灵事件。</para>
/// 对强一致性有要求的场景，请在业务侧引入 Outbox 模式，或覆写
/// <see cref="DispatchDomainEventsAsync"/> 改变分发时机。
/// </remarks>
public abstract class FrameworkDbContext : DbContext
{
    private readonly IDomainEventDispatcher? _domainEventDispatcher;
    private readonly ICurrentUser? _currentUser;
    private readonly ICloudLClock _clock;

    /// <summary>事务范围内延迟分发的领域事件。</summary>
    private readonly List<IDomainEvent> _deferredDomainEvents = [];

    /// <summary>领域事件延迟深度（支持嵌套）。</summary>
    private int _domainEventDeferralDepth;

    protected FrameworkDbContext(
        DbContextOptions options,
        IDomainEventDispatcher? domainEventDispatcher = null,
        ICurrentUser? currentUser = null)
        : base(options)
    {
        _domainEventDispatcher = domainEventDispatcher;
        _currentUser = currentUser;
        // 正常路径由 AddCloudLEntityFrameworkCore 从 DI 挂入时钟；
        // 手工 new 的context/测试保持旧的静态口径作为兼容回退。
        _clock = options.FindExtension<CloudLClockOptionsExtension>()?.Clock
                 ?? new CloudLClock(CloudLTime.Current);
    }

    /// <summary>
    /// 实体配置（<see cref="IEntityTypeConfiguration{TEntity}"/>）所在程序集。
    /// 默认取派生 Context 所在程序集；若业务把实体配置放在独立程序集，覆写此属性即可。
    /// </summary>
    protected virtual Assembly ConfigurationAssembly => GetType().Assembly;

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesCoreAsync(acceptAllChangesOnSuccess, CancellationToken.None)
            .GetAwaiter()
            .GetResult();

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default) =>
        SaveChangesCoreAsync(acceptAllChangesOnSuccess, cancellationToken);

    /// <summary>在模型构建完成后应用实体配置与全局约定。</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(ConfigurationAssembly);
        ApplyDefaultStringConventions(modelBuilder);
    }

    /// <summary>
    /// 分发领域事件。默认交由 <see cref="IDomainEventDispatcher"/> 处理；
    /// 覆写此方法可改变分发时机或接入 Outbox。
    /// </summary>
    protected virtual async Task DispatchDomainEventsAsync(
        IReadOnlyCollection<IDomainEvent> domainEvents,
        CancellationToken cancellationToken)
    {
        if (_domainEventDispatcher is null || domainEvents.Count == 0)
            return;

        await _domainEventDispatcher.DispatchAsync(domainEvents, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 开启领域事件延迟：范围内的 <c>SaveChanges</c> 只收集事件，直到
    /// <see cref="FlushDeferredDomainEventsAsync"/> 才真正分发。
    /// 由 <c>EfCoreUnitOfWork.ExecuteInTransactionAsync</c> 使用。
    /// </summary>
    internal IDisposable BeginDomainEventDeferral()
    {
        _domainEventDeferralDepth++;
        return new DomainEventDeferral(this);
    }

    /// <summary>分发并清空延迟的领域事件（事务提交后调用）。</summary>
    internal async Task FlushDeferredDomainEventsAsync(CancellationToken cancellationToken)
    {
        if (_deferredDomainEvents.Count == 0)
            return;

        var events = _deferredDomainEvents.ToArray();
        _deferredDomainEvents.Clear();

        await DispatchDomainEventsAsync(events, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>丢弃延迟的领域事件（事务回滚时调用）。</summary>
    internal void DiscardDeferredDomainEvents() => _deferredDomainEvents.Clear();

    private async Task<int> SaveChangesCoreAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken)
    {
        // 1. 收集领域事件：此时实体仍处于 Added/Modified 状态，事件最完整。
        // 同时记住这批条目，保存后清空事件时复用 —— 不必再遍历一次 ChangeTracker
        // （顺带修掉一个小问题：被删除的实体在保存后已 Detached，重新查询会漏掉它的事件）。
        var eventfulEntries = ChangeTracker.Entries<BaseEntity>().ToArray();
        var domainEvents = eventfulEntries
            .SelectMany(entry => entry.Entity.DomainEvents)
            .ToArray();

        // 2. 填充审计字段与并发令牌
        ApplyAuditFields();

        // 2.5 墙上钟守卫：库里不存时区，Kind != Unspecified 的 DateTime 先换算成墙上钟。
        //     PostgreSQL 写 Kind=Utc 会直接抛异常（表现为 500），SqlServer/SQLite 则会静默存进去 ——
        //     在这里统一换算，把三种库的行为拉齐。Unspecified 原样保留（它本身已是墙上钟）。
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
                continue;

            foreach (var property in entry.Properties)
            {
                var type = property.Metadata.ClrType;

                if (type != typeof(DateTime) && type != typeof(DateTime?))
                    continue;

                if (property.CurrentValue is DateTime value && value.Kind != DateTimeKind.Unspecified)
                    property.CurrentValue = _clock.ToWallClock(value);
            }
        }

        int affectedRows;
        try
        {
            // 3. 持久化
            affectedRows = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("数据已被其他用户修改，请刷新后重试", ex);
        }

        // 只有本次写入成功才清空事件：保存失败（包括可重试的瞬时故障）时事务会回滚，
        // 实体上保留的事件必须在执行策略重放委托时仍能被收集；成功后再清空，避免重复分发。
        foreach (var entry in eventfulEntries)
        {
            entry.Entity.ClearDomainEvents();
        }

        // 4. 提交成功后再分发；若处在事务延迟范围内，则先攒起来等事务提交
        if (_domainEventDeferralDepth > 0)
        {
            _deferredDomainEvents.AddRange(domainEvents);
        }
        else
        {
            await DispatchDomainEventsAsync(domainEvents, cancellationToken).ConfigureAwait(false);
        }

        return affectedRows;
    }

        private void ApplyAuditFields()
        {
            var userId = _currentUser?.UserId;
            var now = _clock.Now();

            // 遍历所有 Entity（而不是只遍历 IAuditable）：RowVersion 定义在 Entity 上、
            // 且被配置为并发令牌，若只对 IAuditable 推进，普通实体的令牌永不前进、
            // IsConcurrencyToken 形同虚设（2026-09-30 修正）。
            foreach (var entry in ChangeTracker.Entries<Entity>())
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        EntityLifecycle.MarkCreated(entry.Entity, userId, now);
                        break;

                    case EntityState.Modified:
                        EntityLifecycle.MarkModified(entry.Entity, userId, now);
                        break;
                }
            }
        }


    /// <summary>
    /// 时间列一律映射为不带时区的类型（本框架不存储时区）。
    /// </summary>
    /// <remarks>
    /// 各提供程序<strong>并列判断、互不嵌套</strong>：<c>Database.ProviderName</c> 只会命中其中一个分支。
    /// 用 <c>else if</c> 而不是嵌套 <c>if</c>，是为了让"新增一个提供程序"永远只是往链条末尾追加一段，
    /// 不会像下面这个 bug 那样被误塞进别人的分支里而静默失效。
    /// </remarks>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        base.ConfigureConventions(configurationBuilder);

        // 首选：由提供程序包在 UseCloudL* 中挂载自己的约定。新增数据库时只需在提供程序包里维护。
        var providerConventions = this
            .GetService<IDbContextOptions>()
            .FindExtension<CloudLModelConventionsExtension>();

        if (providerConventions is not null)
        {
            providerConventions.ConfigureConventions(configurationBuilder);
            return;
        }

        // 兼容旧用法：业务直接调用 UseNpgsql / UseDm、没有经过 UseCloudL* 时，保留按名字的兜底分支。
        // 新提供程序不要往这里加分支；请使用 CloudLModelConventionsExtension（下个大版本会移除本段）。
        // Npgsql 默认把 DateTime 映射成 timestamptz（带时区）；SQL Server 的 datetime2 本来就不带时区
        if (Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true)
        {
            configurationBuilder.Properties<DateTime>().HaveColumnType("timestamp without time zone");
            configurationBuilder.Properties<DateTime?>().HaveColumnType("timestamp without time zone");
        }
        // 达梦：provider 默认的 TIMESTAMP 本身不带时区，这里显式写出来，避免依赖 provider 默认值
        //
        // ⚠️ 修复（原实现有 bug，且是静默失效）：这一支原本嵌在上面 Npgsql 的 if <strong>内部</strong>。
        //    达梦的 ProviderName 是 "DM.Microsoft.EntityFrameworkCore"，不含 "Npgsql"，
        //    所以外层条件恒为假 —— 达梦这段约定<strong>一次也不会执行</strong>，既不报错也不告警；
        //    表现是时间列类型悄悄退化成 provider 默认值，只有在达梦上实测列类型时才会发现。
        //    凡是非 Npgsql 的提供程序（达梦等）都会踩到这一点，故改为与 Npgsql 并列的分支，两者都保留。
        else if (Database.ProviderName?.Contains("Dm", StringComparison.OrdinalIgnoreCase) == true)
        {
            configurationBuilder.Properties<DateTime>().HaveColumnType("TIMESTAMP");
            configurationBuilder.Properties<DateTime?>().HaveColumnType("TIMESTAMP");
        }
    }

    /// <summary>
    /// 为字符串列应用默认长度与 Unicode 约定。
    /// 关键点：仅当属性<strong>未显式配置</strong> MaxLength 时才套用默认值，
    /// 因此实体配置里的 <c>HasMaxLength(32)</c> 等不会被覆盖。
    /// </summary>
    private static void ApplyDefaultStringConventions(ModelBuilder modelBuilder)
    {
        var stringProperties = modelBuilder.Model
            .GetEntityTypes()
            .SelectMany(entityType => entityType.GetProperties())
            .Where(property => property.ClrType == typeof(string));

        foreach (var property in stringProperties)
        {
            if (property.GetMaxLength() is null)
            {
                property.SetMaxLength(AppConstants.DefaultStringMaxLength);
            }

            if (property.IsUnicode() is null)
            {
                property.SetIsUnicode(true);
            }
        }
    }

    /// <summary>领域事件延迟范围：释放时递减深度，重复释放无副作用。</summary>
    private sealed class DomainEventDeferral : IDisposable
    {
        private readonly FrameworkDbContext _dbContext;
        private bool _disposed;

        public DomainEventDeferral(FrameworkDbContext dbContext) => _dbContext = dbContext;

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _dbContext._domainEventDeferralDepth--;
        }
    }
}
