using CloudL.Domain.Repositories;

namespace CloudL.EntityFrameworkCore.Repositories;

/// <summary>绑定到指定 DbContext 的工作单元；多 DbContext 应用中用于隔离事务边界。</summary>
public interface IContextUnitOfWork<TContext> : IUnitOfWork
    where TContext : FrameworkDbContext
{
}
