// ============================================================================
// 本文件由 CloudL 模板生成，属于「框架装配」部分。
// 升级 CloudL.* 包不会更新本文件（模板是复制，不是依赖）。
// 需要同步模板改进时，在框架仓库执行：
//     pwsh ./build/compare-template.ps1 -ProjectPath <你的项目根目录>
// ============================================================================
using CloudL.Domain.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using SqlSugar;
using TemplateProject.Domain.Entities;
using TemplateProject.Domain.Shared.Constants;
using TemplateProject.SqlSugar;

// ============================================================
// TemplateProject DbMigrator — SqlSugar 开发期初始化与角色种子
// 用法: dotnet run --project src/TemplateProject.DbMigrator
// ============================================================

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("====== DbMigrator 启动（SqlSugar） ======");

    using var host = Host.CreateDefaultBuilder(args)
        .ConfigureAppConfiguration((context, config) => config
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .AddJsonFile($"appsettings.{context.HostingEnvironment.EnvironmentName}.json", optional: true)
            .AddEnvironmentVariables())
        .UseSerilog((context, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .WriteTo.Console())
        .ConfigureServices((context, services) =>
        {
            services.AddProjectSqlSugar(context.Configuration);
        })
        .Build();

    await using var scope = host.Services.CreateAsyncScope();
    var client = scope.ServiceProvider.GetRequiredService<ISqlSugarClient>();

    // 模板只提供开发期 CodeFirst 初始化；生产请使用版本化 SQL 脚本 + SqlSugarMigrationRunner。
    client.CodeFirst.InitTables(typeof(User), typeof(Role), typeof(UserRole));
    Log.Information("SqlSugar 表结构已初始化（CodeFirst，仅限开发期流程）");

    // ---------- 种子数据：仅插入缺失的角色 ----------
    var roleRepository = scope.ServiceProvider.GetRequiredService<IRepository<Role, Guid>>();
    var existingRoleCodes = (await roleRepository.FindAsync(_ => true).ConfigureAwait(false))
        .Select(role => role.Code)
        .ToHashSet(StringComparer.Ordinal);

    var roleSeeds = new (string Code, string Name)[]
    {
        (RoleCode.User, "普通用户"),
        (RoleCode.Manager, "管理者"),
        (RoleCode.Admin, "管理员"),
        (RoleCode.Super, "超级管理员")
    };

    var missingRoles = roleSeeds
        .Where(seed => !existingRoleCodes.Contains(seed.Code))
        .Select(seed => new Role(seed.Code, seed.Name))
        .ToList();

    if (missingRoles.Count > 0)
    {
        await roleRepository.AddRangeAsync(missingRoles).ConfigureAwait(false);
        Log.Information(
            "已补充 {Count} 个角色: {Roles}",
            missingRoles.Count,
            string.Join(", ", missingRoles.Select(role => role.Code)));
    }
    else
    {
        Log.Information("角色种子数据已存在，跳过");
    }

    Log.Information("====== DbMigrator 完成 ======");
}
catch (Exception exception)
{
    Log.Fatal(exception, "DbMigrator 执行失败");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
