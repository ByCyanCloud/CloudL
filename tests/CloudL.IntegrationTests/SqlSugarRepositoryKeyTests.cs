using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CloudL.Domain.Entities;
using CloudL.SqlSugar;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 仓储的主键查询/删除已改为表达式条件（不再使用 InSingle / 内联字面量），这里守住非 Guid 主键的兼容性。
/// </summary>
public class SqlSugarRepositoryKeyTests : IDisposable
{
    private readonly SqliteConnection _keepAlive;
    private readonly ServiceProvider _provider;
    private readonly ISqlSugarClient _client;

    public SqlSugarRepositoryKeyTests()
    {
        var name = "mem_" + Guid.NewGuid().ToString("N");
        var connectionString = $"DataSource=file:{name}?mode=memory&cache=shared";

        _keepAlive = new SqliteConnection(connectionString);
        _keepAlive.Open();

        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = connectionString;
            options.DbType = "Sqlite";
        });

        _provider = services.BuildServiceProvider();
        _client = _provider.GetRequiredService<ISqlSugarClient>();
        _client.CodeFirst.InitTables<IntKeyRepositoryItem>();
        _client.CodeFirst.InitTables<StringKeyRepositoryItem>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _keepAlive.Dispose();
    }

    [Fact]
    public async Task IntKey_GetDeleteAndDeleteById_ShouldWork()
    {
        var repository = new SqlSugarRepository<IntKeyRepositoryItem, int>(_client);

        var item = new IntKeyRepositoryItem { Name = "int" };
        item.AssignId(42);
        await repository.AddAsync(item);

        var loaded = await repository.GetByIdAsync(42);
        Assert.NotNull(loaded);
        Assert.Equal("int", loaded!.Name);

        loaded.Name = "int-updated";
        await repository.UpdateAsync(loaded);
        await repository.DeleteAsync(loaded);
        Assert.Null(await repository.GetByIdAsync(42));

        var second = new IntKeyRepositoryItem { Name = "int-delete-by-id" };
        second.AssignId(43);
        await repository.AddAsync(second);
        await repository.DeleteByIdAsync(43);
        Assert.Null(await repository.GetByIdAsync(43));
    }

    [Fact]
    public async Task StringKey_GetAndDeleteById_ShouldWork()
    {
        var repository = new SqlSugarRepository<StringKeyRepositoryItem, string>(_client);

        var item = new StringKeyRepositoryItem { Name = "string" };
        item.AssignId("key-1");
        await repository.AddAsync(item);

        var loaded = await repository.GetByIdAsync("key-1");
        Assert.NotNull(loaded);
        Assert.Equal("string", loaded!.Name);

        await repository.DeleteByIdAsync("key-1");
        Assert.Null(await repository.GetByIdAsync("key-1"));
    }

    [Fact]
    public async Task DeleteAsync_DefaultChar36_ShouldPreserveSqlSugarDataAopCallbacks()
    {
        var operations = new List<DataFilterType>();

        _client.Aop.DataExecuting = (_, model) =>
        {
            if (model.OperationType == DataFilterType.DeleteByObject)
                operations.Add(model.OperationType);
        };
        _client.Aop.DataChangesExecuted = (_, model) =>
        {
            if (model.OperationType == DataFilterType.DeleteByObject)
                operations.Add(model.OperationType);
        };

        var repository = new SqlSugarRepository<IntKeyRepositoryItem, int>(_client);
        var item = new IntKeyRepositoryItem { Name = "data-aop" };
        item.AssignId(88);
        await repository.AddAsync(item);

        var loaded = await repository.GetByIdAsync(88);
        Assert.NotNull(loaded);

        await repository.DeleteAsync(loaded!);

        Assert.Equal(
            new[] { DataFilterType.DeleteByObject, DataFilterType.DeleteByObject },
            operations);
        Assert.Null(await repository.GetByIdAsync(88));
    }
}

public sealed class IntKeyRepositoryItem : Entity<int>
{
    public string Name { get; set; } = string.Empty;
}

public sealed class StringKeyRepositoryItem : Entity<string>
{
    public string Name { get; set; } = string.Empty;
}
