using System.Reflection;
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

    public SqlSugarColumnConventions(DbType dbType) => _dbType = dbType;

    /// <summary>SqlSugar <c>ConfigureExternalServices.EntityService</c> 回调本体。</summary>
    public void Apply(PropertyInfo property, EntityColumnInfo column)
    {
        var sugarColumn = property.GetCustomAttribute<SugarColumn>();
        var explicitType = sugarColumn?.ColumnDataType;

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

            if (property.PropertyType == typeof(Guid) && GetGuidKeyDataType(_dbType) is { } guidDataType)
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
