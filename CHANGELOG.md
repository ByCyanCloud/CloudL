## [0.9.2] - 2027-01-02

### 变更

- **优化默认 `InMemoryRefreshTokenStore` 的清理与撤销成本**：过期清理从“每次 `StoreAsync` 全量扫描”改为至多每 30 秒一次且并发时只允许一个线程扫描；
  `RevokeAllForUserAsync` 改为通过按用户维护的 Token 索引删除，不再遍历全部 Token。一次性消费、过期校验和撤销语义不变，
  主表和按用户分组的 `HashSet` 在同一把锁内更新，避免并发写入与撤销导致漏撤销或误删。全量清理期间其他操作需等待。
- **优化 EF Core `SaveChanges` 的 ChangeTracker 扫描**：原来事件收集、审计字段填充、墙上钟换算各遍历一次 ChangeTracker，
  现在只取一次跟踪快照，在一次遍历中完成三件事，保存成功后复用快照清空事件。无事件实体不再创建只读包装对象。
- **优化领域事件分发器的反射开销**：按事件类型缓存编译后的调用委托和处理器类型，不再每个事件/处理器执行
  `MakeGenericType`、`GetMethod`、`MethodInfo.Invoke` 及 `object[]` 分配。跳过未启用的调试和信息日志参数构造，异常列表按需分配。
- **优化 SqlSugar 写路径的 DateTime 反射与主键表达式构建**：墙上钟字段访问器按实体类型编译缓存，
  不再每次新增/更新用 `PropertyInfo.GetValue/SetValue` 反射；`GetByIdAsync` / `DeleteByIdAsync` 的主键表达式
  复用参数与属性表达式节点，减少每次调用的小对象分配。
- **新增性能基准工程**：引入 `benchmarks/CloudL.Benchmarks`（BenchmarkDotNet，覆盖领域事件、EF 保存、
  Refresh Token 与 SqlSugar 四类场景，不参与 NuGet 打包）及一键运行脚本 `build/benchmark.ps1`。

### 迁移影响

- 无 API 变更，无需迁移。过期 Token 仍不会通过 `ConsumeAsync` 返回，并会在后续写入触发的节流清理中被释放；
  清理由写入触发，间隔至少 30 秒。没有后续写入时不主动扫描，消费时仍会校验过期时间。
- `SaveChanges` 优化不改变审计字段、并发令牌和领域事件的可见语义。领域事件处理器若**同步**抛异常，不再被反射
  额外包一层 `TargetInvocationException`，而是直接向上传播原本异常（异步返回的 `Task` 异常行为不变）。
- 基准工程仅用于开发和性能对比，不随框架包发布，也不要求业务项目引用。Refresh Token 存储仍为单进程默认实现，
  多实例部署继续需要替换为共享存储。

## [0.9.1] - 2027-01-02

### 变更

- **`CloudL.SqlSugar` 增加 `IConfiguration` 绑定与 `ConnectionConfig` 原生扩展钩子**：
  新增 `AddCloudLSqlSugar(IConfiguration, ...)` 重载（默认 `SqlSugar` 配置节，可指定节名；`ConnectionString`
  未配置时回退到 `ConnectionStrings:Default`，并保留绑定后的 `Action<SqlSugarOptions>` 回调）。新增
  `AddCloudLSqlSugar(..., Action<ConnectionConfig>)` 重载，在框架默认配置完成后允许追加 `MoreSettings`、AOP、
  外部服务等 SqlSugar 原生设置。模板 `ProjectSqlSugarModule` 改用配置绑定重载。
- **修复达梦二进制 Guid 与业务 AOP 的组合方式**：启用 SQL 兼容重写时，框架自动先执行 Guid 改写，再调用业务在
  `ConnectionConfig` 钩子中设置的 `AopEvents.OnExecutingChangeSql` 回调，业务无需再手动保存/包装框架回调；
  其它 AOP 字段不受影响。
- **模板新增 `--database` 选项**：`postgresql`（默认）/ `sqlserver` / `dm` 同时支持 EF Core 与 SqlSugar；
  `mysql` / `sqlite` / `oracle` 当前仅 SqlSugar 版支持（EF Core 版选择时会给出明确的编译错误）。
  生成时同步切换 EF 提供程序包与 `UseCloudL*`、SqlSugar `DbType` 以及开发环境连接串示例。
- **EF Core 注册新增 `Action<IServiceProvider, DbContextOptionsBuilder>` 重载**：可在配置数据库时从容器解析依赖
  （动态连接串、租户路由、密钥读取等）；原有单参数重载保持不变。

### 迁移影响

- 新增重载是增量 API，现有 `AddCloudLSqlSugar(Action<SqlSugarOptions>)` 行为不变，无需迁移。
- 使用新 `ConnectionConfig` 钩子时，不要整体替换 `ConfigureExternalServices` 或 `EntityService`，否则会丢失框架列约定；
  只应修改现有对象/属性或追加 AOP 回调。若此前业务自行组合过 `OnExecutingChangeSql`，请避免再手动包装，改用钩子。
- 模板中的 SqlSugar 配置继续使用相同的 `SqlSugar:*` 键和 `ConnectionStrings:Default`；无需改配置节结构。
- `--database` 默认 `postgresql`，不传时生成的既有行为不变；`--orm ef --database mysql|sqlite|oracle` 会编译失败并
  提示改用 `--orm sqlsugar`。生成后的数据库切换仍可按 README 手动修改（EF 迁移需重新生成）。

## [0.9.0] - 2026-12-28

### 变更

- **`CloudL.SqlSugar` 新增可选二进制 Guid 存储**：新增 `SqlSugarGuidStorageMode`（`Char36` / `Binary16`）、
  `SqlSugarGuidStorageOptions` 与 `SqlSugarOptions.GuidStorage`，按 `Identifiers` / `Audit` / `RowVersion`
  三个角色独立配置；默认全部 `Char36`，不配置时与旧版本行为一致。
  - 达梦 `Binary16` 使用 `RAW(16)` + `GuidBinaryConverter`（RFC 4122 大端 16 字节），公开
    `GuidBinaryConverter.ToBytes` / `FromBytes` 供 raw SQL 等场景手动转换。列约定按属性名或列名识别角色
    （覆盖查询 DTO / 种子行等非实体类型）；对应角色为 Binary16 时，作者显式 `[SugarColumn(ColumnDataType = "...")]`
    优先，显式二进制类型只接受 16 字节的 `RAW(16)` / `BINARY(16)` / `VARBINARY(16)`，其它二进制长度或 `BLOB` 会在模型映射时报错。
  - PostgreSQL / SQL Server 保持原生 `uuid` / `uniqueidentifier`，`Binary16` 作为同义模式接受、不安装转换器；
    MySQL / SQLite / Oracle 等其他 provider 开启 Binary16 会在启动时明确失败（MySQL 尚未完成真库集成验证）。
  - 新增可空 Guid 比较改写（`NormalizeNullableGuidComparisons` 默认 `true`，仅达梦二进制模式安装）：只在 WHERE
    条件范围内改写转换器生成的空 GUID 比较（支持包装查询、CTE / 子查询中的 WHERE，不触碰 SET 赋值）。同时新增可选的
    raw SQL Guid 参数兼容开关 `ConvertRawSqlGuidParameters`（默认 `false`；仅支持达梦且 `Identifiers = Binary16`，
    其它配置启动失败），按名称跳过仍为文本的审计 / RowVersion 参数以及模型映射时登记的显式 opt-out 文本 Guid 列。
  - 仓储 `GetByIdAsync`、`DeleteByIdAsync` 改为按主键表达式查询 / 删除；`DeleteAsync` 在二进制标识列模式下改用主键表达式，
    默认 `Char36` 仍保留 `Deleteable(entity)`（继续触发 SqlSugar 实体级 Data AOP），两种路径都仍收集领域事件。
    同步补充非 Guid 主键与默认路径 Data AOP 回归。
- **测试与文档**：新增达梦真库二进制测试（5 个）和离线 Guid 存储测试（40 个）；README / CONTRACT 增加配置、
  Provider 支持、字节序、兼容边界与达梦实测记录。

### 迁移影响

- **默认零变化**：不配置 `SqlSugarOptions.GuidStorage` 的项目继续使用原有 `CHAR(36)` / 原生 UUID 映射和仓储行为
  （`DeleteAsync` 仍走 `Deleteable(entity)`，实体级 Data AOP 不变），无需数据库迁移；新增公开 API 为增量。
- **开启 Binary16 是库结构破坏性变更**：框架不会自动修改表结构或搬迁数据。请先备份，由业务迁移脚本 / 重建将相关
  Guid 列改为 `RAW(16)` 并转换数据，再切换配置；旧 `CHAR(36)` 表不能只改配置运行。
- **角色组合**：`Identifiers` 覆盖主键、外键及其它业务 Guid；主键与外键必须使用相同模式。`Audit`、`RowVersion`
  可独立保持文本或切二进制；在对应角色为 Binary16 时，显式 `[SugarColumn(ColumnDataType)]` 可对个别列 opt-out 或指定二进制类型。
- **raw SQL 兼容有边界**：`ConvertRawSqlGuidParameters` 默认关闭；开启后仍按参数名跳过文本审计 / 令牌参数，
  并跳过模型映射时登记的显式 opt-out 文本 Guid 列；与属性 / 列名完全无关的自定义参数名仍可能被误转，生产代码优先用仓储 /
  表达式或显式二进制参数。该开关现在要求所有 provider 都必须满足“达梦 + `Identifiers = Binary16`”，否则启动失败。
  直接使用 SqlSugar `InSingle` /
  `.In(guid)` / 绕过仓储的 `Deleteable(entity)` 及 `SqlQueryAsync<Guid>` 不在兼容范围内；`SqlQueryAsync<Guid>`
  请改用 `RAWTOHEX` 或 `GuidBinaryConverter.FromBytes`。
- **二进制模式的删除 AOP**：达梦二进制标识列模式下 `DeleteAsync` 使用主键表达式，SqlSugar 实体级
  `DataExecuting` / `DataChangesExecuted` 的 `DeleteByObject` 回调不会触发；默认 `Char36` 不受影响。若业务依赖删除侧实体级
  Data AOP，请评估后再开启二进制标识列。
- **AOP 占用**：达梦二进制模式在启用 SQL 兼容重写时会设置 `ConnectionConfig.AopEvents.OnExecutingChangeSql`；
  业务若需自定义 AOP，请组合而非覆盖。
- **MySQL 尚未开放**：`binary(16)` 需补充真库集成测试后再支持；当前配置会在启动时失败并提示。

## [0.8.1] - 2026-12-25

> 本版主要是 **模板增强**：框架运行时包（Core / EF Core / SqlSugar / AspNetCore / Time 等）的公开 API 与运行行为较
> 0.8.0 **没有变化**，已有 0.8.0 项目无需升级运行时包；从更早版本升级请仍阅读下方 [0.8.0] 的迁移说明。

### 变更

- **`CloudL.Templates` 新增 `--orm` 选项**：默认 `ef` 仍生成 `TemplateProject.EntityFrameworkCore`；新增
  `--orm sqlsugar` 生成 `TemplateProject.SqlSugar`（`AddProjectSqlSugar`、`UserRepository`、`SqlSugarHealthCheck`、
  SqlSugar 版 `DbMigrator`），并从解决方案/包引用中排除 EF Core 项目。SqlSugar 版实体导航属性标记 `[NotPersisted]`、
  公共无参构造供 ORM 物化，模板 `UserRepository` 显式维护 `UserRole` 关联表。
  `appsettings.json` 在 SqlSugar 版加入 `SqlSugar:DbType` / `IsAutoToUpper` / `EnableInitTables` / `EnableSqlLog` 配置项。

### 迁移影响

- 默认 `--orm ef` 的生成结果与旧模板保持同构（只多出供 SqlSugar 使用的 `[NotPersisted]` 标注与公共无参构造，不影响 EF 模型/迁移）。
- SqlSugar 版模板的 `DbMigrator` 使用开发期 `CodeFirst.InitTables(...)` 初始化表结构；生产请改用版本化 SQL 脚本
  + `SqlSugarMigrationRunner`。已有项目无法通过升级包自动切换 ORM，需重新生成骨架或手工迁移持久化层。
- 该模板选项自 `CloudL.Templates 0.8.1` 起提供；使用旧版模板请先 `dotnet new uninstall CloudL.Templates`，
  再 `dotnet new install CloudL.Templates::0.8.1`（或更新到更高版本）。

## [0.8.0] - 2026-12-23

> ⚠️ **已有 NuGet 业务项目升级前请先确认以下变化**（本批未删除公开成员；除运行语义变化外，还包含 `[Obsolete]` 警告与需要调整装配的破坏性变更）：
>
> 1. **SqlSugar 乐观锁变严格**：`UpdateAsync(entity)` 现在会用实体携带的 `RowVersion` 做条件更新；旧代码若直接更新新建/未先查询的实体，
>    会得到 `ConcurrencyConflictException`（不再静默覆盖）。先查询实体，或改用 `UpdateAsync(entity, expectedRowVersion)`。
> 2. **`CloudLTime` 静态门面已过时且框架内部不再使用**：`Time:Clock` 改为注册容器级 `ICloudLClock`。业务代码若直接调用
>    `CloudLTime.Now()` / `CloudLTime.Configure(...)`，升级会出现 `CS0618` 过时警告（项目开了 warnings-as-errors 会编译失败），
>    请改为注入 `ICloudLClock`；手工构造、未注入时钟的 Context/仓储现在回退不可变 `CloudLClock.Default`（Utc），不再读旧静态配置。
> 3. **`Logging:RevealSensitiveDataInLogs=false` 现在对验证/异常/认证失败日志的 query 也脱敏**；若显式设为 `false`，这些日志里的
>    `access_token` 等不再明文（默认 `true` 的输出不变）。
> 4. **领域事件与重试边界修正**：EF 执行策略不再重放提交后的领域事件处理；保存失败不再清空实体上的领域事件；SqlSugar 提交后先结束事务深度再分发事件。
>    依赖旧行为（例如把事件当重试去重、或在事件处理器里依赖事务内状态）的自定义代码请检查。
> 5. **仓储分页参数开始强制校验**：`GetPagedAsync` 现在对 `pageIndex < 1`、`pageSize < 1`、`pageSize > 100`
>    或偏移量溢出直接抛 `ArgumentOutOfRangeException`（HTTP 层的 `PagedRequestDto` 原本就会校验/模板服务会 clamp，
>    直接调用仓储且依赖数据库自行处理的代码需先修正参数）。
> 6. **移除按 `ProviderName` 的模型约定兜底**：直接调用 `UseNpgsql(...)` / `UseDm(...)` 的 Context 不再套用框架的时间列约定；
>    必须改用 `UseCloudLPostgreSql(...)` / `UseCloudLDm(...)`，或自行注册 `CloudLModelConventionsExtension`。
> 7. **`CloudL.Core` 已拆分为兼容元包**：真实类型迁至 `CloudL.Domain.Shared`、`CloudL.Domain`、`CloudL.Application.Contracts`、
>    `CloudL.Application`。继续引用 `CloudL.Core` 的旧项目通过类型转发/传递依赖**无需改 csproj 即可编译运行**；
>    但用 `typeof(...).Assembly` 判断 `CloudL.Core` 的反射/扫描代码会看到新的程序集名（如 `CloudL.Domain` / `CloudL.Application`），
>    需要按新包名调整。想减少依赖时，可按层改为直接引用四个拆分包（新模板已切换）。
>
> 框架模板的 `Program.cs` / 模块文件是“复制”而非 NuGet 依赖：升级包不会自动更新它们，建议按 `CONTRACT.md §7` 运行
> `pwsh ./build/compare-template.ps1 -ProjectPath <项目根>` 合并；不合并也不影响已有 API，但拿不到模板的后续改进。

### 变更

- **Web 注册入口可组合**：`AddCloudLAspNetCore(configuration)` 保留为全量总装入口，内部拆出可单独调用的
  `AddCloudLTime`、`AddCloudLSensitiveDataLogging`、`AddCloudLJwtAuthentication(configuration)`、
  `AddCloudLAccountSecurity`、`AddCloudLHttpClients`；新增 `AddCloudLControllers(configuration)`
  一次完成 MVC、snake_case JSON、`ValidationFilter` 与敏感日志策略装配。模板已改用该入口；
  只需要统一响应/验证的宿主不必再配置 JWT。
- **SqlSugar 默认更新启用乐观锁检测**：`UpdateAsync(entity)` 以实体当前携带的 `RowVersion` 为期望令牌做条件更新，
  受影响行数为 0 时抛 `ConcurrencyConflictException`；保留 `UpdateAsync(entity, expectedRowVersion)` 供独立传入期望令牌。
  EF 与 SqlSugar 的实体审计/并发字段变更规则抽到 Core 的同一份 internal 实现，减少两边漂移。
- **`Time:Clock` 提前到注册/启动期校验**：`TimeOptions` 实现 `IValidatableObject`；`AddCloudLTime` 在注册时立即校验并生效，
  `AddCloudLAspNetCore` 复用同一入口。未知口径或无法解析的偏移不再拖到第一次写入实体才抛异常。
- **时钟从进程级静态迁移到 DI**：新增 `ICloudLClock` / `CloudLClock`；`AddCloudLTime` 现在注册由
  `TimeOptions` + `TimeProvider` 组成的容器级时钟，**不再写 `CloudLTime` 静态**。EF Core 通过
  `CloudLClockOptionsExtension` 把宿主时钟带入 `SaveChanges`，SqlSugar 仓储通过构造注入同一时钟，
  `SqlSugarMigrationRunner` 新增 `(client, ICloudLClock)` 重载。`JwtTokenService` 使用注入的 UTC `TimeProvider`
  生成 `iat` / `nbf` / `exp`（`nbf` 与 `exp` 现在来自同一个注入时钟，避免假时钟下 nbf 晚于 exp）。
- **异常映射成为可替换策略**：新增 `IExceptionMapper` / `ExceptionMapping` / `DefaultExceptionMapper`；
  `ExceptionHandlingMiddleware` 改为从 DI 取映射器（保留的旧公开构造仍使用默认映射），并新增
  `AddCloudLExceptionHandling()` 与 `UseCloudLExceptionHandling()`。业务自定义异常不再需要修改框架 `switch`。
  异常中间件、JWT 认证失败与限流响应统一经由 `ApiResponseWriter` 写出。
- **EF 数据库模型约定下放到提供程序包**：新增 `CloudLModelConventionsExtension`；
  `UseCloudLPostgreSql` / `UseCloudLDm` 通过它挂载时间列类型约定，新增提供程序无需修改 `FrameworkDbContext`。
  现在进一步移除了核心中按 `ProviderName` 的旧兜底分支：列约定只由提供程序通过该扩展挂载，核心不再包含数据库名称判断。
- **旧静态 `CloudLTime` 标记 `[Obsolete]` 且内部彻底脱钩**：Web、EF、SqlSugar、迁移执行器与实体构造占位均改用
  `ICloudLClock` 或不可变 `CloudLClock.Default`（Utc）；静态类仅为旧代码源码兼容保留，后续主版本移除。
- **模板示例改为兼容两种 ORM 的写法**：`UserService` 的 `CreateAsync` / `UpdateAsync` / `DeleteAsync`
  把多步数据库写入包进 `IUnitOfWork.ExecuteInTransactionAsync`，不再依赖 EF 的延迟提交语义；
  刷新令牌/访问令牌的过期时间改用注入的 `TimeProvider`，不再直接读 `DateTimeOffset.UtcNow`。
- **仓储契约注释对齐实现**：`IRepository` XML 文档现在明确写出 EF 跟踪 vs SqlSugar 即时 SQL 的写时机差异、
  `FindSingleForUpdateAsync` 不保证数据库行锁、`DeleteByIdAsync` 在 SqlSugar 下不收集领域事件；
  新增一组同一用例分别运行 EF 与 SqlSugar 的仓储契约测试（CRUD 往返与过期并发更新）。
- **SqlSugar 列约定从 DI 模块剥离**：列类型/列名/可空性/主键/`NotPersisted` 规则集中到内部
  `SqlSugarColumnConventions`，`SqlSugarModule` 只保留注册与客户端配置，便于单独维护。
- **仓储分页边界由 EF 与 SqlSugar 共用同一校验**：新增内部 `PagingGuard`，`GetPagedAsync` 在访问数据库前拒绝
  `pageIndex < 1`、`pageSize < 1 / > 100` 以及 Skip 偏移量溢出，避免把错误参数交给 SQL 或产生 int 溢出。
- **新增容器级对象映射入口**：`AddCloudLApplication(mappingAssemblies)` 为本容器创建独立 Mapster 配置并注册
  `ICloudLMapper`（不读写 `TypeAdapterConfig.GlobalSettings`）；模板 `Program.cs` 与 `UserService` 已改用该入口。
  `AddCloudLCore` 与 `.Adapt<T>()` 保留为兼容旧项目的全局路径。
- **支持多个不同的 EF CloudL DbContext**：首次 `AddCloudLEntityFrameworkCore<TContext>` 仍是主 Context，
  继续承接默认 `IRepository<,>` / `IUnitOfWork`；后续 Context 新增
  `IContextRepository<TContext,TEntity,TKey>` / `IContextUnitOfWork<TContext>` 访问，事务与事件边界按 Context 隔离。
  同一 `TContext` 重复注册仍抛清晰异常；SqlSugar 仍只支持单 Context。
- **领域事件处理器失败策略可配置**：新增 `DomainEventDispatchOptions.ContinueOnHandlerException`（默认 `false`，保持
  任一处理器异常即中止并原样抛出的旧行为）；设为 `true` 时记录每个失败、继续执行其余处理器并在最后统一抛
  `AggregateException`（取消令牌触发的中止始终立即抛出）。
- **注入时钟的 Local 口径换算与 `TimeProvider.LocalTimeZone` 对齐**：`CloudLClock.ToWallClock` 使用注入
  `TimeProvider` 的本地时区，而非进程本地时区，使假时钟的 `Now()` 与墙上钟换算一致。
- **`CloudL.Core` 拆分为四个细粒度包 + 兼容元包**：
  - `CloudL.Domain.Shared`：常量、异常、时间/时钟、持久化标记
  - `CloudL.Domain`：实体/值对象/领域事件/`IRepository`/`IUnitOfWork`
  - `CloudL.Application.Contracts`：分页 DTO 与应用端口接口
  - `CloudL.Application`：领域事件分发与对象映射（依赖 Mapster）
  - `CloudL.Core` 程序集只保留 47 个公开类型的 `TypeForwardedTo`，并依赖上面四包；不再直接携带实现或 Mapster 依赖
  框架的 EF/SqlSugar/AspNetCore 包已改为只引用所需的最小子集；模板各层 csproj 改为按层引用拆分包，
  `Domain.Shared` / `Domain` / `Application.Contracts` 不再被迫带入 Mapster 或应用基础设施。
- **从 `CloudL.AspNetCore` 拆出 `CloudL.AspNetCore.HttpClients`**：把 `HttpClientEntryOptions`、`HttpClientService`
  与 `AddCloudLHttpClients` 的实际实现移到新包；原 `HttpClientService`/`HttpClientEntryOptions` 类型通过类型转发保留旧命名空间，
  主包旧扩展方法仍保留并委托新入口（行为不变）。只需要 HTTP 客户端封装的宿主可直接引用新包并使用
  `CloudL.AspNetCore.HttpClients.HttpClientServiceCollectionExtensions.AddCloudLHttpClients(...)`。
- **从 `CloudL.AspNetCore` 拆出 `CloudL.AspNetCore.Logging`**：把 `SensitiveDataLoggingOptions`、`ISensitiveDataLogPolicy`、
  `SensitiveDataLogPolicy`、`SensitiveDataRedactor`、`AddCloudLSensitiveDataLogging` 与 `UseCloudLRequestLogging`
  的实现移到新包；原类型通过类型转发保留旧命名空间，旧扩展入口保留并委托（行为不变）。需要独立使用日志能力的宿主可只引用新包，
  使用 `CloudL.AspNetCore.Logging.Extensions` 命名空间下的入口。
- **从 `CloudL.AspNetCore` 拆出 `CloudL.AspNetCore.Security`**：把 `JwtOptions`、`LoginProtectionOptions`、`PasswordHasherOptions`、
  `CurrentUser`、`JwtTokenService`、`Pbkdf2PasswordHasher`、`InMemoryLoginAttemptGuard`、`InMemoryRefreshTokenStore`
  与 `AddCloudLAccountSecurity` 的实现移到新包；原类型通过类型转发保留旧命名空间，主包旧入口保留并委托。
  后续又把 `AddCloudLJwtAuthentication`（含 401/403 统一响应）实现迁入 Security 包，主包旧入口继续保留并委托。
- **Security 包承接 JWT Bearer 注册实现**：两个 `AddCloudLJwtAuthentication` 重载及认证失败响应日志/统一响应写出从
  `CloudL.AspNetCore` 移入 `CloudL.AspNetCore.Security`；Security 增加对 Web/Logging 拆分包的项目依赖，主包移除
  `Microsoft.AspNetCore.Authentication.JwtBearer` 与 `Microsoft.Bcl.Cryptography` 的直接包引用（由 Security 传递）。
- **Web 包承接剩余管道辅助实现**：`UseCloudLExceptionHandling` 与 `UseCloudLRequestBodyBuffering` 的实现迁入
  `CloudL.AspNetCore.Web.Extensions.WebApplicationBuilderExtensions`；主包旧入口保留并委托，清空主包的空包引用并清理
  堆积 using。`CloudL.AspNetCore` 现为聚合/兼容入口包（`AddCloudLAspNetCore`、旧门面、启动信息日志）。
- **新增不依赖 ASP.NET Core 的 `CloudL.Time` 包**：把 `AddCloudLTime` 的配置绑定、`Time:Clock` 校验与
  `ICloudLClock`/`TimeProvider` 注册实现移入新包；`CloudL.AspNetCore` 旧扩展门面保留并委托，行为不变。
  `TimeOptions` / `ICloudLClock` / `CloudLClock` 等类型位置不变（仍在 `CloudL.Domain.Shared`）。
- **从 `CloudL.AspNetCore` 拆出 `CloudL.AspNetCore.Web`**：把统一响应（`ApiResponse`）、异常映射/中间件、验证过滤器、
  `CloudLJson`、CORS 选项、限流类型与 `AddCloudLControllers`/`AddCloudLJsonOptions`/`AddCloudLCors`/`AddCloudLSwagger`/
  `UseCloudLSwagger` 的实现移到新包；原类型通过类型转发保留旧命名空间，主包旧扩展入口保留并委托。
  Swagger 依赖随之移入 Web 包，主包通过引用 Web 包继续提供完整能力。

### 修复

- **脱敏模式仍可能泄露 query 里的敏感值**：`ValidationFilter`、`ExceptionHandlingMiddleware` 与 JWT Challenge/Forbidden
  的日志 `[Request]` 行此前直接记录原始 `QueryString`，即使 `Logging:RevealSensitiveDataInLogs=false`，`access_token` 等仍会明文落盘；
  现在统一经 `ISensitiveDataLogPolicy.FormatQueryString` 处理（请求摘要此前已经处理）。`true` 时保持原文。
- **EF 重复注册报错误导**：重复调用 `AddCloudLEntityFrameworkCore` 现在明确提示“当前只支持一个 CloudL DbContext”，
  不再误报“已启用 SqlSugar”。
- **传递依赖安全升级**：`Microsoft.Bcl.Cryptography` 固定到 `10.0.16`（原 `10.0.2`），
  `System.Security.Cryptography.Pkcs` 统一固定到 `10.0.13`（原 `8.0.1` / `9.0.11`），
  消除 NuGet 审计报告的高危/中危 DoS 告警（GHSA-jhxf-6qff-p2jg、GHSA-846f-f764-76mx、GHSA-2fmv-rv2c-59x7）。
- **模板冒烟脚本的两个可靠性问题**：每次运行先清理专用包缓存里的 `CloudL.*`，避免版本号未变时 NuGet 复用上一版二进制；
  健康检查改用 `-SkipHttpErrorCheck`，按脚本原意把数据库未启动时的 503 也视为“已到达探针”（仍拒绝 401/403）。
- **EF 执行策略可能重放已提交事务**：`ExecuteInTransactionAsync` 原先在 `ExecutionStrategy.ExecuteAsync` 委托内部调用提交后的领域事件分发；
  若处理器抛出可重试的瞬时异常，策略会把已经提交的业务事务再执行一次。现在延迟范围跨策略存在，**提交成功并退出执行策略之后才分发事件**。
- **保存失败会丢掉领域事件**：`FrameworkDbContext.SaveChangesCoreAsync` 原先在 `finally` 里无条件清空实体事件，
  执行策略遇到瞬时保存失败重试时事件已经消失。现在仅在保存成功后清空，失败时事件保留供重试重新收集。
- **SqlSugar 提交后处理器的新事件会滞留**：`SqlSugarUnitOfWork` 原先在 `_transactionDepth > 0` 时执行提交后的分发，
  处理器里的新写入会把事件塞进已经取走的延迟队列。现在先结束事务深度并退出 try/catch，再分发事件，处理器写入立即按新事务处理。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。公开 API 仅新增重载/方法，未删除或修改已有签名。**
- 默认异常映射与 HTTP 响应体不变。自定义 `IExceptionMapper` 返回的 `Message` 会直接返回给调用方，需自行确保不泄露内部信息。
- `CloudL.EntityFrameworkCore.PostgreSql` 现在项目引用 `CloudL.EntityFrameworkCore`（同版本锁步）；`UseCloudLPostgreSql` 的列类型结果不变。
- ⚠️ **SqlSugar 行为更严格**：若旧代码把新建/令牌不是数据库原始值的实体直接交给 `UpdateAsync(entity)`，依赖的是无条件覆盖，
  升级后会得到 `ConcurrencyConflictException`。请先查询实体，或改用 `UpdateAsync(entity, expectedRowVersion)` 明确传入期望令牌；
  EF 侧不变。
- `Logging:RevealSensitiveDataInLogs=false` 时，验证失败、异常与认证失败日志中的 query 由明文变为脱敏；
  默认值 `true` 的日志内容不变。
- `Time:Clock` 为非法值时现在在服务注册阶段抛 `InvalidOperationException`；合法配置行为不变。
- ⚠️ `CloudLTime` 已标记 `[Obsolete]`，且 `AddCloudLTime`/持久化/迁移/实体构造占位全部不再读取或配置它。直接调用旧静态 API
  会产生 `CS0618` 警告（warnings-as-errors 下会失败）；手工构造且未注入时钟的 EF Context / SqlSugar 仓储回退不可变
  `CloudLClock.Default`（Utc），原 `CloudLTime.Configure(...)` 不再影响它们。请注入或注册 `ICloudLClock`；EF/SqlSugar 实际审计时间走容器时钟。
- ⚠️ **直接使用 `UseNpgsql(...)` / `UseDm(...)` 的 Context 不再应用框架的“不带时区时间列”等模型约定**：请改用
  `UseCloudLPostgreSql(...)` / `UseCloudLDm(...)`，或手工添加 `CloudLModelConventionsExtension`（可通过公开构造器注册到
  `DbContextOptionsBuilder`）。`UseCloudLPostgreSql` / `UseCloudLDm` 的结果不变。直接 `UseSqlServer` 原本不需要时间列约定，不受影响。
- 实体 `CreatedAt` 在插入时由持久化时钟写入（`CreatedAt` 构造占位值不再决定落库值）；手工构造的 EF Context / SqlSugar 仓储
  未注入时钟时回退 `CloudLClock.Default`（Utc）。
- EF `SaveChanges` 失败后，实体上的领域事件不会再被无条件清空：如果后续在同一实体上成功保存，事件会在那次成功保存后分发。
  不打算重试失败实体时，丢弃该实体/上下文即可；需要清理其待发事件可调用 `ClearDomainEvents()`。
- EF 提交后领域事件处理器抛错仍会向调用方抛出（此时数据已提交，这是既有的“提交后分发”代价），但不再导致事务自动重放。
- SqlSugar 提交后领域事件处理器里的新写入现在属于独立新事务并立即分发其领域事件；不再滞留在旧事务的延迟队列中。
- 模板文件是复制式升级：现有业务项目若执行 `compare-template.ps1` 同步模板，会拿到 `UserService` 的事务化写法与
  新增的 `TimeProvider`、`ICloudLMapper` 构造参数，以及 `Program.cs` 从 `AddCloudLCore` 改为
  `AddCloudLApplication`（均自动由 DI 解析，无需手工注册）；不运行脚本不影响 NuGet 包的现有 API。
- `AddCloudLCore` + `.Adapt<T>()` 的行为不变，仍使用进程级 Mapster 全局配置；只有改用 `AddCloudLApplication`
  并注入 `ICloudLMapper` 的新写法才获得容器隔离。多宿主/并行测试请迁移到新入口。
- 多 Context 是增量能力：只注册一个 Context 的项目行为不变；若曾把“第二次 AddCloudLEntityFrameworkCore 必失败”作为守卫，
  现在只对**同一 TContext 重复**或 **EF/SqlSugar 混用**失败。后续 Context 不会覆盖主 Context 的默认仓储/工作单元。
- **拆包迁移**：现有项目继续引用 `CloudL.Core` 即可获得四个新包的传递依赖，类型身份与命名空间不变；已编译程序集通过
  `CloudL.Core` 的类型转发解析到新程序集（需正常通过 NuGet 还原到新包）。程序集中不含真实类型是预期行为。
  若代码用 `Assembly.GetName().Name == "CloudL.Core"`、按程序集名扫描 `IRegister`/处理器/控制器，请改为扫描对应的新程序集或入口程序集。
  新模板的 csproj 是最小依赖示例；升级旧项目时建议运行 `compare-template.ps1` 后按需采纳（不强制）。
- 新拆出的分包（`Domain.Shared` / `Domain` / `Application.Contracts` / `Application` / `CloudL.Time` / `AspNetCore.HttpClients` / `AspNetCore.Logging` / `AspNetCore.Security` / `AspNetCore.Web`）于
  `0.8.0` 首次发布；发布时暂未启用 ApiCompat 基线，发布成功后已统一开启包校验并将全局基线更新为 `0.8.0`。
  各包发布前已按 `0.7.2` 旧基线完成类型转发/公开 API 兼容性校验。
- `CloudL.AspNetCore.HttpClients` 是增量拆包：继续引用 `CloudL.AspNetCore` 的项目无需改代码或 csproj；只有主动改为只引用
  新包的宿主才需要改用 `CloudL.AspNetCore.HttpClients` 命名空间下的扩展入口。`typeof(HttpClientService).Assembly` 的
  程序集名由 `CloudL.AspNetCore` 变为 `CloudL.AspNetCore.HttpClients`（依赖程序集名的反射代码需检查）。
- `CloudL.AspNetCore.Logging` 同样是增量拆包：继续引用 `CloudL.AspNetCore` 的项目不改变行为；只引用新包的宿主使用
  `CloudL.AspNetCore.Logging.Extensions` 入口。对应的日志策略/脱敏器程序集名由 `CloudL.AspNetCore` 变为 `CloudL.AspNetCore.Logging`。
- `CloudL.AspNetCore.Security` 为增量拆包：不改变旧项目行为；只引用新包的宿主可使用
  `CloudL.AspNetCore.Security.Extensions` 下的账户安全入口。安全选项与实现类（例如 `JwtTokenService`、`Pbkdf2PasswordHasher`）
  的程序集名由 `CloudL.AspNetCore` 变为 `CloudL.AspNetCore.Security`。
- `CloudL.AspNetCore.Security` 现在同时提供 `AddCloudLJwtAuthentication`（含统一 401/403 响应）；继续使用
  `CloudL.AspNetCore.Extensions` 旧扩展的代码无需改动。只引用 Security 包的宿主需同时还原其 Web/Logging 依赖。
- `CloudL.Time` 是新增独立入口：旧 `CloudL.AspNetCore.Extensions` 下的 `AddCloudLTime` 仍可用且委托到新包；
  非 ASP.NET 宿主可直接引用 `CloudL.Time` 并使用 `CloudL.Time.TimeServiceCollectionExtensions.AddCloudLTime(...)`。
- `CloudL.AspNetCore.Web` 是增量拆包：继续引用 `CloudL.AspNetCore` 的项目行为不变；只引用 Web 包的宿主使用
  `CloudL.AspNetCore.Web.Extensions` 下的入口。统一响应、异常映射、验证过滤器、JSON/限流等类型的程序集名已变为
  `CloudL.AspNetCore.Web`（依赖程序集名的反射/扫描代码需检查）。主包中 JWT Bearer 的认证失败响应通过 Web 的
  internal `ApiResponseWriter` 写出，公开 API 面不变。
- 直接使用 Web 拆分包时，异常处理与请求体缓冲管道入口在 `CloudL.AspNetCore.Web.Extensions.WebApplicationBuilderExtensions`；
  继续使用主包旧 `ApplicationBuilderExtensions` 的代码无需改动。
- 仓储 `GetPagedAsync` 的非法分页参数现在由框架先抛 `ArgumentOutOfRangeException`；模板服务层原本就会 clamp，
  正常请求不受影响，直接以编程方式调用仓储的代码需遵守 `pageIndex >= 1`、`1 <= pageSize <= 100`。

## [0.7.5] - 2026-09-30

### 变更

- **验证失败日志与全局业务异常日志统一为同一结构**：块状标签与顺序统一为
  `[Response]` → `[Request]` → `[Auth]` → `[Body]`。失败字段明细并入 `[Response]` 那一行
  （`statusCode=4000, errorId=…, message=请求参数验证失败, errors=page_size: 每页条数必须大于等于 1; page_index: 页码必须大于等于 1`），
  不再是 `[ErrorId=…]` 独占一行 + `[Errors]` 独占一段；`[Auth]` 与 `[Body]` 复用异常中间件同款脱敏实现。
  标题（`请求参数验证失败`）与级别（Warning）不变；两条防护不变（最多列 30 个字段并标注 `…（共 N 项）`、
  总长超 1000 字符截断）；**响应结构不变**（统一 `ApiResponse`、snake_case 错误键、`error_id`，且日志里的 `errorId`
  与响应里的 `error_id` 是同一个值）。异常中间件自身未改动，其日志渲染结果**逐字节不变**。
- **新增日志敏感信息开关 `Logging:RevealSensitiveDataInLogs`（默认 `true` = 明文显示）**：
  `true` 时 `[Auth]` 请求头、`[Body]` 请求体与请求日志摘要里的 query **按原文记录**（不再出现 `***`）；
  设为 `false` 恢复原有的两层脱敏（`Bearer ***XXXXXX`、敏感键 `***`）。该键复用标准日志节 `Logging`
  （`LogLevel` 不受影响）；想看"到底记了什么"的开发/联调期不用改代码，生产环境请显式设为 `false`。
- **开关打开时的启动横幅警告**：`true` 时应用启动后输出**一条且仅一条** Warning
  （`⚠️ 日志明文模式已开启…生产环境请改为 false。`），写在 `ApplicationStarted` 回调里，
  **不会每请求刷屏**；`false` 时不输出。
- 开关以**显式依赖**落到各调用点（新增 `ISensitiveDataLogPolicy` / `SensitiveDataLogPolicy`，`AddCloudLAspNetCore` 注册；
  用 `IOptions<T>` 而非 `IOptionsMonitor`：启动期定型、装配阶段解析一次即可安全捕获），
  没有引入可变的全局静态字段；`SensitiveDataRedactor` 仍是无状态的脱敏纯函数（`false` 时才被调用）。
  `ValidationFilter` / `ExceptionHandlingMiddleware` 的旧公开构造**保留**（二进制兼容），
  新增构造标注 `[ActivatorUtilitiesConstructor]` 供 DI 选用（否则 MVC / `UseMiddleware` 会因多个公开构造而歧义）。
- **空值 `(none)` 语义不变**：空请求体与缺失的 Authorization 头在两种模式下都渲染为 `(none)`
  （`SensitiveDataRedactor.NonePlaceholder`，两条路径共用）。

### 修复

- **请求体为空时块状日志以换行结尾**：`[Body]` 段此前在空请求体下渲染成空串，于是消息以 `\n` 收尾
  （`[Auth]` 与 `[Body]` 两段都空时还会多出一个空行），与契约「消息内不夹换行、空行由输出模板的 `{NewLine}` 产生」冲突。
  现在空体（含只有空白）与缺失的 Authorization 头一样渲染为 `(none)`（沿用既有的空值写法，抽为
  `SensitiveDataRedactor.NonePlaceholder` 常量，`ValidationFilter` 与 `ExceptionHandlingMiddleware`
  两条路径共用，避免再次漂移），**两条路径逐字节一致**。
  补上回归测试：两条路径都断言消息**不以 `\n` 开头、也不以 `\n` 结尾**（含空请求体这一情形）并逐字节比对。
  其余不变（脱敏实现、`ApiResponse`/snake_case 错误键/`error_id`、30 项/1000 字符防护、`[Response]` 行字段顺序）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否**（仅日志内容变化）。
- ⚠️ **这是默认行为变更：升级后日志会包含明文凭据**（`[Auth]` 头、`[Body]` 请求体、请求日志 query 里的
  口令/令牌/密钥按原文落盘），因为 `Logging:RevealSensitiveDataInLogs` 的默认值就是 `true`。
  **生产环境请显式设为 `false`**（`appsettings.json` 里的 `Logging:RevealSensitiveDataInLogs`，
  或环境变量 `Logging__RevealSensitiveDataInLogs=false`）；不设置即沿用明文，启动日志里会有一条 `⚠️` 警告提醒。
- 若你曾直接 `new ValidationFilter(logger)` / `new ExceptionHandlingMiddleware(next, logger, env)`，
  旧构造仍然可用（行为 = 默认明文）；通过 DI 激活的路径会自动拿到按配置构造的策略，无需改业务代码。

## [0.7.4] - 2026-09-30

### 变更

- **参数验证失败日志的字段上限由 10 提到 30**
- 同时补上**截断路径的测试**：超过 30 个字段时只列前 30 个并标注 `…（共 N 项）`、正好 30 个为边界、
  总长超 1000 字符的截断也逐字符断言（此前提高上限后该路径**没有测试**）。（`ValidationFilter.MaxLoggedErrorFields`）：字段较多的表单/查询出错时，
  一次就能看全，而不是只看到前 10 个。其余防护不变（总长超 1000 字符截断、同一字段多条错误只取第一条、**响应结构不变**）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否**（仅日志内容变化）。
## [0.7.3] - 2026-09-30

### 修复

- **参数验证失败的日志看不到是哪个字段没过**：此前只记录 `[ErrorId]`、方法路径与请求体，排查时只能靠人肉看 body 反推。
  现在补上 `[Errors]` 段，按 snake_case 字段名给出消息（与响应里的 `errors` 键一致），例如：
  `page_size: 每页条数必须大于等于 1; page_index: 页码必须大于等于 1`。
  防护：最多列 10 个字段（超出标注 `…（共 N 项）`）、总长超 1000 字符截断、同一字段多条错误只取第一条（**响应结构不变**）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否**（仅日志内容变化）。
## [0.7.2] - 2026-09-30

### 变更（SqlSugar 侧，真达梦实例实测得出）

- **达梦字符串列改用 `NVARCHAR2(256)`**（原 `VARCHAR(256)`）：达梦的 `VARCHAR(n)` 按**字节**计，256 字节只装得下 85 个汉字；`NVARCHAR2(n)` 按**字符**计，与 EF 侧 `IsUnicode(true)` 意图一致。⚠️ **已有达梦库的字符串列类型会因此变化**，请核对/迁移。
- **Guid 主键列类型按 provider 对齐 EF 建出的库**：达梦 `CHAR(36)`、PostgreSQL `uuid`、SqlServer `uniqueidentifier`、MySql `char(36)`（Oracle 保持 SqlSugar 默认，未验证）。此前 SqlSugar 默认 `varchar(36)` 与 EF 各 provider 都不一致，会让 `InitTables` 反复 ALTER。
- **新增 `SqlSugarOptions.IsAutoToUpper`**（默认 `true`，即 SqlSugar 原默认）：达梦实例 `CASE_SENSITIVE=1` 且库表为小写时**必须设为 `false`** —— 否则 ORM 去找 `"ORGANIZATIONS"` 而库里是 `"organizations"`，报「无效的表或视图名」；而原生 SQL 用引号小写却正常，极易误判为数据没同步。
- 修复**类型串被重复拼长度**：SqlSugar 会把 `column.Length` 再拼一次 → `NVARCHAR2(256)(200)`（达梦语法错），连迁移执行器自己的历史表都建不出来。规则改为**按类型串是否自带括号统一判断** —— 框架自己写的完整类型串与**作者显式写的** `[SugarColumn(ColumnDataType="NVARCHAR2(256)", Length=200)]` 一视同仁（后者此前漏网）。
- **迁移历史表版本列加长到 512**（原为默认 256）：`SchemaHistoryRow.Version` 存的是**脚本文件名**，长文件名不能被静默截断成同一个版本号。
- 主键列强制 `NOT NULL`（模型与数据字典一致），否则**第二次** `InitTables` 会生成改可空的 ALTER 并在达梦上报错。

# 更新日志

本文件记录框架每个版本的变化，并对**是否需要业务侧动作**给出明确声明。
格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。
契约分级与各节的权威描述见 [CONTRACT.md](https://github.com/ByCyanCloud/CloudL/blob/main/CONTRACT.md)。

## [0.7.1] - 2026-09-30

### 修复

- **SqlSugar 列约定此前完全不生效**：SqlSugar 会把 `DataType` 预填成自己的默认值（`DateTime` → `TIMESTAMP`），
  因此"未配置才套默认值"的判断永不命中 —— **时间列不带时区**与**字符串默认长度**两条约定一条都没生效。
  现改为按 `[SugarColumn(ColumnDataType=…)]` 判断是否显式配置。
- **显式设置 `DataType` 会丢掉可空性**，把可空列建成 `NOT NULL`（已按 CLR 类型补回）。
- **墙上钟守卫补齐到 SqlSugar**：此前只有 EF 侧有，SqlSugar 写 `Kind=Utc` 到 PostgreSQL 会抛异常。
- **审计人字段补齐到 SqlSugar**：`created_by`/`updated_by` 此前恒为 NULL 且无任何报错。
- **`FindSingleAsync` 统一 `Single` 语义**（此前用 `FirstAsync`，多条匹配时静默取首条，与 EF 不一致）。
- **EF 侧 `RowVersion` 推进范围**：此前只对 `IAuditable` 推进，普通实体的并发令牌永不前进。
- **`EnableInitTables` 从死选项变为真正接线**（需配合 `InitTablesEntityTypes`；留空则启动即失败）。
- SqlSugar 事务深度只在 `finally` 递减一次（此前提交抛异常会被双重递减，导致写操作**静默脱离事务**）。
- `EnableSqlLog` 改走 `ILogger`（不再用同步 `Console.WriteLine` 绕过 Serilog）。

### 新增

- `ISqlSugarRepository<,>`：把**带期望令牌的乐观锁更新**暴露到接口上（此前只在具体类上，注入 `IRepository` 的调用方调不到）。
- 达梦真库测试（列约定/CRUD/事务回滚）：设 `CLOUDL_DM_CONNECTION` 后运行，未配置时**显式 Skipped**。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否。**
- ⚠️ **SqlSugar 用户请核对表结构**：0.7.0 的列约定实际未生效 —— 若你已用 `InitTables` 或迁移建过表，
  时间列类型可能与预期不同（例如字符串不是 256 长度、时间列类型不符）。建议按新版本**重新生成或核对** schema。

## [0.7.0] - 2026-09-29

### 新增

- **`Sha256SaltedHash`（`CloudL.Core/Domain.Shared/Security`）**：把"单次 SHA-256 + 随机盐"这一算法纳入框架
  （格式 `sha256$<Base64盐>$<Base64哈希>`，**盐在前**）。供存量哈希兼容与机构密钥等场景使用；
  用户口令仍应使用框架默认的 **PBKDF2**，并在校验通过后按 `NeedsRehash` 升级。
- **SqlSugar 领域事件**：写操作成功后由仓储喂入工作单元；事务内**延迟**、**提交后分发**、**回滚丢弃**
  （不会出现"通知发出去了、数据却没落库"的幽灵事件）；实体上的事件立即清空，避免重复分发。
- **SqlSugar 乐观锁**：`UpdateAsync(entity, expectedRowVersion)` 按期望令牌做条件更新，影响 0 行即抛
  `ConcurrencyConflictException` 并**不分发领域事件**（与 EF 的 `DbUpdateConcurrencyException` 语义对应）。

### 修复

- SqlSugar 侧**声明主键**：`EntityService` 现在把 `Entity<TKey>.Id` 标为 `IsPrimarykey` —— 此前 EF 的
  `BaseEntityConfiguration` 声明对 SqlSugar 不可见，`Updateable(entity)` 会抛
  "You cannot have no primary key and no conditions"。
- **DI 注册**：`SqlSugarUnitOfWork` 同时以具体类型与 `IUnitOfWork` 注册（否则仓储拿不到它，
  **领域事件永远不会被收集**，且完全静默）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否**（均为新增）。
- SqlSugar 的乐观锁**必须显式传期望令牌**（无变更跟踪，拿不到原值）。

## [0.6.1] - 2026-09-29

### 修复

- **0.6.0 静默漏发了两个新包**：`build/pack.ps1` 用**显式项目数组**决定打包范围，
  而 `CloudL.SqlSugar` 与 `CloudL.EntityFrameworkCore.Dm` 没有被列进去 —— 它们从未进入 `local-feed`，
  工作流的 `local-feed/*.nupkg` 通配推送自然无从推它们；而发布后校验只轮询 `cloudl.core` 与 `cloudl.templates`，
  **于是 run 是绿的、两个包却没发** ✗。
- 已把两个项目补进 `pack.ps1`；本版本重新发布，使这两个包**首次上架**为 0.6.1（其余 6 个包由 `--skip-duplicate` 跳过）。
- **`FrameworkDbContext.ConfigureConventions` 的达梦分支嵌在 Npgsql 判断内部 —— 静默失效** ✗：
  "时间列用 `TIMESTAMP`"的达梦约定被写在了 `ProviderName.Contains("Npgsql")` 的 `if` **内部**，
  而达梦的 provider 名是 `DM.Microsoft.EntityFrameworkCore`（不含 `Npgsql`）——
  外层条件恒为 false，这段分支**一次也不会执行**，并且**不报错、不告警**：
  时间列类型悄悄退化成 provider 默认值，只有**非 Npgsql 的提供程序（达梦等）**才会暴露；
  Npgsql 侧一直正常，所以这个 bug 能潜伏很久。已改为两个**并列**分支（`if` / `else if`），
  **Npgsql 与达梦两者都保留**，并在注释里写明原委；同时补了回归测试
  `ProviderTimeColumnConventionTests`（达梦侧断言 `TIMESTAMP`、Npgsql 侧断言 `timestamp without time zone`，
  两条缺一不可）钉住它。达梦 provider 的默认类型本来就是 `TIMESTAMP`，故**既有库与既有迁移无需改动**
  （这也正是它此前没有暴露的原因）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否。**
- 框架维护者：`CloudL.SqlSugar` 与 `CloudL.EntityFrameworkCore.Dm` 的包校验基线应在本次上架后改为 `0.6.1`。

## [0.6.0] - 2026-09-27

### 新增

- **`CloudL.SqlSugar` 包**：SqlSugar 持久化实现（适用于**达梦等国产数据库**），与 `CloudL.EntityFrameworkCore` **并列二选一**；
  提供 `AddCloudLSqlSugar(...)`、`SqlSugarRepository<,>`（与 `IRepository<,>` 同一份契约）、`SqlSugarUnitOfWork`。
- **中立持久化标记** `PersistenceProvider`：同一应用同时注册 EF 与 SqlSugar 时**启动即失败**，避免两套审计/事务/迁移语义造成数据不一致。
- **中立忽略声明** `NotPersistedAttribute`：忽略规则**只写一份**（已用于 `BaseEntity.DomainEvents` —— 此前 SqlSugar 会把它当列写并抛异常）。
- **`Entity<TKey>.AssignId`**：主键补齐入口（**仅供持久化实现/测试**，业务不要调用）。
- **`CloudL.EntityFrameworkCore.Dm` 包**：达梦（DM）EF Core 提供程序（`UseCloudLDm`）。⚠️ 依赖达梦官方 **EF Core 9** 版提供程序而框架用 EF Core 10，属**未经真实达梦实例验证**的组合；官方发布 EF10 版后应立即升级。`DM.DmProvider` 已直接引用并钉在 `8.3.1.36935`（官方声明的 `8.3.1.33719` 不在 nuget.org）。

### 变更

- SqlSugar 侧时间列按 `DbType` 映射为**不带时区**类型（达梦 `TIMESTAMP`），与 EF 侧一致。
- SqlSugar 侧字符串默认长度引用**同一个常量** `AppConstants.DefaultStringMaxLength`。
- SqlSugar 的 `UpdateAsync` 通过 `IAuditable` 刷新 `UpdatedAt`。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否**（均为新增）。
- SqlSugar 与 EF 有**三个固有差异**（无变更跟踪、主键不自动生成、回滚只能靠事务），详见 CONTRACT.md。
- 框架维护者注意：`CloudL.SqlSugar` 首次发布前关闭了包校验基线，**0.6.0 发布后应改为 `PackageValidationBaselineVersion=0.6.0`**。

## [0.5.0] - 2026-09-27

### 变更（破坏性：仓储契约分层）

- 把 **EF Core 专属**的两个成员从通用契约 `IRepository<TEntity, TKey>` **下移**到新增的
  `IEfCoreRepository<TEntity, TKey>`（位于 `CloudL.EntityFrameworkCore`）：
  `GetQueryable()` 与 `ToListAsync<TResult>(IQueryable<TResult>)`。
- `IEfCoreRepository<,>` **继承** `IRepository<,>` —— 继承它的业务接口**能力只增不减**。
- 分层原因：这两个成员依赖 **LINQ 提供程序**，除 EF Core 外的实现（如 SqlSugar 的 `ISugarQueryable`）
  **无法实现 `IQueryable<T>`**，放在通用契约里会让"通用仓储"绑死 EF。
- `AddCloudLEntityFrameworkCore` 现在**同时注册**两个契约（指向同一个 `EfCoreRepository<,>`）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。**
- ⚠️ **破坏性变更：是**（`IRepository` 少了两个成员）：
  - 若你的仓储接口继承了 `IRepository` **且应用层调用过** `GetQueryable()` / `ToListAsync(IQueryable<>)`
    → 升级后**编译报错**（不会静默失效）→ 把业务接口的基接口改为 `IEfCoreRepository<...>` 即可；
    **应用层与仓储实现类都无需改动**（基类已实现新契约）。
  - 若未用过这两个方法 → **零改动**。
- 本次中断已登记在 `src/CloudL.Core/CompatibilitySuppressions.xml`（有意为之的 API 中断）。
## [0.4.1] - 2026-09-27

### 新增

- **启动时输出运行环境与监听地址**：由 `AddCloudLAspNetCore` 自动注册（**零配置**，业务项目无需改
  `Program.cs`），在 `ApplicationStarted`（服务器**已开始监听之后**）输出一行，例如：
  `服务已启动 —— 应用=MyApp，运行环境=Production（生产环境），监听地址：http://0.0.0.0:10003`。

### 修复

- **日志排版**：块状日志的换行从"消息开头"改为由**输出模板最前面的 `{NewLine}`** 产生 ——
  原先那个换行会落在 Serilog 的 `[级别]` 前缀之后，导致**前缀独占一行、标题与正文分离**。
  模板项目已默认改好；**项目自带的 `appsettings.json` 需要自行调整**（见迁移影响）。

### 其它

- 冒烟测试改用**独立 NuGet 包目录**，避免"框架重新打包但版本号未变"时链接到全局缓存里的旧副本
  ——那会造成"冒烟通过、实际测的是旧二进制"的假绿。
- 新增集成测试：用真实宿主 + 捕获 logger 断言启动信息确实被输出（可长期回归）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。破坏性变更：否。**
- ⚠️ 若要日志"每条之前一个空行"，请在自己的 `appsettings.json` 里把 Serilog 的 `outputTemplate`
  改成以 `{NewLine}` 开头（模板项目已默认改好）。
## [0.4.0] - 2026-09-27

### 变更（破坏性：依赖大版本升级）

- **Swashbuckle.AspNetCore 6.9 → 10.2**（连同 `Microsoft.OpenApi` 1.6 → 3.x）：
  `Microsoft.OpenApi.Models` 并入根命名空间；`OpenApiSecurityScheme.Reference` / `OpenApiReference` 被移除
  （改用 `OpenApiSecuritySchemeReference`）；`OpenApiSecurityRequirement` 的 scopes 由 `string[]` 改为 `List<string>`；
  `AddSecurityRequirement` 改收 `Func<OpenApiDocument, …>`。框架内部已全部适配；
  **业务项目若自己用过这些类型需要同步改**。
- **Serilog.AspNetCore 8.0 → 10.0**（模板侧 Sinks 同步升到 Console 6.1.1 / File 7.0.0，否则生成的项目会 NU1605）。
- **Mapster 7.4 → 10.0**、**Microsoft.NET.Test.Sdk 17.12 → 18.10**、**xunit.runner.visualstudio 2.8 → 4.0**、**coverlet 6.0 → 10.0**。
- 补丁级同步升级：EF Core 与 Microsoft.Extensions 10.0.9 → 10.0.12、JwtBearer/TestHost 10.0.0 → 10.0.12、
  Npgsql 10.0.2 → 10.0.3、xunit 2.9.2 → 2.9.3。
- **日志排版修正**：块状日志的换行从"消息开头"改为由**输出模板最前面的 `{NewLine}`** 产生 —— 原先换行落在
  `[级别]` 前缀之后，导致前缀独占一行（日志看起来"标题与正文分离"）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。**
- ⚠️ **破坏性变更：是**（依赖大版本）。业务项目升级后如出现 NU1605 包降级，说明项目侧钉了更低的版本
  —— 请**不要钉框架已传递的包**（EF Core / Serilog / Swashbuckle 等）。
- ⚠️ 日志模板：若项目自带 `appsettings.json` 的 `outputTemplate`，请改成以 `{NewLine}` 开头，才能得到
  "每条日志前一个空行"的效果（模板项目已默认改好）。
- 未升级项：`SQLitePCLRaw.lib.e_sqlite3` 固定 2.1.13（3.x 与 EF 带来的 `bundle_e_sqlite3 2.1.11` 不兼容）。
## [0.3.2] - 2026-09-25

### 新增

- **时间墙上钟保证**：新增 `TimeOptions.ToWallClock(DateTime)` / `(DateTime?)`（实例与静态 `CloudLTime` 各一份）。
  `Unspecified` 原样返回（它本身就是墙上钟），只有 `Utc`/`Local` 才换算 —— 顺序不能反：
  `new DateTimeOffset(Unspecified)` 会把它当作服务器本地时间，导致墙上钟再被套一层偏移。
- **写入守卫**：`SaveChanges` 前扫描 `Added`/`Modified` 实体的 `DateTime`/`DateTime?` 属性，
  `Kind != Unspecified` 一律换算成本口径的墙上钟。此前 `Kind=Utc` 在 PostgreSQL 上会直接抛异常
  （表现为 500），在 SqlServer/SQLite 上却会静默存进去 —— 现在三种库行为一致。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。**
- **破坏性变更：否**（均为新增；`extraClaims` 是可选参数，现有调用不受影响）。
- 行为变化：写入的 `DateTime` 会被归一为墙上钟（原先在 PostgreSQL 上写 `Kind=Utc` 会 500、
  在 SqlServer 上会带着 Utc Kind 落库，属缺陷修正）。
## [0.3.1] - 2026-09-25

### 修复

- **Swagger 文档里的 query 参数名显示为 PascalCase**，与对外约定（camelCase）不一致：0.2.2 停用了旧的
  snake_case 改写过滤器，却没有补上 camelCase，于是文档退回显示 C# 原名。现已新增
  `CamelCaseQueryParameterOperationFilter`，文档显示 `pageIndex`。
  （query 的**实际绑定一直是大小写不敏感的**，所以这不影响能否调用，只影响文档可读性。）

### 变更

- 包校验基线更新为 `0.3.0`，并清理了相对旧基线的抑制条目。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。**
- **破坏性变更：否。** 仅文档显示与构建配置调整。
## [0.3.0] - 2026-09-25

### 变更（破坏性：时间存储与输出格式 + 删除公开类型）

- **时间一律不存储时区**：数据库时间列改为"不带时区"类型（PostgreSQL 由 `timestamptz` 改为
  `timestamp without time zone`；SQL Server 的 `datetime2` 本来就不带）。库里存的就是墙上钟时间。
- **API 输出的时间不再带 `Z`**（此前带 `Z` 表示 UTC）。
- 新增时间口径配置 `Time:Clock`：`Utc`（默认）、固定偏移（如 `+08:00`，与服务器时区无关）、
  `Local`（等价于 `DateTime.Now`，跟随服务器时区）。审计字段按该口径写入。
  ⚠️ 选 `Local` 时必须把运行环境时区钉死（容器 `TZ=Asia/Shanghai`），否则不同环境会写出不同的墙上钟。

### 迁移影响

- ⚠️ **需要重新生成 EF 迁移**：时间列类型已变更。
- **客户端**：不要再假设时间带时区标识，按"服务端约定的本地时间"理解。
- 存量数据：由使用方自行决定（本次未提供数据迁移脚本）。
## [0.2.2] - 2026-09-25

### 修复

- **Swagger 文档与实际接口不一致**（0.2.1 遗留的**功能性**缺陷）：`SnakeCaseQueryParameterOperationFilter` 仍把
  Swagger 里的 query 参数名改写成 snake_case，而 0.2.1 起服务端只接受 camelCase —— 照 Swagger「Try it out」
  发出的请求会导致**分页静默失效**。现已停用该过滤器，Swagger 显示真实可用的参数名。
- 修正随包发布的 **XML 文档注释**：`SnakeCaseQueryValueProvider` 等类型的注释此前仍写着「query 使用 snake_case、
  含大写字母返回 400」，与 0.2.1 的行为相反（IntelliSense 中会误导使用者）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。** 未改数据库。
- **破坏性变更：否。** 仅修正文档与 Swagger 的一致性。
## [0.2.1] - 2026-09-25

### 修复

- **分页与排序在全平台不可用**（0.2.0 引入的严重缺陷）：snake_case query 键（`page_index`/`page_size`/`sort_by`/
  `sort_direction`）对**复杂对象**（`[FromQuery] PagedRequestDto request`）一个都绑不上 —— 自定义值提供器
  只在简单参数上生效，复杂类型绑定会按其 `BindingSource` 过滤掉它；而 camelCase 又会被命名校验拦成 400。

### 变更（破坏性：query 参数命名约定调整）

- query 参数**只支持 camelCase / PascalCase**（MVC 原生大小写不敏感绑定），**snake_case 支持已移除**：
  停用了 snake_case 值提供器与"含大写字母即 400"的命名校验过滤器。
- 响应 JSON 仍为 snake_case（两者互不影响）。

### 迁移影响

- **需要业务侧新增 EF 迁移：否。**
- ⚠️ **客户端需要改 query 参数名**：`?page_index=2&page_size=20&sort_by=name&sort_direction=asc`
  → `?pageIndex=2&pageSize=20&sortBy=name&sortDirection=asc`。升级前请先改客户端，否则分页会退化为默认值。
- **破坏性变更：是**（对依赖 snake_case query 的调用方），但这是恢复分页/排序可用性的前提。
- 新增受测契约：复杂对象与简单参数的 query 绑定均以 camelCase 验证。
## [0.2.0] - 2026-09-25

> 这一版把框架从"能跑"推到了"可长期依赖"：新增了限流/账号锁定/事务/请求日志，
> 建立了四层自动化防线（API 兼容性校验、138 个测试、包内容安检、冒烟测试），
> 并修掉了一批安全与正确性问题。**破坏性变更较多**，请按下面的「迁移影响」逐条处理。

### 新增

- **请求日志** `UseCloudLRequestLogging()`：每个请求一条结构化摘要（方法、路径、脱敏后的 query、状态码、耗时、TraceId、客户端 IP、用户名）；`/health`、`/swagger`、`/favicon.ico` 降级为 Verbose。
- **IP 维度限流** `AddCloudLRateLimiting()`：认证类接口用 `[EnableRateLimiting(RateLimitPolicies.Auth)]` 开启；被限流返回**框架统一响应体**（`status_code = 4290`）并带 `Retry-After`；IPv6 按 `/64` 前缀聚合（否则换源地址即可绕过）。
- **账号维度锁定** `ILoginAttemptGuard`：连续登录失败达到阈值后临时锁定（默认 5 次 / 锁定 60 秒），返回 429 + 业务码 `4291`；用户名大小写不敏感；带清理节流与跟踪量硬上限，防止被海量用户名撑爆内存。
- **事务助手** `IUnitOfWork.ExecuteInTransactionAsync(...)`：把多次写入包进一个事务，任一步失败整体回滚；支持嵌套（复用最外层事务）；内部走执行策略，兼容 `EnableRetryOnFailure`；**领域事件在事务提交后才分发**，回滚不留事件。
- **query 参数命名校验**：只接受 snake_case（含大写字母直接返回 400），Swagger 文档同步显示 snake_case；同时新增 snake_case 绑定支持。
- **数据库提供程序拆包**：`CloudL.EntityFrameworkCore` 变为**与数据库无关**，提供程序独立为 `CloudL.EntityFrameworkCore.PostgreSql` 与 `CloudL.EntityFrameworkCore.SqlServer`（消费方不再被拖入用不到的提供程序依赖，实测减少 12 个 DLL / 4 MB）。
- **公开 API 兼容性守卫**：打包时与上一个已发布版本比对公开 API 面（底层 ApiCompat），破坏性变更即失败，除非登记到 `CompatibilitySuppressions.xml`（即契约变更台账）。
- **集成测试基座**：TestServer（真实 MVC 管道）+ SQLite 内存库；测试总数 20 → **138**。
- **包内容安检** `build/check-packages.ps1`：禁止配置/证书/私钥混入包，并有规则自测（防止安检静默失效）。
- **模板比对工具** `build/compare-template.ps1`：用当前模板重新生成同名项目，列出"框架装配"文件的差异（模板是复制而非依赖，升级包不会更新它们）。
- **`.editorconfig`**（框架仓库 + 模板）：让代码风格由仓库而非各人 IDE 设置决定。
- **`CONTRACT.md` 对外契约**：契约分级、13 个接口的替换语义、配置键清单、行为约定、数据库约定、升级步骤。

### 变更

- 统一响应中的**字典键不再被改写**：以前会把响应里所有字典的键转成 snake_case（业务字典 `{"USD":"美元"}` 会被改成 `usd`，属语义损坏）。
- **异常映射收紧**：只有框架定义的业务异常才把消息透传给调用方；其它（含 BCL 的 `ArgumentException`、`InvalidOperationException`、`KeyNotFoundException`）一律 500 + 通用消息。
- **新增异常类型** `NotFoundException`（404）与 `ForbiddenBusinessException`（403），`TooManyRequestsException`（429）；异常→状态码映射表见 README。
- 日志级别改为**由映射出的状态码推导**（5xx→Error，4xx→Warning），不再维护第二份"预期异常清单"。
- 健康检查 `/health` 改为**匿名可访问**（此前 FallbackPolicy 会让探针拿到 401）。
- 请求体缓冲收窄：只在"非 multipart、非分块、且体积可控"时启用，避免为上传额外落一份临时文件。
- `SaveChanges` 只遍历一次变更跟踪器（顺带修掉"被删除实体的事件残留"）。
- 框架自身启用**零警告策略**（`TreatWarningsAsErrors`，NuGet 审计类警告除外）。
- 发布工作流：手动触发必须显式指定一个已存在的 `v*` 标签（此前手动触发会算出预览版本并真的推送到 nuget.org）。
- 框架包新增依赖 `Serilog.AspNetCore 8.0.3`（请求日志用；与模板保持一致）。

### 修复

- **分页排序缺少次级排序键**：并列 `created_at` 时翻页会重复或漏行 → 自动追加主键。
- **日志脱敏存在覆盖漏洞**：键名比较不忽略 `_`/`-`，导致 `access_token`、`client_secret`、`api-key` 等未被遮蔽 → 现在忽略分隔符，且新增"按值形态识别"（JWT、≥40 位不透明令牌）；query 串同样脱敏并截断。
- 脱敏后的日志会把中文转义成 `\uXXXX` → 已改用不转义编码器。
- 事务助手在**延迟范围内**分发事件，导致处理器内部触发的事件被静默丢弃 → 改为先结束延迟范围再分发。
- 登录失败计数的清理：高基数时每次失败都全表扫描（CPU 放大）、且活跃攻击下内存无上限 → 加时间节流（默认 30 秒）与跟踪量硬上限（默认 20 万，超出按最久未活动淘汰）。
- 分块传输（`ContentLength` 为 null）的请求仍被缓冲，使"收窄"失效 → 已排除。
- README 包一览只列 3 个包、且写着不存在的 API（`AddFrameworkDbContext`、`AddFramework`）→ 已更正为 6 个包与实际 API 名。

### 迁移影响

**需要业务侧新增 EF 迁移：否**（本版没有改动列名、默认长度等数据库约定）。

**破坏性变更：是。** 逐条如下（⭐ 表示必须处理）：

| # | 变更 | 业务侧要做的事 |
|---|---|---|
| ⭐ 1 | 数据库提供程序拆包，`UseCloudLDatabaseProvider` 与提供程序名常量**已删除** | EF 项目加 `CloudL.EntityFrameworkCore.PostgreSql`（或 `.SqlServer`）包；装配处改为 `services.AddCloudLEntityFrameworkCore<AppDbContext>(options => options.UseCloudLPostgreSql(connectionString))`；`DesignTimeDbContextFactory` 同步；`Database:Provider` 配置键不再使用 |
| ⭐ 2 | `AddCloudLEntityFrameworkCore(IConfiguration)` 与 `(string, string)` 重载**已删除** | 改用接收 `Action<DbContextOptionsBuilder>` 的重载（见上一条） |
| ⭐ 3 | `IRepository<,>.GetAllAsync` 与 `AppConstants.MaxGetAllCount`**已删除** | 改用 `GetPagedAsync`（旧接口会静默截断到 1000 行，属陷阱 API） |
| ⭐ 4 | query 参数**含大写字母直接返回 400** | 客户端改用 snake_case（如 `?pageIndex=2` → `?page_index=2`） |
| ⭐ 5 | 响应中的**字典键不再被改写** | 若客户端依赖旧的"字典键被转成 snake_case"行为，需要适配 |
| 6 | `IUnitOfWork` 新增两个成员 | 仅影响**自行实现**该接口的项目（只使用它则不受影响） |
| 7 | 异常映射收紧：`ArgumentException` / `InvalidOperationException` / `KeyNotFoundException` 不再映射为 400/404 并透传消息 | 若业务代码靠抛这些异常表达"参数错误/资源不存在"，改用 `BusinessException` / `NotFoundException` / `ForbiddenBusinessException` |
| 8 | 模板改用 `NotFoundException` / `ForbiddenBusinessException` | 若你拷贝过模板的 `UserService`，把 `KeyNotFoundException` 与 `UnauthorizedBusinessException(ErrorCodes.Forbidden, …)` 换成新类型 |
| 9 | `/health` 改为匿名 | 若你**有意**让它需要认证，需自行加回授权要求 |
| 10 | 框架包新增 `Serilog.AspNetCore` 依赖 | 若你的项目用其它日志库，会多带一个 Serilog 依赖（可接受） |

**升级步骤**见 `CONTRACT.md` 第 7 节；其中第 4 步（同步模板装配文件）可用：

```powershell
pwsh ./build/compare-template.ps1 -ProjectPath <你的项目根目录>
```

## [0.1.0] - 2026-09-24

### 新增
- 框架从单体模板改造为 NuGet 包：`CloudL.Core`、`CloudL.EntityFrameworkCore`、`CloudL.AspNetCore`。
- 引入中央包管理（`Directory.Packages.props`）与 MinVer 版本自动化。
- 新增包源映射（`nuget.config`），防御依赖混淆。
- 新增 `FrameworkDbContext`，业务 `AppDbContext` 继承即可获得审计、乐观锁与领域事件分发能力。
- 新增 Options 配置模型（`JwtOptions`、`CorsOptions`、`HttpClients`），并启用启动期校验。
- 新增 PBKDF2 版本化哈希格式与登录透明重哈希。

### 变更
- 命名空间由 `TemplateProject.*` 统一改为 `CloudL.*`。
- 全局字符串长度约定（默认 256）改为**仅对未显式配置的属性生效**，显式的 `HasMaxLength` 不再被覆盖。

### 修复
- 修复全局字符串约定覆盖所有 `HasMaxLength` 配置的问题。
- 修复异常中间件与验证过滤器把请求体、Authorization 头原文写入日志的问题。

### 迁移影响
- **需要业务侧新增 EF 迁移**：是。全局字符串约定修复会改变列长度（如 `code` → `string(32)`、`password_hash` → `string(512)`）。
- **破坏性变更**：是。命名空间与配置绑定方式变化。
