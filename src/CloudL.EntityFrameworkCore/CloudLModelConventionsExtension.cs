using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CloudL.EntityFrameworkCore;

/// <summary>
/// 数据库提供程序自带模型约定的载体：提供程序在 <c>UseCloudL*</c> 中注册列类型等约定，
/// <see cref="FrameworkDbContext.ConfigureConventions"/> 只调用它，不再认识具体数据库名字。
/// </summary>
public sealed class CloudLModelConventionsExtension : IDbContextOptionsExtension
{
    private readonly Action<ModelConfigurationBuilder> _configureConventions;
    private ExtensionInfo? _info;

    /// <summary>创建提供程序模型约定扩展。</summary>
    /// <param name="providerName">提供程序短名，用于服务提供程序缓存区分与调试信息。</param>
    /// <param name="configureConventions">向 EF 模型配置构建器应用该提供程序的约定。</param>
    public CloudLModelConventionsExtension(
        string providerName,
        Action<ModelConfigurationBuilder> configureConventions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(configureConventions);

        ProviderName = providerName;
        _configureConventions = configureConventions;
    }

    /// <summary>提供程序短名（例如 <c>PostgreSql</c>）。</summary>
    public string ProviderName { get; }

    /// <inheritdoc />
    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    /// <summary>应用该提供程序的模型约定。</summary>
    public void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        _configureConventions(configurationBuilder);

    /// <inheritdoc />
    public void ApplyServices(IServiceCollection services)
    {
    }

    /// <inheritdoc />
    public void ApplyDefaults(IDbContextOptions options)
    {
    }

    /// <inheritdoc />
    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(CloudLModelConventionsExtension extension)
            : base(extension)
        {
        }

        private new CloudLModelConventionsExtension Extension =>
            (CloudLModelConventionsExtension)base.Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => $"CloudLModelConventions({Extension.ProviderName}) ";

        public override int GetServiceProviderHashCode() =>
            StringComparer.Ordinal.GetHashCode(Extension.ProviderName);

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo otherInfo
            && StringComparer.Ordinal.Equals(otherInfo.Extension.ProviderName, Extension.ProviderName);

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) =>
            debugInfo["CloudL:ModelConventions"] = Extension.ProviderName;
    }
}
