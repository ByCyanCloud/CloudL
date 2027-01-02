# TemplateProject

基于 **CloudL 框架**（NuGet 包）的 DDD 九层 Web API 业务骨架，目标框架 .NET 10。

> 持久化 ORM 在生成时由 `--orm` 选择：`ef`（默认，Entity Framework Core）或 `sqlsugar`（SqlSugar）；
> 数据库由 `--database` 选择：`postgresql`（默认）/ `sqlserver` / `dm` 同时支持两套 ORM，
> `mysql` / `sqlite` / `oracle` 当前仅支持 SqlSugar 版。本骨架只包含其中一个持久化层项目。

> 本 README 由模板生成，请按项目实际情况修改。

## 快速开始

```powershell
dotnet restore
dotnet build

# ---- 仅 EF Core 版（--orm ef，默认）：创建初始迁移 ----
# 生成初始迁移（模板不预置迁移，迁移属于各业务项目）
dotnet ef migrations add InitialCreate --project src/TemplateProject.EntityFrameworkCore

# ---- 两种 ORM 都用：初始化数据库结构并写入角色种子数据 ----
# EF 版应用迁移；SqlSugar 版执行开发期 CodeFirst 初始化
dotnet run --project src/TemplateProject.DbMigrator

# 启动 API（开发环境含 Swagger）
dotnet run --project src/TemplateProject.Web
```

Swagger：`http://localhost:10003/swagger`　健康检查：`http://localhost:10003/health`

## 九层结构与职责

| 层 | 职责 | 框架能力来自 |
|---|---|---|
| `Domain.Shared` | 业务枚举、常量（如角色码） | `CloudL.Domain.Shared`（`AppConstants`/`ErrorCodes`/业务异常基类） |
| `Domain` | 实体、值对象、仓储接口、领域事件 | `CloudL.Domain`（`AuditableEntity`/`ValueObject`/`IRepository`/`IDomainEvent`） |
| `Application.Contracts` | DTO、服务接口 | `CloudL.Application.Contracts`（`PagedRequestDto`/`IPasswordHasher`/`ICurrentUser` 等契约） |
| `Application` | 用例编排、DTO 映射、领域事件处理器 | `CloudL.Application`（领域事件分发、`AddCloudLApplication` 容器级映射 `ICloudLMapper`） |
| `Infrastructure` | 业务侧基础设施（邮件、短信、第三方适配） | `CloudL.AspNetCore`（聚合入口）/ `CloudL.AspNetCore.HttpClients`（`IHttpClientService` 实现） |
| `EntityFrameworkCore`（`--orm ef`） | `AppDbContext`、实体配置、**迁移** | `CloudL.EntityFrameworkCore`（`FrameworkDbContext`/仓储/配置基类） |
| `SqlSugar`（`--orm sqlsugar`） | SqlSugar 客户端接入、业务仓储实现、健康检查 | `CloudL.SqlSugar`（`AddCloudLSqlSugar`/`SqlSugarRepository`/`SqlSugarUnitOfWork`） |
| `HttpApi` | 控制器 | `CloudL.AspNetCore`（聚合入口）/ `CloudL.AspNetCore.Web`（`BaseApiController`/统一响应/异常与验证） |
| `Web` | 启动与配置 | `CloudL.AspNetCore`（`AddCloudLAspNetCore`/JWT/CORS/Swagger） |
| `DbMigrator` | 数据库初始化/迁移与种子数据 | EF 版 `CloudL.EntityFrameworkCore`；SqlSugar 版 `CloudL.SqlSugar` |

### ⚠️ 重要约定：框架代码不在本仓库里

`Entity<TKey>`、`IRepository<,>`、`FrameworkDbContext`、`ExceptionHandlingMiddleware`、`ApiResponse`、
`JwtTokenService`、`Pbkdf2PasswordHasher` 等**全部来自 CloudL 的拆分 NuGet 包**，本仓库只放业务代码。
各层按需引用 `CloudL.Domain.Shared` / `CloudL.Domain` / `CloudL.Application.Contracts` / `CloudL.Application` /
`CloudL.EntityFrameworkCore` 或 `CloudL.SqlSugar` / `CloudL.AspNetCore` 等；`CloudL.Core` 只作为旧项目兼容元包保留。

- ❌ 不要把框架代码复制进本项目 —— 那会造成分叉，之后无法跟随框架升级。
- ✅ 需要改框架行为时，优先用框架提供的扩展点：Options 配置、覆写 `FrameworkDbContext` 的虚方法、
  替换 DI 注册（如自定义 `IRefreshTokenStore`）。
- ✅ 确实要改框架本身，请到框架仓库提 PR。

各层的「应该放什么 / 不应该放什么」详见 `src/TemplateProject.Infrastructure/README.md`。

## 框架升级

所有 CloudL 包锁步同版本，版本只在 `Directory.Packages.props` 的 `CloudLVersion` 里出现一次：

```powershell
# 升级到可用最新版本
dotnet package update

# 或指定版本（推荐直接改 Directory.Packages.props 的 CloudLVersion，所有 CloudL.* 一起变）
dotnet package update CloudL.Domain CloudL.Application CloudL.AspNetCore CloudL.EntityFrameworkCore

# 回滚：把 CloudLVersion 改回旧版本
```

升级前请先看框架 `CHANGELOG.md` 中的**「迁移影响」**。
EF Core 版（`--orm ef`）若声明需要新增 EF 迁移，执行：

```powershell
dotnet ef migrations has-pending-model-changes --project src/TemplateProject.EntityFrameworkCore
dotnet ef migrations add <Name> --project src/TemplateProject.EntityFrameworkCore
```

### 生成时指定框架版本

```powershell
dotnet new cloudl -n MyApp --frameworkVersion 1.2.0

# 需要 SqlSugar 版本时：
dotnet new cloudl -n MyApp --frameworkVersion 0.9.0 --orm sqlsugar

# 指定数据库提供程序（EF Core 支持 postgresql / sqlserver / dm）：
dotnet new cloudl -n MyApp --frameworkVersion 0.9.0 --orm ef --database sqlserver

# SqlSugar 额外支持 mysql / sqlite / oracle：
dotnet new cloudl -n MyApp --frameworkVersion 0.9.0 --orm sqlsugar --database mysql
```

模板默认使用浮动版本（`0.9.*`，即 0.9 线），便于本地开发始终取到最新构建；
`Directory.Packages.props` 中已开启 `CentralPackageFloatingVersionsEnabled` 以允许此写法。
**正式项目建议把 `CloudLVersion` 固定为具体版本**，让构建可复现。

### 本地联调（框架包尚未发布到 nuget.org 时）

先把框架仓库的本地源注册到本机（只需一次）：

```powershell
dotnet nuget add source <框架仓库路径>/local-feed -n cloudl-local
```

之后 `dotnet restore` 即可从本地源解析 `CloudL.*` 包。

## API 命名约定

请求体 / 响应体统一使用 snake_case；**query 参数用 camelCase**（**0.2.1 起 query 参数只支持 camelCase / PascalCase**，snake_case 支持已移除）：

| 位置 | 约定 | 示例 |
|---|---|---|
| JSON 请求体 / 响应体 | snake_case | `{"user_name":"alice","row_version":"..."}` |
| **Query 参数** | **camelCase**（MVC 大小写不敏感，PascalCase 亦可） | `?pageIndex=2&pageSize=20&sortBy=name&sortDirection=asc` |
| 验证错误键 | snake_case | `{"errors":{"page_index":["页码必须大于等于 1"]}}` |
| 业务字典的键 | **原样保留**（不做转换，避免 `USD` → `usd` 这类语义损坏） | `{"USD":"美元"}` |

实现：JSON 由 `CloudLJson` 统一配置；query 参数由 MVC 原生的、大小写不敏感的绑定完成。

## 必须修改的配置

上线前请务必处理 `src/TemplateProject.Web/appsettings.json`：

- `ConnectionStrings:Default` —— 数据库连接串；
- `SqlSugar:DbType`（仅 SqlSugar 版）—— SqlSugar 数据库类型枚举名（由生成时的 `--database` 设置，默认 `PostgreSQL`）；`SqlSugar:EnableInitTables` 仅开发期可设为 `true`，生产保持 `false`；
- `Jwt:SecretKey` —— **生产环境必须通过环境变量注入**（至少 32 字符），不要提交到仓库；
- `Cors:AllowedOrigins` —— 前端来源白名单；
- `Logging:RevealSensitiveDataInLogs` —— **⚠️ 生产环境建议显式改为 `false`**，否则日志会包含明文凭据
  （`[Auth]` 头、`[Body]` 请求体与 query 里的口令/令牌/密钥都会按原文落盘）。模板里显式写成 `true`，与框架默认值一致：
  框架的语义是 **`true` = 明文显示（默认）**、`false` = 脱敏；开关开启时应用启动会打印一条一次性警告。
  不想改文件时可用环境变量覆盖：`Logging__RevealSensitiveDataInLogs=false`。

配置缺失或非法时应用会在**启动阶段**直接报错（`ValidateOnStart`），不会拖到第一次请求才失败。

## 认证与授权

- 登录：`POST /api/auth/login`；刷新：`POST /api/auth/refresh-token`；登出：`POST /api/auth/logout`；改密：`POST /api/auth/change-password`。
- Refresh Token **一次性使用**（旋转），默认存储为进程内实现；多实例部署请替换 `IRefreshTokenStore`（例如 Redis）。
- 已配置 `FallbackPolicy`：**新增接口默认要求认证**，需要匿名访问时必须显式标注 `[AllowAnonymous]`。
- 角色策略 `AdminOrAbove` / `ManagerOrAbove` 已注册，可直接用于 `[Authorize(Policy = "AdminOrAbove")]`。

## 数据库迁移（EF Core 版，`--orm ef`）

```powershell
# 生成迁移（由 EF 项目内置的 DesignTimeDbContextFactory 提供连接串与提供程序）
dotnet ef migrations add <Name> --project src/TemplateProject.EntityFrameworkCore

# 查看待应用的迁移
dotnet ef migrations list --project src/TemplateProject.EntityFrameworkCore

# 应用迁移（或直接运行 DbMigrator）
dotnet run --project src/TemplateProject.DbMigrator
```

`TemplateProject.EntityFrameworkCore` 已引用 `Microsoft.EntityFrameworkCore.Design`（`PrivateAssets=all`），
其内置的 `DesignTimeDbContextFactory` 会从 Web 项目读取 `appsettings.json`，因此**不依赖当前工作目录**。

如需让 `dotnet ef` 通过 Web 主机的依赖注入来构造 `DbContext`，请给 Web 项目也加上
`Microsoft.EntityFrameworkCore.Design`，并追加 `--startup-project src/TemplateProject.Web`。

## 换数据库（EF Core 版：PostgreSQL / SQL Server / 达梦）

生成时用 `--database postgresql|sqlserver|dm` 选择（默认 PostgreSQL）；生成后也可按下表手动替换：

| 位置 | PostgreSQL（默认） | SQL Server | 达梦 |
|---|---|---|---|
| 1. 包引用 | `CloudL.EntityFrameworkCore.PostgreSql` | `CloudL.EntityFrameworkCore.SqlServer` | `CloudL.EntityFrameworkCore.Dm` |
| 2. 运行时装配 | `options.UseCloudLPostgreSql(connectionString)` | `options.UseCloudLSqlServer(connectionString)` | `options.UseCloudLDm(connectionString)` |
| 3. 设计时工厂 | 同上 | 同上 | 同上 |

- 包引用在 `src/<项目>.EntityFrameworkCore/<项目>.EntityFrameworkCore.csproj`；
- 装配位置：`ProjectEntityFrameworkCoreModule` 与 `Data/DesignTimeDbContextFactory`（各一行）；
- 连接串都是 `ConnectionStrings:Default`，各数据库共用。
- 不同数据库提供程序生成的迁移**不通用**：换库后请删掉 `Migrations` 目录并重新生成初始迁移。
- EF Core 版没有 MySQL / SQLite / Oracle 提供程序包；若使用 `--orm ef --database mysql|sqlite|oracle`，编译时会给出明确错误。

## 数据库初始化与迁移（SqlSugar）

- 开发期：运行 `dotnet run --project src/TemplateProject.DbMigrator`，它会调用 `CodeFirst.InitTables(...)` 并补充角色种子数据；
  也可以将 `SqlSugar:EnableInitTables` 设为 `true`，让 Web/DbMigrator 启动时按 `InitTablesEntityTypes` 自动建表（仅限开发期）。
- 生产：请使用**版本化 SQL 脚本 + 迁移记录表**，通过 `SqlSugarMigrationRunner` 执行；不要依赖 CodeFirst 自动改表。
- `TemplateProject.SqlSugar/Repositories/UserRepository.cs` 显式维护 `UserRole` 关联表（SqlSugar 不追踪导航属性）。

## 换数据库（SqlSugar）

- 生成时用 `--database postgresql|sqlserver|dm|mysql|sqlite|oracle` 选择（默认 `postgresql`），模板会设置 `SqlSugar:DbType` 与开发环境连接串示例；
  生成后也可修改 `src/TemplateProject.Web/appsettings.json` 中的 `SqlSugar:DbType`
  （`PostgreSQL` / `SqlServer` / `MySql` / `Dm` / `Sqlite` / `Oracle` 等）
  与 `ConnectionStrings:Default`。
- `SqlSugar:IsAutoToUpper` 控制标识符是否转大写，请按目标实例与建表时的大小写设置（例如达梦 `CASE_SENSITIVE=1` 且库表为小写时应设为 `false`）。
- 不同数据库的迁移脚本不通用，换库后请重新准备对应数据库的版本化 SQL 脚本。
