using CloudL.Domain.Shared.Persistence;
using CloudL.Domain.Shared.Time;
using CloudL.Domain.Repositories;
using CloudL.EntityFrameworkCore.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudL.EntityFrameworkCore;

/// <summary>
/// CloudL.EntityFrameworkCore 的依赖注入入口。
/// </summary>
public static class EntityFrameworkCoreModule
{
    /// <summary>
    /// 注册 DbContext（审计 / 乐观锁 / 领域事件）、通用仓储与工作单元。可为多个不同的
    /// <typeparamref name="TContext"/> 分别调用：首次调用成为“主 Context”，同时注册默认的
    /// <c>IRepository&lt;,&gt;</c> / <c>IUnitOfWork</c> / <c>FrameworkDbContext</c> 别名；后续 Context
    /// 通过 <see cref="IContextRepository{TContext,TEntity,TKey}"/> / <see cref="IContextUnitOfWork{TContext}"/>
    /// 访问，不影响主 Context 的默认仓储。
    /// </summary>
    /// <remarks>
    /// <para>数据库提供程序由调用方显式指定，因此核心包<strong>不依赖任何具体数据库</strong>，
    /// 消费方也不会被拖入用不到的提供程序依赖：</para>
    /// <code>
    /// // PostgreSQL：引用 CloudL.EntityFrameworkCore.PostgreSql 包
    /// services.AddCloudLEntityFrameworkCore&lt;AppDbContext&gt;(options =&gt;
    ///     options.UseCloudLPostgreSql(configuration.GetRequiredConnectionString()));
    ///
    /// // SQL Server：引用 CloudL.EntityFrameworkCore.SqlServer 包
    /// services.AddCloudLEntityFrameworkCore&lt;AppDbContext&gt;(options =&gt;
    ///     options.UseCloudLSqlServer(configuration.GetRequiredConnectionString()));
    /// </code>
    /// </remarks>
    /// <typeparam name="TContext">业务 DbContext 类型。</typeparam>
    /// <param name="services">服务集合。</param>
    /// <param name="configureDatabase">数据库提供程序与连接串的配置委托。</param>
    public static IServiceCollection AddCloudLEntityFrameworkCore<TContext>(
        this IServiceCollection services,
        Action<DbContextOptionsBuilder> configureDatabase)
        where TContext : FrameworkDbContext
    {
        ArgumentNullException.ThrowIfNull(configureDatabase);
        return AddCloudLEntityFrameworkCore<TContext>(
            services,
            (_, options) => configureDatabase(options));
    }

    /// <summary>
    /// 注册 DbContext、仓储与工作单元，并允许在配置数据库时从容器解析依赖
    /// （例如按作用域读取连接串、租户路由或动态凭据）。
    /// </summary>
    /// <typeparam name="TContext">业务 DbContext 类型。</typeparam>
    /// <param name="services">服务集合。</param>
    /// <param name="configureDatabase">从服务容器取依赖并配置数据库的委托。</param>
    public static IServiceCollection AddCloudLEntityFrameworkCore<TContext>(
        this IServiceCollection services,
        Action<IServiceProvider, DbContextOptionsBuilder> configureDatabase)
        where TContext : FrameworkDbContext
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureDatabase);

        // 同一个项目仍只允许一套 ORM（详见 CONTRACT.md）；同一套 EF 内可注册多个不同的 Context。
        var existingProvider = services
            .FirstOrDefault(descriptor => descriptor.ServiceType == typeof(PersistenceProvider))
            ?.ImplementationInstance as PersistenceProvider;

        if (existingProvider is not null
            && existingProvider.Kind != PersistenceProviderKind.EntityFrameworkCore)
        {
            throw new InvalidOperationException(
                "本应用已启用另一套持久化实现（SqlSugar）。同一个项目只允许一套 ORM，请二选一。");
        }

        if (services.Any(descriptor =>
                descriptor.ServiceType == typeof(CloudLEfCoreContextRegistration<TContext>)))
        {
            throw new InvalidOperationException(
                $"CloudL DbContext '{typeof(TContext).Name}' 已注册，请勿重复调用 " +
                $"AddCloudLEntityFrameworkCore<{typeof(TContext).Name}>。");
        }

        var isPrimaryContext = existingProvider is null;

        if (isPrimaryContext)
            services.AddSingleton(new PersistenceProvider(PersistenceProviderKind.EntityFrameworkCore));

        services.AddSingleton(new CloudLEfCoreContextRegistration<TContext>());
        services.TryAddSingleton<ICloudLClock>(CloudLClock.Default);

        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            configureDatabase(serviceProvider, options);
            options.UseCloudLClock(serviceProvider.GetRequiredService<ICloudLClock>());
        });

        // 所有 Context（含主 Context）都可以用绑定到自身的仓储/工作单元访问。
        services.TryAddScoped(typeof(IContextRepository<,,>), typeof(EfCoreContextRepository<,,>));
        services.TryAddScoped(typeof(IContextUnitOfWork<>), typeof(EfCoreContextUnitOfWork<>));

        if (isPrimaryContext)
        {
            // 兼容单 Context 用法：首个注册的 Context 同时作为非泛型 FrameworkDbContext 别名，
            // 承接 IRepository<,> / IEfCoreRepository<,> / IUnitOfWork；不要让后续 Context 覆盖它。
            services.AddScoped<FrameworkDbContext>(serviceProvider =>
                serviceProvider.GetRequiredService<TContext>());
            services.AddScoped<IUnitOfWork, EfCoreUnitOfWork>();
            services.AddScoped(typeof(IRepository<,>), typeof(EfCoreRepository<,>));
            services.AddScoped(typeof(IEfCoreRepository<,>), typeof(EfCoreRepository<,>));
        }

        return services;
    }
}

/// <summary>内部标记：某具体业务 DbContext 已作为 CloudL Context 注册，用于阻止重复注册。</summary>
internal sealed class CloudLEfCoreContextRegistration<TContext>
    where TContext : FrameworkDbContext
{
}
