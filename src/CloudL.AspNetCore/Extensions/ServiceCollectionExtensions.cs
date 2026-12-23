using CloudL.AspNetCore.Startup;
using CloudL.AspNetCore.HttpApi.Swagger;
using CloudL.Domain.Shared.Time;
using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.HttpApi.Extensions;
using CloudL.AspNetCore.HttpApi.Exceptions;
using CloudL.AspNetCore.HttpApi.Filters;
using CloudL.AspNetCore.Infrastructure.Services;
using CloudL.AspNetCore.Json;
using CloudL.AspNetCore.Logging;
using CloudL.Application.Contracts.IServices;
using CloudL.Domain.Shared.Constants;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CloudL.AspNetCore.Extensions;

/// <summary>
/// CloudL.AspNetCore 的依赖注入入口。
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// 注册 ASP.NET Core 集成：配置校验、当前用户、密码哈希、Refresh Token、JWT 认证、CORS 与 HTTP 客户端。
    /// 全量总装入口；只需要其中一部分能力时，请单独调用对应的按需入口。
    /// </summary>
    /// <remarks>
    /// 配置项缺失或非法会在<strong>应用启动阶段</strong>直接抛出异常（ValidateOnStart），
    /// 而不是等到第一次请求才以 500 的形式暴露。
    /// </remarks>
    public static IServiceCollection AddCloudLAspNetCore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddCloudLTime(configuration);
        services.AddCloudLSensitiveDataLogging(configuration);
        services.AddCloudLExceptionHandling();

        services.AddCloudLJwtAuthentication(configuration);
        services.AddCloudLAccountSecurity(configuration);
        services.AddCloudLHttpClients(configuration);
        services.AddCloudLCors(configuration);
        services.AddCloudLRateLimiting(configuration);

        // 启动信息：等服务真正开始监听后输出运行环境与监听地址（零配置，业务项目无需改动）
        services.AddHostedService<StartupInfoLogger>();

        return services;
    }

    /// <summary>
    /// 只注册日志敏感信息策略（<c>Logging:RevealSensitiveDataInLogs</c> 与
    /// <see cref="ISensitiveDataLogPolicy"/>），供单独使用验证过滤器、异常中间件等场景按需组合。
    /// </summary>
    public static IServiceCollection AddCloudLSensitiveDataLogging(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // 日志敏感信息开关：Logging:RevealSensitiveDataInLogs，默认 true（明文）。
        // 只用 IOptions（启动期定型）—— 装配阶段（如 UseCloudLRequestLogging）会解析一次并捕获这个单例。
        services.AddOptions<SensitiveDataLoggingOptions>()
            .Bind(configuration.GetSection(SensitiveDataLoggingOptions.SectionName));

        services.TryAddSingleton<ISensitiveDataLogPolicy, SensitiveDataLogPolicy>();

        return services;
    }

    /// <summary>
    /// 注册异常映射策略的默认实现（<see cref="IExceptionMapper"/> → <see cref="DefaultExceptionMapper"/>）。
    /// 在调用之后注册自定义 <see cref="IExceptionMapper"/> 即可覆盖；旧的手工构造中间件仍使用默认映射。
    /// </summary>
    public static IServiceCollection AddCloudLExceptionHandling(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IExceptionMapper, DefaultExceptionMapper>();

        return services;
    }

    /// <summary>
    /// 只注册并校验时间口径（<c>Time:Clock</c>），随后立即生效；不要求启用整套安全或 HTTP 服务。
    /// </summary>
    /// <remarks>
    /// 非法口径在<strong>服务注册阶段</strong>就失败（早于宿主启动与第一次写入实体）。
    /// 时钟以 <see cref="ICloudLClock"/> 注册到当前容器的 DI，不写进程级 <see cref="CloudLTime"/> 静态，
    /// 因此同进程多个宿主可以拥有不同口径。需要自定义时钟请在调用本方法<strong>之后</strong>覆盖注册。
    /// </remarks>
    public static IServiceCollection AddCloudLTime(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // 时间口径：本框架不存储时区，库里就是墙上钟时间。
        // Clock = Utc（默认）/ 固定偏移（如 +08:00，与服务器时区无关）/ Local（跟随服务器时区）。
        // ⚠️ 选 Local 时必须把运行环境时区钉死（容器 TZ=Asia/Shanghai），否则不同环境会写出不同的墙上钟。
        services.AddOptions<TimeOptions>()
            .Bind(configuration.GetSection(TimeOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var timeOptions = configuration.GetSection(TimeOptions.SectionName).Get<TimeOptions>() ?? new TimeOptions();
        var validationResults = new List<ValidationResult>();

        if (!Validator.TryValidateObject(
                timeOptions,
                new ValidationContext(timeOptions),
                validationResults,
                validateAllProperties: true))
        {
            var detail = string.Join(
                "；",
                validationResults
                    .Select(result => result.ErrorMessage)
                    .Where(message => !string.IsNullOrWhiteSpace(message)));

            throw new InvalidOperationException($"{TimeOptions.SectionName} 配置无效：{detail}");
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ICloudLClock>(serviceProvider =>
            new CloudLClock(timeOptions, serviceProvider.GetRequiredService<TimeProvider>()));

        return services;
    }

    /// <summary>
    /// 只注册账户安全默认实现（密码哈希、Refresh Token 存储、登录失败锁定），不启用 JWT 与 MVC。
    /// </summary>
    public static IServiceCollection AddCloudLAccountSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<PasswordHasherOptions>()
            .Bind(configuration.GetSection(PasswordHasherOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<LoginProtectionOptions>()
            .Bind(configuration.GetSection(LoginProtectionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // 登录锁定与 Refresh Token 存储依赖 TimeProvider；随账户安全模块一起注册，单独采用时也自洽。
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.TryAddSingleton<IRefreshTokenStore, InMemoryRefreshTokenStore>();
        services.TryAddSingleton<ILoginAttemptGuard, InMemoryLoginAttemptGuard>();

        return services;
    }

    /// <summary>
    /// 按需注册 JWT 认证及其配置绑定、当前用户与令牌签发服务；不包含 MVC、CORS 或限流。
    /// </summary>
    public static IServiceCollection AddCloudLJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.TryAddScoped<ICurrentUser, CurrentUser>();
        services.TryAddScoped<IJwtTokenService, JwtTokenService>();

        return services.AddCloudLJwtAuthentication();
    }

    /// <summary>
    /// 原子化注册统一 Web 交付约定：MVC、snake_case JSON、验证过滤器与敏感日志策略。
    /// 不注册 JWT、CORS、限流或账户安全实现，适合只需要统一响应/验证的 API 按需组合。
    /// </summary>
    /// <returns>可继续链式追加 <c>AddApplicationPart</c> 等 MVC 配置的构建器。</returns>
    public static IMvcBuilder AddCloudLControllers(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddCloudLSensitiveDataLogging(configuration);
        services.AddCloudLExceptionHandling();

        // 关闭默认的 ModelState 自动 400，统一由框架的 ValidationFilter 输出 ApiResponse。
        services.Configure<ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

        return services
            .AddControllers(options => options.Filters.Add<ValidationFilter>())
            .AddCloudLJsonOptions();
    }

    /// <summary>
    /// 让 MVC 管道使用框架统一的 JSON 约定（snake_case、忽略 null、不转义中文），
    /// 与中间件、JWT 事件写出的响应体保持一致。
    /// </summary>
    public static IMvcBuilder AddCloudLJsonOptions(this IMvcBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddJsonOptions(options =>
        {
            var source = CloudLJson.SerializerOptions;
            var target = options.JsonSerializerOptions;
            target.PropertyNamingPolicy = source.PropertyNamingPolicy;
            target.DefaultIgnoreCondition = source.DefaultIgnoreCondition;
            target.Encoder = source.Encoder;
            target.PropertyNameCaseInsensitive = true;
        });

        return builder;
    }

    /// <summary>
    /// 注册 JWT Bearer 认证，并让 401 / 403 也返回统一的 <see cref="ApiResponse"/>。
    /// <para>本重载<strong>不绑定配置与签发服务</strong>；完整按需注册请调用带
    /// <see cref="IConfiguration"/> 的重载。</para>
    /// </summary>
    public static IServiceCollection AddCloudLJwtAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptionsAccessor) =>
            {
                var jwt = jwtOptionsAccessor.Value;

                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SecretKey)),
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds)
                };

                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        // SignalR：允许通过 query string 传递 access_token
                        var accessToken = context.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(accessToken)
                            && context.Request.Path.StartsWithSegments("/signalr"))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },

                    OnChallenge = async context =>
                    {
                        // 阻止默认的 401 纯文本响应
                        context.HandleResponse();
                        await WriteAuthFailureAsync(
                            context.HttpContext,
                            StatusCodes.Status401Unauthorized,
                            ErrorCodes.Unauthorized,
                            ResolveChallengeMessage(context)).ConfigureAwait(false);
                    },

                    OnForbidden = async context =>
                    {
                        await WriteAuthFailureAsync(
                            context.HttpContext,
                            StatusCodes.Status403Forbidden,
                            ErrorCodes.Forbidden,
                            "权限不足，拒绝访问").ConfigureAwait(false);
                    }
                };
            });

        return services;
    }

    /// <summary>
    /// 注册 CORS 策略。白名单优先；<c>Cors:AllowAnyOrigin</c> 默认为 false，未配置白名单时不放行任何来源。
    /// </summary>
    public static IServiceCollection AddCloudLCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CorsOptions>()
            .Bind(configuration.GetSection(CorsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var cors = new CorsOptions();
        configuration.GetSection(CorsOptions.SectionName).Bind(cors);

        services.AddCors(options =>
        {
            options.AddPolicy(CorsOptions.DefaultPolicyName, policy =>
            {
                if (cors.AllowedOrigins.Length > 0)
                {
                    policy.WithOrigins(cors.AllowedOrigins);

                    if (cors.AllowCredentials)
                    {
                        policy.AllowCredentials();
                    }
                }
                else if (cors.AllowAnyOrigin)
                {
                    policy.AllowAnyOrigin();
                }
                else
                {
                    // 安全默认：未配置白名单且未显式放开时，拒绝所有跨域来源
                    policy.SetIsOriginAllowed(_ => false);
                }

                policy.AllowAnyMethod().AllowAnyHeader();

                if (cors.ExposedHeaders.Length > 0)
                {
                    policy.WithExposedHeaders(cors.ExposedHeaders);
                }
            });
        });

        return services;
    }

    /// <summary>
    /// 注册 Swagger / OpenAPI，并内置 Bearer 安全定义。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="title">文档标题。</param>
    /// <param name="xmlDocumentAssemblies">需要加载 XML 注释的程序集（控制器、DTO 所在程序集）。</param>
    public static IServiceCollection AddCloudLSwagger(
        this IServiceCollection services,
        string title = "CloudL API",
        params Assembly[] xmlDocumentAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddEndpointsApiExplorer();

        services.AddSwaggerGen(options =>
        {
            // query 参数在文档里显示为 camelCase（绑定本身大小写不敏感，这里只为与对外约定一致）
            options.OperationFilter<CamelCaseQueryParameterOperationFilter>();
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = title,
                Version = "v1",
                Description = "由 CloudL DDD 框架生成的 API 文档"
            });

            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "请输入 JWT（无需添加 Bearer 前缀）",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "Bearer"
            });

            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecuritySchemeReference("Bearer"),
                    new List<string>()
                }
            });

            // query 参数名保持原样，保证 Swagger 显示与实际可用的参数名一致
            // 0.2.1 起 query 参数只支持 camelCase/PascalCase：不再改写 Swagger 中的参数名，

            foreach (var assembly in (xmlDocumentAssemblies ?? []).Where(a => a is not null).Distinct())
            {
                IncludeXmlCommentsIfExists(options, assembly);
            }
        });

        return services;
    }

    /// <summary>
    /// 启用 Swagger 中间件与 UI（通常仅在开发环境调用）。
    /// </summary>
    public static WebApplication UseCloudLSwagger(
        this WebApplication app,
        string routePrefix = "swagger")
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "v1");
            options.RoutePrefix = routePrefix;
        });

        return app;
    }

    /// <summary>
    /// 只注册具名 HTTP 客户端及其配置绑定。
    /// </summary>
    public static IServiceCollection AddCloudLHttpClients(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions();
        services.AddHttpContextAccessor();
        services.TryAddScoped<IHttpClientService, HttpClientService>();

        var sections = configuration.GetSection(HttpClientEntryOptions.SectionName).GetChildren().ToList();

        if (sections.All(section =>
                !string.Equals(section.Key, IHttpClientService.DefaultClientName, StringComparison.Ordinal)))
        {
            // 配置中未定义 Default 客户端时补一个，保证默认调用（省略 clientName）可用
            services.AddHttpClient(IHttpClientService.DefaultClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        }

        foreach (var section in sections)
        {
            var clientName = section.Key;
            services.Configure<HttpClientEntryOptions>(clientName, section);

            services.AddHttpClient(clientName, (serviceProvider, client) =>
            {
                var entry = serviceProvider
                    .GetRequiredService<IOptionsMonitor<HttpClientEntryOptions>>()
                    .Get(clientName);

                if (!string.IsNullOrWhiteSpace(entry.BaseUrl)
                    && Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out var baseAddress))
                {
                    client.BaseAddress = baseAddress;
                }

                client.Timeout = TimeSpan.FromSeconds(entry.TimeoutSeconds);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        }

        return services;
    }

    private static async Task WriteAuthFailureAsync(
        HttpContext httpContext,
        int statusCode,
        int businessCode,
        string message)
    {
        var logger = httpContext.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("CloudL.JwtBearer");

        // JWT 事件回调不是 DI 激活的，因此从当前请求的容器里取策略（显式依赖，不读静态全局状态）。
        var sensitiveDataLogPolicy = httpContext.RequestServices
            .GetRequiredService<ISensitiveDataLogPolicy>();

        var authHeader = sensitiveDataLogPolicy.FormatAuthorizationHeader(
            httpContext.Request.Headers.Authorization.ToString());
        var queryString = sensitiveDataLogPolicy.FormatQueryString(
            httpContext.Request.QueryString.Value);

        logger.LogWarning(
            "认证/授权失败: {Message}\n{Method} {Path}{QueryString}\n[Auth]\n{AuthHeader}",
            message,
            httpContext.Request.Method,
            httpContext.Request.Path,
            queryString,
            authHeader);

        if (httpContext.Response.HasStarted)
            return;

        await ApiResponseWriter
            .WriteAsync(httpContext, statusCode, ApiResponse.Fail(businessCode, message))
            .ConfigureAwait(false);
    }

    private static string ResolveChallengeMessage(JwtBearerChallengeContext context)
    {
        if (context.AuthenticateFailure is SecurityTokenExpiredException expired)
        {
            return $"token 已过期（过期时间 {expired.Expires:yyyy-MM-dd HH:mm:ss} UTC）";
        }

        return string.IsNullOrEmpty(context.ErrorDescription)
            ? "未授权访问，请提供有效的认证凭据"
            : context.ErrorDescription;
    }

    private static void IncludeXmlCommentsIfExists(SwaggerGenOptions options, Assembly assembly)
    {
        var fileName = $"{assembly.GetName().Name}.xml";

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(Path.GetDirectoryName(assembly.Location) ?? AppContext.BaseDirectory, fileName)
        ];

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                options.IncludeXmlComments(candidate);
                return;
            }
        }
    }
}
