using CloudL.Domain.Repositories;
using CloudL.Domain.Shared.Persistence;
using CloudL.Domain.Shared.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SqlSugar;

namespace CloudL.SqlSugar;

/// <summary>
/// CloudL.SqlSugar 的依赖注入入口。
/// </summary>
public static class SqlSugarModule
{
    /// <summary>
    /// 注册 SqlSugar 客户端（<see cref="ISqlSugarClient"/>，线程安全）、列映射约定、仓储与工作单元。
    /// </summary>
    /// <remarks>
    /// <para><strong>互斥</strong>：若同一应用已经注册了 EF Core 持久化（<c>AddCloudLEntityFrameworkCore</c>），
    /// 本方法会<strong>立即抛异常</strong> —— 一个项目只允许一套 ORM，理由见 CONTRACT.md。</para>
    /// </remarks>
    /// <param name="services">服务集合。</param>
    /// <param name="configure">配置委托。</param>
    public static IServiceCollection AddCloudLSqlSugar(
        this IServiceCollection services,
        Action<SqlSugarOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new SqlSugarOptions();
        configure(options);

        return AddCloudLSqlSugarCore(services, options, configureConnection: null);
    }

    /// <summary>
    /// 注册 SqlSugar，并允许在框架默认配置完成后追加 <see cref="ConnectionConfig"/> 原生配置。
    /// </summary>
    /// <remarks>
    /// <para><paramref name="configureConnection"/> 在框架设置连接、列约定与 Guid 选项之后调用；
    /// 可追加 <see cref="ConnectionConfig.MoreSettings"/>、Aop 事件、外部服务等 SqlSugar 原生配置。
    /// 请<strong>修改现有对象</strong>（例如 <c>connection.AopEvents ??= new AopEvents()</c>）而不是整体替换
    /// 框架已配置的 <see cref="ConnectionConfig.ConfigureExternalServices"/>，否则会丢失列约定。</para>
    /// <para>若启用了达梦二进制 Guid 的 SQL 兼容重写，业务在钩子中设置的
    /// <see cref="AopEvents.OnExecutingChangeSql"/> 会与框架重写<strong>自动组合</strong>：
    /// 框架先做 Guid 兼容改写，再调用业务回调，因此不需要（也不应）手动保存框架回调。</para>
    /// </remarks>
    /// <param name="services">服务集合。</param>
    /// <param name="configure">SqlSugarOptions 配置委托。</param>
    /// <param name="configureConnection">框架默认配置完成后的 ConnectionConfig 扩展钩子。</param>
    public static IServiceCollection AddCloudLSqlSugar(
        this IServiceCollection services,
        Action<SqlSugarOptions> configure,
        Action<ConnectionConfig> configureConnection)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        ArgumentNullException.ThrowIfNull(configureConnection);

        var options = new SqlSugarOptions();
        configure(options);

        return AddCloudLSqlSugarCore(services, options, configureConnection);
    }

    /// <summary>
    /// 从配置节（默认 <c>SqlSugar</c>）绑定 <see cref="SqlSugarOptions"/> 并注册 SqlSugar。
    /// </summary>
    /// <remarks>
    /// <para>配置节中的 <c>ConnectionString</c> 优先；未配置时回退到 <c>ConnectionStrings:Default</c>。
    /// 可选 <paramref name="configure"/> 在绑定之后执行，可用于添加无法从配置绑定的
    /// <see cref="SqlSugarOptions.InitTablesEntityTypes"/> 或覆盖绑定值。</para>
    /// <para>例如：<c>SqlSugar:DbType=Dm</c>、<c>SqlSugar:GuidStorage:Identifiers=Binary16</c>。</para>
    /// </remarks>
    public static IServiceCollection AddCloudLSqlSugar(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<SqlSugarOptions>? configure = null,
        Action<ConnectionConfig>? configureConnection = null,
        string sectionName = SqlSugarOptions.SectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);

        var options = BindOptions(configuration, sectionName);
        configure?.Invoke(options);

        return AddCloudLSqlSugarCore(services, options, configureConnection);
    }

    /// <summary>
    /// 从指定名称的配置节绑定 <see cref="SqlSugarOptions"/> 并注册 SqlSugar。
    /// </summary>
    public static IServiceCollection AddCloudLSqlSugar(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);

        return AddCloudLSqlSugarCore(services, BindOptions(configuration, sectionName), configureConnection: null);
    }

    private static SqlSugarOptions BindOptions(IConfiguration configuration, string sectionName)
    {
        var options = new SqlSugarOptions();
        configuration.GetSection(sectionName).Bind(options);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            options.ConnectionString = configuration.GetConnectionString("Default") ?? string.Empty;

        return options;
    }

    private static IServiceCollection AddCloudLSqlSugarCore(
        IServiceCollection services,
        SqlSugarOptions options,
        Action<ConnectionConfig>? configureConnection)
    {
        EnsureNoOtherPersistenceProvider(services);

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            throw new InvalidOperationException("SqlSugar 连接字符串未配置（SqlSugarOptions.ConnectionString）。");

        var dbType = ParseDbType(options.DbType);
        var guidStoragePlan = new SqlSugarGuidStoragePlan(dbType, options.GuidStorage);
        var textGuidColumnNames = new SqlSugarGuidTextColumnNames();
        var conventions = new SqlSugarColumnConventions(dbType, options.GuidStorage, textGuidColumnNames);

        var connectionConfig = new ConnectionConfig
        {
            ConnectionString = options.ConnectionString,
            DbType = dbType,
            IsAutoCloseConnection = true,
            // 标识符大小写：SqlSugar 默认把标识符转成大写下发。达梦实例 CASE_SENSITIVE=1 且库表
            // 是小写时，转大写会让 ORM 报「无效的表或视图名」。是否关闭由业务显式设置 IsAutoToUpper。
            MoreSettings = new ConnMoreSettings { IsAutoToUpper = options.IsAutoToUpper },
            ConfigureExternalServices = new ConfigureExternalServices
            {
                // 实体的列类型/列名/可空性/主键/NotPersisted 约定全部在 SqlSugarColumnConventions 中维护。
                EntityService = conventions.Apply
            }
        };

        // 在框架默认配置完成后执行扩展钩子：业务可追加 SqlSugar 原生配置（AOP/MoreSettings/外部服务等）。
        configureConnection?.Invoke(connectionConfig);

        // 只有达梦启用二进制 Guid 转换器且需要兼容时才挂 SQL 重写；默认 Char36 项目不安装，行为与旧版一致。
        if (guidStoragePlan.RewritesSql)
        {
            var compatibility = new SqlSugarGuidCompatibility(options.GuidStorage, textGuidColumnNames);

            // 钩子可能已设置业务 AOP；先取出再组合，保证框架的 Guid 改写总在业务回调之前执行，
            // 业务通过普通赋值即可注册回调，无需知晓/保存框架内部回调。
            var userSqlRewrite = connectionConfig.AopEvents?.OnExecutingChangeSql;
            connectionConfig.AopEvents ??= new AopEvents();
            connectionConfig.AopEvents.OnExecutingChangeSql = (sql, parameters) =>
            {
                var rewritten = compatibility.Rewrite(sql, parameters);
                return userSqlRewrite is null
                    ? rewritten
                    : userSqlRewrite(rewritten.Key, rewritten.Value);
            };
        }

        services.AddSingleton(new PersistenceProvider(PersistenceProviderKind.SqlSugar));
        services.TryAddSingleton<ICloudLClock>(CloudLClock.Default);

        // SqlSugarScope 是线程安全实现，适合注册为单例；连接由 SqlSugar 自行管理
        services.AddSingleton<ISqlSugarClient>(serviceProvider =>
        {
            var scope = new SqlSugarScope(
                connectionConfig,
                client =>
                {
                    if (options.EnableSqlLog)
                    {
                        var logger = serviceProvider.GetService<ILoggerFactory>()?.CreateLogger("CloudL.SqlSugar");

                        client.Aop.OnLogExecuting = (sql, _) =>
                            logger?.LogDebug("SqlSugar 执行 SQL：{Sql}", sql);
                    }
                });

            // 仓储据此决定 DeleteAsync 是否改用主键表达式：默认 Char36 保留 Deleteable(entity) 的实体级 Data AOP。
            SqlSugarGuidStorageRegistry.Register(
                scope,
                guidStoragePlan.UsesDmBinaryConverter
                && options.GuidStorage.Identifiers == SqlSugarGuidStorageMode.Binary16);

            return scope;
        });

        // 通用仓储与工作单元（与 EF 版同一份契约）
        services.AddScoped(typeof(IRepository<,>), typeof(SqlSugarRepository<,>));
        services.AddScoped(typeof(ISqlSugarRepository<,>), typeof(SqlSugarRepository<,>));
        services.AddScoped<SqlSugarUnitOfWork>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<SqlSugarUnitOfWork>());

        // 把配置暴露给宿主服务（InitTables 需要它）
        services.AddSingleton(options);

        if (options.EnableInitTables)
        {
            // 开启却不给实体清单 = 什么都不会发生（此前正是这种静默失效），所以启动即失败
            if (options.InitTablesEntityTypes.Count == 0)
                throw new InvalidOperationException(
                    "SqlSugarOptions.EnableInitTables 已开启，但 InitTablesEntityTypes 为空 —— " +
                    "那样不会建任何表（静默失效）。请列出需要建表的实体类型，或关闭该选项。");

            services.AddHostedService<SqlSugarInitTablesHostedService>();
        }

        return services;
    }

    /// <summary>
    /// 互斥检查：发现已注册<strong>其它</strong>持久化实现时立即失败（启动即失败）。
    /// </summary>
    private static void EnsureNoOtherPersistenceProvider(IServiceCollection services)
    {
        var existing = services.FirstOrDefault(descriptor =>
            descriptor.ServiceType == typeof(PersistenceProvider));

        if (existing?.ImplementationInstance is PersistenceProvider provider
            && provider.Kind != PersistenceProviderKind.SqlSugar)
        {
            throw new InvalidOperationException(
                $"本应用已启用持久化实现：{provider.Kind}。" +
                "同一个项目只允许一套 ORM（否则会出现两套审计/事务/领域事件/迁移语义，导致数据不一致）。" +
                "请二选一：CloudL.EntityFrameworkCore 或 CloudL.SqlSugar。");
        }
    }

    /// <summary>解析数据库类型（含常见别名），无法识别时给出可操作的错误。</summary>
    private static DbType ParseDbType(string value)
    {
        var normalized = value?.Trim() switch
        {
            null or "" => "Dm",
            var v when v.Equals("Npgsql", StringComparison.OrdinalIgnoreCase) => "PostgreSQL",
            var v when v.Equals("MSSQL", StringComparison.OrdinalIgnoreCase) => "SqlServer",
            var v when v.Equals("MySQL", StringComparison.OrdinalIgnoreCase) => "MySql",
            var v => v
        };

        if (Enum.TryParse<DbType>(normalized, ignoreCase: true, out var dbType))
            return dbType;

        throw new InvalidOperationException(
            $"SqlSugarOptions.DbType 无法识别：'{value}'。请使用 SqlSugar.DbType 的枚举名，" +
            "例如 Dm（达梦）、PostgreSQL、SqlServer、MySql、Sqlite、Oracle。");
    }
}
