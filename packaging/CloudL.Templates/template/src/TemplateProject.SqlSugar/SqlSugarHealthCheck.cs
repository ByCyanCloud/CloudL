using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TemplateProject.SqlSugar;

/// <summary>基于 SqlSugar 连接检测的数据库健康检查。</summary>
public sealed class SqlSugarHealthCheck : IHealthCheck
{
    private readonly global::SqlSugar.ISqlSugarClient _client;

    public SqlSugarHealthCheck(global::SqlSugar.ISqlSugarClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var isHealthy = await Task.Run(() => _client.Ado.IsValidConnection(), cancellationToken)
                .ConfigureAwait(false);

            return isHealthy
                ? HealthCheckResult.Healthy("SqlSugar 数据库连接正常")
                : HealthCheckResult.Unhealthy("SqlSugar 数据库连接不可用");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("SqlSugar 数据库连接不可用", exception);
        }
    }
}
