using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using CloudL.Domain.Entities;
using CloudL.Domain.Repositories;
using CloudL.Domain.Shared.Exceptions;
using CloudL.SqlSugar;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 达梦真库的二进制 Guid 存储验证：列类型、仓储 CRUD、可空比较、乐观锁、raw SQL 参数与映射、审计/RowVersion 角色组合。
/// </summary>
/// <remarks>
/// <para>与 <see cref="DmDatabaseTests"/> 一样只在设置 <c>CLOUDL_DM_CONNECTION</c> 时运行。这里使用
/// <c>IsAutoToUpper = false</c> 与小写带引号标识符，贴近实际业务库的达梦配置（CASE_SENSITIVE=1 + 小写 schema）。</para>
/// <para>每个用例自己建表并在 finally 中删表；表名都带 <c>cloudl_guid_</c> 前缀，不触碰业务表。</para>
/// </remarks>
public class DmBinaryGuidTests
{
    private const string ConventionTable = "cloudl_guid_convention";
    private const string ItemTable = "cloudl_guid_item";
    private const string RawTable = "cloudl_guid_raw";
    private const string AllRolesTable = "cloudl_guid_all";
    private const string MixedRolesTable = "cloudl_guid_mixed";

    private static bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DmFactAttribute.ConnectionVariable));

    [DmFact]
    public async Task Dm_BinaryGuid_ColumnConventions_ShouldMapIdentifiersToRawAndKeepTextRoles()
    {
        if (!IsConfigured)
            return;

        await using var provider = BuildProvider(options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            // 同时开启过渡兼容开关：显式 opt-out 的 legacy_id 不能被误转为二进制参数。
            options.ConvertRawSqlGuidParameters = true;
        });
        var client = provider.GetRequiredService<ISqlSugarClient>();

        DropTable(client, ConventionTable);

        try
        {
            // 第二次 InitTables 不得试图把二进制主键改成可空。
            client.CodeFirst.InitTables<DmBinaryGuidConventionItem>();
            client.CodeFirst.InitTables<DmBinaryGuidConventionItem>();

            var columns = ReadColumns(client, ConventionTable);
            Assert.NotEmpty(columns);

            AssertBinaryColumn(columns, "id");
            Assert.Equal("N", columns["id"].Nullable);

            AssertBinaryColumn(columns, "parent_id");
            Assert.Equal("Y", columns["parent_id"].Nullable);

            AssertBinaryColumn(columns, "explicit_binary_id");

            AssertTextGuidColumn(columns, "legacy_id");
            AssertTextGuidColumn(columns, "row_version");
            AssertTextGuidColumn(columns, "created_by");
            AssertTextGuidColumn(columns, "updated_by");
            Assert.Equal("Y", columns["created_by"].Nullable);
            Assert.Equal("Y", columns["updated_by"].Nullable);
            Assert.Equal("N", columns["row_version"].Nullable);

            // 显式 RAW(16) 的 Guid 属性仍走转换器；显式 CHAR(36) 的 Guid 属性 opt-out，按文本读写。
            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider
                .GetRequiredService<IRepository<DmBinaryGuidConventionItem, Guid>>();

            var parentId = Guid.NewGuid();
            var legacyId = Guid.NewGuid();
            var explicitBinaryId = Guid.NewGuid();

            var added = await repository.AddAsync(new DmBinaryGuidConventionItem
            {
                Name = "convention",
                ParentId = parentId,
                LegacyId = legacyId,
                ExplicitBinaryId = explicitBinaryId
            });

            var loaded = await repository.GetByIdAsync(added.Id);

            Assert.NotNull(loaded);
            Assert.Equal(parentId, loaded!.ParentId);
            Assert.Equal(legacyId, loaded.LegacyId);
            Assert.Equal(explicitBinaryId, loaded.ExplicitBinaryId);

            loaded.Name = "convention-updated";
            await repository.UpdateAsync(loaded);

            // 显式 opt-out 的 legacy_id 在开启 raw SQL 参数转换时也不能被 AOP 误转为二进制。
            var byLegacyId = await repository.FindAsync(item => item.LegacyId == legacyId);
            Assert.Single(byLegacyId);
            Assert.Equal(added.Id, byLegacyId[0].Id);
            Assert.Equal("convention-updated", byLegacyId[0].Name);
        }
        finally
        {
            DropTable(client, ConventionTable);
        }
    }

    [DmFact]
    public async Task Dm_BinaryGuid_Repository_ShouldSupportCrudNullableQueriesAndOptimisticLock()
    {
        if (!IsConfigured)
            return;

        await using var provider = BuildProvider(options => options.Identifiers = SqlSugarGuidStorageMode.Binary16);
        var client = provider.GetRequiredService<ISqlSugarClient>();

        DropTable(client, ItemTable);

        try
        {
            client.CodeFirst.InitTables<DmBinaryGuidItem>();

            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<DmBinaryGuidItem, Guid>>();

            var parent = await repository.AddAsync(new DmBinaryGuidItem { Name = "parent" });
            var child = await repository.AddAsync(new DmBinaryGuidItem { Name = "child", ParentId = parent.Id });

            Assert.NotEqual(Guid.Empty, parent.Id);
            Assert.NotEqual(Guid.Empty, child.Id);

            var loadedChild = await repository.GetByIdAsync(child.Id);
            Assert.NotNull(loadedChild);
            Assert.Equal("child", loadedChild!.Name);
            Assert.Equal(parent.Id, loadedChild.ParentId);
            Assert.Null(await repository.GetByIdAsync(Guid.NewGuid()));

            // 可空 Guid：== null / != null 经 SqlSugar 转换器后会被写成 @__guid_N + NULL，框架须改写为 IS NULL / IS NOT NULL。
            var roots = await repository.FindAsync(item => item.ParentId == null);
            Assert.Single(roots);
            Assert.Equal(parent.Id, roots[0].Id);

            var withParent = await repository.FindAsync(item => item.ParentId != null);
            Assert.Single(withParent);
            Assert.Equal(child.Id, withParent[0].Id);

            var byParent = await repository.FindAsync(item => item.ParentId == parent.Id);
            Assert.Single(byParent);
            Assert.Equal(child.Id, byParent[0].Id);

            var hasParent = await repository.FindAsync(item => item.ParentId.HasValue);
            Assert.Single(hasParent);

            var ids = new[] { parent.Id, child.Id };
            var byIds = await repository.FindAsync(item => ids.Contains(item.Id));
            Assert.Equal(2, byIds.Count);

            // ExistsAsync 会把 WHERE 包在分页子查询里，可空比较改写必须仍能命中。
            Assert.True(await repository.ExistsAsync(item => item.ParentId == null));
            Assert.Equal(1, await repository.CountAsync(item => item.ParentId == null));
            Assert.Equal(2, await repository.CountAsync());

            var page = await repository.GetPagedAsync(1, 10);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal(2, page.Items.Count);

            // 乐观锁：默认 RowVersion 仍是文本列；正确令牌成功，过期令牌抛并发冲突。
            var loaded = await repository.GetByIdAsync(child.Id);
            var stale = await repository.GetByIdAsync(child.Id);
            loaded!.Name = "child-updated";
            await repository.UpdateAsync(loaded);
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => repository.UpdateAsync(stale!));

            // 原始存储核对：id 为 16 字节大端，row_version 仍是文本列但可还原为 Guid。
            var storage = ReadStorage(client, ItemTable, "child-updated");
            Assert.Equal(child.Id.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][0]));
            Assert.Equal(16L, Convert.ToInt64(storage.Rows[0][1]));
            Assert.Equal(loaded.RowVersion, Guid.Parse(Convert.ToString(storage.Rows[0][2])!));

            // DeleteAsync 与 DeleteByIdAsync 都改走主键表达式，不能依赖内联 UUID 字面量。
            await repository.DeleteAsync(loaded);
            Assert.Null(await repository.GetByIdAsync(child.Id));

            await repository.DeleteByIdAsync(parent.Id);
            Assert.Equal(0, await repository.CountAsync());
        }
        finally
        {
            DropTable(client, ItemTable);
        }
    }

    [DmFact]
    public async Task Dm_BinaryGuid_RawSql_ShouldConvertGuidParametersAndMapEntitiesAndDtos()
    {
        if (!IsConfigured)
            return;

        await using var provider = BuildProvider(options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            options.ConvertRawSqlGuidParameters = true;
            options.NormalizeNullableGuidComparisons = true;
        });
        var client = provider.GetRequiredService<ISqlSugarClient>();

        DropTable(client, RawTable);

        try
        {
            client.CodeFirst.InitTables<DmBinaryGuidRawItem>();

            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<DmBinaryGuidRawItem, Guid>>();

            var parent = await repository.AddAsync(new DmBinaryGuidRawItem { Name = "raw-parent" });
            var child = await repository.AddAsync(new DmBinaryGuidRawItem { Name = "raw-child", ParentId = parent.Id });

            // 1) raw SQL 查询：@Id 是 Guid 参数，由兼容层转为 16 字节；DTO 的二进制 Guid 由转换器读取。
            var initialDto = Assert.Single(await client.Ado.SqlQueryAsync<DmBinaryGuidRawDto>(
                """
                SELECT "id" AS "Id",
                       "name" AS "Name",
                       "parent_id" AS "ParentId",
                       "row_version" AS "RowVersion",
                       "created_by" AS "CreatedBy",
                       "updated_by" AS "UpdatedBy"
                FROM "cloudl_guid_raw"
                WHERE "id" = @Id
                """,
                new SugarParameter[] { new("@Id", child.Id) }));

            Assert.Equal(child.Id, initialDto.Id);
            Assert.Equal("raw-child", initialDto.Name);
            Assert.Equal(parent.Id, initialDto.ParentId);
            Assert.Equal(child.RowVersion, initialDto.RowVersion);
            Assert.Null(initialDto.CreatedBy);
            Assert.Null(initialDto.UpdatedBy);

            // 2) raw SQL 更新：标识/外键 Guid 参数转二进制；文本 created_by / updated_by / row_version 参数按名称跳过，保持文本绑定。
            var newParentId = Guid.NewGuid();
            var newCreatedBy = Guid.NewGuid();
            var newUpdatedBy = Guid.NewGuid();
            var newRowVersion = Guid.NewGuid();

            var updated = await client.Ado.ExecuteCommandAsync(
                """
                UPDATE "cloudl_guid_raw"
                SET "parent_id" = @ParentId,
                    "created_by" = @CreatedBy,
                    "updated_by" = @UpdatedBy,
                    "row_version" = @RowVersion
                WHERE "id" = @Id
                """,
                new SugarParameter[]
                {
                    new("@ParentId", newParentId),
                    new("@CreatedBy", newCreatedBy),
                    new("@UpdatedBy", newUpdatedBy),
                    new("@RowVersion", newRowVersion),
                    new("@Id", child.Id)
                });

            Assert.Equal(1, updated);

            // raw SQL 直接按文本列比较：@CreatedBy / @RowVersion 必须未被转换为二进制，否则达梦会类型不匹配。
            var matchedText = await client.Ado.GetIntAsync(
                """
                SELECT COUNT(*) FROM "cloudl_guid_raw"
                WHERE "created_by" = @CreatedBy
                  AND "updated_by" = @UpdatedBy
                  AND "row_version" = @RowVersion
                """,
                new List<SugarParameter>
                {
                    new("@CreatedBy", newCreatedBy),
                    new("@UpdatedBy", newUpdatedBy),
                    new("@RowVersion", newRowVersion)
                });

            Assert.Equal(1, matchedText);

            // 3) raw SQL DTO 映射：二进制外键与文本审计/令牌列同时还原为 Guid。
            var updatedDto = Assert.Single(await client.Ado.SqlQueryAsync<DmBinaryGuidRawDto>(
                """
                SELECT "id" AS "Id",
                       "name" AS "Name",
                       "parent_id" AS "ParentId",
                       "row_version" AS "RowVersion",
                       "created_by" AS "CreatedBy",
                       "updated_by" AS "UpdatedBy"
                FROM "cloudl_guid_raw"
                WHERE "id" = @Id
                """,
                new SugarParameter[] { new("@Id", child.Id) }));

            Assert.Equal(child.Id, updatedDto.Id);
            Assert.Equal(newParentId, updatedDto.ParentId);
            Assert.Equal(newRowVersion, updatedDto.RowVersion);
            Assert.Equal(newCreatedBy, updatedDto.CreatedBy);
            Assert.Equal(newUpdatedBy, updatedDto.UpdatedBy);

            // 4) ORM 读取与表达式查询：二进制外键 / 文本审计与令牌列都能正确比较。
            var ormLoaded = await repository.GetByIdAsync(child.Id);
            Assert.NotNull(ormLoaded);
            Assert.Equal(newParentId, ormLoaded!.ParentId);
            Assert.Equal(newRowVersion, ormLoaded.RowVersion);
            Assert.Equal(newCreatedBy, ormLoaded.CreatedBy);
            Assert.Equal(newUpdatedBy, ormLoaded.UpdatedBy);

            var byParent = await repository.FindAsync(item => item.ParentId == newParentId);
            Assert.Single(byParent);

            var byCreatedBy = await repository.FindAsync(item => item.CreatedBy == newCreatedBy);
            Assert.Single(byCreatedBy);

            var byRowVersion = await repository.FindAsync(item => item.RowVersion == newRowVersion);
            Assert.Single(byRowVersion);

            // 5) 打开 raw SQL 参数转换时，ORM 自身的更新也不能把文本审计/令牌参数误转为二进制。
            ormLoaded.UpdatedBy = newUpdatedBy;
            ormLoaded.Name = "raw-child-updated";
            await repository.UpdateAsync(ormLoaded);

            var updatedViaOrm = await repository.GetByIdAsync(child.Id);
            Assert.NotNull(updatedViaOrm);
            Assert.Equal("raw-child-updated", updatedViaOrm!.Name);
            Assert.Equal(ormLoaded.RowVersion, updatedViaOrm.RowVersion);
            Assert.Equal(newCreatedBy, updatedViaOrm.CreatedBy);
            Assert.Equal(newUpdatedBy, updatedViaOrm.UpdatedBy);

            var ormStorage = ReadStorage(client, RawTable, "raw-child-updated");
            Assert.Equal(ormLoaded.RowVersion, Guid.Parse(Convert.ToString(ormStorage.Rows[0][2])!));
            Assert.Equal(newUpdatedBy, Guid.Parse(Convert.ToString(ormStorage.Rows[0][4])!));

            // 6) 标量 Guid 直读会拿到 byte[]，需要 RAWTOHEX 后再解析（迁移文档中的推荐做法）。
            var hex = await client.Ado.GetStringAsync(
                """SELECT RAWTOHEX("id") FROM "cloudl_guid_raw" WHERE "name" = @Name""",
                new SugarParameter[] { new("@Name", "raw-child-updated") });

            Assert.Equal(child.Id, Guid.Parse(hex));
        }
        finally
        {
            DropTable(client, RawTable);
        }
    }

    [DmFact]
    public async Task Dm_BinaryGuid_AllRolesBinary_ShouldSupportAuditAndRowVersionBinaryColumns()
    {
        if (!IsConfigured)
            return;

        await using var provider = BuildProvider(options =>
        {
            options.Identifiers = SqlSugarGuidStorageMode.Binary16;
            options.Audit = SqlSugarGuidStorageMode.Binary16;
            options.RowVersion = SqlSugarGuidStorageMode.Binary16;
            options.ConvertRawSqlGuidParameters = true;
        });
        var client = provider.GetRequiredService<ISqlSugarClient>();

        DropTable(client, AllRolesTable);

        try
        {
            client.CodeFirst.InitTables<DmBinaryGuidAllRolesItem>();

            var columns = ReadColumns(client, AllRolesTable);
            AssertBinaryColumn(columns, "id");
            AssertBinaryColumn(columns, "parent_id");
            AssertBinaryColumn(columns, "created_by");
            AssertBinaryColumn(columns, "updated_by");
            AssertBinaryColumn(columns, "row_version");
            Assert.Equal("Y", columns["created_by"].Nullable);
            Assert.Equal("Y", columns["updated_by"].Nullable);
            Assert.Equal("N", columns["row_version"].Nullable);

            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<DmBinaryGuidAllRolesItem, Guid>>();

            var actor = Guid.NewGuid();
            var item = await repository.AddAsync(new DmBinaryGuidAllRolesItem
            {
                Name = "all-roles",
                CreatedBy = actor,
                UpdatedBy = actor
            });
            var withoutUpdatedBy = await repository.AddAsync(new DmBinaryGuidAllRolesItem
            {
                Name = "without-updated-by",
                CreatedBy = actor
            });

            // Audit 也配置为二进制时，可空 UpdatedBy == null 仍需按 IS NULL 语义工作。
            var withoutUpdatedByRows = await repository.FindAsync(x => x.UpdatedBy == null);
            Assert.Single(withoutUpdatedByRows);
            Assert.Equal(withoutUpdatedBy.Id, withoutUpdatedByRows[0].Id);

            // 全部角色二进制时，raw SQL 的 @CreatedBy / @RowVersion 不再跳过，按二进制参数匹配。
            var rawMatched = await client.Ado.GetIntAsync(
                """
                SELECT COUNT(*) FROM "cloudl_guid_all"
                WHERE "created_by" = @CreatedBy AND "row_version" = @RowVersion
                """,
                new List<SugarParameter>
                {
                    new("@CreatedBy", actor),
                    new("@RowVersion", item.RowVersion)
                });

            Assert.Equal(1, rawMatched);

            // RowVersion 为 RAW(16) 时，仓储的乐观锁条件更新同样走转换器。
            var loaded = await repository.GetByIdAsync(item.Id);
            var stale = await repository.GetByIdAsync(item.Id);
            loaded!.Name = "all-roles-updated";
            await repository.UpdateAsync(loaded);
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => repository.UpdateAsync(stale!));

            // Audit / RowVersion 全部为二进制时，raw DTO 映射也同样走转换器。
            var dto = Assert.Single(await client.Ado.SqlQueryAsync<DmBinaryGuidAllRolesDto>(
                """
                SELECT "id" AS "Id",
                       "parent_id" AS "ParentId",
                       "row_version" AS "RowVersion",
                       "created_by" AS "CreatedBy",
                       "updated_by" AS "UpdatedBy"
                FROM "cloudl_guid_all"
                WHERE "id" = @Id
                """,
                new SugarParameter[] { new("@Id", item.Id) }));

            Assert.Equal(item.Id, dto.Id);
            Assert.Equal(loaded.RowVersion, dto.RowVersion);
            Assert.Equal(actor, dto.CreatedBy);
            Assert.Equal(actor, dto.UpdatedBy);

            var storage = client.Ado.GetDataTable(
                """
                SELECT RAWTOHEX("id") AS "id_hex",
                       LENGTHB("id") AS "id_bytes",
                       RAWTOHEX("row_version") AS "row_version_hex",
                       RAWTOHEX("created_by") AS "created_by_hex",
                       RAWTOHEX("updated_by") AS "updated_by_hex"
                FROM "cloudl_guid_all"
                WHERE "name" = @Name
                """,
                new SugarParameter[] { new("@Name", "all-roles-updated") });

            Assert.Equal(item.Id.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][0]));
            Assert.Equal(16L, Convert.ToInt64(storage.Rows[0][1]));
            Assert.Equal(loaded.RowVersion.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][2]));
            Assert.Equal(actor.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][3]));
            Assert.Equal(actor.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][4]));

            var ormByCreatedBy = await repository.FindAsync(x => x.CreatedBy == actor);
            Assert.Equal(2, ormByCreatedBy.Count);
        }
        finally
        {
            DropTable(client, AllRolesTable);
        }
    }

    [DmFact]
    public async Task Dm_BinaryGuid_MixedRoles_ShouldKeepIdentifiersChar36WhileAuditAndRowVersionAreBinary()
    {
        if (!IsConfigured)
            return;

        await using var provider = BuildProvider(options =>
        {
            options.Audit = SqlSugarGuidStorageMode.Binary16;
            options.RowVersion = SqlSugarGuidStorageMode.Binary16;
        });
        var client = provider.GetRequiredService<ISqlSugarClient>();

        DropTable(client, MixedRolesTable);

        try
        {
            client.CodeFirst.InitTables<DmBinaryGuidMixedRolesItem>();

            var columns = ReadColumns(client, MixedRolesTable);
            AssertTextGuidColumn(columns, "id");
            Assert.Equal("N", columns["id"].Nullable);
            AssertTextGuidColumn(columns, "parent_id");
            AssertBinaryColumn(columns, "created_by");
            AssertBinaryColumn(columns, "updated_by");
            AssertBinaryColumn(columns, "row_version");

            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<DmBinaryGuidMixedRolesItem, Guid>>();

            var actor = Guid.NewGuid();
            var item = await repository.AddAsync(new DmBinaryGuidMixedRolesItem
            {
                Name = "mixed",
                CreatedBy = actor,
                UpdatedBy = actor
            });
            var withoutUpdatedBy = await repository.AddAsync(new DmBinaryGuidMixedRolesItem
            {
                Name = "mixed-without-updated-by",
                CreatedBy = actor
            });

            var loadedByTextKey = await repository.GetByIdAsync(item.Id);
            Assert.NotNull(loadedByTextKey);
            Assert.Equal("mixed", loadedByTextKey!.Name);
            Assert.Equal(actor, loadedByTextKey.CreatedBy);

            var byCreatedBy = await repository.FindAsync(x => x.CreatedBy == actor);
            Assert.Equal(2, byCreatedBy.Count);

            var withoutUpdatedByRows = await repository.FindAsync(x => x.UpdatedBy == null);
            Assert.Single(withoutUpdatedByRows);
            Assert.Equal(withoutUpdatedBy.Id, withoutUpdatedByRows[0].Id);

            // 文本主键 + 二进制 RowVersion：仓储的乐观锁条件更新仍须按二进制令牌匹配。
            var stale = await repository.GetByIdAsync(item.Id);
            loadedByTextKey.Name = "mixed-updated";
            await repository.UpdateAsync(loadedByTextKey);
            await Assert.ThrowsAsync<ConcurrencyConflictException>(() => repository.UpdateAsync(stale!));

            var storage = client.Ado.GetDataTable(
                """
                SELECT "id",
                       RAWTOHEX("row_version") AS "row_version_hex",
                       RAWTOHEX("created_by") AS "created_by_hex",
                       RAWTOHEX("updated_by") AS "updated_by_hex"
                FROM "cloudl_guid_mixed"
                WHERE "name" = @Name
                """,
                new SugarParameter[] { new("@Name", "mixed-updated") });

            Assert.Equal(item.Id, Guid.Parse(Convert.ToString(storage.Rows[0][0])!));
            Assert.Equal(loadedByTextKey.RowVersion.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][1]));
            Assert.Equal(actor.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][2]));
            Assert.Equal(actor.ToString("N").ToUpperInvariant(), Convert.ToString(storage.Rows[0][3]));

            await repository.DeleteAsync(loadedByTextKey);
            Assert.Null(await repository.GetByIdAsync(item.Id));
        }
        finally
        {
            DropTable(client, MixedRolesTable);
        }
    }

    private static ServiceProvider BuildProvider(Action<SqlSugarGuidStorageOptions> configureGuidStorage)
    {
        var connectionString = Environment.GetEnvironmentVariable(DmFactAttribute.ConnectionVariable)!;
        var services = new ServiceCollection();

        services.AddCloudLSqlSugar(options =>
        {
            options.ConnectionString = connectionString;
            options.DbType = "Dm";
            options.IsAutoToUpper = false;
            configureGuidStorage(options.GuidStorage);
        });

        return services.BuildServiceProvider();
    }

    private static void DropTable(ISqlSugarClient client, string tableName) =>
        client.Ado.ExecuteCommand($"DROP TABLE IF EXISTS \"{tableName}\"");

    private static Dictionary<string, (string Type, long DataLength, long CharLength, string Nullable)> ReadColumns(
        ISqlSugarClient client,
        string tableName)
    {
        var table = client.Ado.GetDataTable(
            "SELECT COLUMN_NAME, DATA_TYPE, DATA_LENGTH, CHAR_LENGTH, NULLABLE " +
            "FROM ALL_TAB_COLUMNS WHERE TABLE_NAME = @TableName",
            new SugarParameter[] { new("@TableName", tableName) });

        var columns = new Dictionary<string, (string Type, long DataLength, long CharLength, string Nullable)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in table.Rows)
        {
            columns[Convert.ToString(row[0])!] = (
                Convert.ToString(row[1]) ?? string.Empty,
                Convert.ToInt64(row[2]),
                Convert.ToInt64(row[3]),
                Convert.ToString(row[4]) ?? string.Empty);
        }

        return columns;
    }

    private static void AssertBinaryColumn(
        Dictionary<string, (string Type, long DataLength, long CharLength, string Nullable)> columns,
        string name)
    {
        Assert.True(columns.ContainsKey(name), $"缺少列 {name}，实际列：{string.Join(", ", columns.Keys)}");

        var column = columns[name];
        var isBinary = column.Type.Contains("BINARY", StringComparison.OrdinalIgnoreCase)
            || column.Type.Contains("RAW", StringComparison.OrdinalIgnoreCase);

        Assert.True(isBinary, $"列 {name} 应为 RAW(16)/VARBINARY(16)，实际为 {column.Type}");
        Assert.Equal(16L, column.DataLength);
    }

    private static void AssertTextGuidColumn(
        Dictionary<string, (string Type, long DataLength, long CharLength, string Nullable)> columns,
        string name)
    {
        Assert.True(columns.ContainsKey(name), $"缺少列 {name}，实际列：{string.Join(", ", columns.Keys)}");

        var column = columns[name];
        var isBinary = column.Type.Contains("BINARY", StringComparison.OrdinalIgnoreCase)
            || column.Type.Contains("RAW", StringComparison.OrdinalIgnoreCase);

        Assert.False(isBinary, $"列 {name} 应保持文本存储，实际为 {column.Type}");
        Assert.Contains("CHAR", column.Type, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(36L, column.CharLength);
    }

    /// <summary>
    /// 读取原始存储列：序号 0=id 的 32 位 HEX、1=id 字节数、2=row_version 文本、3=created_by 文本、4=updated_by 文本。
    /// </summary>
    private static DataTable ReadStorage(ISqlSugarClient client, string tableName, string name) =>
        client.Ado.GetDataTable(
            $"""
             SELECT RAWTOHEX("id") AS "id_hex",
                    LENGTHB("id") AS "id_bytes",
                    "row_version" AS "row_version_text",
                    "created_by" AS "created_by_text",
                    "updated_by" AS "updated_by_text"
             FROM "{tableName}"
             WHERE "name" = @Name
             """,
            new SugarParameter[] { new("@Name", name) });
}

/// <summary>列约定测试实体：包含显式文本 opt-out 与显式二进制 Guid 属性。</summary>
[SugarTable("cloudl_guid_convention")]
public sealed class DmBinaryGuidConventionItem : AuditableEntity<Guid>
{
    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "parent_id")]
    public Guid? ParentId { get; set; }

    [SugarColumn(ColumnName = "legacy_id", ColumnDataType = "CHAR(36)")]
    public Guid? LegacyId { get; set; }

    [SugarColumn(ColumnName = "explicit_binary_id", ColumnDataType = "RAW(16)")]
    public Guid? ExplicitBinaryId { get; set; }
}

/// <summary>仓储 CRUD 测试实体。</summary>
[SugarTable("cloudl_guid_item")]
public sealed class DmBinaryGuidItem : AuditableEntity<Guid>
{
    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "parent_id")]
    public Guid? ParentId { get; set; }
}

/// <summary>raw SQL 映射与参数转换测试实体。</summary>
[SugarTable("cloudl_guid_raw")]
public sealed class DmBinaryGuidRawItem : AuditableEntity<Guid>
{
    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "parent_id")]
    public Guid? ParentId { get; set; }
}

/// <summary>raw SQL 查询 DTO：标识列为二进制，审计/令牌列为文本。</summary>
public sealed class DmBinaryGuidRawDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public Guid? ParentId { get; set; }

    public Guid RowVersion { get; set; }

    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>raw SQL 查询 DTO：审计与 RowVersion 也映射为二进制 Guid。</summary>
public sealed class DmBinaryGuidAllRolesDto
{
    public Guid Id { get; set; }

    public Guid? ParentId { get; set; }

    public Guid RowVersion { get; set; }

    public Guid? CreatedBy { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>审计与 RowVersion 全部切二进制的测试实体。</summary>
[SugarTable("cloudl_guid_all")]
public sealed class DmBinaryGuidAllRolesItem : AuditableEntity<Guid>
{
    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "parent_id")]
    public Guid? ParentId { get; set; }
}

/// <summary>标识列保持文本、审计与 RowVersion 二进制的混合配置测试实体。</summary>
[SugarTable("cloudl_guid_mixed")]
public sealed class DmBinaryGuidMixedRolesItem : AuditableEntity<Guid>
{
    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "parent_id")]
    public Guid? ParentId { get; set; }
}
