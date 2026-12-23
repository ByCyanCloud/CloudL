namespace CloudL.Domain.Entities;

/// <summary>
/// 持久化实现共用的实体审计/并发字段变更规则。
/// </summary>
/// <remarks>
/// EF Core 通过变更跟踪、SqlSugar 通过显式写入调用这里，保证两边在“新增填谁、修改填什么、
/// 令牌何时推进”上的字段语义只有一份实现。具体何时调用仍由各持久化实现负责。
/// </remarks>
internal static class EntityLifecycle
{
    /// <summary>新增实体：写入创建时间，并在有当前用户时写入创建人。</summary>
    public static void MarkCreated(Entity entity, Guid? userId, DateTime now)
    {
        entity.SetCreatedAt(now);

        if (entity is IAuditable auditable && userId.HasValue)
            auditable.CreatedBy = userId;
    }

    /// <summary>修改实体：推进并发令牌，并按可审计契约刷新修改时间与修改人。</summary>
    public static void MarkModified(Entity entity, Guid? userId, DateTime now)
    {
        entity.RowVersion = Guid.NewGuid();

        if (entity is not IAuditable auditable)
            return;

        auditable.UpdatedAt = now;

        if (userId.HasValue)
            auditable.UpdatedBy = userId;
    }
}
