# CloudL

面向 **.NET 10** 的 DDD Web API 框架。框架以 **NuGet 包**形式发布，业务项目通过引用包使用框架；
框架升级 = 改版本号（或 `dotnet package update`），不再需要复制/同步源码。

> 框架的**对外契约**（哪些是承诺、哪些是实现；配置键、行为约定、数据库约定、升级步骤）见
> [CONTRACT.md](https://github.com/ByCyanCloud/CloudL/blob/main/CONTRACT.md)。

## 包一览

| 包 | 内容 |
|---|---|
| `CloudL.Domain.Shared` | 共享内核：常量（`AppConstants`/`ErrorCodes`）、业务异常、时间口径（`ICloudLClock`）、`[NotPersisted]`、密码工具 |
| `CloudL.Domain` | 领域基类（`Entity<TKey>`/`AuditableEntity`/`ValueObject`）、领域事件契约、`IRepository` / `IUnitOfWork`、`PagedResult<T>` |
| `CloudL.Application.Contracts` | 应用层端口：分页 DTO、`ICurrentUser` / `IPasswordHasher` / `IJwtTokenService` / `IRefreshTokenStore` / `ILoginAttemptGuard` / `IHttpClientService` |
| `CloudL.Application` | 领域事件分发与失败策略、容器级对象映射（`ICloudLMapper` + `AddCloudLApplication`）、Mapster 兼容全局约定 |
| `CloudL.Core` | **兼容元包**：不包含实现，所有旧公开类型通过类型转发指向上面四个拆分包；已有项目可不改直接升级，新项目建议按需直接引用分包 |
| `CloudL.Time` | 不依赖 ASP.NET Core 的时间口径注册包：`AddCloudLTime`、`Time:Clock` 校验与 `ICloudLClock` 注入（类型仍在 `CloudL.Domain.Shared`） |
| `CloudL.EntityFrameworkCore` | 持久化核心（**与数据库无关**）：`FrameworkDbContext`（审计/乐观锁/领域事件）、`EfCoreRepository<,>`、`EfCoreUnitOfWork`（`ExecuteInTransactionAsync`）、实体配置基类、`AddCloudLEntityFrameworkCore<TContext>()`、`GetRequiredConnectionString()` |
| `CloudL.EntityFrameworkCore.PostgreSql` | PostgreSQL 提供程序：`options.UseCloudLPostgreSql(connectionString)` |
| `CloudL.EntityFrameworkCore.SqlServer` | SQL Server 提供程序：`options.UseCloudLSqlServer(connectionString)` |
| `CloudL.SqlSugar` | **SqlSugar 持久化实现**（与 `CloudL.EntityFrameworkCore` **并列二选一**，适用达梦等国产库）：`AddCloudLSqlSugar(...)`、`SqlSugarRepository<,>`、`SqlSugarUnitOfWork`、`SqlSugarMigrationRunner`（版本化脚本迁移） |
| `CloudL.EntityFrameworkCore.Dm` | 达梦（DM）提供程序：`options.UseCloudLDm(connectionString)`。⚠️ 依赖达梦官方 **EF Core 9** 版提供程序而框架用 EF Core 10，属**未经真实达梦实例验证**的组合 |
| `CloudL.AspNetCore` | **聚合与兼容入口包**：`AddCloudLAspNetCore()` 全量总装、旧扩展门面、启动信息日志与类型转发；具体能力由以下 Web / Security / Logging / HttpClients / Time 拆分包提供 |
| `CloudL.AspNetCore.HttpClients` | 从 AspNetCore 拆出的独立 HTTP 客户端包：`IHttpClientService` 默认实现、`HttpClientEntryOptions`、`AddCloudLHttpClients`；主包仍通过它提供同一能力 |
| `CloudL.AspNetCore.Logging` | 从 AspNetCore 拆出的独立日志包：`ISensitiveDataLogPolicy`、`SensitiveDataRedactor`、请求日志入口与 `AddCloudLSensitiveDataLogging`；主包仍通过它提供同一能力 |
| `CloudL.AspNetCore.Security` | 从 AspNetCore 拆出的安全实现包：JWT 选项/令牌服务、当前用户、PBKDF2 密码哈希、Refresh Token 存储、登录失败保护、`AddCloudLAccountSecurity` 与 `AddCloudLJwtAuthentication`（含统一 401/403 响应） |
| `CloudL.AspNetCore.Web` | 从 AspNetCore 拆出的 Web 交付约定包：`ApiResponse`、异常映射中间件、验证过滤器、JSON 约定、MVC/CORS/限流/Swagger、`WebServiceCollectionExtensions`、`WebApplicationBuilderExtensions`；主包旧入口保留并委托 |
| `CloudL.Templates` | `dotnet new` 模板（九层业务骨架），短名 `cloudl`；`--orm ef/sqlsugar` 与 `--database postgresql/sqlserver/dm/mysql/sqlite/oracle` 可选；`dotnet new install CloudL.Templates` |

## 架构概览

框架 = **16 个框架包（含 1 个 `CloudL.Core` 兼容元包） + 1 个模板包** + **9 层业务骨架**（由 `dotnet new cloudl` 生成）：

```
业务项目
├── Web                 只做装配与管道（Program.cs）
├── HttpApi             控制器（统一响应 / 异常 / 验证由框架接管）
├── Application         用例编排
├── Application.Contracts
├── Domain              实体、领域事件、仓储接口（不依赖任何基础设施）
├── Domain.Shared
├── EntityFrameworkCore AppDbContext + 实体配置 + 迁移
├── Infrastructure
└── DbMigrator          建库 + 种子数据
          │
          └─ 依赖框架包：CloudL.Domain.Shared / CloudL.Domain
                         CloudL.Application.Contracts / CloudL.Application
                         CloudL.AspNetCore
                         CloudL.EntityFrameworkCore
                         CloudL.EntityFrameworkCore.PostgreSql / .SqlServer / .Dm
                         CloudL.Templates（dotnet new 模板）
```

依赖方向始终单向：`Web → HttpApi → Application → Domain`；
基础设施层只实现 Domain 定义的接口，由 Web 在启动时装配。
框架包同样保持依赖单向：`Domain.Shared` 无框架依赖；`Domain` 与 `Application.Contracts` 只依赖
`Domain.Shared`；`Application` 依赖 `Domain` 与 `Application.Contracts`；`AspNetCore` 只依赖
`Domain.Shared` + `Application.Contracts`；`EntityFrameworkCore` / `SqlSugar` 只依赖
`Domain.Shared` + `Domain` + `Application.Contracts`。`CloudL.Core` 只是四包的类型转发元包。

## 业务项目快速开始

```powershell
dotnet new cloudl -n MyCompany.BookStore -o ./BookStore
cd ./BookStore
dotnet build
```

生成的骨架保留九层结构，但只承载业务代码；框架代码全部来自上表各包。

## 目录结构

```
CloudL/
├── Directory.Build.props          # 全仓库统一的 TFM / 语言 / 包元数据
├── Directory.Packages.props       # 中央包管理：所有版本集中在此
├── nuget.config                   # 包源 + 源映射（防依赖混淆）
├── CloudL.slnx                     # 框架解决方案
├── build/pack.ps1                 # 打包脚本：pack + 推本地源 + 装模板
├── src/                           # 十六个框架包（含兼容元包）
├── tests/                         # 单元测试 + 模板冒烟测试
├── benchmarks/                    # 独立的 BenchmarkDotNet 性能基准，不随框架打包
├── packaging/CloudL.Templates/    # dotnet new 模板包（内容为 template/，九层业务骨架）
└── local-feed/                    # 本机 NuGet 源（打包输出）
```

## 框架开发者指南

```powershell
# 构建
dotnet build CloudL.slnx

# 打包并推送到本机源 local-feed，然后重装模板
pwsh ./build/pack.ps1

# 冒烟验证：生成一个项目并编译
dotnet new cloudl -n SmokeTest -o ./artifacts/smoke
dotnet build ./artifacts/smoke
```

### 性能基准

使用 .NET 10 SDK 和 PowerShell 7，运行时无需外部数据库。基准项目参与解决方案构建，但普通构建和测试不会执行性能测量。

```powershell
pwsh ./build/benchmark.ps1 -Job Dry                    # 快速验证，不用于性能比较
pwsh ./build/benchmark.ps1                             # Short：全部场景，适合初步比较
pwsh ./build/benchmark.ps1 -Job Default -Filter '*EfSave*' # 完整测量指定模块
```

每次运行在 `artifacts/benchmarks/<模式>-<时间>/results/` 生成汇总 Markdown 报告。对比时使用同一机器、运行时、模式和参数，结合 Mean、Error 和 Allocated 判断。

| 筛选词 | 每次操作的范围 |
|---|---|
| `*RefreshToken*` | 100 / 1,000 / 10,000 条的整批写入、写入后消费或写入后按用户撤销。每轮重建存储，固定时钟，排除等待过期的影响 |
| `*DomainEvent*` | 单个事件，0 / 1 / 5 / 20 个空处理器，包含 DI 解析，关闭日志 |
| `*EfSave*` | 跟踪 10 / 100 / 1,000 个实体时，无变更保存或更新一行 |
| `*SqlSugar*` | 主键查询或写入 UTC 时间字段，包含仓储和 SQL 执行 |

两组 ORM 基准使用各自的内存 SQLite，建表和初始化数据不计入测量。结果不代表生产数据库或 HTTP 吞吐量。当前 SqlSugarCore 包被识别为未优化程序集，因此基准入口关闭了 BenchmarkDotNet 的优化标记校验并拒绝 Debug 运行；比较 SqlSugar 时请保持包版本一致。

## 版本与发布

- 版本号由 **MinVer** 依据 git tag（`v1.2.3`）自动计算，所有框架包锁步同版本。
- 发布新版本：`git tag v0.2.0 && git push --tags`，再执行 `build/pack.ps1 -Push`。
- 每个版本的**迁移影响**（是否需要业务侧新增 EF 迁移、是否含破坏性变更）记录在 `CHANGELOG.md`。

## 升级业务项目

```powershell
# 升级到最新
dotnet package update
# 或锁定到指定版本（新模板按层引用分包；旧项目也可继续只升级 CloudL.Core 元包）
dotnet package update CloudL.Domain.Shared@0.2.0 CloudL.Domain@0.2.0 CloudL.Application.Contracts@0.2.0 CloudL.Application@0.2.0
# 回滚
dotnet package update CloudL.Domain.Shared@0.1.0 CloudL.Domain@0.1.0 CloudL.Application.Contracts@0.1.0 CloudL.Application@0.1.0
```

## API 命名约定

请求体 / 响应体统一采用 snake_case；**query 参数用 camelCase**（**0.2.1 起 query 参数只支持 camelCase / PascalCase**，snake_case 支持已移除）：

| 位置 | 约定 | 示例 |
|---|---|---|
| JSON 请求体 / 响应体 | snake_case | `{"user_name":"alice","row_version":"..."}` |
| **Query 参数** | **camelCase**（MVC 大小写不敏感，PascalCase 亦可） | `?pageIndex=2&pageSize=20&sortBy=name&sortDirection=asc` |
| 验证错误键 | snake_case | `{"errors":{"page_index":["页码必须大于等于 1"]}}` |
| 业务字典的键 | **原样保留**（不做转换，避免 `USD` → `usd` 这类语义损坏） | `{"USD":"美元"}` |

实现：JSON 由 `CloudLJson` 统一配置；query 参数由 MVC 原生的、大小写不敏感的绑定完成。

## 日志约定

- **敏感信息开关**：`Logging:RevealSensitiveDataInLogs` —— **`true`（默认）日志明文显示敏感信息**，
  `false` 走脱敏。开启时应启动阶段会输出**一条** `⚠️` 警告提醒；
  **生产环境请显式设为 `false`**（或环境变量 `Logging__RevealSensitiveDataInLogs=false`），否则日志里会出现明文口令/令牌/密钥。
- **请求日志**：`app.UseCloudLRequestLogging()` —— 每个请求一条摘要（方法、路径、状态码、耗时、TraceId、客户端 IP、用户名）。
  query string 按上面的开关处理：默认**原文**，设为 `false` 时敏感参数（如 `access_token`）被遮蔽为 `***`；
  `/health`、`/swagger`、`/favicon.ico` 降级为 Verbose。
- **异常与验证失败**：由 `ExceptionHandlingMiddleware` 与 `ValidationFilter` 输出，请求体、Authorization 头与
  `[Request]` 行里的 query 同样按该开关处理（JWT 认证失败日志也遵守）。
  默认明文；`false` 时 Authorization 渲染为 `Bearer ***XXXXXX`、query 敏感参数与敏感键渲染为 `***`；
  块状日志以空行开头，便于在日志文件中区分不同日志段。
- **脱敏两层策略**（`false` 时生效）：按键名（忽略大小写与 `_`/`-`，因此 `access_token`、`api-key`、`client_secret` 均命中）
  与按值的形态（JWT、≥40 位不透明令牌），键名起成 `ticket` 也遮得住。

## 按需装配 Web 能力

`AddCloudLAspNetCore(configuration)` 仍是开箱即用的全量入口；只需要部分能力时，可以单独调用下列入口
（全量入口内部也由这些部分组成）：

| 入口 | 只注册什么 |
|---|---|
| `AddCloudLControllers(configuration)` | MVC + snake_case JSON + `ValidationFilter` + 敏感日志策略；**不要求 JWT 配置** |
| `AddCloudLTime(configuration)` | 绑定、校验 `Time:Clock`，并注册基于 `TimeProvider` 的 `ICloudLClock` |
| `AddCloudLSensitiveDataLogging(configuration)` | `Logging:RevealSensitiveDataInLogs` 与 `ISensitiveDataLogPolicy` |
| `AddCloudLJwtAuthentication(configuration)` | `JwtOptions`、Bearer 认证、`ICurrentUser`、`IJwtTokenService` |
| `AddCloudLAccountSecurity(configuration)` | 密码哈希、Refresh Token 存储、登录失败锁定及其配置 |
| `AddCloudLHttpClients(configuration)` | 具名 HTTP 客户端与 `IHttpClientService` |
| `AddCloudLExceptionHandling()` + `UseCloudLExceptionHandling()` | 异常映射默认实现（`IExceptionMapper`）与统一异常中间件 |
| `AddCloudLCors` / `AddCloudLRateLimiting` / `AddCloudLSwagger` | CORS / IP 限流 / Swagger（原有独立入口） |

模板的 `Program.cs` 已使用 `AddCloudLControllers(builder.Configuration)` 与 `UseCloudLExceptionHandling()`，
把之前分散的 `SuppressModelStateInvalidFilter`、`ValidationFilter`、JSON 与异常中间件配置收拢到统一入口。

## 时间与时钟

- `AddCloudLTime(configuration)` 校验 `Time:Clock` 后，会把当次配置的 `TimeOptions` 与容器里的 `TimeProvider`
  组成 `ICloudLClock` 注册到 DI。**它不再写入进程级 `CloudLTime` 静态**：同一进程里的两个宿主可以配置不同的时间口径。
- EF Core 通过 `DbContextOptions` 扩展把当前宿主的 `ICloudLClock` 带进 `SaveChanges` 的审计/墙上钟守卫；
  SqlSugar 通过仓储构造注入同一时钟；`SqlSugarMigrationRunner` 新增 `(client, ICloudLClock)` 重载供显式传入。
- 非 Web 宿主可以自己注册时钟：
  ```csharp
  services.AddSingleton<ICloudLClock>(new CloudLClock(new TimeOptions { Clock = "+08:00" }));
  ```
  `AddCloudLEntityFrameworkCore` / `AddCloudLSqlSugar` 会用 `TryAdd` 补一个不可变回退 `CloudLClock.Default`（`Utc`）。
  因此要让 `Time:Clock` 生效，请调用 `AddCloudLTime(configuration)` 或自行注册 `ICloudLClock`。
- 旧静态 `CloudLTime` 已标记 `[Obsolete]`，仅为旧代码源码兼容保留；**框架内部已不再读取或配置它**，计划在后续主版本移除。
  手工构造且未注入时钟的 EF Context / SqlSugar 仓储使用 `CloudLClock.Default`，不再读取 `CloudLTime.Configure(...)` 的结果。
  JWT 的 `iat` / `nbf` / `exp` 属于协议时间，使用注入的 UTC `TimeProvider`，不受业务 `Time:Clock` 影响。

## 应用层对象映射

- 新项目推荐调用 `AddCloudLApplication(typeof(UserMappingRegister).Assembly)`：它为本容器创建独立的 Mapster
  `TypeAdapterConfig` 并注册 `ICloudLMapper`，不读写进程级 `TypeAdapterConfig.GlobalSettings`。
  模板的 `UserService` 已改为注入 `ICloudLMapper` 并调用 `_mapper.Map<T>(source)`。
- `AddCloudLCore(...)` + `.Adapt<T>()` 仍保留用于兼容旧项目，但它会写 Mapster 全局配置，同进程多宿主/并行测试会共享映射；
  新代码请使用 `AddCloudLApplication`，并避免在同一应用里混用两套映射入口。

## 限流

- **IP 维度**（已实现）：`AddCloudLRateLimiting` 由 `AddCloudLAspNetCore` 自动注册；
  管道里加 `app.UseRateLimiter()`（放在 `UseCors` 之后、`UseRouting` 之后），
  控制器上用 `[EnableRateLimiting(RateLimitPolicies.Auth)]` 为认证类接口开启配额。
- 配置：`RateLimits:Auth:PermitLimit`（默认 10）、`RateLimits:Auth:WindowSeconds`（默认 60）、
  `RateLimits:Auth:QueueLimit`（默认 0，即立即拒绝）。
- 被限流时返回**框架统一响应体**（`status_code = 4290`）并带 `Retry-After` 头，而不是裸 429。
- **部署前提**：服务在反向代理 / 网关之后时，必须先启用 ForwardedHeaders，
  否则所有请求的 `RemoteIpAddress` 都是代理地址，会让所有人共用一个配额。
- **用户名维度**（已实现）：`ILoginAttemptGuard` 在登录流程内做失败计数与临时锁定 ——
  默认连续 5 次失败锁定 60 秒，锁定期内登录返回 429（业务码 4291）。
  中间件阶段用户名还在请求体里，强行读取请求体既昂贵又不可靠；
  而且把 IP 与用户名拼成一个分区键反而更弱 —— 换个用户名就是新配额。
- 登录保护配置（配置节 `LoginProtection`）：`MaxFailures`（默认 5）、`FailureWindowSeconds`（默认 300）、`LockoutSeconds`（默认 60）、
  `MaxTrackedAccounts`（默认 200000，超过后按最久未活动淘汰）、`CleanupIntervalSeconds`（默认 30，清理节流）。
- **默认实现是进程内的**：多实例部署时每个实例各算一套计数，实际允许次数会成倍放大，
  此时应替换为分布式实现（如 Redis），接口不变。

## 异常与状态码映射

| 异常类型 | HTTP | 业务码 |
|---|---|---|
| `BusinessException` | 400 | 构造时指定 |
| `UnauthorizedBusinessException` | 401 | 构造时指定 |
| `ForbiddenBusinessException` | 403 | 默认 4030 |
| `NotFoundException` | 404 | 默认 4040 |
| `BusinessConflictException` / `ConcurrencyConflictException` | 409 | 4090 |
| `TooManyRequestsException` | 429 | 默认 4290；账号锁定用 4291 |
| `DownstreamServiceException` | 502 | 构造时指定 |
| `DownstreamTimeoutException` | 504 | 构造时指定 |
| **其它一切异常**（含 BCL 的 `ArgumentException`、`InvalidOperationException`、`KeyNotFoundException`） | 500 | 5000 |

- 只有框架定义的业务异常会把异常消息透传给调用方；其余异常统一返回「服务器内部错误」并附带 `error_id`（便于对照日志排查）。
- 日志级别由映射出的状态码决定：5xx 记 Error（含堆栈），4xx 记 Warning —— 规则只有一处，不会随时间跑偏。
- 开发环境下 5xx 响应会附带 `error_detail`（堆栈）；生产环境不返回。请求体与 Authorization 头在写日志前一律脱敏。
- **自定义异常映射**：默认规则在 `DefaultExceptionMapper`；注册自己的 `IExceptionMapper`（单例）即可接管映射，
  也可以只处理少量类型后回退 `DefaultExceptionMapper.Instance.Map(...)`。替换后无需改异常中间件。

## 事务

把多次写入包进一个事务：

```csharp
await _unitOfWork.ExecuteInTransactionAsync(async ct =>
{
    orderRepository.Add(order);
    await _unitOfWork.SaveChangesAsync(ct);

    inventoryRepository.Update(item);
    await _unitOfWork.SaveChangesAsync(ct);
}, cancellationToken);
```

- 任一步抛异常 → 整体回滚，并且**领域事件也不会分发** —— 不会出现"通知已经发出去、数据却没落库"的幽灵事件。
- 嵌套调用复用最外层事务，由最外层决定提交或回滚。
- 操作结束后会自动 `SaveChanges` 收尾，最后一步不必手动提交。
- 兼容 `EnableRetryOnFailure`：内部通过执行策略（ExecutionStrategy）执行，手动事务不会与重试冲突。
- 执行策略只重放数据库事务；**领域事件在提交后且离开执行策略之后才分发**，处理器抛瞬时异常不会把已提交事务与业务操作再跑一遍。
- EF 的 `SaveChanges` 失败时不清空实体上的领域事件（策略重试可继续收集）；保存成功后才清空。SqlSugar 在提交后先恢复事务深度再分发事件，
  处理器里的新写入属于新事务，其事件会立即分发。
- **代价（务必知晓）**：领域事件处理器在**事务提交之后**运行，因此处理器里的写操作属于新事务，不随主事务回滚。
  需要与主事务同生共死的工作，请直接写在主操作里，而不是放进事件处理器。
- 默认任一处理器抛异常会立即中止并向上抛出；需要让其余处理器继续执行时，可把自己的
  `DomainEventDispatchOptions { ContinueOnHandlerException = true }` 单例注册进 DI，全部执行完后再统一抛
  `AggregateException`（取消令牌触发的中止始终立即抛出）。
- 需要跨进程最终一致（发消息、发通知）时，仍建议在业务侧引入 Outbox 模式。

## 公开 API 兼容性守卫

打包时会自动与**上一个已发布版本**比对公开 API 面（底层是 ApiCompat），出现破坏性变更即失败：

```xml
<EnablePackageValidation>true</EnablePackageValidation>
<PackageValidationBaselineVersion>0.7.2</PackageValidationBaselineVersion>
```

- 目的不是"禁止破坏"，而是**让每一次破坏都必须是有意识的**：手滑删掉一个 public 成员会直接让打包失败。
- 有意的破坏 → 登记到 `src/<项目>/CompatibilitySuppressions.xml`（工具生成，也可手写注释说明理由）。
  那份文件同时就是**机器可读的迁移清单**，应与 CHANGELOG 的「迁移影响」互相印证。
- 重新生成抑制文件：`dotnet pack <项目> -c Release /p:ApiCompatGenerateSuppressionFile=true`。
- **每次发布后要更新基线版本**，否则新版本的破坏又会去和旧基线比对。
- 它管不到**行为变更**（例如 camelCase 参数开始返回 400、响应字典键不再改写、异常映射收敛）——
  那类变更靠 CHANGELOG 的迁移影响说明与集成测试来兜。

## 数据库提供程序

| 包 | 说明 |
|---|---|
| `CloudL.EntityFrameworkCore` | 持久化核心，**与数据库无关**（不含任何 provider 依赖） |
| `CloudL.EntityFrameworkCore.PostgreSql` | `options.UseCloudLPostgreSql(connectionString)` |
| `CloudL.EntityFrameworkCore.SqlServer` | `options.UseCloudLSqlServer(connectionString)` |

```csharp
services.AddCloudLEntityFrameworkCore<AppDbContext>(options =>
    options.UseCloudLPostgreSql(configuration.GetRequiredConnectionString()));
```

- 核心包刻意不引用任何 provider：否则每个消费方都会被拖入用不到的 `Microsoft.Data.SqlClient` / `Npgsql`
  （实测多余程序集约 1.5 MB，还多一份安全面与还原时间）。
- 提供程序在**代码里显式选择**，而不是靠配置里的名字字符串 —— 用错会在编译期暴露，而不是运行期。
- `GetRequiredConnectionString()` 在连接串缺失或为空白时给出明确的配置路径，而不是等到第一次访问数据库。
- 数据库列类型等模型约定由提供程序包通过 `CloudLModelConventionsExtension` 挂载（`UseCloudLPostgreSql` / `UseCloudLDm` 已使用）。
  核心不再按 `ProviderName` 识别数据库，新增提供程序不需要修改 `FrameworkDbContext`；反过来，业务必须通过
  `UseCloudLPostgreSql` / `UseCloudLDm`（或自行注册 `CloudLModelConventionsExtension`）使用列约定，直接调用
  `UseNpgsql` / `UseDm` 不会再套用框架的“不带时区时间列”等约定。
- **支持多个不同的 CloudL DbContext**：首次调用 `AddCloudLEntityFrameworkCore<TContext>` 的 Context 是主 Context，
  继续承接默认的 `IRepository<,>` / `IUnitOfWork`；后续不同 Context 用
  `IContextRepository<TContext, TEntity, TKey>` / `IContextUnitOfWork<TContext>` 访问，有独立事务边界。
  同一 `TContext` 重复注册仍会抛异常。
- **EF 注册支持从容器解析配置依赖**：新增重载
  `AddCloudLEntityFrameworkCore<TContext>(Action<IServiceProvider, DbContextOptionsBuilder>)`，可按作用域读取连接串、
  租户路由或动态凭据；原 `Action<DbContextOptionsBuilder>` 重载保留。

## SqlSugar 配置绑定与原生扩展钩子

`AddCloudLSqlSugar` 支持直接绑定 `SqlSugar` 配置节，也可在框架默认配置完成后追加 SqlSugar 原生配置：

```csharp
services.AddCloudLSqlSugar(
    configuration,
    options =>
    {
        // 绑定之后可补上无法从配置绑定的内容（例如 InitTablesEntityTypes）
    },
    connection =>
    {
        // 框架默认配置完成后执行：可追加 AOP、MoreSettings 等
        connection.AopEvents ??= new AopEvents();
        connection.AopEvents.OnExecutingChangeSql = (sql, parameters) => (sql, parameters);
    });
```

- `SqlSugar` 配置节中的 `ConnectionString` 优先；未配置时回退到 `ConnectionStrings:Default`。
  `DbType`、`IsAutoToUpper`、`EnableInitTables`、`EnableSqlLog`、`GuidStorage:*` 等属性均可从该节绑定。
- `AddCloudLSqlSugar(configuration, "CustomSqlSugar")` 可指定自定义配置节名。
- 扩展钩子在框架设置连接、列约定与 Guid 选项之后执行；**请修改现有对象或属性**，不要整体替换
  `ConfigureExternalServices`（否则会丢失框架列约定）。
- 达梦二进制 Guid 模式下，业务在钩子中设置的 `AopEvents.OnExecutingChangeSql` 会与框架自动组合：
  框架先执行 Guid 兼容改写，再调用业务回调；无需手动保存框架回调。

## SqlSugar 二进制 Guid 存储（可选）

`CloudL.SqlSugar` 默认保持历史行为：达梦 / MySQL 的 Guid 列是 36 位字符，PostgreSQL / SQL Server 是原生 UUID。
如果项目希望把 UUID 以 16 字节存储，可在现有 `AddCloudLSqlSugar` 配置中加入以下设置（默认不变）：

```csharp
services.AddCloudLSqlSugar(options =>
{
    options.GuidStorage.Identifiers = SqlSugarGuidStorageMode.Binary16; // 主键、外键及其它 Guid 列
    // Audit / RowVersion 默认仍是 Char36；需要时分别设置：
    // options.GuidStorage.Audit = SqlSugarGuidStorageMode.Binary16;
    // options.GuidStorage.RowVersion = SqlSugarGuidStorageMode.Binary16;
});
```

| 角色 | 覆盖范围 | 默认 | 达梦 `Binary16` |
|---|---|---|---|
| `Identifiers` | 主键、外键及其它 Guid / Guid? 列 | Char36 | `RAW(16)` + 转换器 |
| `Audit` | `CreatedBy` / `UpdatedBy`（按属性名或 `created_by` / `updated_by` 列名识别） | Char36 | `RAW(16)` + 转换器 |
| `RowVersion` | `RowVersion`（按属性名或 `row_version` 列名识别） | Char36 | `RAW(16)` + 转换器 |

- 字节序固定为 RFC 4122 大端：`guid.ToByteArray(bigEndian: true)` ↔ `new Guid(bytes, bigEndian: true)`；达梦用
  `RAWTOHEX("id")` 可直接得到 32 位十六进制。实体、DTO 和接口仍使用 `Guid`，业务代码不需要改类型。
- **Provider**：达梦 `RAW(16)` 已通过真库验证；PostgreSQL / SQL Server 的 Guid 列本来就是原生 UUID，`Binary16`
  与 `Char36` 等价且不安装转换器；MySQL 的 `binary(16)` 尚未完成真库验证，开启会启动失败；SQLite / Oracle 等暂不支持 Binary16。
- **显式类型优先**（对应角色为 `Binary16` 时）：`[SugarColumn(ColumnDataType = "...")]` 声明为 `CHAR(36)` 等非二进制类型时
  该列 opt-out；声明为 `RAW(16)` / `BINARY(16)` / `VARBINARY(16)`（必须 16 字节）时沿用作者类型并挂转换器；
  声明为其它二进制长度（如 `RAW(32)`）或 `BLOB` 会报错。角色保持 `Char36` 时不会启用二进制转换器。
- **框架不迁移数据库**：它负责 ORM 映射与 SQL 兼容，不负责把现有 `CHAR(36)` 表改成 `RAW(16)`。DDL 与数据迁移由业务迁移脚本完成；
  先备份，旧库不能只切配置。
- **可空比较与旧 raw SQL**：`NormalizeNullableGuidComparisons`（默认 `true`）只在 WHERE 条件范围内把转换器生成的空
  `@__guid_N` 改写为 `IS NULL` / `IS NOT NULL`（支持包装查询、CTE 与子查询中的 WHERE，不触碰 SET 赋值）。
  `ConvertRawSqlGuidParameters` 默认为 `false`，仅支持达梦且 `Identifiers = Binary16`（其它 provider 配置会启动失败）；
  开启后，仍为文本的审计 / RowVersion 参数以及显式 opt-out 的文本 Guid 列会按属性名 / 列名跳过（如 `@CreatedBy`、
  `@RowVersion`、`@LegacyId`）。新代码优先用仓储 / 表达式，或直接传 `GuidBinaryConverter.ToBytes(...)`。
- **直接使用 SqlSugar 的边界**：二进制主键请通过 `IRepository<,>` / 表达式查询。框架已把 `GetByIdAsync`、`DeleteByIdAsync`
  改为表达式条件，`DeleteAsync` 在二进制标识列模式也改用表达式；直接调用 `InSingle`、`Deleteable(entity)`、`.In(Guid)`
  或 `SqlQueryAsync<Guid>` 不保证兼容。
  标量读取用 `RAWTOHEX("id")` + `Guid.Parse`，或 `byte[]` + `GuidBinaryConverter.FromBytes`；raw SQL 映射到实体 / DTO 时可正常使用转换器。
- **删除与 Data AOP**：默认 `Char36` 下 `DeleteAsync` 仍走 `Deleteable(entity)`，保留 SqlSugar 实体级 `DataExecuting` /
  `DataChangesExecuted` 回调；达梦二进制标识列模式为匹配 16 字节主键改用表达式删除，此时这两个实体级删除回调不会触发。
- **主键与外键必须使用相同模式**；`Audit`、`RowVersion` 可以独立于 `Identifiers` 配置。

完整契约、达梦实测记录与迁移影响见 [CONTRACT.md](CONTRACT.md) 与 [CHANGELOG.md](CHANGELOG.md)。

## 模板包（dotnet new）

业务项目骨架以**模板包**形式发布，任何机器上一条命令即可使用：

```bash
dotnet new install CloudL.Templates
dotnet new cloudl -n MyCompany.BookStore -o ./BookStore                    # 默认 EF Core
dotnet new cloudl -n MyCompany.BookStore -o ./BookStore --orm sqlsugar    # SqlSugar（达梦等）
dotnet new cloudl -n MyCompany.BookStore -o ./BookStore --orm ef --database sqlserver
dotnet new cloudl -n MyCompany.BookStore -o ./BookStore --orm sqlsugar --database dm
```

- 包 ID `CloudL.Templates`，短名 `cloudl`，模板标识 `CloudL.WebApi`；
- 持久化 ORM 用 `--orm ef`（默认，生成 `*.EntityFrameworkCore`）或 `--orm sqlsugar`（生成 `*.SqlSugar`）二选一；
  SqlSugar 版提供 `AddProjectSqlSugar`、专用仓储、`SqlSugarHealthCheck` 与 SqlSugar 版 `DbMigrator`，不引用 EF Core 项目。
- 数据库用 `--database postgresql|sqlserver|dm|mysql|sqlite|oracle` 选择（默认 `postgresql`）；EF Core 版当前支持
  `postgresql|sqlserver|dm`，选择 MySQL/SQLite/Oracle 会提示使用 SqlSugar 版。选择会同步生成提供程序包、EF `UseCloudL*`
  或 `SqlSugar:DbType` 配置以及开发环境连接串示例。
- 用 `--frameworkVersion 0.x.*` 可以指定生成的业务项目引用哪个框架版本；
- 升级模板：先 `dotnet new uninstall CloudL.Templates`，再重新 install；
- 本仓库开发时不必手动安装：`pwsh ./build/pack.ps1` 打完包会**从包安装**模板；
- 冒烟测试同样从包安装，因此每次 CI 都在验证**打包结果本身**可用（而不是只验证源码目录）。

## 发版清单

每次发布（打 `v*` 标签）按顺序检查：

1. **CHANGELOG**：把「未发布」整理成 `[x.y.z]`，重点写清「迁移影响」——是否需要业务侧改代码、是否要重新生成迁移。
   契约分级与各节的权威描述在 `CONTRACT.md`，CHANGELOG 直接引用其分节名即可。
2. **模板默认版本**：改 `packaging/CloudL.Templates/template/.template.config/template.json` 中
   `frameworkVersion` 符号的 `defaultValue`（版本线，形如 `0.9.*`）为新版本线，
   并同步 `template/README.md` 里提到 `0.1.0-*` 的那句示例。
   注意：`template/Directory.Packages.props` 里写的是占位符 `CLOUDL_VERSION` —— **不要**在那里写死版本，
   生成时由模板引擎替换。
3. **API 兼容性基线**：发布成功后把 `Directory.Build.props` 的 `PackageValidationBaselineVersion` 更新为新版本，
   并删掉两个 provider 包（`CloudL.EntityFrameworkCore.PostgreSql` / `.SqlServer`）里那两行空的基线覆盖；
   基线更新后，`CompatibilitySuppressions.xml` 中针对旧基线的条目即失效，可以清理。
4. **框架与模板共同依赖的包要同步升级**：例如 `Serilog.AspNetCore` 两边都引用（当前都是 10.0.0），
   只升一边会让消费方撞上 NU1605 包降级错误。
5. **发布后核对**：nuget.org 上 17 个包（含 `CloudL.Core` 兼容元包与 `CloudL.Templates`）与符号包是否齐全、README 是否正常展示。
