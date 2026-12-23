using System;
using CloudL.Domain.Entities;
using CloudL.EntityFrameworkCore;
using CloudL.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 回归测试：框架"时间列一律不带时区"的约定，由提供程序包通过
/// <see cref="CloudLModelConventionsExtension"/> 挂载；核心不再按 ProviderName 识别数据库。
/// </summary>
/// <remarks>
/// <para>
/// 断言是有效的：Npgsql 对 <see cref="DateTime"/> 的默认映射是 <c>timestamp with time zone</c>，
/// 而 Sqlite 模型栈默认是 <c>TEXT</c> —— 拿到期望值只可能来自提供程序的显式约定。
/// </para>
/// <para>
/// 达梦侧刻意<strong>不调用 <c>UseCloudLDm</c></strong>：达梦官方 EF Core 9 版提供程序
/// （DM.Microsoft.EntityFrameworkCore 9.0.0.x）在 EF Core 10 上<strong>调用即抛
/// <see cref="MissingMethodException"/></strong>，根本走不到模型构建；这里直接调用与
/// <c>UseCloudLDm</c> 共用的内部约定挂载方法，在 SQLite 模型栈上验证同一份列映射代码，全程不连库。
/// </para>
/// <para>
/// 另外，EF Core 的模型按<strong>上下文类型</strong>缓存，同一个上下文类型不能用于两个提供程序，
/// 因此这里用两个派生上下文，各构建一次模型。
/// </para>
/// </remarks>
public class ProviderTimeColumnConventionTests
{
    [Fact]
    public void DmProvider_DateTimeColumns_ShouldUseTimestamp()
    {
        var optionsBuilder = new DbContextOptionsBuilder<DmTimeColumnDbContext>();
        optionsBuilder.UseSqlite("DataSource=:memory:");
        optionsBuilder.UseCloudLDmModelConventions();

        using var context = new DmTimeColumnDbContext(optionsBuilder.Options);

        Assert.Equal("TIMESTAMP", ColumnType(context, nameof(TimeColumnItem.Moment)));
        Assert.Equal("TIMESTAMP", ColumnType(context, nameof(TimeColumnItem.OptionalMoment)));
    }

    [Fact]
    public void NpgsqlProvider_DateTimeColumns_ShouldUseTimestampWithoutTimeZone()
    {
        // 这一侧用真实提供程序（Npgsql），同样不连库：只构建模型。
        var optionsBuilder = new DbContextOptionsBuilder<NpgsqlTimeColumnDbContext>();
        optionsBuilder.UseCloudLPostgreSql("Host=model-only;Port=5432;Database=model-only;Username=model-only;Password=model-only");

        using var context = new NpgsqlTimeColumnDbContext(optionsBuilder.Options);

        Assert.Equal("timestamp without time zone", ColumnType(context, nameof(TimeColumnItem.Moment)));
        Assert.Equal("timestamp without time zone", ColumnType(context, nameof(TimeColumnItem.OptionalMoment)));
    }

    [Fact]
    public void ProviderExtension_ShouldApplyWithoutProviderNameBranch()
    {
        // 用默认映射为 TEXT 的 Sqlite 证明：约定只来自 CloudLModelConventionsExtension，
        // 新数据库不需要修改 FrameworkDbContext。
        var optionsBuilder = new DbContextOptionsBuilder<CustomConventionTimeColumnDbContext>();
        optionsBuilder.UseSqlite("DataSource=:memory:");
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(
            new CloudLModelConventionsExtension("TestOnly", conventions =>
            {
                conventions.Properties<DateTime>().HaveColumnType("CUSTOM_TIMESTAMP");
                conventions.Properties<DateTime?>().HaveColumnType("CUSTOM_TIMESTAMP");
            }));

        using var context = new CustomConventionTimeColumnDbContext(optionsBuilder.Options);

        Assert.Equal("CUSTOM_TIMESTAMP", ColumnType(context, nameof(TimeColumnItem.Moment)));
        Assert.Equal("CUSTOM_TIMESTAMP", ColumnType(context, nameof(TimeColumnItem.OptionalMoment)));
    }

    private static string? ColumnType(DbContext context, string propertyName)
    {
        var entityType = context.Model.FindEntityType(typeof(TimeColumnItem));
        Assert.NotNull(entityType);

        var property = entityType!.FindProperty(propertyName);
        Assert.NotNull(property);

        return property!.GetColumnType();
    }
}

/// <summary>测试实体：同时覆盖 <see cref="DateTime"/> 与 <see cref="Nullable{DateTime}"/> 两种属性。</summary>
public sealed class TimeColumnItem : Entity<Guid>
{
    public DateTime Moment { get; set; }

    public DateTime? OptionalMoment { get; set; }
}

/// <summary>达梦（DM）侧的最小派生上下文。</summary>
public sealed class DmTimeColumnDbContext : FrameworkDbContext
{
    public DmTimeColumnDbContext(DbContextOptions<DmTimeColumnDbContext> options)
        : base(options)
    {
    }

    public DbSet<TimeColumnItem> Items => Set<TimeColumnItem>();
}

/// <summary>PostgreSQL（Npgsql）侧的最小派生上下文。</summary>
public sealed class NpgsqlTimeColumnDbContext : FrameworkDbContext
{
    public NpgsqlTimeColumnDbContext(DbContextOptions<NpgsqlTimeColumnDbContext> options)
        : base(options)
    {
    }

    public DbSet<TimeColumnItem> Items => Set<TimeColumnItem>();
}

/// <summary>不经过任何具体提供程序包，只靠 <see cref="CloudLModelConventionsExtension"/> 挂自定义约定的上下文。</summary>
public sealed class CustomConventionTimeColumnDbContext : FrameworkDbContext
{
    public CustomConventionTimeColumnDbContext(DbContextOptions<CustomConventionTimeColumnDbContext> options)
        : base(options)
    {
    }

    public DbSet<TimeColumnItem> Items => Set<TimeColumnItem>();
}
