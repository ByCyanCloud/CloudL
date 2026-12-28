namespace CloudL.SqlSugar;

/// <summary>
/// Guid 列的存储格式。
/// </summary>
public enum SqlSugarGuidStorageMode
{
    /// <summary>
    /// 框架既有行为：达梦 / MySQL 使用 36 位字符类型，PostgreSQL / SQL Server 使用原生 UUID 类型。
    /// </summary>
    Char36 = 0,

    /// <summary>
    /// 16 字节二进制：达梦使用 <c>RAW(16)</c> 并启用转换器；PostgreSQL / SQL Server 保持原生 UUID 类型。
    /// 字节序为 RFC 4122 大端序，与 <see cref="Guid.ToByteArray(bool)"/> 及
    /// <c>new Guid(bytes, bigEndian: true)</c> 的 <c>bigEndian: true</c> 一致。
    /// </summary>
    Binary16 = 1
}

/// <summary>
/// SqlSugar 的 Guid 列存储配置。按列的用途分别设置，默认全部保持 <see cref="SqlSugarGuidStorageMode.Char36"/>，
/// 因此不配置时与历史版本行为一致。
/// </summary>
/// <remarks>
/// <para><see cref="Identifiers"/> 覆盖主键、外键以及其它业务 Guid / Guid? 列；
/// 主键与外键必须共用同一模式，否则关联列两侧类型不一致。</para>
/// <para><see cref="Audit"/> 只覆盖 <c>CreatedBy</c> / <c>UpdatedBy</c>（也按 <c>created_by</c> / <c>updated_by</c>
/// 列名识别）；<see cref="RowVersion"/> 只覆盖 <c>RowVersion</c>（也按 <c>row_version</c> 列名识别）。
/// 这两类列默认保持文本，允许显式改为二进制。</para>
/// <para>在对应角色启用 <see cref="SqlSugarGuidStorageMode.Binary16"/> 时，作者显式写了
/// <c>[SugarColumn(ColumnDataType = "...")]</c> 仍以作者声明为准：声明为非二进制类型即退出二进制映射；
/// 声明为 <c>RAW(16)</c> / <c>BINARY(16)</c> / <c>VARBINARY(16)</c> 时仍启用转换器；其它二进制长度或
/// <c>BLOB</c> 会在模型映射时抛错。角色保持
/// <see cref="SqlSugarGuidStorageMode.Char36"/> 时不会自动启用二进制转换器，以保持默认行为不变。
/// 框架不会自动修改数据库表结构，已有库的 DDL 与数据迁移由业务脚本负责。</para>
/// </remarks>
public sealed class SqlSugarGuidStorageOptions
{
    /// <summary>主键与业务 Guid / Guid? 标识列（外键、引用 ID）的存储模式，默认 <see cref="SqlSugarGuidStorageMode.Char36"/>。</summary>
    public SqlSugarGuidStorageMode Identifiers { get; set; } = SqlSugarGuidStorageMode.Char36;

    /// <summary><c>CreatedBy</c> / <c>UpdatedBy</c> 的存储模式，默认 <see cref="SqlSugarGuidStorageMode.Char36"/>。</summary>
    public SqlSugarGuidStorageMode Audit { get; set; } = SqlSugarGuidStorageMode.Char36;

    /// <summary><c>RowVersion</c> 乐观锁令牌的存储模式，默认 <see cref="SqlSugarGuidStorageMode.Char36"/>。</summary>
    public SqlSugarGuidStorageMode RowVersion { get; set; } = SqlSugarGuidStorageMode.Char36;

    /// <summary>
    /// 是否重写转换器生成的可空 Guid 比较，默认 <c>true</c>。SqlSugar 会把
    /// <c>x.NullableFk == null</c> 生成为 <c>col = @__guid_N</c> 加 NULL 参数（三值逻辑下永不匹配）；
    /// 开启后框架只在 WHERE 条件范围内把值为 NULL 的转换器参数改写为 <c>IS NULL</c> / <c>IS NOT NULL</c>
    /// （包括包装查询、CTE 与子查询中的 WHERE，不触碰 SET 赋值）。
    /// 仅在达梦启用二进制转换器时生效；默认 Char36 配置不会安装该重写。
    /// </summary>
    public bool NormalizeNullableGuidComparisons { get; set; } = true;

    /// <summary>
    /// 过渡兼容开关：是否把 raw SQL（以及未被列转换器接管的 ORM 参数）中的 <see cref="Guid"/> 参数按二进制写入，默认 <c>false</c>。
    /// 仅支持达梦且 <see cref="Identifiers"/> 为 <see cref="SqlSugarGuidStorageMode.Binary16"/>，其它配置启动失败。
    /// 仍为文本存储的审计 / RowVersion 参数按名称识别并跳过（例如 <c>@CreatedBy</c>、<c>@RowVersion</c>、
    /// <c>@ExpectedRowVersion</c>），模型映射时登记的显式 opt-out 文本 Guid 列也会跳过；新代码建议直接传二进制参数
    /// 或使用框架仓储/表达式查询。
    /// </summary>
    public bool ConvertRawSqlGuidParameters { get; set; }
}
