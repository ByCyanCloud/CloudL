using CloudL.Domain.Entities;
using CloudL.Domain.Repositories;
using CloudL.Domain.Shared.Exceptions;
using CloudL.EntityFrameworkCore;
using CloudL.EntityFrameworkCore.EntityConfigurations;
using CloudL.SqlSugar;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 同一组用例同时跑 EF 与 SqlSugar：验证两者共享的 <see cref="IRepository{TEntity,TKey}"/> /
/// <see cref="IUnitOfWork"/> 行为确实一致，而不是只分别验证“各自没坏”。
/// </summary>
public class RepositoryContractTests
{
    [Theory]
    [InlineData("EF")]
    [InlineData("SqlSugar")]
    public async Task Add_Get_Update_Delete_RoundTrip(string provider)
    {
        var environment = await ContractEnvironment.CreateAsync(provider);
        await using var _ = environment;
        var id = Guid.NewGuid();

        using (var scope = environment.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var item = new ContractItem(id, "initial");
            await repository.AddAsync(item);
            await unitOfWork.SaveChangesAsync();
        }

        using (var scope = environment.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var loaded = await repository.GetByIdAsync(id);
            Assert.NotNull(loaded);
            Assert.Equal("initial", loaded!.Name);

            loaded.Name = "updated";
            await repository.UpdateAsync(loaded);
            await unitOfWork.SaveChangesAsync();
        }

        using (var scope = environment.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var loaded = await repository.GetByIdAsync(id);
            Assert.NotNull(loaded);
            Assert.Equal("updated", loaded!.Name);

            await repository.DeleteAsync(loaded);
            await unitOfWork.SaveChangesAsync();
            Assert.Null(await repository.GetByIdAsync(id));
        }
    }

    [Theory]
    [InlineData("EF")]
    [InlineData("SqlSugar")]
    public async Task StaleUpdate_ShouldThrowConcurrencyConflict(string provider)
    {
        var environment = await ContractEnvironment.CreateAsync(provider);
        await using var _ = environment;
        var id = Guid.NewGuid();

        using (var seedScope = environment.Services.CreateScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
            var unitOfWork = seedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await repository.AddAsync(new ContractItem(id, "initial"));
            await unitOfWork.SaveChangesAsync();
        }

        using var firstScope = environment.Services.CreateScope();
        using var secondScope = environment.Services.CreateScope();
        var firstRepository = firstScope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
        var secondRepository = secondScope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
        var firstUnitOfWork = firstScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var secondUnitOfWork = secondScope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var first = await firstRepository.GetByIdAsync(id);
        var second = await secondRepository.GetByIdAsync(id);
        Assert.NotNull(first);
        Assert.NotNull(second);

        first!.Name = "first";
        await firstRepository.UpdateAsync(first);
        await firstUnitOfWork.SaveChangesAsync();

        second!.Name = "second";

        // SqlSugar 在 UpdateAsync 时就立即检测；EF 在 SaveChanges 时检测 —— 两种事务性更新路径都应抛同一业务异常。
        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
        {
            await secondRepository.UpdateAsync(second);
            await secondUnitOfWork.SaveChangesAsync();
        });

        using var verifyScope = environment.Services.CreateScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();
        var reloaded = await verifyRepository.GetByIdAsync(id);
        Assert.Equal("first", reloaded!.Name);
    }

    [Theory]
    [InlineData("EF", 0, 10)]
    [InlineData("EF", 1, 0)]
    [InlineData("EF", 1, 101)]
    [InlineData("SqlSugar", 0, 10)]
    [InlineData("SqlSugar", 1, 0)]
    [InlineData("SqlSugar", 1, 101)]
    public async Task GetPagedAsync_InvalidBounds_ShouldThrowBeforeQuerying(
        string provider,
        int pageIndex,
        int pageSize)
    {
        var environment = await ContractEnvironment.CreateAsync(provider);
        await using var _ = environment;
        using var scope = environment.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRepository<ContractItem, Guid>>();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => repository.GetPagedAsync(pageIndex, pageSize));
    }

    private sealed class ContractEnvironment : IAsyncDisposable
    {
        private readonly SqliteConnection _keepAlive;

        private ContractEnvironment(ServiceProvider services, SqliteConnection keepAlive)
        {
            Services = services;
            _keepAlive = keepAlive;
        }

        public ServiceProvider Services { get; }

        public static async Task<ContractEnvironment> CreateAsync(string provider)
        {
            var name = "contract_" + Guid.NewGuid().ToString("N");
            var connection = new SqliteConnection($"DataSource=file:{name}?mode=memory&cache=shared");
            await connection.OpenAsync();
            var services = new ServiceCollection();

            if (provider == "EF")
            {
                services.AddCloudLEntityFrameworkCore<ContractDbContext>(options => options.UseSqlite(connection));
                var serviceProvider = services.BuildServiceProvider();
                using var scope = serviceProvider.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ContractDbContext>().Database.EnsureCreatedAsync();
                return new ContractEnvironment(serviceProvider, connection);
            }

            services.AddCloudLSqlSugar(options =>
            {
                options.ConnectionString = connection.ConnectionString;
                options.DbType = "Sqlite";
            });
            var sqlSugarProvider = services.BuildServiceProvider();
            sqlSugarProvider.GetRequiredService<global::SqlSugar.ISqlSugarClient>()
                .CodeFirst.InitTables<ContractItem>();
            return new ContractEnvironment(sqlSugarProvider, connection);
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            await _keepAlive.DisposeAsync();
        }
    }
}

public sealed class ContractDbContext : FrameworkDbContext
{
    public ContractDbContext(DbContextOptions<ContractDbContext> options)
        : base(options)
    {
    }

    public DbSet<ContractItem> Items => Set<ContractItem>();
}

public sealed class ContractItem : Entity<Guid>
{
    // SqlSugar 的仓储泛型约束要求 new()；EF 可通过该构造后由模型赋值 Id。
    public ContractItem()
        : this(Guid.NewGuid(), string.Empty)
    {
    }

    public ContractItem(Guid id, string name)
        : base(id)
    {
        Name = name;
    }

    public string Name { get; set; } = string.Empty;
}

public sealed class ContractItemConfiguration : BaseEntityConfiguration<ContractItem, Guid>
{
}
