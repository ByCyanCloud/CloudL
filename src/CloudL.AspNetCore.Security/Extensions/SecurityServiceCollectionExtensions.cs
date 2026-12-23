using CloudL.Application.Contracts.IServices;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudL.AspNetCore.Security.Extensions;

/// <summary>
/// Security 拆分包的最小注册入口。当前包含账户安全实现；JWT Bearer 认证仍由
/// <c>CloudL.AspNetCore</c> 主包的兼容入口注册（它还需要依赖统一认证失败响应）。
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
}
