using CloudL.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CloudL.EntityFrameworkCore.Extensions;

/// <summary>
/// PostgreSQL（Npgsql）数据库配置。
/// </summary>
public static class PostgreSqlDbContextOptionsExtensions
{
    /// <summary>
    /// 使用 PostgreSQL 作为数据库提供程序。
    /// </summary>
    /// <remarks>
    /// 需要引用 <c>CloudL.EntityFrameworkCore.PostgreSql</c> 包。
    /// 换 SQL Server 只需把包换成 <c>CloudL.EntityFrameworkCore.SqlServer</c>，
    /// 并把这里改成 <c>UseCloudLSqlServer</c> —— 框架核心包不需要任何改动。
    /// </remarks>
    public static DbContextOptionsBuilder UseCloudLPostgreSql(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        optionsBuilder.UseNpgsql(connectionString);
        return optionsBuilder.UseCloudLPostgreSqlModelConventions();
    }

    /// <summary>只挂载 PostgreSQL 的 CloudL 模型约定（供组合自定义数据库配置与测试使用）。</summary>
    internal static DbContextOptionsBuilder UseCloudLPostgreSqlModelConventions(
        this DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);

        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(
            new CloudLModelConventionsExtension("PostgreSql", conventions =>
            {
                // Npgsql 默认把 DateTime 映射成 timestamptz（带时区）；框架不存储时区。
                conventions.Properties<DateTime>().HaveColumnType("timestamp without time zone");
                conventions.Properties<DateTime?>().HaveColumnType("timestamp without time zone");
            }));

        return optionsBuilder;
    }
}
