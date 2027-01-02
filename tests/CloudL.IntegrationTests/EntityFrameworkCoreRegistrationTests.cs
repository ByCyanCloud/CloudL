using CloudL.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>EF CloudL 注册重载的回归：允许从容器解析依赖来配置数据库。</summary>
public class EntityFrameworkCoreRegistrationTests
{
    [Fact]
    public async Task AddCloudLEntityFrameworkCore_WithServiceProviderOverload_ShouldResolveConfigurationFromServices()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddSingleton(connection);
        services.AddCloudLEntityFrameworkCore<PrimaryLedgerDbContext>((serviceProvider, options) =>
            options.UseSqlite(serviceProvider.GetRequiredService<SqliteConnection>()));

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PrimaryLedgerDbContext>();

        await context.Database.EnsureCreatedAsync();

        var entryId = Guid.NewGuid();
        context.LedgerEntries.Add(new LedgerEntry(entryId, "from-service-provider"));
        await context.SaveChangesAsync();

        var saved = await context.LedgerEntries.SingleAsync(item => item.Id == entryId);
        Assert.Equal("from-service-provider", saved.Name);
    }
}
