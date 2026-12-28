using System;
using System.Data;
using System.Reflection;
using CloudL.SqlSugar;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 二进制 Guid 存储的离线契约：默认值、RFC 4122 大端字节序、转换器行为、启动校验与 SQL 兼容重写。
/// 真正建表与 CRUD 见 <c>DmBinaryGuidTests</c>（需真实达梦实例）。
/// </summary>
public class SqlSugarGuidStorageTests
{
    private const string KnownGuid = "accbb789-17e1-55ce-99b7-42a5e645e271";
    private const string KnownHex = "ACCBB78917E155CE99B742A5E645E271";

    [Fact]
    public void Options_ShouldDefaultToLegacyChar36()
    {
        var options = new SqlSugarOptions();

        Assert.Equal(SqlSugarGuidStorageMode.Char36, options.GuidStorage.Identifiers);
        Assert.Equal(SqlSugarGuidStorageMode.Char36, options.GuidStorage.Audit);
        Assert.Equal(SqlSugarGuidStorageMode.Char36, options.GuidStorage.RowVersion);
        Assert.True(options.GuidStorage.NormalizeNullableGuidComparisons);
        Assert.False(options.GuidStorage.ConvertRawSqlGuidParameters);
    }

    [Fact]
    public void Converter_ShouldUseRfc4122BigEndianBytes()
    {
        var guid = Guid.Parse(KnownGuid);

        var bytes = GuidBinaryConverter.ToBytes(guid);

        Assert.Equal(16, bytes.Length);
        Assert.Equal(KnownHex, Convert.ToHexString(bytes));
        Assert.Equal(guid, GuidBinaryConverter.FromBytes(bytes));

        // .NET 默认布局会把前三段按小端解释；框架刻意不用它。
        Assert.NotEqual(guid, new Guid(bytes));
    }

    [Fact]
    public void Converter_ParameterConverter_ShouldEmitBinary16Parameter()
    {
        var guid = Guid.Parse(KnownGuid);
        var converter = new GuidBinaryConverter();

        var parameter = converter.ParameterConverter<Guid>(guid, 3);

        Assert.Equal("@__guid_3", parameter.ParameterName);
        Assert.Equal(System.Data.DbType.Binary, parameter.DbType);
        Assert.Equal(16, parameter.Size);
        Assert.Equal(Convert.FromHexString(KnownHex), Assert.IsType<byte[]>(parameter.Value));
    }

    [Fact]
    public void Converter_ParameterConverter_WithNull_ShouldEmitNullBinaryParameter()
    {
        var converter = new GuidBinaryConverter();

        var parameter = converter.ParameterConverter<Guid?>(null!, 0);

        Assert.Equal("@__guid_0", parameter.ParameterName);
        Assert.Null(parameter.Value);
        Assert.Equal(System.Data.DbType.Binary, parameter.DbType);
        Assert.Equal(16, parameter.Size);
    }

    [Fact]
    public void Converter_QueryConverter_ShouldReadBinaryAndNullableValues()
    {
        var guid = Guid.Parse(KnownGuid);
        var converter = new GuidBinaryConverter();

        var table = new DataTable();
        table.Columns.Add("id", typeof(byte[]));
        table.Rows.Add(GuidBinaryConverter.ToBytes(guid));
        table.Rows.Add(DBNull.Value);

        using var reader = table.CreateDataReader();

        Assert.True(reader.Read());
        Assert.Equal(guid, converter.QueryConverter<Guid>(reader, 0));
        Assert.Equal(guid, converter.QueryConverter<Guid?>(reader, 0));

        Assert.True(reader.Read());
        Assert.Equal(Guid.Empty, converter.QueryConverter<Guid>(reader, 0));
        Assert.Null(converter.QueryConverter<Guid?>(reader, 0));
    }

    [Fact]
    public void Converter_RejectsWrongByteLength()
    {
        var converter = new GuidBinaryConverter();

        Assert.Throws<ArgumentException>(() => GuidBinaryConverter.FromBytes(new byte[15]));
        Assert.Throws<InvalidOperationException>(() => converter.ParameterConverter<Guid>(new byte[15], 0));
    }

    [Fact]
    public void AddCloudLSqlSugar_DmBinaryIdentifiers_ShouldAcceptAndInstallSqlRewrite()
    {
        using var provider = BuildProvider("Dm", options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
        });

        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.NotNull(client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmDefault_ShouldNotInstallSqlRewrite()
    {
        using var provider = BuildProvider("Dm");

        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.Null(client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmBinaryWithoutSqlCompatibility_ShouldNotInstallSqlRewrite()
    {
        using var provider = BuildProvider("Dm", options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            options.NormalizeNullableGuidComparisons = false;
            options.ConvertRawSqlGuidParameters = false;
        });

        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.Null(client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmBinaryWithRawSqlConversionOnly_ShouldInstallSqlRewrite()
    {
        using var provider = BuildProvider("Dm", options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            options.NormalizeNullableGuidComparisons = false;
            options.ConvertRawSqlGuidParameters = true;
        });

        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.NotNull(client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql);
    }

    [Theory]
    [InlineData("PostgreSQL")]
    [InlineData("SqlServer")]
    public void AddCloudLSqlSugar_NativeUuidProviderBinaryMode_ShouldBeAccepted(string dbType)
    {
        using var provider = BuildProvider(dbType, options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            options.Audit = SqlSugarGuidStorageMode.Binary16;
            options.RowVersion = SqlSugarGuidStorageMode.Binary16;
        });

        var stored = provider.GetRequiredService<SqlSugarOptions>();

        Assert.Equal(SqlSugarGuidStorageMode.Binary16, stored.GuidStorage.Identifiers);
        Assert.Equal(SqlSugarGuidStorageMode.Binary16, stored.GuidStorage.Audit);
        Assert.Equal(SqlSugarGuidStorageMode.Binary16, stored.GuidStorage.RowVersion);
    }

    [Theory]
    [InlineData(global::SqlSugar.DbType.PostgreSQL)]
    [InlineData(global::SqlSugar.DbType.SqlServer)]
    public void StoragePlan_NativeUuidProviderBinaryMode_ShouldNotUseDmConverterOrRewriteSql(
        global::SqlSugar.DbType dbType)
    {
        var options = new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16,
            Audit = SqlSugarGuidStorageMode.Binary16,
            RowVersion = SqlSugarGuidStorageMode.Binary16
        };

        var plan = new SqlSugarGuidStoragePlan(dbType, options);

        Assert.True(plan.AnyBinary);
        Assert.False(plan.UsesDmBinaryConverter);
        Assert.False(plan.RewritesSql);
    }

    [Theory]
    [InlineData("PostgreSQL")]
    [InlineData("SqlServer")]
    [InlineData("MySql")]
    [InlineData("Sqlite")]
    [InlineData("Oracle")]
    public void AddCloudLSqlSugar_RawSqlConversionOnNonDm_ShouldFailFast(string dbType)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider(dbType, options =>
        {
            options.ConvertRawSqlGuidParameters = true;
        }));

        Assert.Contains("ConvertRawSqlGuidParameters", exception.Message, StringComparison.Ordinal);
        Assert.Contains("仅支持达梦", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MySql")]
    [InlineData("Sqlite")]
    [InlineData("Oracle")]
    public void AddCloudLSqlSugar_UnsupportedBinaryProvider_ShouldFailFast(string dbType)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider(dbType, options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
        }));

        Assert.Contains("Binary16", exception.Message, StringComparison.Ordinal);
        Assert.Contains("不支持", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmBinaryAuditOnly_ShouldBeAcceptedAndInstallRewrite()
    {
        using var provider = BuildProvider("Dm", options =>
        {
            options.Audit = SqlSugarGuidStorageMode.Binary16;
        });

        var stored = provider.GetRequiredService<SqlSugarOptions>();
        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.Equal(SqlSugarGuidStorageMode.Char36, stored.GuidStorage.Identifiers);
        Assert.Equal(SqlSugarGuidStorageMode.Binary16, stored.GuidStorage.Audit);
        Assert.NotNull(client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmBinaryRowVersionOnly_ShouldBeAccepted()
    {
        using var provider = BuildProvider("Dm", options =>
        {
            options.RowVersion = SqlSugarGuidStorageMode.Binary16;
        });

        var stored = provider.GetRequiredService<SqlSugarOptions>();

        Assert.Equal(SqlSugarGuidStorageMode.Binary16, stored.GuidStorage.RowVersion);
    }

    [Fact]
    public void AddCloudLSqlSugar_DmRawSqlConversionWithoutBinaryIdentifiers_ShouldFailFast()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider("Dm", options =>
        {
            options.ConvertRawSqlGuidParameters = true;
        }));

        Assert.Contains("Identifiers = Binary16", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("Oracle")]
    public void AddCloudLSqlSugar_DefaultChar36OnOtherProviders_ShouldRemainAccepted(string dbType)
    {
        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = DummyConnectionString;
            options.DbType = dbType;
        });

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ISqlSugarClient));
    }

    [Fact]
    public void AddCloudLSqlSugar_InvalidGuidStorageMode_ShouldFailFast()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => BuildProvider("Dm", options =>
        {
            options.Identifiers = (SqlSugarGuidStorageMode)99;
        }));

        Assert.Contains("Identifiers", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Char36", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Binary16", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compatibility_ShouldRewriteNullableGuidNullComparisons()
    {
        var compatibility = new SqlSugarGuidCompatibility(new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        });

        var parameters = new[]
        {
            new SugarParameter("@__guid_0", null) { DbType = System.Data.DbType.Binary, Size = 16 },
            new SugarParameter("@__guid_1", null) { DbType = System.Data.DbType.Binary, Size = 16 },
            new SugarParameter("@name", "x")
        };

        var rewritten = compatibility.Rewrite(
            "SELECT * FROM \"T\" WHERE (\"parent_id\" = @__guid_0 OR \"other_id\" <> @__guid_1) AND \"name\" = @name",
            parameters);

        Assert.Contains("\"parent_id\"  IS NULL ", rewritten.Key, StringComparison.Ordinal);
        Assert.Contains("\"other_id\"  IS NOT NULL ", rewritten.Key, StringComparison.Ordinal);
        Assert.DoesNotContain("@__guid_0", rewritten.Key, StringComparison.Ordinal);
        Assert.DoesNotContain("@__guid_1", rewritten.Key, StringComparison.Ordinal);
        Assert.Contains("\"name\" = @name", rewritten.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void Compatibility_ShouldNotRewriteSetClauseOrNonNullComparison()
    {
        var compatibility = new SqlSugarGuidCompatibility(new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        });

        var setSql = "UPDATE \"T\" SET \"parent_id\" = @__guid_0 WHERE \"id\" = @__guid_1";
        var setParameters = new[]
        {
            new SugarParameter("@__guid_0", null) { DbType = System.Data.DbType.Binary, Size = 16 },
            new SugarParameter("@__guid_1", new byte[16]) { DbType = System.Data.DbType.Binary, Size = 16 }
        };

        var setRewritten = compatibility.Rewrite(setSql, setParameters);
        Assert.Equal(setSql, setRewritten.Key);

        var nonNullSql = "SELECT * FROM \"T\" WHERE \"parent_id\" = @__guid_0";
        var nonNullParameters = new[]
        {
            new SugarParameter("@__guid_0", new byte[16]) { DbType = System.Data.DbType.Binary, Size = 16 }
        };

        var nonNullRewritten = compatibility.Rewrite(nonNullSql, nonNullParameters);
        Assert.Equal(nonNullSql, nonNullRewritten.Key);
    }

    [Fact]
    public void Compatibility_ShouldRewriteOnlyWhereClausesAndNotSetAssignments()
    {
        var compatibility = new SqlSugarGuidCompatibility(new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        });

        var scalarSetSql =
            "UPDATE \"T\" SET \"name\"=(SELECT \"name\" FROM \"U\" WHERE \"id\"=\"T\".\"uid\"), " +
            "\"parent_id\"=@__guid_0 WHERE \"id\"=@__guid_1";

        var scalarParameters = new[]
        {
            new SugarParameter("@__guid_0", null) { DbType = System.Data.DbType.Binary, Size = 16 },
            new SugarParameter("@__guid_1", new byte[16]) { DbType = System.Data.DbType.Binary, Size = 16 }
        };

        // SET 中标量子查询的 WHERE 是独立条件范围，但 SET 自身的空参数赋值必须保持原样。
        Assert.Equal(scalarSetSql, compatibility.Rewrite(scalarSetSql, scalarParameters).Key);

        var cteUpdateSql =
            "WITH s AS (SELECT * FROM \"U\" WHERE \"parent_id\"=@__guid_0) " +
            "UPDATE \"T\" SET \"parent_id\"=@__guid_0 WHERE \"id\"=@__guid_1";

        // CTE 的 WHERE 可以改写；主语句 SET 里的同一空参数不能跟着改写。
        var cteUpdateResult = compatibility.Rewrite(cteUpdateSql, scalarParameters);
        Assert.Contains("WHERE \"parent_id\" IS NULL", cteUpdateResult.Key, StringComparison.Ordinal);
        Assert.Contains("SET \"parent_id\"=@__guid_0 WHERE", cteUpdateResult.Key, StringComparison.Ordinal);
        Assert.Contains("WHERE \"id\"=@__guid_1", cteUpdateResult.Key, StringComparison.Ordinal);

        // SqlSugar 的 ExistsAsync 会把 WHERE 包在分页子查询里；嵌套 WHERE 也必须能改写。
        var wrapperSql =
            "SELECT * FROM (SELECT 1,ROW_NUMBER() OVER( ORDER BY sysdate ) AS RowIndex " +
            "FROM \"cloudl_guid_item\" WHERE ( \"parent_id\" =@__guid_1000)) T WHERE RowIndex BETWEEN 1 AND 1";
        var wrapperParameters = new[]
        {
            new SugarParameter("@__guid_1000", null) { DbType = System.Data.DbType.Binary, Size = 16 }
        };

        var wrapperResult = compatibility.Rewrite(wrapperSql, wrapperParameters);
        Assert.Contains("\"parent_id\"  IS NULL", wrapperResult.Key, StringComparison.Ordinal);
        Assert.DoesNotContain("@__guid_1000", wrapperResult.Key, StringComparison.Ordinal);

        var cteSelectSql =
            "WITH s AS (SELECT * FROM \"U\" WHERE \"name\" = 'WHERE') " +
            "SELECT * FROM \"T\" WHERE \"parent_id\" = @__guid_0 AND \"note\" = 'WHERE x'";

        var cteSelectResult = compatibility.Rewrite(cteSelectSql, scalarParameters);
        Assert.Contains("\"parent_id\"  IS NULL ", cteSelectResult.Key, StringComparison.Ordinal);
        Assert.DoesNotContain("@__guid_0", cteSelectResult.Key, StringComparison.Ordinal);
        Assert.Contains("\"note\" = 'WHERE x'", cteSelectResult.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void Compatibility_RawSqlGuidParameters_ShouldConvertIdentifiersAndSkipTextAuditAndRowVersion()
    {
        var compatibility = new SqlSugarGuidCompatibility(new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16,
            ConvertRawSqlGuidParameters = true
        });

        var id = Guid.NewGuid();
        var parentId = Guid.NewGuid();
        var createdBy = Guid.NewGuid();
        var updatedBy = Guid.NewGuid();
        var rowVersion = Guid.NewGuid();
        var expectedRowVersion = Guid.NewGuid();

        var parameters = new[]
        {
            new SugarParameter("@Id", id),
            new SugarParameter("@parent_id", parentId),
            new SugarParameter("@created_by", createdBy),
            new SugarParameter("@UpdatedBy", updatedBy),
            new SugarParameter("@row_version", rowVersion),
            new SugarParameter("@expected_row_version", expectedRowVersion),
            new SugarParameter("@Name", "text")
        };

        var rewritten = compatibility.Rewrite(
            "UPDATE \"T\" SET \"created_by\" = @created_by, \"updated_by\" = @UpdatedBy, \"row_version\" = @row_version " +
            "WHERE \"id\" = @Id AND \"parent_id\" = @parent_id AND \"row_version\" = @expected_row_version AND \"name\" = @Name",
            parameters);

        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(id)), Convert.ToHexString((byte[])parameters[0].Value));
        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(parentId)), Convert.ToHexString((byte[])parameters[1].Value));
        Assert.Equal(System.Data.DbType.Binary, parameters[0].DbType);
        Assert.Equal(16, parameters[0].Size);

        Assert.Equal(createdBy, Assert.IsType<Guid>(parameters[2].Value));
        Assert.Equal(updatedBy, Assert.IsType<Guid>(parameters[3].Value));
        Assert.Equal(rowVersion, Assert.IsType<Guid>(parameters[4].Value));
        Assert.Equal(expectedRowVersion, Assert.IsType<Guid>(parameters[5].Value));
        Assert.Equal("text", Assert.IsType<string>(parameters[6].Value));
        Assert.Contains("\"id\" = @Id", rewritten.Key, StringComparison.Ordinal);
    }

    [Fact]
    public void Compatibility_RawSqlGuidParameters_WhenAuditAndRowVersionAreBinary_ShouldConvertThemToo()
    {
        var compatibility = new SqlSugarGuidCompatibility(new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16,
            Audit = SqlSugarGuidStorageMode.Binary16,
            RowVersion = SqlSugarGuidStorageMode.Binary16,
            ConvertRawSqlGuidParameters = true
        });

        var createdBy = Guid.NewGuid();
        var rowVersion = Guid.NewGuid();
        var parameters = new[]
        {
            new SugarParameter("@CreatedBy", createdBy),
            new SugarParameter("@RowVersion", rowVersion)
        };

        var rewritten = compatibility.Rewrite(
            "UPDATE \"T\" SET \"created_by\" = @CreatedBy, \"row_version\" = @RowVersion WHERE \"id\" = @Id",
            parameters);

        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(createdBy)), Convert.ToHexString((byte[])parameters[0].Value));
        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(rowVersion)), Convert.ToHexString((byte[])parameters[1].Value));
        Assert.Equal(System.Data.DbType.Binary, parameters[0].DbType);
        Assert.Equal(System.Data.DbType.Binary, parameters[1].DbType);
        Assert.Equal("UPDATE \"T\" SET \"created_by\" = @CreatedBy, \"row_version\" = @RowVersion WHERE \"id\" = @Id", rewritten.Key);
    }

    [Fact]
    public void Compatibility_RawSqlGuidParameters_ShouldSkipExplicitlyOptedOutTextGuidColumns()
    {
        var textGuidColumnNames = new SqlSugarGuidTextColumnNames();
        var options = new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16,
            RowVersion = SqlSugarGuidStorageMode.Binary16,
            ConvertRawSqlGuidParameters = true
        };

        ApplyConventions(
            options,
            typeof(ExplicitGuidTypeDto).GetProperty("LegacyId")!,
            textGuidColumnNames: textGuidColumnNames);
        ApplyConventions(
            options,
            typeof(AuditOptOutDto).GetProperty("Version")!,
            textGuidColumnNames: textGuidColumnNames);
        ApplyConventions(
            options,
            typeof(ExplicitGuidTypeDto).GetProperty("ExplicitBinaryId")!,
            textGuidColumnNames: textGuidColumnNames);

        var compatibility = new SqlSugarGuidCompatibility(options, textGuidColumnNames);
        var id = Guid.NewGuid();
        var legacyId = Guid.NewGuid();
        var rowVersion = Guid.NewGuid();
        var explicitBinaryId = Guid.NewGuid();

        var parameters = new[]
        {
            new SugarParameter("@Id", id),
            new SugarParameter("@LegacyId", legacyId),
            new SugarParameter("@legacy_id", legacyId),
            new SugarParameter("@Version", rowVersion),
            new SugarParameter("@row_version", rowVersion),
            new SugarParameter("@LegacyId0", legacyId),
            new SugarParameter("@row_version0", rowVersion),
            new SugarParameter("@ExplicitBinaryId", explicitBinaryId)
        };

        compatibility.Rewrite(
            "UPDATE \"T\" SET \"legacy_id\"=@LegacyId, \"row_version\"=@row_version, " +
            "\"explicit_binary_id\"=@ExplicitBinaryId WHERE \"id\"=@Id",
            parameters);

        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(id)), Convert.ToHexString((byte[])parameters[0].Value));
        Assert.Equal(Convert.ToHexString(GuidBinaryConverter.ToBytes(explicitBinaryId)), Convert.ToHexString((byte[])parameters[7].Value));
        Assert.Equal(legacyId, Assert.IsType<Guid>(parameters[1].Value));
        Assert.Equal(legacyId, Assert.IsType<Guid>(parameters[2].Value));
        Assert.Equal(rowVersion, Assert.IsType<Guid>(parameters[3].Value));
        Assert.Equal(rowVersion, Assert.IsType<Guid>(parameters[4].Value));
        Assert.Equal(legacyId, Assert.IsType<Guid>(parameters[5].Value));
        Assert.Equal(rowVersion, Assert.IsType<Guid>(parameters[6].Value));
    }

    [Fact]
    public void ColumnConventions_IdentifiersBinary_ShouldOnlyConvertIdentifierRoles()
    {
        var options = new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        };

        var parentId = ApplyConventions(options, typeof(RoleByPropertyNameDto).GetProperty("ParentId")!);
        var rowVersion = ApplyConventions(options, typeof(RoleByPropertyNameDto).GetProperty("RowVersion")!);
        var createdBy = ApplyConventions(options, typeof(RoleByPropertyNameDto).GetProperty("CreatedBy")!);
        var updatedBy = ApplyConventions(options, typeof(RoleByPropertyNameDto).GetProperty("UpdatedBy")!);

        AssertBinaryConvention(parentId);
        AssertNoConverter(rowVersion);
        AssertNoConverter(createdBy);
        AssertNoConverter(updatedBy);
    }

    [Fact]
    public void ColumnConventions_AuditAndRowVersionBinary_ShouldClassifyByColumnNameWhenPropertyNameDiffers()
    {
        var options = new SqlSugarGuidStorageOptions
        {
            RowVersion = SqlSugarGuidStorageMode.Binary16,
            Audit = SqlSugarGuidStorageMode.Binary16
        };

        var version = ApplyConventions(options, typeof(RoleByColumnNameDto).GetProperty("Version")!);
        var creator = ApplyConventions(options, typeof(RoleByColumnNameDto).GetProperty("Creator")!);
        var parent = ApplyConventions(options, typeof(RoleByColumnNameDto).GetProperty("Parent")!);

        AssertBinaryConvention(version);
        AssertBinaryConvention(creator);
        AssertNoConverter(parent);
    }

    [Fact]
    public void ColumnConventions_ExplicitColumnDataType_ShouldRespectOptOutAndBinaryOptIn()
    {
        var options = new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        };

        var legacy = ApplyConventions(options, typeof(ExplicitGuidTypeDto).GetProperty("LegacyId")!);
        var explicitBinary = ApplyConventions(options, typeof(ExplicitGuidTypeDto).GetProperty("ExplicitBinaryId")!);

        AssertNoConverter(legacy);
        AssertBinaryConvention(explicitBinary);
    }

    [Fact]
    public void ColumnConventions_ExplicitBinaryTypeUnderDefaultChar36_ShouldNotEnableConverter()
    {
        var options = new SqlSugarGuidStorageOptions();

        var explicitBinary = ApplyConventions(options, typeof(ExplicitGuidTypeDto).GetProperty("ExplicitBinaryId")!);

        AssertNoConverter(explicitBinary);
        Assert.Equal("RAW(16)", explicitBinary.DataType);
    }

    [Fact]
    public void ColumnConventions_ExplicitNon16ByteBinaryType_ShouldThrowInBinaryMode()
    {
        var options = new SqlSugarGuidStorageOptions
        {
            Identifiers = SqlSugarGuidStorageMode.Binary16
        };

        foreach (var propertyName in new[] { "Raw32Id", "Binary20Id", "BlobId" })
        {
            var property = typeof(InvalidExplicitBinaryTypeDto).GetProperty(propertyName)!;

            var exception = Assert.Throws<InvalidOperationException>(() => ApplyConventions(options, property));

            Assert.Contains("16 字节", exception.Message, StringComparison.Ordinal);
            Assert.Contains(propertyName, exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ColumnConventions_ExplicitNon16ByteBinaryType_ShouldRemainUntouchedUnderDefaultChar36()
    {
        var options = new SqlSugarGuidStorageOptions();

        var column = ApplyConventions(options, typeof(InvalidExplicitBinaryTypeDto).GetProperty("Raw32Id")!);

        AssertNoConverter(column);
        Assert.Equal("RAW(32)", column.DataType);
    }

    private const string DummyConnectionString = "Server=127.0.0.1;Port=5236;User=test;Password=test";

    private static ServiceProvider BuildProvider(
        string dbType,
        Action<SqlSugarGuidStorageOptions>? configureGuidStorage = null)
    {
        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = DummyConnectionString;
            options.DbType = dbType;
            configureGuidStorage?.Invoke(options.GuidStorage);
        });

        return services.BuildServiceProvider();
    }

    private static EntityColumnInfo ApplyConventions(
        SqlSugarGuidStorageOptions options,
        PropertyInfo property,
        string? dbColumnName = null,
        SqlSugarGuidTextColumnNames? textGuidColumnNames = null)
    {
        var conventions = new SqlSugarColumnConventions(global::SqlSugar.DbType.Dm, options, textGuidColumnNames);
        var explicitDataType = property.GetCustomAttribute<SugarColumn>()?.ColumnDataType;
        var column = new EntityColumnInfo
        {
            PropertyName = property.Name,
            DbColumnName = dbColumnName ?? property.Name,
            DataType = explicitDataType
        };

        conventions.Apply(property, column);
        return column;
    }

    private static void AssertBinaryConvention(EntityColumnInfo column)
    {
        Assert.Equal("RAW(16)", column.DataType);
        Assert.Equal(0, column.Length);
        Assert.Equal(typeof(GuidBinaryConverter), column.SqlParameterDbType);
    }

    private static void AssertNoConverter(EntityColumnInfo column) =>
        Assert.Null(column.SqlParameterDbType);

    private sealed class RoleByPropertyNameDto
    {
        public Guid ParentId { get; set; }

        public Guid RowVersion { get; set; }

        public Guid? CreatedBy { get; set; }

        public Guid? UpdatedBy { get; set; }
    }

    private sealed class RoleByColumnNameDto
    {
        [SugarColumn(ColumnName = "row_version")]
        public Guid Version { get; set; }

        [SugarColumn(ColumnName = "created_by")]
        public Guid? Creator { get; set; }

        [SugarColumn(ColumnName = "parent_id")]
        public Guid? Parent { get; set; }
    }

    private sealed class ExplicitGuidTypeDto
    {
        [SugarColumn(ColumnName = "legacy_id", ColumnDataType = "CHAR(36)")]
        public Guid? LegacyId { get; set; }

        [SugarColumn(ColumnName = "explicit_binary_id", ColumnDataType = "RAW(16)")]
        public Guid? ExplicitBinaryId { get; set; }
    }

    private sealed class AuditOptOutDto
    {
        [SugarColumn(ColumnName = "row_version", ColumnDataType = "CHAR(36)")]
        public Guid Version { get; set; }
    }

    private sealed class InvalidExplicitBinaryTypeDto
    {
        [SugarColumn(ColumnName = "raw32_id", ColumnDataType = "RAW(32)")]
        public Guid? Raw32Id { get; set; }

        [SugarColumn(ColumnName = "binary20_id", ColumnDataType = "BINARY(20)")]
        public Guid? Binary20Id { get; set; }

        [SugarColumn(ColumnName = "blob_id", ColumnDataType = "BLOB")]
        public Guid? BlobId { get; set; }
    }
}
