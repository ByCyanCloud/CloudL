namespace CloudL.EntityFrameworkCore.Repositories;

/// <summary>基于指定 DbContext 的工作单元（沿用 <see cref="EfCoreUnitOfWork"/> 的事务与事件语义）。</summary>
public class EfCoreContextUnitOfWork<TContext> : EfCoreUnitOfWork, IContextUnitOfWork<TContext>
    where TContext : FrameworkDbContext
{
    public EfCoreContextUnitOfWork(TContext dbContext)
        : base(dbContext)
    {
    }
}
