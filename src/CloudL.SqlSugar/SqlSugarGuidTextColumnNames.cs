using System.Collections.Concurrent;

namespace CloudL.SqlSugar;

/// <summary>
/// 记录仍然按文本存储的 Guid 列（属性名与列名），供 raw SQL 参数兼容层跳过这些列。
/// 除标准的审计 / RowVersion 名称外，显式 <c>[SugarColumn(ColumnDataType = "CHAR(36)")]</c> opt-out 的 Guid 列
/// 也会在模型映射时登记；映射可能延迟到首次查询，登记表线程安全。
/// </summary>
internal sealed class SqlSugarGuidTextColumnNames
{
    private readonly ConcurrentDictionary<string, byte> _names = new(StringComparer.Ordinal);

    public void Add(string? name)
    {
        var normalized = Normalize(name);
        if (normalized.Length > 0)
            _names.TryAdd(normalized, 0);
    }

    public bool Contains(string? parameterName)
    {
        var normalized = Normalize(parameterName);
        if (normalized.Length == 0)
            return false;

        if (_names.ContainsKey(normalized))
            return true;

        // SqlSugar 表达式参数会追加数字后缀（例如 LegacyId0）；逐位去掉末尾数字后匹配登记的属性/列名。
        // 逐位匹配也覆盖“列名本身以数字结尾 + 追加后缀”的情况（例如 LegacyId2 -> LegacyId20）。
        var end = normalized.Length;
        while (end > 0 && char.IsDigit(normalized[end - 1]))
        {
            end--;
            if (end > 0 && _names.ContainsKey(normalized[..end]))
                return true;
        }

        return false;
    }

    /// <summary>去掉参数前缀、引号、下划线、连字符并转小写，使 <c>LegacyId</c> / <c>legacy_id</c> / <c>@LegacyId</c> 归为同一个名字。</summary>
    public static string Normalize(string? name)
    {
        var value = (name ?? string.Empty).Trim().TrimStart('@', ':').Trim('"', '\'', '[', ']');
        return value
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
    }
}
