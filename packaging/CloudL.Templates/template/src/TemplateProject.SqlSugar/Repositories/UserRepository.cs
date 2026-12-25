using CloudL.Application.Contracts.IServices;
using CloudL.Domain.Shared.Time;
using CloudL.SqlSugar;
using TemplateProject.Domain.Entities;
using TemplateProject.Domain.Repositories;

namespace TemplateProject.SqlSugar.Repositories;

/// <summary>
/// 用户仓储实现：SqlSugar 没有 EF 的导航属性追踪/延迟加载，
/// 因此角色关联需要显式查询，并在新增/删除用户时同步维护关联表。
/// </summary>
public class UserRepository : SqlSugarRepository<User, Guid>, IUserRepository
{
    public UserRepository(
        global::SqlSugar.ISqlSugarClient client,
        SqlSugarUnitOfWork? unitOfWork = null,
        ICurrentUser? currentUser = null,
        ICloudLClock? clock = null)
        : base(client, unitOfWork, currentUser, clock)
    {
    }

    /// <inheritdoc />
    public override async Task<User> AddAsync(User entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await base.AddAsync(entity, cancellationToken).ConfigureAwait(false);

        if (entity.UserRoles.Count > 0)
        {
            await Client.Insertable(entity.UserRoles.ToList())
                .ExecuteCommandAsync()
                .ConfigureAwait(false);
        }

        return entity;
    }

    /// <inheritdoc />
    public override async Task DeleteAsync(User entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        // 先清理关联表（模板没有数据库级外键级联；EF 版由 EF 配置负责级联删除）
        await Client.Deleteable<UserRole>()
            .Where(userRole => userRole.UserId == entity.Id)
            .ExecuteCommandAsync()
            .ConfigureAwait(false);

        await base.DeleteAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<User?> GetByIdWithRolesAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (user is null)
            return null;

        await LoadRolesAsync(user, cancellationToken).ConfigureAwait(false);
        return user;
    }

    /// <inheritdoc />
    public async Task<User?> FindByUserNameWithRolesAsync(
        string userName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await FindSingleAsync(
            item => item.UserName == userName,
            cancellationToken).ConfigureAwait(false);
        if (user is null)
            return null;

        await LoadRolesAsync(user, cancellationToken).ConfigureAwait(false);
        return user;
    }

    private async Task LoadRolesAsync(User user, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var roles = await Client.Queryable<UserRole>()
            .InnerJoin<Role>((userRole, role) => userRole.RoleId == role.Id)
            .Where((userRole, role) => userRole.UserId == user.Id)
            .Select((userRole, role) => role)
            .ToListAsync()
            .ConfigureAwait(false);

        foreach (var role in roles)
        {
            user.AssignRole(role);
        }
    }
}
