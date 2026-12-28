using System.Reflection;
using System.Text.RegularExpressions;
using CloudL.Domain.Entities;
using CloudL.Domain.Shared.Constants;
using CloudL.Domain.Shared.Persistence;
using SqlSugar;

namespace CloudL.SqlSugar;

/// <summary>
/// SqlSugar 的列映射约定：把框架实体基类字段、时间/字符串/Guid 类型、显式 [SugarColumn] 的处理集中在一处。
/// 从 DI 注册模块中剥离，便于独立测试与维护；<see cref="SqlSugarModule"/> 只负责装配。
/// </summary>
internal sealed class SqlSugarColumnConventions
{
    private readonly DbType _dbType;
    private readonly SqlSugarGuidStorageOptions _guidStorage;
    private readonly SqlSugarGuidTextColumnNames _textGuidColumnNames;

    private static readonly Regex SixteenByteBinaryTypePattern = new(
        @"^(?:RAW|BINARY|VARBINARY)\s*\(\s*16\s*\)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public SqlSugarColumnConventions(
        DbType dbType,
        SqlSugarGuidStorageOptions guidStorage,
        SqlSugarGuidTextColumnNames? textGuidColumnNames = null)
    {
        _dbType = dbType;
        _guidStorage = guidStorage ?? throw new ArgumentNullException(nameof(guidStorage));
        _textGuidColumnNames = textGuidColumnNames ?? new SqlSugarGuidTextColumnNames();
    }

    /// <summary>SqlSugar <c>ConfigureExternalServices.EntityService</c> 回调本体。</summary>
    public void Apply(PropertyInfo property, EntityColumnInfo column)
    {
        var sugarColumn = property.GetCustomAttribute<SugarColumn>();
        var explicitType = sugarColumn?.ColumnDataType;
        var hasExplicitType = !string.IsNullOrWhiteSpace(explicitType);

        var isGuid = property.PropertyType == typeof(Guid) || property.PropertyType == typeof(Guid?);
        var guidRole = isGuid
            ? ResolveGuidColumnRole(property, sugarColumn, column)
            : GuidColumnRole.Identifier;
        var binaryGuid = isGuid
            && _dbType == DbType.Dm
            && GetGuidStorageMode(guidRole) == SqlSugarGuidStorageMode.Binary16;
        var explicitBinaryGuidType = binaryGuid && hasExplicitType && LooksLikeBinaryDataType(explicitType!);

        if (explicitBinaryGuidType && !IsSixteenByteBinaryDataType(explicitType!))
        {
            throw new InvalidOperationException(
                $"属性 {property.DeclaringType?.Name}.{property.Name} 显式声明了 Guid 二进制列类型 '{explicitType}'，" +
                "但 GuidBinaryConverter 只支持 16 字节的 RAW(16) / BINARY(16) / VARBINARY(16)。" +
                "请修正 ColumnDataType，或在对应角色保持 Char36。");
        }

        var binaryGuidOptOut = binaryGuid && hasExplicitType && !explicitBinaryGuidType;

        if (isGuid && !(binaryGuid && !binaryGuidOptOut))
        {
            // 文本 Guid 列（含显式 opt-out）：登记属性名与列名，供 raw SQL 参数兼容层按名称跳过，避免误转为二进制。
            _textGuidColumnNames.Add(property.Name);
            _textGuidColumnNames.Add(GetEffectiveColumnName(property, sugarColumn, column));
        }

        if (string.IsNullOrWhiteSpace(explicitType))
        {
            var overrodeDataType = false;

            if (property.PropertyType == typeof(string))
            {
                var stringLength = GetExplicitLength(property) ?? AppConstants.DefaultStringMaxLength;
                column.DataType = GetStringDataType(_dbType, stringLength);
                overrodeDataType = true;
            }
            else if (property.PropertyType == typeof(DateTime) || property.PropertyType == typeof(DateTime?))
            {
                // 框架不存储时区：时间列必须是不带时区的类型（与 EF 侧 ConfigureConventions 同一意图）。
                column.DataType = GetDateTimeDataType(_dbType);
                overrodeDataType = true;
            }

            if (overrodeDataType)
            {
                // 上面赋的是完整类型串（自带括号）。SqlSugar 建表时会再拼一次 column.Length，
                // 不清零会生成 "NVARCHAR2(256)(200)" 一类语法垃圾（达梦实测必崩）。
                column.Length = 0;
            }
        }
        else if (TypeStringCarriesItsOwnLength(explicitType))
        {
            // 作者显式写下的类型串只要自带长度括号，同样把 Length 归零。
            column.Length = 0;
        }

        // 二进制 Guid：框架负责列类型（RAW(16)）与参数/读取转换；作者显式声明为二进制类型的列沿用作者类型，
        // 显式声明为文本等非二进制类型的列视为 opt-out（只保留作者声明的类型，不挂转换器）。
        if (binaryGuid && !binaryGuidOptOut)
        {
            if (!hasExplicitType)
            {
                column.DataType = "RAW(16)";
                column.Length = 0;
            }

            column.SqlParameterDbType ??= typeof(GuidBinaryConverter);
        }

        // 显式 DataType 会丢掉可空性；按 CLR 类型补回（与 EF 默认一致），但作者显式写的 IsNullable 不能被吞。
        if (!HasExplicitNullability(property)
            && (property.PropertyType.IsClass || Nullable.GetUnderlyingType(property.PropertyType) is not null))
        {
            column.IsNullable = true;
        }

        // 框架基类成员的列名必须与 CONTRACT.md §6 冻结的 6 个列名一致；作者显式写了 ColumnName 则优先。
        if (string.IsNullOrWhiteSpace(sugarColumn?.ColumnName)
            && GetBaseClassColumnName(property) is { } baseColumnName)
        {
            column.DbColumnName = baseColumnName;
        }

        if (property.Name == "Id"
            && property.DeclaringType is { IsGenericType: true } declaring
            && declaring.GetGenericTypeDefinition() == typeof(Entity<>))
        {
            column.IsPrimarykey = true;

            // 二进制 Guid 的列类型已在上面处理；显式 opt-out 时也必须保留作者声明的类型，不能再套回默认键类型。
            if (!binaryGuid
                && property.PropertyType == typeof(Guid)
                && GetGuidKeyDataType(_dbType) is { } guidDataType)
            {
                column.DataType = guidDataType;
                column.Length = 0;
            }
        }

        if (property.IsDefined(typeof(NotPersistedAttribute), inherit: true))
        {
            column.IsIgnore = true;
        }

        // 主键不可能为 NULL：达梦/Oracle 数据字典对主键列恒报 NOT NULL，否则第二次 InitTables 会尝试
        // 生成可空 ALTER 并报「无效的表约束」。
        if (column.IsPrimarykey)
        {
            column.IsNullable = false;
        }
    }

    /// <summary>Guid 列在框架中的用途分类；只有 Guid/Guid? 属性会进入分类。</summary>
    private enum GuidColumnRole
    {
        Identifier,
        Audit,
        RowVersion
    }

    private static string GetStringDataType(DbType dbType, int stringLength) => dbType switch
    {
        DbType.PostgreSQL => $"character varying({stringLength})",
        DbType.SqlServer => $"nvarchar({stringLength})",
        // 达梦 VARCHAR(n) 按字节计，NVARCHAR2(n) 按字符计；与 EF 的 IsUnicode(true) 意图一致。
        DbType.Dm => $"NVARCHAR2({stringLength})",
        DbType.Oracle => $"VARCHAR2({stringLength})",
        DbType.MySql => $"varchar({stringLength})",
        _ => "TEXT"
    };

    private static string GetDateTimeDataType(DbType dbType) => dbType switch
    {
        DbType.PostgreSQL => "timestamp without time zone",
        DbType.SqlServer => "datetime2",
        DbType.Dm => "TIMESTAMP",
        DbType.Oracle => "TIMESTAMP",
        DbType.MySql => "datetime",
        _ => "TEXT"
    };

    private static string? GetGuidKeyDataType(DbType dbType) => dbType switch
    {
        DbType.Dm => "CHAR(36)",
        DbType.PostgreSQL => "uuid",
        DbType.SqlServer => "uniqueidentifier",
        DbType.MySql => "char(36)",
        _ => null
    };

    private SqlSugarGuidStorageMode GetGuidStorageMode(GuidColumnRole role) => role switch
    {
        GuidColumnRole.RowVersion => _guidStorage.RowVersion,
        GuidColumnRole.Audit => _guidStorage.Audit,
        _ => _guidStorage.Identifiers
    };

    /// <summary>
    /// 识别 Guid 列的角色：优先看属性名，其次看最终列名（显式 ColumnName、框架基类冻结列名或 SqlSugar 已解析的列名）。
    /// 查询 DTO / 种子行等非实体类型也走同一规则。
    /// </summary>
    private static GuidColumnRole ResolveGuidColumnRole(
        PropertyInfo property,
        SugarColumn? sugarColumn,
        EntityColumnInfo column)
    {
        var propertyName = NormalizeSqlName(property.Name);
        var columnName = NormalizeSqlName(GetEffectiveColumnName(property, sugarColumn, column));

        if (IsRowVersionSqlName(propertyName) || IsRowVersionSqlName(columnName))
            return GuidColumnRole.RowVersion;

        if (IsAuditSqlName(propertyName) || IsAuditSqlName(columnName))
            return GuidColumnRole.Audit;

        return GuidColumnRole.Identifier;
    }

    private static string GetEffectiveColumnName(
        PropertyInfo property,
        SugarColumn? sugarColumn,
        EntityColumnInfo column)
    {
        if (!string.IsNullOrWhiteSpace(sugarColumn?.ColumnName))
            return sugarColumn.ColumnName;

        if (GetBaseClassColumnName(property) is { } baseColumnName)
            return baseColumnName;

        return !string.IsNullOrWhiteSpace(column.DbColumnName) ? column.DbColumnName : property.Name;
    }

    private static string NormalizeSqlName(string? value) =>
        (value ?? string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();

    private static bool IsRowVersionSqlName(string normalizedName) => normalizedName == "rowversion";

    private static bool IsAuditSqlName(string normalizedName) =>
        normalizedName is "createdby" or "updatedby";

    private static bool LooksLikeBinaryDataType(string dataType) =>
        dataType.Contains("RAW", StringComparison.OrdinalIgnoreCase)
        || dataType.Contains("BINARY", StringComparison.OrdinalIgnoreCase)
        || dataType.Contains("BLOB", StringComparison.OrdinalIgnoreCase)
        || dataType.Contains("IMAGE", StringComparison.OrdinalIgnoreCase);

    private static bool IsSixteenByteBinaryDataType(string dataType) =>
        SixteenByteBinaryTypePattern.IsMatch(dataType.Trim());

    private static bool TypeStringCarriesItsOwnLength(string? dataType) =>
        !string.IsNullOrWhiteSpace(dataType) && dataType.Contains('(');

    /// <summary>作者显式写的 <c>SugarColumn.Length</c>（没写 / 非正数返回 null）；看元数据，避免被全局默认值干扰。</summary>
    private static int? GetExplicitLength(PropertyInfo property)
    {
        foreach (var data in property.GetCustomAttributesData())
        {
            if (data.AttributeType != typeof(SugarColumn))
                continue;

            foreach (var argument in data.NamedArguments)
            {
                if (argument.MemberName == nameof(SugarColumn.Length)
                    && argument.TypedValue.Value is int length
                    && length > 0)
                {
                    return length;
                }
            }
        }

        return null;
    }

    /// <summary>作者是否显式写过 <c>SugarColumn.IsNullable</c>（bool 默认 false 无法通过特性实例区分未配置）。</summary>
    private static bool HasExplicitNullability(PropertyInfo property) =>
        property.GetCustomAttributesData().Any(data =>
            data.AttributeType == typeof(SugarColumn)
            && data.NamedArguments.Any(argument => argument.MemberName == nameof(SugarColumn.IsNullable)));

    /// <summary>框架基类成员对应的冻结列名（id / created_at / row_version / updated_at / created_by / updated_by）。</summary>
    private static string? GetBaseClassColumnName(PropertyInfo property)
    {
        var declaringType = property.DeclaringType;
        if (declaringType is null)
            return null;

        var definition = declaringType.IsGenericType
            ? declaringType.GetGenericTypeDefinition()
            : declaringType;

        if (definition == typeof(Entity))
        {
            return property.Name switch
            {
                nameof(Entity.CreatedAt) => "created_at",
                nameof(Entity.RowVersion) => "row_version",
                _ => null
            };
        }

        if (definition == typeof(Entity<>))
        {
            return property.Name == nameof(Entity<Guid>.Id) ? "id" : null;
        }

        if (definition == typeof(AuditableEntity) || definition == typeof(AuditableEntity<>))
        {
            return property.Name switch
            {
                nameof(IAuditable.UpdatedAt) => "updated_at",
                nameof(IAuditable.CreatedBy) => "created_by",
                nameof(IAuditable.UpdatedBy) => "updated_by",
                _ => null
            };
        }

        return null;
    }
}
