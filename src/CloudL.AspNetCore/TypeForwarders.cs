using System.Runtime.CompilerServices;

// 从 CloudL.AspNetCore 抽离的实现类型仍保持原命名空间，通过类型转发兼容已编译的消费方。
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Configuration.HttpClientEntryOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.HttpClientService))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Configuration.SensitiveDataLoggingOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Logging.ISensitiveDataLogPolicy))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Logging.SensitiveDataLogPolicy))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Logging.SensitiveDataRedactor))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Configuration.JwtOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Configuration.LoginProtectionOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Configuration.PasswordHasherOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.CurrentUser))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.InMemoryLoginAttemptGuard))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.InMemoryRefreshTokenStore))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.JwtTokenService))]
[assembly: TypeForwardedTo(typeof(CloudL.AspNetCore.Infrastructure.Services.Pbkdf2PasswordHasher))]
