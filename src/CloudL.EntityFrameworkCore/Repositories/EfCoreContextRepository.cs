using CloudL.Domain.Entities;

namespace CloudL.EntityFrameworkCore.Repositories;

/// <summary>基于指定 DbContext 的通用仓储（继承 <see cref="EfCoreRepository{TEntity, TKey}"/> 的全部能力）。</summary>
public class EfCoreContextRepository<TContext, TEntity, TKey>
    : EfCoreRepository<TEntity, TKey>, IContextRepository<TContext, TEntity, TKey>
    where TContext : FrameworkDbContext
    where TEntity : Entity<TKey>
    where TKey : notnull
{
    public EfCoreContextRepository(TContext dbContext)
        : base(dbContext)
    {
    }
}
