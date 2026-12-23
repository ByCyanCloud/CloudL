using System.Reflection;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.HttpApi.Exceptions;
using CloudL.AspNetCore.HttpApi.Filters;
using CloudL.AspNetCore.HttpApi.Swagger;
using CloudL.AspNetCore.Json;
using CloudL.AspNetCore.Logging.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CloudL.AspNetCore.Web.Extensions;

/// <summary>
/// Web 拆分包的最小注册入口：MVC/JSON、统一异常、验证、CORS、限流与 Swagger。
/// 既有项目继续使用 <c>CloudL.AspNetCore.Extensions</c> 下的同名入口即可。
/// </summary>
public static class WebServiceCollectionExtensions
{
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
