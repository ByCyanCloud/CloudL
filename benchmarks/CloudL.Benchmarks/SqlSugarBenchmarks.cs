using BenchmarkDotNet.Attributes;
using CloudL.Domain.Entities;
using CloudL.SqlSugar;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace CloudL.Benchmarks;

[MemoryDiagnoser]
public class SqlSugarBenchmarks
{
    private SqliteConnection _connection = null!;
    private ServiceProvider _provider = null!;
    private SqlSugarRepository<SugarItem, Guid> _repository = null!;
    private SugarItem _item = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        var connectionString = $"DataSource=file:bench_{Guid.NewGuid():N}?mode=memory&cache=shared";
        _connection = new(connectionString);
        _connection.Open();
        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = connectionString;
            options.DbType = "Sqlite";
        });
        _provider = services.BuildServiceProvider();
        var client = _provider.GetRequiredService<ISqlSugarClient>();
        client.CodeFirst.InitTables<SugarItem>();
        _repository = new(client);
        _item = new SugarItem { Moment = DateTime.UnixEpoch };
        await _repository.AddAsync(_item);
        _item = await _repository.GetByIdAsync(_item.Id) ?? throw new InvalidOperationException("未找到初始化记录");
    }

    [Benchmark]
    public Task<SugarItem?> GetById() => _repository.GetByIdAsync(_item.Id);

    [Benchmark]
    public Task UpdateUtc()
    {
        _item.Moment = DateTime.UnixEpoch;
        return _repository.UpdateAsync(_item);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _provider.Dispose();
        _connection.Dispose();
    }
}

public sealed class SugarItem : Entity<Guid>
{
    public DateTime? Moment { get; set; }
}
