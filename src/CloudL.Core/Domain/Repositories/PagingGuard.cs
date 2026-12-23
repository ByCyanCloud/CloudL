using CloudL.Domain.Shared.Constants;

namespace CloudL.Domain.Repositories;

/// <summary>
/// 仓储分页参数校验：DTO 校验只保护 HTTP 入口，直接调用仓储时也必须在 SQL 执行前拦住非法值。
/// </summary>
internal static class PagingGuard
{
    /// <summary>校验页码/页大小并返回可安全传给 Skip 的偏移量。</summary>
    public static int GetSkip(int pageIndex, int pageSize)
    {
        if (pageIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "pageIndex 必须大于等于 1。");

        if (pageSize < 1 || pageSize > AppConstants.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pageSize),
                pageSize,
                $"pageSize 必须在 1 到 {AppConstants.MaxPageSize} 之间。");
        }

        var skip = ((long)pageIndex - 1) * pageSize;
        if (skip > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "分页偏移量超出 Int32 范围。");

        return (int)skip;
    }
}
