// ============================================================================
// 本文件由 CloudL 模板生成，属于「框架装配」部分。
// 升级 CloudL.* 包不会更新本文件（模板是复制，不是依赖）。
// 需要同步模板改进时，在框架仓库执行：
//     pwsh ./build/compare-template.ps1 -ProjectPath <你的项目根目录>
// ============================================================================
using CloudL.SqlSugar;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TemplateProject.Domain.Entities;
using TemplateProject.Domain.Repositories;
using TemplateProject.SqlSugar.Repositories;

namespace TemplateProject.SqlSugar;

/// <summary>
/// SqlSugar 层依赖注入注册（与 EntityFrameworkCore 版二选一，不能同时注册）。
/// </summary>
public static class ProjectSqlSugarModule
{
    /// <summary>
    /// 注册 SqlSugar 客户端、框架通用仓储/工作单元与业务专用仓储。
    /// </summary>
    /// <remarks>
    /// <para>数据库类型来自 <c>SqlSugar:DbType</c>（默认 PostgreSQL，对应模板默认连接串）。</para>
    /// <para><c>SqlSugar:EnableInitTables</c> 仅供开发期使用；生产请用版本化 SQL 脚本 +
    /// <c>SqlSugarMigrationRunner</c>（参见 CONTRACT.md 的 SqlSugar 章节）。</para>
    /// </remarks>
    public static IServiceCollection AddProjectSqlSugar(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "未配置数据库连接串：ConnectionStrings:Default。请在 appsettings、用户机密或环境变量中配置。");
        }

        var dbType = configuration["SqlSugar:DbType"];
        if (string.IsNullOrWhiteSpace(dbType))
            dbType = "PostgreSQL";

        var isAutoToUpper = ReadBool(configuration, "SqlSugar:IsAutoToUpper", true);
        var enableInitTables = ReadBool(configuration, "SqlSugar:EnableInitTables", false);
        var enableSqlLog = ReadBool(configuration, "SqlSugar:EnableSqlLog", false);

        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = connectionString;
            options.DbType = dbType;
            options.IsAutoToUpper = isAutoToUpper;
            options.EnableInitTables = enableInitTables;
            options.EnableSqlLog = enableSqlLog;

            if (enableInitTables)
            {
                options.InitTablesEntityTypes.Add(typeof(User));
                options.InitTablesEntityTypes.Add(typeof(Role));
                options.InitTablesEntityTypes.Add(typeof(UserRole));
            }
        });

        // 业务：专用仓储（负责角色关联的查询与写入，SqlSugar 不会追踪导航属性）
        services.AddScoped<IUserRepository, UserRepository>();

        return services;
    }

    private static bool ReadBool(IConfiguration configuration, string key, bool defaultValue) =>
        bool.TryParse(configuration[key], out var value) ? value : defaultValue;
}
