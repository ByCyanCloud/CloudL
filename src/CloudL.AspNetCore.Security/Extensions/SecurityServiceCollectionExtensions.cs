using System.Text;
using CloudL.Application.Contracts.IServices;
using CloudL.AspNetCore.HttpApi.Exceptions;
using CloudL.AspNetCore.HttpApi.Extensions;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.Infrastructure.Services;
using CloudL.AspNetCore.Logging;
using CloudL.Domain.Shared.Constants;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CloudL.AspNetCore.Security.Extensions;

/// <summary>
/// Security 拆分包的最小注册入口：账户安全默认实现与 JWT Bearer 认证注册。
/// 既有项目继续使用 <c>CloudL.AspNetCore.Extensions</c> 下的同名入口即可。
/// </summary>
public static class SecurityServiceCollectionExtensions
{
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
}
