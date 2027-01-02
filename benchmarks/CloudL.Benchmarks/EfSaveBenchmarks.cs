using BenchmarkDotNet.Attributes;
using CloudL.Domain.Entities;
using CloudL.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CloudL.Benchmarks;

[MemoryDiagnoser]
public class EfSaveBenchmarks
{
    private Context _db = null!;
    private Item _item = null!;

    [Params(10, 100, 1000)]
    public int Tracked { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _db = new(new DbContextOptionsBuilder<Context>().UseSqlite("Data Source=:memory:").Options);
        _db.Database.OpenConnection();
        _db.Database.EnsureCreated();
        for (var i = 0; i < Tracked; i++)
            _db.Items.Add(_item = new Item());
        _db.SaveChanges();
    }

    [Benchmark]
    public Task<int> NoChanges() => _db.SaveChangesAsync();

    [Benchmark]
    public Task<int> UpdateOne()
    {
        _item.Counter++;
        return _db.SaveChangesAsync();
    }

    [GlobalCleanup]
    public void Cleanup() => _db.Dispose();

    private sealed class Item : Entity<Guid>
    {
        public int Counter { get; set; }
    }

    private sealed class Context(DbContextOptions<Context> options) : FrameworkDbContext(options)
    {
        public DbSet<Item> Items => Set<Item>();
    }
}
