using CloudL.Domain.Entities;

namespace CloudL.EntityFrameworkCore.Repositories;

/// <summary>
/// 绑定到指定 DbContext 的仓储契约。多 DbContext 应用中，业务仓储/服务用它访问非默认 Context；
/// 单 Context 项目继续使用 <see cref="CloudL.Domain.Repositories.IRepository{TEntity, TKey}"/> 即可。
/// </summary>
public interface IContextRepository<TContext, TEntity, TKey> : IEfCoreRepository<TEntity, TKey>
    where TContext : FrameworkDbContext
    where TEntity : Entity<TKey>
    where TKey : notnull
{
}
