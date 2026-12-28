using SqlSugar;

namespace CloudL.SqlSugar;

/// <summary>
/// 校验并固化 Guid 存储配置，供模块装配与启动校验使用。
/// </summary>
internal sealed class SqlSugarGuidStoragePlan
{
    private const string OptionPath = "SqlSugarOptions.GuidStorage";

    public SqlSugarGuidStoragePlan(DbType dbType, SqlSugarGuidStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        ValidateMode(nameof(options.Identifiers), options.Identifiers);
        ValidateMode(nameof(options.Audit), options.Audit);
        ValidateMode(nameof(options.RowVersion), options.RowVersion);

        DbType = dbType;
        Options = options;

        AnyBinary = options.Identifiers == SqlSugarGuidStorageMode.Binary16
            || options.Audit == SqlSugarGuidStorageMode.Binary16
            || options.RowVersion == SqlSugarGuidStorageMode.Binary16;

        // 这是达梦文本/二进制混合列的过渡兼容开关：其它 provider 使用原生 UUID 或文本 Guid，不存在“把残留 Guid 参数
        // 转成二进制”的语义。无论是否开启 Binary16，只要不在达梦 + Binary16 标识列配置下就明确失败，避免开关静默失效。
        if (options.ConvertRawSqlGuidParameters
            && (dbType != DbType.Dm || options.Identifiers != SqlSugarGuidStorageMode.Binary16))
        {
            throw new InvalidOperationException(
                $"{OptionPath}.ConvertRawSqlGuidParameters 仅支持达梦（Dm）且 Identifiers = Binary16 的配置。" +
                "该开关会把 SQL 中的 Guid 参数转成二进制，但仅凭参数无法可靠区分标识列与仍为文本的审计/RowVersion 列；" +
                "请先设置 Identifiers = Binary16，并让文本审计/并发令牌参数使用可识别的名称（如 @CreatedBy、@RowVersion）。");
        }

        // PostgreSQL / SQL Server 的 Guid 列本来就是 16 字节原生 UUID，Binary16 与 Char36 的实际列类型相同，
        // 不需要转换器，也不安装 SQL 重写。把它们保留为可配置的同义模式，避免误导性报错。
        if (dbType is DbType.PostgreSQL or DbType.SqlServer)
            return;

        if (dbType == DbType.Dm)
            return;

        if (!AnyBinary)
            return;

        if (dbType == DbType.MySql)
        {
            throw new InvalidOperationException(
                $"{OptionPath} 在 MySQL 上暂不支持 Binary16：MySQL 的 binary(16) 路径尚未完成真库集成验证，" +
                "当前版本不开放。请保持 Char36，或使用已验证的达梦（Dm）。");
        }

        throw new InvalidOperationException(
            $"{OptionPath} 在 {dbType} 上不支持 Binary16。当前仅达梦（Dm）以 RAW(16) + 转换器支持；" +
            "PostgreSQL / SQL Server 使用原生 UUID 类型，无需转换；MySQL 尚未完成真库验证。");
    }

    public DbType DbType { get; }

    public SqlSugarGuidStorageOptions Options { get; }

    /// <summary>是否至少有一个角色配置为 Binary16。</summary>
    public bool AnyBinary { get; }

    /// <summary>是否在达梦上启用了二进制 Guid 转换器。</summary>
    public bool UsesDmBinaryConverter => DbType == DbType.Dm && AnyBinary;

    /// <summary>是否需要安装 SQL 兼容重写（可空 Guid 比较和/或 raw SQL Guid 参数转换）。</summary>
    public bool RewritesSql => UsesDmBinaryConverter
        && (Options.NormalizeNullableGuidComparisons || Options.ConvertRawSqlGuidParameters);

    private static void ValidateMode(string propertyName, SqlSugarGuidStorageMode mode)
    {
        if (mode is not (SqlSugarGuidStorageMode.Char36 or SqlSugarGuidStorageMode.Binary16))
        {
            throw new InvalidOperationException(
                $"{OptionPath}.{propertyName} 的值无效：{(int)mode}。可选值：Char36（默认）或 Binary16。");
        }
    }
}
