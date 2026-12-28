using System.Data;
using System.Text;
using System.Text.RegularExpressions;
using SqlSugar;
using DbType = System.Data.DbType;

namespace CloudL.SqlSugar;

/// <summary>
/// 达梦二进制 Guid 的两项 SQL 兼容：
/// (1) 转换器生成的 <c>x.NullableFk == null</c> 会变成 <c>col = @__guid_N</c> + NULL 参数，需要改写为 <c>IS NULL</c>；
/// (2) 过渡开关打开时，把 raw SQL 的 Guid 参数转为 16 字节大端二进制，并跳过仍为文本的 Guid 列
/// （审计 / RowVersion 按名称规则，显式 opt-out 列按模型映射时登记的属性名 / 列名）。
/// </summary>
internal sealed class SqlSugarGuidCompatibility
{
    private static readonly Regex RowVersionParameterName = new(
        @"^(?:expected|current|original|old|new)?rowversion(?:value|token)?\d*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AuditParameterName = new(
        @"^(?:created|updated)by(?:id|userid)?\d*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly bool _normalizeNullableComparisons;
    private readonly bool _convertRawSqlParameters;
    private readonly bool _rowVersionIsText;
    private readonly bool _auditIsText;
    private readonly SqlSugarGuidTextColumnNames _textGuidColumnNames;

    public SqlSugarGuidCompatibility(
        SqlSugarGuidStorageOptions options,
        SqlSugarGuidTextColumnNames? textGuidColumnNames = null)
    {
        _normalizeNullableComparisons = options.NormalizeNullableGuidComparisons;
        _convertRawSqlParameters = options.ConvertRawSqlGuidParameters;
        _rowVersionIsText = options.RowVersion == SqlSugarGuidStorageMode.Char36;
        _auditIsText = options.Audit == SqlSugarGuidStorageMode.Char36;
        _textGuidColumnNames = textGuidColumnNames ?? new SqlSugarGuidTextColumnNames();
    }

    /// <summary>SqlSugar <c>OnExecutingChangeSql</c> 回调。</summary>
    public KeyValuePair<string, SugarParameter[]> Rewrite(string sql, SugarParameter[] parameters)
    {
        parameters ??= [];

        if (parameters.Length > 0 && _convertRawSqlParameters)
            ConvertRawSqlGuidParameters(parameters);

        if (parameters.Length > 0 && _normalizeNullableComparisons)
            return NormalizeNullableComparisons(sql, parameters);

        return new KeyValuePair<string, SugarParameter[]>(sql, parameters);
    }

    private void ConvertRawSqlGuidParameters(SugarParameter[] parameters)
    {
        foreach (var parameter in parameters)
        {
            if (parameter is null || parameter.Value is not Guid guid)
                continue;

            if (IsTextGuidParameter(parameter.ParameterName))
                continue;

            parameter.Value = GuidBinaryConverter.ToBytes(guid);
            parameter.DbType = DbType.Binary;
            parameter.Size = GuidBinaryConverter.ByteLength;
        }
    }

    private bool IsTextGuidParameter(string? parameterName)
    {
        if (_textGuidColumnNames.Contains(parameterName))
            return true;

        var normalized = SqlSugarGuidTextColumnNames.Normalize(parameterName);
        if (normalized.Length == 0)
            return false;

        if (_rowVersionIsText && RowVersionParameterName.IsMatch(normalized))
            return true;

        if (_auditIsText && AuditParameterName.IsMatch(normalized))
            return true;

        return false;
    }

    private static KeyValuePair<string, SugarParameter[]> NormalizeNullableComparisons(
        string sql,
        SugarParameter[] parameters)
    {
        if (string.IsNullOrEmpty(sql))
            return new KeyValuePair<string, SugarParameter[]>(sql, parameters);

        List<string>? nullParameterNames = null;

        foreach (var parameter in parameters)
        {
            if (parameter is null || parameter.Value is not (null or DBNull))
                continue;

            var rawName = TrimParameterName(parameter.ParameterName);
            if (!rawName.StartsWith("__guid_", StringComparison.OrdinalIgnoreCase))
                continue;

            (nullParameterNames ??= []).Add(rawName);
        }

        if (nullParameterNames is null)
            return new KeyValuePair<string, SugarParameter[]>(sql, parameters);

        var whereRanges = FindWhereRanges(sql);
        if (whereRanges.Count == 0)
            return new KeyValuePair<string, SugarParameter[]>(sql, parameters);

        // 只在 WHERE 条件范围内改写（包括包装查询和 CTE 里的 WHERE）；SET 赋值、VALUES、ON 等子句不受影响。
        var builder = new StringBuilder(sql.Length);
        var cursor = 0;

        foreach (var range in whereRanges)
        {
            if (range.Start > cursor)
                builder.Append(sql, cursor, range.Start - cursor);

            var segment = sql[range.Start..range.End];

            foreach (var name in nullParameterNames.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var escaped = Regex.Escape(name);

                segment = Regex.Replace(
                    segment,
                    $@"(?<![<>!=])=[ \t\r\n]*[@:]?{escaped}(?![\w])",
                    " IS NULL ",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

                segment = Regex.Replace(
                    segment,
                    $@"(?<![<>!])(?:<>|!=)[ \t\r\n]*[@:]?{escaped}(?![\w])",
                    " IS NOT NULL ",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            builder.Append(segment);
            cursor = range.End;
        }

        if (cursor < sql.Length)
            builder.Append(sql, cursor, sql.Length - cursor);

        return new KeyValuePair<string, SugarParameter[]>(builder.ToString(), parameters);
    }

    private static string TrimParameterName(string? parameterName) =>
        (parameterName ?? string.Empty).Trim().TrimStart('@', ':');

    private static readonly string[] WhereTerminators =
    [
        "HAVING", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR",
        "RETURNING", "OPTION", "WINDOW", "INTO", "SET", "SELECT", "UPDATE", "DELETE", "INSERT",
        "MERGE", "VALUES"
    ];

    /// <summary>
    /// 找出所有 WHERE 条件范围（忽略字符串、带引号标识符与注释中的内容）。WHERE 可以位于包装查询、CTE 或
    /// 子查询的括号内；范围在匹配的右括号、同层的 GROUP BY / ORDER BY / HAVING / UNION / LIMIT 等子句处结束。
    /// </summary>
    private static List<(int Start, int End)> FindWhereRanges(string sql)
    {
        var ranges = new List<(int Start, int End)>();
        var starts = new Stack<int>();
        var depths = new Stack<int>();
        var depth = 0;
        var index = 0;

        while (index < sql.Length)
        {
            var current = sql[index];

            if (current is '\'' or '"')
            {
                index = SkipQuoted(sql, index, current);
                continue;
            }

            if (current == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
            {
                index += 2;
                while (index < sql.Length && sql[index] is not ('\r' or '\n'))
                    index++;
                continue;
            }

            if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
            {
                index += 2;
                while (index + 1 < sql.Length && !(sql[index] == '*' && sql[index + 1] == '/'))
                    index++;
                index = Math.Min(index + 2, sql.Length);
                continue;
            }

            if (current == '(')
            {
                depth++;
                index++;
                continue;
            }

            if (current == ')')
            {
                while (depths.Count > 0 && depths.Peek() == depth)
                {
                    ranges.Add((starts.Pop(), index));
                    depths.Pop();
                }

                if (depth > 0)
                    depth--;
                index++;
                continue;
            }

            if (IsKeywordAt(sql, index, "WHERE"))
            {
                starts.Push(index);
                depths.Push(depth);
                index += "WHERE".Length;
                continue;
            }

            if (depths.Count > 0
                && depths.Peek() == depth
                && TryGetWhereTerminatorLength(sql, index, out var terminatorLength))
            {
                ranges.Add((starts.Pop(), index));
                depths.Pop();
                index += terminatorLength;
                continue;
            }

            index++;
        }

        while (starts.Count > 0)
            ranges.Add((starts.Pop(), sql.Length));

        ranges.Sort((left, right) => left.Start.CompareTo(right.Start));

        var merged = new List<(int Start, int End)>(ranges.Count);

        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                if (range.End > merged[^1].End)
                    merged[^1] = (merged[^1].Start, range.End);
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    private static bool TryGetWhereTerminatorLength(string sql, int index, out int length)
    {
        if (IsKeywordAt(sql, index, "GROUP") && IsKeywordAfterWhitespace(sql, index + "GROUP".Length, "BY"))
        {
            length = "GROUP".Length;
            return true;
        }

        if (IsKeywordAt(sql, index, "ORDER") && IsKeywordAfterWhitespace(sql, index + "ORDER".Length, "BY"))
        {
            length = "ORDER".Length;
            return true;
        }

        foreach (var keyword in WhereTerminators)
        {
            if (IsKeywordAt(sql, index, keyword))
            {
                length = keyword.Length;
                return true;
            }
        }

        length = 0;
        return false;
    }

    private static bool IsKeywordAfterWhitespace(string sql, int index, string keyword)
    {
        while (index < sql.Length && char.IsWhiteSpace(sql[index]))
            index++;

        return IsKeywordAt(sql, index, keyword);
    }

    private static int SkipQuoted(string sql, int index, char quote)
    {
        index++;

        while (index < sql.Length)
        {
            if (sql[index] != quote)
            {
                index++;
                continue;
            }

            if (index + 1 < sql.Length && sql[index + 1] == quote)
            {
                index += 2;
                continue;
            }

            return index + 1;
        }

        return index;
    }

    private static bool IsKeywordAt(string sql, int index, string keyword)
    {
        if (index + keyword.Length > sql.Length)
            return false;

        if (string.Compare(sql, index, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) != 0)
            return false;

        var before = index - 1;
        if (before >= 0 && IsIdentifierChar(sql[before]))
            return false;

        var after = index + keyword.Length;
        return after >= sql.Length || !IsIdentifierChar(sql[after]);
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';
}
