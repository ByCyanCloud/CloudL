using CloudL.Domain.Entities;
using CloudL.Domain.Repositories;
using CloudL.AspNetCore.Extensions;
using CloudL.EntityFrameworkCore;
using CloudL.EntityFrameworkCore.EntityConfigurations;
using CloudL.SqlSugar;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 注入时钟的宿主隔离：两个容器配置不同 <c>Time:Clock</c>，必须各写各的墙上钟，
/// 不能像进程级静态配置那样被后注册的一方覆盖。
/// </summary>
public class ClockInjectionTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2030, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EfAuditTimestamps_ShouldUseEachServiceProvidersInjectedClock()
    {
        await using var connectionA = new SqliteConnection("DataSource=:memory:");
        await using var connectionB = new SqliteConnection("DataSource=:memory:");
        await connectionA.OpenAsync();
        await connectionB.OpenAsync();

        // 两个容器都在任何实体保存之前构建完；旧实现会共享 CloudLTime 静态，后者覆盖前者。
        await using var providerA = BuildEfProvider(connectionA, "+08:00", clockRegisteredFirst: true);
        await using var providerB = BuildEfProvider(connectionB, "-05:00", clockRegisteredFirst: false);

        var itemA = await SaveAndUpdateEfAsync(providerA);
        var itemB = await SaveAndUpdateEfAsync(providerB);

        Assert.Equal(DateTimeKind.Unspecified, itemA.CreatedAt.Kind);
        Assert.Equal(new DateTime(2030, 6, 15, 20, 0, 0), itemA.CreatedAt);
        Assert.Equal(itemA.CreatedAt, itemA.UpdatedAt);

        Assert.Equal(DateTimeKind.Unspecified, itemB.CreatedAt.Kind);
        Assert.Equal(new DateTime(2030, 6, 15, 7, 0, 0), itemB.CreatedAt);
        Assert.Equal(itemB.CreatedAt, itemB.UpdatedAt);
    }

    [Fact]
    public async Task SqlSugarAuditTimestamps_ShouldUseEachServiceProvidersInjectedClock()
    {
        var connectionStringA = SharedConnection("clock-a");
        var connectionStringB = SharedConnection("clock-b");
        await using var keepAliveA = new SqliteConnection(connectionStringA);
        await using var keepAliveB = new SqliteConnection(connectionStringB);
        await keepAliveA.OpenAsync();
        await keepAliveB.OpenAsync();

        await using var providerA = BuildSqlSugarProvider(connectionStringA, "+08:00");
        await using var providerB = BuildSqlSugarProvider(connectionStringB, "-05:00");

        var itemA = await SaveAndUpdateSqlSugarAsync(providerA);
        var itemB = await SaveAndUpdateSqlSugarAsync(providerB);

        Assert.Equal(DateTimeKind.Unspecified, itemA.CreatedAt.Kind);
        Assert.Equal(new DateTime(2030, 6, 15, 20, 0, 0), itemA.CreatedAt);
        Assert.Equal(itemA.CreatedAt, itemA.UpdatedAt);

        Assert.Equal(DateTimeKind.Unspecified, itemB.CreatedAt.Kind);
        Assert.Equal(new DateTime(2030, 6, 15, 7, 0, 0), itemB.CreatedAt);
        Assert.Equal(itemB.CreatedAt, itemB.UpdatedAt);
    }

    private static ServiceProvider BuildEfProvider(
        SqliteConnection connection,
        string clock,
        bool clockRegisteredFirst)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedUtcTimeProvider(FixedUtcNow));

        if (clockRegisteredFirst)
        {
            services.AddCloudLTime(BuildConfiguration(clock));
            services.AddCloudLEntityFrameworkCore<ClockAuditDbContext>(options => options.UseSqlite(connection));
        }
        else
        {
            // 反过来注册也应由最后注册的时钟配置生效（不能再用 TryAdd 把配置时钟挡掉）。
            services.AddCloudLEntityFrameworkCore<ClockAuditDbContext>(options => options.UseSqlite(connection));
            services.AddCloudLTime(BuildConfiguration(clock));
        }

        return services.BuildServiceProvider();
    }

    private static async Task<ClockAuditItem> SaveAndUpdateEfAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ClockAuditDbContext>();
        await context.Database.EnsureCreatedAsync();

        var item = new ClockAuditItem { Name = "created" };
        context.Items.Add(item);
        await context.SaveChangesAsync();

        item.Name = "updated";
        await context.SaveChangesAsync();

        return item;
    }

    private static ServiceProvider BuildSqlSugarProvider(string connectionString, string clock)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new FixedUtcTimeProvider(FixedUtcNow));
        services.AddCloudLTime(BuildConfiguration(clock));
        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = connectionString;
            options.DbType = "Sqlite";
        });

        return services.BuildServiceProvider();
    }

    private static async Task<ClockAuditItem> SaveAndUpdateSqlSugarAsync(ServiceProvider provider)
    {
        provider.GetRequiredService<global::SqlSugar.ISqlSugarClient>().CodeFirst.InitTables<ClockAuditItem>();

        using var scope = provider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRepository<ClockAuditItem, Guid>>();

        var item = new ClockAuditItem { Name = "created" };
        await repository.AddAsync(item);
        item.Name = "updated";
        await repository.UpdateAsync(item);

        return item;
    }

    private static IConfiguration BuildConfiguration(string clock) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Time:Clock"] = clock
            })
            .Build();

    private static string SharedConnection(string name) =>
        $"DataSource=file:{name}-{Guid.NewGuid():N}?mode=memory&cache=shared";

    internal sealed class FixedUtcTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class ClockAuditDbContext : FrameworkDbContext
{
    public ClockAuditDbContext(DbContextOptions<ClockAuditDbContext> options)
        : base(options)
    {
    }

    public DbSet<ClockAuditItem> Items => Set<ClockAuditItem>();
}

public sealed class ClockAuditItem : AuditableEntity<Guid>
{
    public ClockAuditItem()
        : base(Guid.NewGuid())
    {
    }

    public string Name { get; set; } = string.Empty;
}

public sealed class ClockAuditItemConfiguration : AuditableEntityConfiguration<ClockAuditItem>
{
}
