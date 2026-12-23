using CloudL.Domain.Entities;
using CloudL.Domain.Repositories;
using CloudL.EntityFrameworkCore;
using CloudL.EntityFrameworkCore.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 同一应用允许注册多个不同的 CloudL DbContext：首个注册的是兼容单 Context 的主 Context，
/// 后续 Context 通过绑定其类型的仓储/工作单元访问，不能覆盖主 Context 的默认 IRepository/IUnitOfWork。
/// </summary>
public class MultipleDbContextTests
{
    [Fact]
    public async Task SeparateContexts_ShouldUseIndependentRepositoriesAndTransactions()
    {
        await using var primaryConnection = new SqliteConnection("DataSource=:memory:");
        await using var secondaryConnection = new SqliteConnection("DataSource=:memory:");
        await primaryConnection.OpenAsync();
        await secondaryConnection.OpenAsync();

        var services = new ServiceCollection();
        services.AddCloudLEntityFrameworkCore<PrimaryLedgerDbContext>(options =>
            options.UseSqlite(primaryConnection));
        services.AddCloudLEntityFrameworkCore<SecondaryAnalyticsDbContext>(options =>
            options.UseSqlite(secondaryConnection));

        await using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var sp = scope.ServiceProvider;
            await sp.GetRequiredService<PrimaryLedgerDbContext>().Database.EnsureCreatedAsync();
            await sp.GetRequiredService<SecondaryAnalyticsDbContext>().Database.EnsureCreatedAsync();

            // 默认泛型仓储仍然属于第一个（主）Context。
            var defaultRepository = sp.GetRequiredService<IRepository<LedgerEntry, Guid>>();
            var defaultUnitOfWork = sp.GetRequiredService<IUnitOfWork>();
            await defaultRepository.AddAsync(new LedgerEntry(Guid.NewGuid(), "ledger"));
            await defaultUnitOfWork.SaveChangesAsync();

            // 次要 Context 必须用绑定 Context 类型的接口访问。
            var secondaryRepository =
                sp.GetRequiredService<IContextRepository<SecondaryAnalyticsDbContext, AnalyticsEvent, Guid>>();
            var secondaryUnitOfWork =
                sp.GetRequiredService<IContextUnitOfWork<SecondaryAnalyticsDbContext>>();
            await secondaryRepository.AddAsync(new AnalyticsEvent(Guid.NewGuid(), "analytics"));
            await secondaryUnitOfWork.SaveChangesAsync();

            // 同一个次要 Context 的回滚不影响主 Context 的数据；回滚后由新 scope 验证落库结果。
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                secondaryUnitOfWork.ExecuteInTransactionAsync(async _ =>
                {
                    await secondaryRepository.AddAsync(new AnalyticsEvent(Guid.NewGuid(), "rolled-back"));
                    throw new InvalidOperationException("rollback");
                }));
        }

        using (var verifyScope = provider.CreateScope())
        {
            var primary = verifyScope.ServiceProvider.GetRequiredService<PrimaryLedgerDbContext>();
            var secondary = verifyScope.ServiceProvider.GetRequiredService<SecondaryAnalyticsDbContext>();

            Assert.Equal(1, await primary.LedgerEntries.CountAsync());
            Assert.Equal(1, await secondary.AnalyticsEvents.CountAsync());
            Assert.Equal(0, await secondary.AnalyticsEvents.CountAsync(item => item.Name == "rolled-back"));
        }
    }

    [Fact]
    public void ContextSpecificRepository_ShouldResolvePrimaryContextToo()
    {
        var services = new ServiceCollection();
        services.AddCloudLEntityFrameworkCore<PrimaryLedgerDbContext>(options =>
            options.UseSqlite("DataSource=:memory:"));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<
            IContextRepository<PrimaryLedgerDbContext, LedgerEntry, Guid>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<
            IContextUnitOfWork<PrimaryLedgerDbContext>>());
    }
}

public sealed class PrimaryLedgerDbContext : FrameworkDbContext
{
    public PrimaryLedgerDbContext(DbContextOptions<PrimaryLedgerDbContext> options)
        : base(options)
    {
    }

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
}

public sealed class SecondaryAnalyticsDbContext : FrameworkDbContext
{
    public SecondaryAnalyticsDbContext(DbContextOptions<SecondaryAnalyticsDbContext> options)
        : base(options)
    {
    }

    public DbSet<AnalyticsEvent> AnalyticsEvents => Set<AnalyticsEvent>();
}

public sealed class LedgerEntry : Entity<Guid>
{
    private LedgerEntry()
    {
    }

    public LedgerEntry(Guid id, string name)
        : base(id)
    {
        Name = name;
    }

    public string Name { get; private set; } = string.Empty;
}

public sealed class AnalyticsEvent : Entity<Guid>
{
    private AnalyticsEvent()
    {
    }

    public AnalyticsEvent(Guid id, string name)
        : base(id)
    {
        Name = name;
    }

    public string Name { get; private set; } = string.Empty;
}
