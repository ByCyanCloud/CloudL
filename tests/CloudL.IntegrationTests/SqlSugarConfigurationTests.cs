using System;
using System.Collections.Generic;
using CloudL.SqlSugar;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// SqlSugar 注册的配置灵活度：IConfiguration 绑定、ConnectionConfig 扩展钩子以及达梦二进制 Guid 的 AOP 组合。
/// 这些用例不连接数据库，只验证注册后容器里的实际配置。
/// </summary>
public class SqlSugarConfigurationTests
{
    private const string DummyConnectionString = "Server=127.0.0.1;Port=5236;User=test;Password=test";

    [Fact]
    public void AddCloudLSqlSugar_WithConfiguration_ShouldBindSectionAndFallbackConnectionString()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = DummyConnectionString,
                ["SqlSugar:DbType"] = "Dm",
                ["SqlSugar:IsAutoToUpper"] = "false",
                ["SqlSugar:EnableSqlLog"] = "true",
                ["SqlSugar:GuidStorage:Identifiers"] = "Binary16",
                ["SqlSugar:GuidStorage:Audit"] = "Binary16",
                ["SqlSugar:GuidStorage:RowVersion"] = "Char36"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(configuration);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<SqlSugarOptions>();
        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        Assert.Equal(DummyConnectionString, options.ConnectionString);
        Assert.Equal("Dm", options.DbType);
        Assert.False(options.IsAutoToUpper);
        Assert.True(options.EnableSqlLog);
        Assert.Equal(SqlSugarGuidStorageMode.Binary16, options.GuidStorage.Identifiers);
        Assert.Equal(SqlSugarGuidStorageMode.Binary16, options.GuidStorage.Audit);
        Assert.Equal(SqlSugarGuidStorageMode.Char36, options.GuidStorage.RowVersion);
        Assert.Equal(DbType.Dm, client.CurrentConnectionConfig.DbType);
        Assert.False(client.CurrentConnectionConfig.MoreSettings.IsAutoToUpper);
    }

    [Fact]
    public void AddCloudLSqlSugar_WithConfiguration_ShouldPreferSectionConnectionStringAndRunConfigureLast()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Server=127.0.0.1;Port=5236;User=fallback;Password=fallback",
                ["SqlSugar:ConnectionString"] = "Server=127.0.0.1;Port=5236;User=section;Password=section",
                ["SqlSugar:DbType"] = "Dm",
                ["SqlSugar:IsAutoToUpper"] = "true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(
            configuration,
            options => options.IsAutoToUpper = false,
            connection => connection.IsAutoCloseConnection = false);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<SqlSugarOptions>();
        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();

        // SqlSugar:ConnectionString 优先于 ConnectionStrings:Default；configure 与 ConnectionConfig 钩子在绑定之后执行。
        Assert.Contains("User=section", options.ConnectionString, StringComparison.Ordinal);
        Assert.False(options.IsAutoToUpper);
        Assert.False(client.CurrentConnectionConfig.IsAutoCloseConnection);
    }

    [Fact]
    public void AddCloudLSqlSugar_WithNamedSection_ShouldBindCustomSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = DummyConnectionString,
                ["SqlSugar:DbType"] = "Dm",
                ["CustomSqlSugar:DbType"] = "SqlServer"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(configuration, "CustomSqlSugar");

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<SqlSugarOptions>();

        Assert.Equal("SqlServer", options.DbType);
        Assert.Equal(DummyConnectionString, options.ConnectionString);
    }

    [Fact]
    public void AddCloudLSqlSugar_ConfigureConnection_ShouldRunAfterFrameworkDefaults()
    {
        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(
            options =>
            {
                options.ConnectionString = DummyConnectionString;
                options.DbType = "Dm";
            },
            connection =>
            {
                connection.IsAutoCloseConnection = false;
                connection.MoreSettings.IsAutoToUpper = false;
                connection.AopEvents = new AopEvents
                {
                    OnExecutingChangeSql = (sql, parameters) => new KeyValuePair<string, SugarParameter[]>(
                        sql + " /* user */",
                        parameters)
                };
            });

        using var provider = services.BuildServiceProvider();
        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();
        var connection = client.CurrentConnectionConfig;

        Assert.False(connection.IsAutoCloseConnection);
        Assert.False(connection.MoreSettings.IsAutoToUpper);
        Assert.NotNull(connection.AopEvents?.OnExecutingChangeSql);
        Assert.NotNull(connection.ConfigureExternalServices?.EntityService);

        var result = connection.AopEvents!.OnExecutingChangeSql!("select 1", []);

        Assert.Equal("select 1 /* user */", result.Key);
    }

    [Fact]
    public void AddCloudLSqlSugar_ConfigureConnection_DmBinaryGuid_ShouldComposeFrameworkRewriteBeforeUserAop()
    {
        string? userSeenSql = null;
        var userCallbackCount = 0;

        var services = new ServiceCollection();
        services.AddCloudLSqlSugar(
            options =>
            {
                options.ConnectionString = DummyConnectionString;
                options.DbType = "Dm";
                options.GuidStorage.Identifiers = SqlSugarGuidStorageMode.Binary16;
            },
            connection =>
            {
                connection.AopEvents = new AopEvents
                {
                    OnExecutingChangeSql = (sql, parameters) =>
                    {
                        userCallbackCount++;
                        userSeenSql = sql;
                        return new KeyValuePair<string, SugarParameter[]>(sql + " /* user */", parameters);
                    }
                };
            });

        using var provider = services.BuildServiceProvider();
        var client = (SqlSugarScope)provider.GetRequiredService<ISqlSugarClient>();
        var callback = client.CurrentConnectionConfig.AopEvents?.OnExecutingChangeSql;

        Assert.NotNull(callback);

        var result = callback!(
            "select * from t where id = @__guid_0",
            [new SugarParameter("@__guid_0", (object?)null)]);

        Assert.Equal(1, userCallbackCount);
        Assert.Contains("IS NULL", userSeenSql, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("/* user */", result.Key, StringComparison.Ordinal);
    }
}
