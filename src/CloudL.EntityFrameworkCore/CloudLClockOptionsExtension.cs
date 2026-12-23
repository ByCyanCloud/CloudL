using CloudL.Domain.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CloudL.EntityFrameworkCore;

/// <summary>把当前宿主的 <see cref="ICloudLClock"/> 带到同一个 DbContext 实例的保存路径。</summary>
internal sealed class CloudLClockOptionsExtension : IDbContextOptionsExtension
{
    private ExtensionInfo? _info;

    public CloudLClockOptionsExtension(ICloudLClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        Clock = clock;
    }

    public ICloudLClock Clock { get; }

    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
    }

    public void ApplyDefaults(IDbContextOptions options)
    {
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo : DbContextOptionsExtensionInfo
    {
        public ExtensionInfo(CloudLClockOptionsExtension extension)
            : base(extension)
        {
        }

        private new CloudLClockOptionsExtension Extension =>
            (CloudLClockOptionsExtension)base.Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "CloudLClock ";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) =>
            debugInfo["CloudL:Clock"] = "injected";
    }
}

internal static class CloudLClockOptionsBuilderExtensions
{
    public static DbContextOptionsBuilder UseCloudLClock(
        this DbContextOptionsBuilder optionsBuilder,
        ICloudLClock clock)
    {
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(
            new CloudLClockOptionsExtension(clock));

        return optionsBuilder;
    }
}
