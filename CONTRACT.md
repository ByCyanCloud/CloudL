# CloudL 对外契约

这份文件回答一个问题：**框架的哪些部分是"承诺"，哪些只是"实现"？**
用途有两个：业务项目判断"我能不能依赖这个"；框架维护者判断"改这里会不会伤到存量项目"。

> 约定：本文件是**行为与约定的权威来源**。`CHANGELOG.md` 的「迁移影响」直接引用本文件的分节名。

---

## 1. 契约分级

| 级别 | 含义 | 典型内容 |
|---|---|---|
| 🔒 **冻结** | 改动会影响**每一个**业务项目或客户端，只在 **major** 版本动，且必须给迁移说明 | 数据库列名与默认长度、配置键名、统一响应结构、业务码、异常→状态码映射、JSON/query 命名约定 |
| ⛔ **可加不可改** | 可以新增，但**不能改也不能删**已有的 | 公开类型、公开成员签名、接口成员（新增接口成员对"自行实现该接口"的项目同样是破坏性的） |
| 🔧 **实现细节** | 可以自由改（包括删除），不要依赖它 | `internal` 成员、日志文本、临时目录、内部缓存策略、`InMemory*` 实现的内部结构 |

**执行方式**：打包时由包校验（ApiCompat）自动比对上一个已发布版本 —— 破坏性变更会让打包失败，除非在对应的
`CompatibilitySuppressions.xml` 里显式登记（那份文件就是契约变更台账，条目数随版本增长）。

---

## 2. 给业务项目用的 vs 不要直接用的

**业务代码应当只依赖这些**：

| 用途 | 类型 |
|---|---|
| 领域建模 | `Entity<TKey>` / `AuditableEntity<TKey>` / `ValueObject` / `BaseEntity` / `IAuditable` / `IAggregateRoot` / `IDomainEvent` |
| 持久化 | `IRepository<TEntity, TKey>` / `IUnitOfWork` / `PagedResult<T>` / 4 个实体配置基类 / `FrameworkDbContext`（仅继承） |
| 应用层 | `CloudL.Application.Contracts.*`（分页 DTO、服务接口）/ `ICloudLMapper`（`AddCloudLApplication` 注册，容器隔离）/ Mapster 全局约定（`AddCloudLCore` + `.Adapt` 旧路径） |
| Web 层 | `BaseApiController` / `ApiResponse` / `ApiResponse<T>` / `ValidationFilter` / `IExceptionMapper`（用于扩展异常映射） |
| 配置 | `TimeOptions` / `JwtOptions` / `CorsOptions` / `PasswordHasherOptions` / `RateLimitOptions` / `LoginProtectionOptions` / `SensitiveDataLoggingOptions` / `HttpClients` |
| 装配入口 | `AddCloudLAspNetCore()`（全量）或 `AddCloudLControllers()` 等按需入口 / `AddCloudLEntityFrameworkCore<TContext>()` / `UseCloudL*()` 系列 / `UseCloudLPostgreSql()` 或 `UseCloudLSqlServer()` |

**拆分后的包归属**：`CloudL.Domain.Shared`（常量/异常/时间/持久化标记）、`CloudL.Domain`（实体/值对象/事件与仓储契约）、
`CloudL.Application.Contracts`（应用端口与分页 DTO）、`CloudL.Application`（事件分发/对象映射）。
`CloudL.Core` 保留为**兼容元包**：程序集只含类型转发并依赖上述四包；旧项目不改引用仍可工作，新项目按层按需引用。
程序集扫描/反射若依赖 `typeof(...).Assembly` 为 `CloudL.Core`，会变为指向对应拆分包，需要检查 `.csproj`/扫描代码。
`CloudL.AspNetCore.HttpClients` 是从 `CloudL.AspNetCore` 抽出的独立模块（`HttpClientEntryOptions` / `HttpClientService` 类型转发保留旧名）；
`CloudL.AspNetCore` 仍通过引用它提供 `AddCloudLHttpClients` 兼容入口，只需要 HTTP 客户端封装的宿主可单独引用新包。
`CloudL.AspNetCore.Logging` 同理承载敏感日志策略/脱敏器、请求日志与 `AddCloudLSensitiveDataLogging` 实现，旧扩展入口保留；
单独使用日志能力时可只引用 Logging 包（使用 `CloudL.AspNetCore.Logging.Extensions` 命名空间下的入口）。
`CloudL.AspNetCore.Security` 承载安全选项/实现（JWT 选项与令牌服务、CurrentUser、密码哈希、Refresh Token 存储、登录保护）与
`AddCloudLAccountSecurity`、`AddCloudLJwtAuthentication`（认证失败响应通过 Web 包写出，沿用统一 ApiResponse）。
`CloudL.Time` 是不依赖 ASP.NET Core 的独立时间注册包（`AddCloudLTime`），主包的旧扩展门面保留并委托；
`TimeOptions` / `ICloudLClock` / `CloudLClock` 类型仍在 `CloudL.Domain.Shared`。
`CloudL.AspNetCore.Web` 承载统一响应/异常映射/验证/JSON/MVC/CORS/限流/Swagger 与对应类型；其新入口在
`CloudL.AspNetCore.Web.Extensions` 命名空间（含 `UseCloudLExceptionHandling` / `UseCloudLRequestBodyBuffering` 管道入口），
主包的旧 `ServiceCollectionExtensions`/`ApplicationBuilderExtensions` 门面保留并委托。`CloudL.AspNetCore` 现为聚合/兼容入口包。

**以下属于实现，请通过上表的接口替换，而不是直接依赖**：
`EfCoreRepository<,>`、`EfCoreUnitOfWork`、`Pbkdf2PasswordHasher`、`JwtTokenService`、`InMemoryRefreshTokenStore`、
`InMemoryLoginAttemptGuard`、`HttpClientService`、`CurrentUser`、`SensitiveDataRedactor`、`DomainEventDispatcher`、
`SensitiveDataLogPolicy`（替换请注册自定义 `ISensitiveDataLogPolicy`）。

---

## 3. 18 个接口的替换语义

| 接口 | 默认实现 | 替换方式 | 替换时的坑 |
|---|---|---|---|
| `IRepository<TEntity,TKey>` | `EfCoreRepository<,>` | 在 `AddCloudLEntityFrameworkCore` **之后**再注册一次（后注册者生效） | 需要自己实现全部成员；注意审计/并发令牌由 `FrameworkDbContext` 负责，不要重复实现 |
| `IUnitOfWork` | `EfCoreUnitOfWork` | 同上 | 必须保持 `ExecuteInTransactionAsync` 的语义：提交后才分发领域事件 |
| `IContextRepository<TContext,TEntity,TKey>` | `EfCoreContextRepository<,,>` | 由 `AddCloudLEntityFrameworkCore<TContext>` 自动注册开放泛型；需要替换时按 Context 注册 | 只作用于指定 DbContext；多 Context 时默认 `IRepository<,>` 只绑定首个（主）Context，不指向后续 Context |
| `IContextUnitOfWork<TContext>` | `EfCoreContextUnitOfWork<>` | 同上 | 每个 Context 有独立事务边界；语义同 `IUnitOfWork`（提交后分发事件） |
| `IPasswordHasher` | `Pbkdf2PasswordHasher` | 注册自定义实现 | **换算法必须有迁移路径**：旧哈希要能验证（参考 `NeedsRehash` 的透明升级机制），否则老用户无法登录 |
| `IRefreshTokenStore` | `InMemoryRefreshTokenStore` | 注册分布式实现（如 Redis） | ⚠️ 默认实现是**单进程**的：多实例部署会让刷新令牌校验随机失败；写入时最多每 30 秒节流清理过期项，并按用户索引撤销 |
| `ILoginAttemptGuard` | `InMemoryLoginAttemptGuard` | 注册分布式实现 | ⚠️ 同上：多实例会成倍放大允许的失败次数 |
| `ICurrentUser` | `CurrentUser`（读 JWT Claims） | 一般不需要替换 | 字段名（`UserId`/`UserCode`/`OrganizationCode`）由 JWT 声明约定决定 |
| `IJwtTokenService` | `JwtTokenService` | 一般不需要替换 | 目前只支持**对称密钥**（HS256），无 `kid`/轮换 |
| `IHttpClientService` | `HttpClientService` | 一般不需要替换 | 具名客户端定义在配置段 `HttpClients` 下 |
| `IExceptionMapper` | `DefaultExceptionMapper` | 注册自定义单例实现（在默认注册之后调用或使用 DI 后注册者生效） | 返回的 `ExceptionMapping.Message` 会直接透传给调用方：自定义映射必须自行避免泄露内部异常信息；可回退 `DefaultExceptionMapper.Instance` |
| `ICloudLClock` | `CloudLClock`（`TimeOptions` + `TimeProvider`） | 注册自定义实现（后注册者生效） | 持久化审计/墙上钟以及 JWT 协议时间都走 DI 时钟；实体构造时的 `CreatedAt` 占位值会在插入时被持久化时钟覆盖 |
| `ICloudLMapper` | `CloudLMapper`（容器专属 `TypeAdapterConfig`） | 在 `AddCloudLApplication` 后注册自定义实现（或先注册再调用；`TryAdd`） | 只对注入的 `ICloudLMapper` 生效；直接 `.Adapt<T>()` 仍用 Mapster 全局配置，不受容器隔离保护 |
| `IDomainEventDispatcher` | `DomainEventDispatcher` | 注册自定义分发器（如接入 Outbox/消息总线） | 分发时机由 `FrameworkDbContext` 决定（`SaveChanges` 提交后；事务内则事务提交后） |
| `IDomainEventHandler<TEvent>` | 你的处理器 | `services.AddDomainEventHandler<TEvent, THandler>()` | 处理器抛异常会导致调用方收到失败响应；事务内事件在提交后才分发 |
| `IDomainEvent` | 你的事件 | 直接实现 | 建议用 `record`；包含 `OccurredAt` |
| `IAuditable` | `AuditableEntity<TKey>` | 自行实现（复合主键场景） | 审计字段由 `FrameworkDbContext` 按 `EntityState` 填充 |
| `IAggregateRoot` | 标记接口 | 直接标记 | 框架不据此做任何行为，仅表达领域意图 |

---

## 4. 🔒 配置键（冻结）

| 配置键 | 必需 | 默认 / 说明 |
|---|---|---|
| `ConnectionStrings:Default` | ✅ | 为空或缺失时**启动即抛异常**（`GetRequiredConnectionString`） |
| `Jwt:SecretKey` | ✅ | 至少 32 字符；缺失/过短启动即失败 |
| `Jwt:Issuer` / `Jwt:Audience` | ✅ | 签发与校验方 |
| `Jwt:ExpirationHours` | | 8 |
| `Jwt:RefreshTokenExpirationDays` | | 7 |
| `Jwt:ClockSkewSeconds` | | 60 |
| `Cors:AllowAnyOrigin` / `AllowCredentials` / `AllowedOrigins` | | 默认不允许任意来源 |
| `PasswordHasher:Iterations` | | 220000（PBKDF2-SHA512）；提升后登录时透明重哈希 |
| `HttpClients:<名称>:{BaseUrl,TimeoutSeconds,ForwardAuthorization}` | | 具名 HTTP 客户端 |
| `RateLimits:Auth:{PermitLimit,WindowSeconds,QueueLimit}` | | 10 / 60 / 0（认证接口按 IP 限流） |
| `LoginProtection:{MaxFailures,FailureWindowSeconds,LockoutSeconds,MaxTrackedAccounts,CleanupIntervalSeconds}` | | 5 / 300 / 60 / 200000 / 30（账号维度锁定） |
| `Logging:RevealSensitiveDataInLogs` | | **默认 `true` = 日志明文显示敏感信息**（`[Auth]` 头、`[Body]` 请求体、请求日志摘要及错误日志 `[Request]` 行里的 query 均按原文记录）；设为 `false` 恢复脱敏（`Bearer ***XXXXXX`、敏感键与 query 敏感参数 `***`）。不改配置就是明文 —— 生产环境请显式设为 `false` |

**改了会怎样**：`ValidateOnStart` 会在**启动阶段**以明确路径报错 —— 响亮失败，但仍然是破坏性变更，只在 major 做。

---

## 5. 🔒 行为契约（Web 层）

| 契约 | 内容 |
|---|---|
| JSON 命名 | 属性名 `snake_case`；**字典键原样保留**（`{"USD":"美元"}` 不会被改成 `usd`）；忽略 `null`；中文不转义 |
| Query 命名 | 只支持 **camelCase**（如 `pageIndex`；MVC 大小写不敏感，PascalCase 亦可）；**Swagger 文档同步显示 camelCase**；请求体/响应体 JSON 仍为 snake_case |
| **时间** | 业务与审计时间**一律不带时区**：库里是墙上钟时间（`timestamp without time zone` / `datetime2`），API 输出**不带 `Z`**；口径由 `Time:Clock` 决定（`Utc` / 固定偏移如 `+08:00` / `Local`），通过注入的 `ICloudLClock` 生效（同一进程不同容器互不影响）；非法口径在 `AddCloudLTime` 注册期即失败；旧静态 `CloudLTime` 已标记过时且框架内部不使用，无注入时钟时回退不可变 `CloudLClock.Default`（`Utc`） |
| **协议时间** | JWT 的 `iat` / `nbf` / `exp` 按 RFC 7519 是 epoch 秒（UTC），**必须用 UTC，不要改成业务墙上钟 `ICloudLClock`** —— 否则配 `Clock=Local` 后令牌会整体偏移；JWT 服务使用注入的 UTC `TimeProvider` |
| 统一响应 | `{ success, status_code, message, data \| errors, error_id, error_detail(仅开发环境且 5xx) }` |
| 业务码 | 2000 成功、4000/4001 参数与业务校验、4010/4011 认证、4030 权限、4040 不存在、4090 冲突、4290 限流、4291 账号锁定、5000 服务端、5020/5040 下游 |
| 异常→状态码 | 默认映射见 README「异常与状态码映射」与 `DefaultExceptionMapper`；**只有框架定义的业务异常才透传消息**，其它一律 500 + 通用消息；可通过 `IExceptionMapper` 扩展自定义异常映射 |
| 分页 | 参数 `pageIndex` / `pageSize` / `sortBy` / `sortDirection`；仓储校验 `pageIndex >= 1`、`1 <= pageSize <= 100`（非法值抛 `ArgumentOutOfRangeException`）；排序自动追加主键次级键（保证翻页稳定） |
| 限流 | 429 + `Retry-After`；IP 维度（IPv6 按 `/64` 聚合）+ 账号维度（锁定返回 429/4291） |
| 领域事件 | `SaveChanges` **提交后**分发；事务内则**事务提交后**统一分发，回滚不分发；EF 执行策略只重试数据库事务，**不重放提交后的处理器**；EF 保存失败时保留实体事件供重试收集；默认处理器异常即中止，可选 `DomainEventDispatchOptions.ContinueOnHandlerException=true` 执行其余后统一抛 `AggregateException` |
| **日志** | 块状日志的**空行由输出模板的 `{NewLine}` 产生**（放在模板最前），**消息内不夹换行** —— 否则换行会落在 Serilog 的 `[级别]` 前缀之后，前缀会独占一行；请求日志摘要中的 query、验证失败/异常/认证失败日志 `[Request]` 行中的 query，以及 `[Auth]`/`[Body]` **统一**受 `Logging:RevealSensitiveDataInLogs` 控制（默认 `true` 明文，`false` 脱敏），开关开启时启动阶段输出一条且仅一条 `⚠️` 警告；请求体在 multipart/超大/分块时**不缓冲** |
| 健康检查 | `/health` **匿名可访问**（有自动化守卫） |

---

## 6. 🔒 数据库约定（爆破半径最大）

| 约定 | 值 |
|---|---|
| 列名 | `id` / `created_at` / `row_version` / `updated_at` / `created_by` / `updated_by` |
| 字符串默认长度 | 256（**仅对未显式配置 `MaxLength` 的属性生效**） |
| 并发令牌 | `row_version`（`IsConcurrencyToken`），更新时自动推进 |
| 表名 | 由业务实体配置决定，框架不干预 |

> 可选：`CloudL.SqlSugar` 支持通过 `SqlSugarOptions.GuidStorage` 把 Guid 列显式配置为 16 字节二进制（达梦 `RAW(16)`，
> 默认仍是既有映射）。该能力不改 EF 约定；详见「SqlSugar 持久化 › Guid 存储模式」。

⚠️ **改动这一节的任何一条，都意味着每个业务项目都要重新生成迁移**。
因此：只在 **major** 版本动，并在 CHANGELOG 的「迁移影响」中明确写出需要执行 `dotnet ef migrations add`。

---

## 7. 升级一个业务项目（推荐步骤）

1. 读 `CHANGELOG.md` 对应版本的「**迁移影响**」；
2. 升级框架包：改 `Directory.Packages.props` 里的 `CloudLVersion`（或 `dotnet package update`）；
3. 编译 —— 若有 `[Obsolete]` 警告，按提示改（框架会保留一个 major 的过渡期）；
4. 用框架仓库里的比对脚本同步**装配类文件**（模板生成的 `Program.cs` / `*Module.cs` / 设计时工厂等）：
   ```
   pwsh ./build/compare-template.ps1 -ProjectPath <你的项目根目录>
   ```
5. 若 CHANGELOG 提示需要，重新生成迁移；
6. 跑你自己的测试 + 冒烟（登录、分页、异常响应）。

**注意**：升级 NuGet 包**不会**更新模板生成的那些文件 —— 它们是"复制"而非"依赖"，第 4 步就是为它们准备的。

---

## 8. 框架维护者自查清单（改这些要特别小心）

- 🔒 数据库约定与配置键 → 只在 major 动，且必须写迁移说明；
- ⛔ 公开类型/成员/接口 → 由 ApiCompat 拦，破了就要在抑制文件里登记**理由**；
- 行为契约 → 先改框架测试（317 个用例：308 个离线通过 + 9 个达梦用例需 `CLOUDL_DM_CONNECTION` 才跑）再改实现，让测试替你通知用户；
- 模板生成的文件 → 改动要能被第 4 步的比对脚本发现（保持文件路径稳定，别随意重命名）；
- 框架与模板**共同引用**的第三方包（如 `Serilog.AspNetCore`）→ 两边必须同步升级。

---

## 持久化：一个项目只允许一套 ORM

框架可以**同时提供**两套持久化实现（EF Core 与 SqlSugar）。它们在**框架层面互不干扰**：独立包、独立依赖链、独立 DI 注册，同进程共存没有问题。

但**在同一个项目里并存会出问题**，因此定下三条规矩：

| # | 规矩 | 原因 |
|---|---|---|
| 1 | **一个项目（一个解决方案）只允许一套 ORM 管理同一批表** | 审计字段填充、并发令牌推进、领域事件分发各有一套实现；两条写入路径会让数据"有时对有时不对"，极难排查 |
| 2 | **严禁在同一请求 / 同一事务里混用两套 ORM** | 两者各有独立连接与事务 → 一边提交、一边回滚 → **数据不一致** |
| 3 | **迁移只能由一方管理** | 两边都跑迁移会互相改坏对方的表 |

**ORM 的选择发生在创建项目时**（一个项目只装一套 ✓），而不是运行时。
模板支持 `dotnet new cloudl --orm ef`（默认，生成 `*.EntityFrameworkCore`）或 `--orm sqlsugar`
（生成 `*.SqlSugar`）；`--database postgresql|sqlserver|dm|mysql|sqlite|oracle`（默认 `postgresql`）选择数据库，
EF Core 版当前仅支持 `postgresql|sqlserver|dm`（MySQL/SQLite/Oracle 仅 SqlSugar 版支持）。一次只生成其中一套持久化项目。
已有项目切换 ORM 仍需手工迁移代码与表结构，不能靠重新生成覆盖。

**过渡期若必须分模块/分表并用**，需同时满足：不同表集、不同事务边界、**只有一套负责建表改表**。

> **落地要求（`CloudL.SqlSugar` 包必须满足）**：实现"**启动即失败**"守卫 —— 若同一应用同时注册了 EF 与 SqlSugar 两套持久化，
> 启动直接抛异常并说明"请二选一"。目的是把"数据不一致的隐形 bug"变成"立刻可见的配置错误"。

---

## 仓储契约的分层（IRepository 与 IEfCoreRepository）

| 契约 | 所在项目 | 内容 |
|---|---|---|
| **`IRepository<TEntity, TKey>`** | `CloudL.Domain` | **ORM 中立**的通用仓储：`GetByIdAsync` / `FindAsync` / `FindSingleAsync` / `FindSingleForUpdateAsync` / `ExistsAsync` / `AddAsync` / `AddRangeAsync` / `UpdateAsync` / `DeleteAsync` / `DeleteByIdAsync` / `CountAsync` / `GetPagedAsync` |
| **`IEfCoreRepository<TEntity, TKey>`** | `CloudL.EntityFrameworkCore` | 在通用契约之上**额外**提供 EF Core 专属的两个成员：`GetQueryable()`（`IQueryable<TEntity>`，无跟踪）与 `ToListAsync<TResult>(IQueryable<TResult>)` |

**为什么分层**：这两个成员依赖 **LINQ 提供程序**，除 EF Core 之外的实现（如 SqlSugar 的 `ISugarQueryable`）**无法实现 `IQueryable<T>`** —— 放在通用契约里会让"通用仓储"绑死 EF。

**继承关系**：`IEfCoreRepository<,>` **继承** `IRepository<,>`，因此业务接口继承它会**同时**获得两套能力：

```csharp
// 只需要中立能力（推荐：不依赖 ORM 专属查询；换 ORM 仍须核对写语义）
public interface IUserRepository : IRepository<User, Guid> { }

// 需要 IQueryable 逃生口（EF 项目）
public interface IUserRepository : IEfCoreRepository<User, Guid> { }
```

**边界提醒**：`IRepository` 统一的是能力名，不保证两种实现的所有写语义一致。尤其是写操作的执行时机、
是否依赖变更跟踪、`SaveChangesAsync` 是否有待提交内容，以及删除/查询的细节（见下一节）。迁移 ORM 时
不能只换包，必须按差异表核对事务与并发写法；“同一个接口”不等于“同一个运行时行为”。

**多 DbContext（仅 EF Core）**：同一应用可多次调用 `AddCloudLEntityFrameworkCore<TContext>`，但首个注册的
Context 是**主 Context**（默认 `FrameworkDbContext` 别名、`IRepository<,>`、`IUnitOfWork` 都绑定它，保持旧项目行为）。
后续 Context 用绑定其类型的 `IContextRepository<TContext,TEntity,TKey>` 与 `IContextUnitOfWork<TContext>` 访问，
各自拥有独立事务边界；同一 `TContext` 重复注册仍抛异常。SqlSugar 包仍只支持单 Context。
`AddCloudLEntityFrameworkCore<TContext>` 提供 `Action<IServiceProvider, DbContextOptionsBuilder>` 重载，可从容器解析
动态连接串/租户路由等依赖；原有 `Action<DbContextOptionsBuilder>` 重载保持不变。

**升级提示（重要）**：`GetQueryable()` 与 `ToListAsync(IQueryable<>)` 已从 `IRepository` **移到** `IEfCoreRepository`。
若你的仓储接口继承了 `IRepository` **且**应用层调用过这两个方法，升级后会**编译报错**（不会静默失效）——
把业务接口的基接口换成 `IEfCoreRepository` 即可，**应用层代码无需改动**。

---

## SqlSugar 持久化（CloudL.SqlSugar）

```csharp
services.AddCloudLSqlSugar(options =>
{
    options.ConnectionString = configuration.GetRequiredConnectionString();
    options.DbType = "Dm";            // Dm(达梦) / PostgreSQL / SqlServer / MySql / Sqlite / Oracle
    options.EnableInitTables = false; // 仅开发期可开；生产用版本化 SQL 脚本
});
```

注册后可用 `IRepository<,>` / `IUnitOfWork`（与 EF 版**同一份契约**）以及 `ISqlSugarClient`。

### 配置绑定与 ConnectionConfig 钩子

`AddCloudLSqlSugar` 除代码配置外提供两个增量入口：

- `AddCloudLSqlSugar(configuration, ...)` 从配置节（默认 `SqlSugar`，可指定节名）绑定 `SqlSugarOptions`；
  配置节未提供 `ConnectionString` 时回退到 `ConnectionStrings:Default`。绑定后可继续执行
  `Action<SqlSugarOptions>` 回调（用于补充无法直接绑定的 `InitTablesEntityTypes` 或覆盖绑定值）。
- `AddCloudLSqlSugar(..., Action<ConnectionConfig> configureConnection)` 在框架设置连接、列约定和 Guid 选项之后调用，
  可追加 `ConnectionConfig` 字段（`MoreSettings`、AOP 事件、外部服务等）。请修改已有对象/属性，不要整体替换
  `ConfigureExternalServices`（会丢失框架的 `EntityService` 列约定）。
- 这两个入口都是新增重载，原有 `AddCloudLSqlSugar(Action<SqlSugarOptions>)` 行为不变。

### 与 EF 版的固有差异（务必先读）

| # | 差异 | 影响 |
|---|---|---|
| 1 | **没有变更跟踪**：`AddAsync`/`UpdateAsync`/`DeleteAsync` **立即下发 SQL** | 不要依赖「不调用 `SaveChangesAsync` 就不会落库」；`SaveChangesAsync` 固定返回 0 |
| 2 | **主键不会自动生成**（EF 侧配置为 `ValueGeneratedNever()`，键由实体构造函数生成，不是数据库生成） | 仓储插入前补齐：`Guid` 主键由框架补；其它类型**必须**在建实体时传入，否则抛明确错误 |
| 3 | **回滚只能靠事务** | 需要同生共死的写操作必须放进 `ExecuteInTransactionAsync` |
| 4 | **`FindSingleAsync` 用 `Single` 语义**（多条匹配抛异常，与 EF 一致）；`DeleteByIdAsync` **按主键直删、不收集领域事件** | 删除若依赖领域事件，请用 `DeleteAsync(entity)` |
| 5 | **必填性不可移植**：SqlSugar 看不到 EF 的 `IsRequired()`，列按 CLR 类型判可空 | 需要 NOT NULL 的列请在 SqlSugar 侧显式配置 |
| 6 | **软删除 / 全局查询过滤器无等价物**：`HasQueryFilter` 是 EF 专属 | 换 ORM 时过滤条件会**静默失效**（被删数据可能重新查出），需另找做法 |
| 7 | **命名空间撞名**：本包命名空间是 `CloudL.SqlSugar`，与库的 `SqlSugar` 同名 | 同文件里引用库类型请写 `global::SqlSugar.XXX` |
| 8 | **默认 `DbType` 是 `Dm`（达梦）** | 连别的库务必显式设置 `DbType`，否则会去连达梦 |

### 约定与对齐

- 分页与 EF 一致：`pageIndex` **1 基**、总数在排序前统计、**两个方向都追加主键次级排序**（否则并列值翻页会重复或漏行）。
- 列约定与 EF 同源：时间列**不带时区**（按 `DbType` 映射，达梦为 `TIMESTAMP`）；字符串未显式配置时用 `AppConstants.DefaultStringMaxLength`（**同一个常量**）。
- `UpdateAsync` 通过 `IAuditable` 刷新 `UpdatedAt`（覆盖泛型与非泛型两种可审计基类）；`CreatedAt` 由实体基类构造时写入。
- `[NotPersisted]`（`CloudL.Domain.Shared`）标记的成员**任何 ORM 都不持久化** —— 忽略规则只写一份。
- `Entity<TKey>.AssignId` **仅供持久化实现或测试**在键未生成时补齐，**业务代码不要调用**。
- 一个项目**只允许一套 ORM**：同时注册 EF 与 SqlSugar 会在**启动时失败**。
- ✅ **领域事件已支持**：仓储在写操作成功后把实体事件交给工作单元 → 事务内延迟、**提交后分发**、**回滚丢弃**（不会出现幽灵事件）；实体上的事件立即清空，避免重复分发。
- ✅ **乐观锁默认启用**：`UpdateAsync(entity)` 以实体当前携带的 `RowVersion` 作为期望令牌做条件更新，受影响行数为 0 时抛 `ConcurrencyConflictException`；
  `UpdateAsync(entity, expectedRowVersion)` 用于期望令牌来自请求参数、快照等独立来源的场景。若传入实体的令牌不是数据库中的原始值，
  会得到并发冲突而不是静默覆盖。
- 📌 **规律**：EF 靠配置声明的元数据（忽略成员如 `DomainEvents`、主键 `Id`），SqlSugar 侧都在 `SqlSugarModule` 的 `EntityService` 里**显式声明过一次** —— 框架基类新增非持久化成员时，**两边都要处理**。
- 迁移方式（方案 C）：开发期可用 `EnableInitTables`（需同时设置 `InitTablesEntityTypes`，留空会**启动即失败**）；生产用**版本化 SQL 脚本 + 迁移记录表**，执行器是 `SqlSugarMigrationRunner`（**已实现但未注册进 DI**，请自行 `new SqlSugarMigrationRunner(client)` 并调用 `MigrateAsync(脚本目录)`）。

### Guid 存储模式（可选二进制 UUID）

`SqlSugarOptions.GuidStorage` 按列角色分别控制，**默认全部 `Char36`：不配置时与旧版本行为一致**；存储方式变化不影响实体 / DTO / 接口中的 `Guid` 类型。

```csharp
services.AddCloudLSqlSugar(options =>
{
    options.ConnectionString = ...;
    options.DbType = "Dm";
    options.IsAutoToUpper = false;
    options.GuidStorage.Identifiers = SqlSugarGuidStorageMode.Binary16; // 主键 + 其它业务 Guid/外键
    // options.GuidStorage.Audit = SqlSugarGuidStorageMode.Binary16;      // CreatedBy / UpdatedBy
    // options.GuidStorage.RowVersion = SqlSugarGuidStorageMode.Binary16; // RowVersion
    // options.GuidStorage.ConvertRawSqlGuidParameters = true;            // 仅旧 raw SQL 兼容需要
});
```

| 角色 | 覆盖范围 | 默认 | 达梦 `Binary16` |
|---|---|---|---|
| `Identifiers` | `Entity<Guid>.Id`，以及其它未归类的 Guid / Guid?（外键、引用 ID、DTO / 种子行 ID） | `Char36` | `RAW(16)` + `GuidBinaryConverter` |
| `Audit` | 属性名或列名为 `CreatedBy` / `UpdatedBy`（含 `created_by` / `updated_by`） | `Char36` | `RAW(16)` + `GuidBinaryConverter` |
| `RowVersion` | 属性名或列名为 `RowVersion`（含 `row_version`） | `Char36` | `RAW(16)` + `GuidBinaryConverter` |

- **字节序**：固定 RFC 4122 大端（`Guid.ToByteArray(bigEndian: true)` / `new Guid(bytes, bigEndian: true)`），与达梦 `RAWTOHEX("id")` 的 32 位十六进制一一对应。不要用默认 `new Guid(bytes)` 读取：那是混合小端布局，会得到另一个 UUID。
- **列映射与显式类型**：二进制 Guid 列由 `EntityService` 设置 `RAW(16)`、`Length = 0` 和 `SqlParameterDbType = typeof(GuidBinaryConverter)`。对应角色启用 `Binary16` 时，显式 `[SugarColumn(ColumnDataType = "...")]` 优先——声明 `CHAR(36)` 等非二进制类型即该列 opt-out（不挂转换器）；声明为 `RAW(16)` / `BINARY(16)` / `VARBINARY(16)` 时沿用作者类型并挂转换器；其它二进制长度（如 `RAW(32)`、`BINARY(20)`）或 `BLOB` 会在模型映射时抛错，避免写入 16 字节而列宽不符。角色保持 `Char36` 时不会自动启用二进制转换器，也不校验作者显式类型。主键与外键必须使用同一模式；同一角色内混用列类型不受支持（显式 opt-out 的个别列除外）。
- **Provider 支持与启动校验**：达梦 `RAW(16)` 已通过真库验证；PostgreSQL / SQL Server 的 Guid 列本来就是原生 `uuid` / `uniqueidentifier`，`Binary16` 等价于 `Char36` 且**不安装转换器**。MySQL 的 `binary(16)` 尚未完成真库集成验证，当前版本开启 Binary16 会在启动时明确失败；SQLite / Oracle 等也不支持 Binary16。校验发生在创建 `SqlSugarScope` 之前。
- **不迁移数据库**：框架只负责 ORM 映射与 SQL 兼容，不会把已有 `CHAR(36)` 表自动改成 `RAW(16)`，也不搬迁数据。业务必须先备份，再通过迁移脚本 / 重建完成 DDL 与数据转换，然后才能切换配置；不能只改配置运行旧表。默认 `Char36` 项目升级包后无需数据库迁移。
- **仓储键路径**：`GetByIdAsync` / `DeleteByIdAsync` 已从 `InSingleAsync` / `.In(id)` 改为按 `Id` 的表达式查询 / 删除，**默认 `Char36` 的 `DeleteAsync` 仍保留 `Deleteable(entity)`**，以继续触发 SqlSugar 实体级 `DataExecuting` / `DataChangesExecuted` 回调；仅达梦二进制标识列模式的 `DeleteAsync` 改用主键表达式，避免内联带连字符 UUID 字面量（此时这两个实体级删除回调不会触发，领域事件仍正常收集）。`DeleteAsync` 两种路径都仍收集领域事件。非 Guid 主键（int / string）的 Get / Delete 均有回归测试。
- **可空 Guid 比较**：SqlSugar 对带转换器的 `x.NullableFk == null` 会生成 `col = @__guid_N` + NULL 参数（三值逻辑下永不匹配）。`NormalizeNullableGuidComparisons` 默认 `true`，仅在达梦启用二进制转换器时安装：只在 WHERE 条件范围内把空 `@__guid_N` 的 `=` / `<>` / `!=` 改写为 `IS NULL` / `IS NOT NULL`。扫描器忽略字符串、带引号标识符与注释中的 `WHERE`，范围覆盖包装查询（如 `ExistsAsync` 的分页子查询）、CTE 和子查询中的 WHERE，在匹配右括号或同层 `GROUP BY` / `ORDER BY` / `HAVING` / `UNION` / `LIMIT` 等子句处结束；SET 赋值、VALUES、ON 等其它位置不受影响。
- **旧 raw SQL 参数兼容**：`ConvertRawSqlGuidParameters` 默认 `false`。开启后通过 `OnExecutingChangeSql` 把 Guid 参数转成 16 字节并设置 `DbType = Binary` / `Size = 16`；**仅支持达梦且 `Identifiers = Binary16`**，其它 provider 或 Dm + `Identifiers = Char36` 配置会启动失败。仍为文本的 `Audit` / `RowVersion` 参数按名称跳过（如 `@CreatedBy`、`@ExpectedRowVersion`、`@RowVersion0`）；模型映射时登记的所有文本 Guid 列（含显式 opt-out 列）也按属性名 / 列名跳过（参数名可带 SqlSugar 的数字后缀，如 `LegacyId0`；登记发生在模型首次映射时，若首条 raw SQL 早于模型映射访问文本 opt-out 列，请显式传二进制参数）。参数名若与属性 / 列名完全无关（例如把文本 `created_by` 参数命名为 `@ActorId`），仍可能被误转，因此新代码应优先用仓储 / 表达式或显式传 `GuidBinaryConverter.ToBytes(guid)`。参数匹配也作用于 ORM 自动生成的 Guid 参数；达梦测试覆盖了 raw SQL 更新、DTO / 实体映射、显式 opt-out 列和 ORM 更新在开启该开关时的组合。
- **直接使用 SqlSugar 的边界**：`.InSingleAsync(guid)`、`.In(guid)`、绕过仓储的 `Deleteable(entity)` 可能生成带连字符 UUID 的内联字面量或未转换 Guid 参数，框架不提供全局字面量改写；请走 `IRepository` / 表达式查询。`SqlQueryAsync<Guid>` 直接读取二进制列不可用（标量结果不经过列转换器）：用 `SELECT RAWTOHEX("id") ...` 后 `Guid.Parse`，或用 `byte[]` + `GuidBinaryConverter.FromBytes`；raw SQL 映射到实体 / DTO 时转换器生效。
- **AOP 组合**：达梦二进制模式需要 SQL 兼容重写时（默认 `NormalizeNullableGuidComparisons = true` 即会启用），
  框架会把 `ConnectionConfig.AopEvents.OnExecutingChangeSql` 包装为：先执行 Guid 兼容改写，再调用业务通过
  `ConnectionConfig` 钩子设置的 `OnExecutingChangeSql` 回调。业务只需在该钩子中正常赋值，无需保存或手动组合框架回调；
  其它 `AopEvents` 字段不受影响。不要整体替换 `ConfigureExternalServices.EntityService`。
- **测试覆盖**：`DmBinaryGuidTests`（5 个真库用例：列约定与显式类型、仓储 CRUD / 可空比较 / 乐观锁 / 删除、raw SQL 参数与 DTO 映射、全部角色二进制、标识列文本 + 审计 / RowVersion 二进制）与 `SqlSugarGuidStorageTests`（40 个离线用例：默认值、转换器、启动校验、列角色与兼容重写）。另补默认路径 Data AOP 与仓储键回归（`SqlSugarRepositoryKeyTests`、`SqlSugarDomainEventTests`）。

---

## 达梦（DM）：EF Core 提供程序（CloudL.EntityFrameworkCore.Dm）

```csharp
services.AddCloudLEntityFrameworkCore<AppDbContext>(options =>
    options.UseCloudLDm(configuration.GetRequiredConnectionString()));
```

- 时间列：达梦侧显式使用**不带时区**的 `TIMESTAMP`（与 Npgsql 分支同一意图，见数据库约定）。

### ⚠️ 依赖版本错位（务必先读）

- 达梦官方 EF Core 提供程序最新为 `DM.Microsoft.EntityFrameworkCore 9.0.0.x`（面向 **EF Core 9**），
  而框架本体使用 **EF Core 10.0.12**。该组合**能还原、能编译**（已验证），但 provider 与 EF 强绑定，
  **尚未在真实达梦实例上验证** —— 请先在测试库确认，再上生产。
- 官方发布 EF Core 10 版后，**应立即升级本包依赖**（本包只用 `UseDm`，升级通常只需改版本号）。
- `DM.DmProvider` 被**直接引用**并钉在 `8.3.1.36935`：官方 EF 包声明依赖 `8.3.1.33719`，而该版本不在 nuget.org 上（不直接引用会报 NU1603）。

### 上线前的三步验证

1. `dotnet ef migrations add Init`；
2. 真连达梦执行迁移；
3. 增删改查各一次 + 一次分页。

若出现 `MissingMethodException` 之类的**运行期**错误，说明 EF9↔10 不兼容 → 等官方 EF Core 10 版，
或改用**已经打通并验证**的 `CloudL.SqlSugar`（见上一节）。

---

## 安全：口令与密钥哈希

| 场景 | 用什么 | 说明 |
|---|---|---|
| **用户登录口令** | 框架默认 **PBKDF2**（`IPasswordHasher` 默认实现） | 有工作因子、定长比较、迭代次数上限；**新口令一律用它** |
| **存量哈希兼容** | `CloudL.Domain.Shared.Security.Sha256SaltedHash` | 单次 SHA-256 + 16 字节随机盐，格式 `sha256$<Base64盐>$<Base64哈希>`；**不带工作因子** |
| **机构密钥等** | 同上（可用） | 适用于"库泄露后可接受离线穷举"的场景 |

**存量迁移姿势**：口令校验通过后，用 `IPasswordHasher.NeedsRehash` 判断并**以 PBKDF2 重写** ——
即"存量兼容 + 登录时自动升级"。

⚠️ **拼接顺序与格式不可更改**：`Sha256SaltedHash` 是"**盐在前、明文在后**"（`SHA256(盐 ‖ UTF8(明文))`）。
改顺序或改格式会让**所有存量哈希失效** —— 单元测试里有钉子用例固定这一点（用测试中独立构造的格式串校验）。

---

## SqlSugar × 达梦：实测踩坑（真库验证得出，务必先读）

| 现象 | 原因 | 做法 |
|---|---|---|
| ORM 报「无效的表或视图名」，原生 SQL 却读得到 | 达梦 `CASE_SENSITIVE=1` 且库表为小写，SqlSugar 默认把标识符转大写 | `SqlSugarOptions.IsAutoToUpper = false` |
| 汉字超长报错（85 个汉字就满） | 达梦 `VARCHAR(n)` 按**字节**计 | 框架已改用 `NVARCHAR2(256)`（按字符计，与 EF `IsUnicode(true)` 一致） |
| 建表报「语法分析出错」/ 历史表都建不出来 | SqlSugar 把 `Length` **再拼一次** → `NVARCHAR2(256)(200)` | 框架写完整类型串时把 `Length` 归零 |
| **第二次** `InitTables` 必崩（改可空报「无效的表约束」） | 主键列在数据字典里恒为 NOT NULL，模型侧若可空会生成 `modify ... null` | 主键列强制 `IsNullable = false` |
| 表结构与实体对不齐、反复 ALTER | SqlSugar 默认 `varchar(36)` 与 EF 建出的 Guid 列类型不一致 | 按 provider 对齐：达梦 `CHAR(36)` / PostgreSQL `uuid` / SqlServer `uniqueidentifier` / MySql `char(36)` |
| 作者写了 `[SugarColumn(ColumnDataType="NVARCHAR2(256)", Length=200)]` 仍报语法错 | 归零 `Length` 的规则此前只覆盖「框架自己写的类型串」，作者显式写的类型串漏网 | 规则改为按**类型串是否自带括号**统一判断（作者写法与框架写法一视同仁），迁移历史表实体也走这条规则 |
| 版本号（脚本文件名）被截断成 256 | 历史表 `VERSION` 未声明 `Length`，只能吃默认的 `AppConstants.DefaultStringMaxLength` | `SchemaHistoryRow.Version` 显式 `Length = 512`（约定会把它拼进类型串，再把 `column.Length` 归零） |
| 二进制 UUID 写入后数据损坏 / 查不到 | DmProvider 把 `Guid` 参数当字符串绑定到 `RAW(16)`，会把 36 位文本前 16 字节写入二进制列 | `GuidStorage.Identifiers = Binary16`，由 `GuidBinaryConverter` 统一大端 16 字节写入；不要绕过转换器直接绑 Guid |
| `x.NullableFk == null` 永远查不到行 | SqlSugar 对转换器列生成 `= @__guid_N` + NULL 参数 | 保持 `NormalizeNullableGuidComparisons = true`（默认）；手写 SQL 则直接写 `IS NULL` |
| 二进制主键的 `GetByIdAsync` / `DeleteAsync` 匹配不到 | 旧实现走 `InSingle` / `Deleteable(entity)`，会生成内联带连字符 UUID 字面量 | 框架已改为按主键表达式；直接调用 SqlSugar 的 `InSingle` / `Deleteable(entity)` 仍不受支持，请走仓储 |
| 默认 `Char36` 下 `DeleteAsync` 的实体级 Data AOP 不再触发 | 表达式删除不带实体对象，`Deleteable(entity)` 的 `DataExecuting` / `DataChangesExecuted` 不会执行 | 默认路径保留 `Deleteable(entity)`；只有达梦二进制标识列模式改用表达式删除，此时这两个回调不触发（领域事件仍收集） |
| Guid 列显式 `RAW(32)` / `BINARY(20)` / `BLOB` 在 Binary16 下模型映射报错 | 转换器固定写 16 字节，不允许列宽不一致 | 显式二进制类型只支持 `RAW(16)` / `BINARY(16)` / `VARBINARY(16)`；改用文本类型则 opt-out |
| `SqlQueryAsync<Guid>` 读二进制列失败 | 标量查询不经过列转换器，返回的是 16 字节 | `SELECT RAWTOHEX("id")` 后 `Guid.Parse`，或 `byte[]` + `GuidBinaryConverter.FromBytes` |
| 用 `new Guid(bytes)` 读出的值与写入不同 | .NET 默认混合小端布局 | 框架统一 `bigEndian: true`；手写转换也必须一致 |
| MySQL 开启 Binary16 启动失败 | MySQL `binary(16)` 尚未完成真库集成验证 | 保持 `Char36`；等后续版本实测开放 |

**验证覆盖（如实标注）**：达梦的**专有**行为（`NVARCHAR2(n)` 按字符计、默认 `CHAR(36)` 主键列、可选 `RAW(16)` 二进制 Guid 列、
`CASE_SENSITIVE` 下的标识符大小写、主键列恒 `NOT NULL`、迁移历史表能否在真库上建出来、二进制主键的可空比较 / raw SQL 参数 / 乐观锁）
**只有连上真库才能验证**。这些用例（`DmDatabaseTests` 4 个、`DmBinaryGuidTests` 5 个）
**只在配置了环境变量 `CLOUDL_DM_CONNECTION` 时才会被验证**；未配置时它们在测试汇总里显示为 **Skipped**（不是静默通过），
因此 **CI 上没有达梦实例 —— CI 的绿不代表达梦专有路径被验证过**。离线（SQLite）只能覆盖与 provider 无关的
列约定（主键 / 可空性 / `[NotPersisted]` 忽略 / `Length` 归零后建表 SQL 不出现 `)(`），以及 `SqlSugarGuidStorageTests`（40 个）
的转换器、启动校验、列角色识别与 SQL 重写。**MySQL 的 `binary(16)` 尚未做真库验证**，因此当前版本直接拒绝开启 Binary16。
