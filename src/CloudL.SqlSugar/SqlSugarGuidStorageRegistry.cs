using System.Runtime.CompilerServices;
using SqlSugar;

namespace CloudL.SqlSugar;

/// <summary>
/// 把启动时确定的 Guid 存储方案关联到 <see cref="ISqlSugarClient"/>。
/// </summary>
/// <remarks>
/// 仓储的公开构造签名保持不变：默认 <c>Char36</c> 仍走旧的实体删除路径（保留 SqlSugar 实体级
/// <c>DataExecuting</c> / <c>DataChangesExecuted</c> 回调）；只有达梦二进制标识列模式才切换为主键表达式删除。
/// </remarks>
internal static class SqlSugarGuidStorageRegistry
{
    private static readonly ConditionalWeakTable<ISqlSugarClient, Marker> Markers = new();

    public static void Register(ISqlSugarClient client, bool usesBinaryIdentifierKeys)
    {
        ArgumentNullException.ThrowIfNull(client);
        Markers.GetValue(client, _ => new Marker(usesBinaryIdentifierKeys));
    }

    public static bool UsesBinaryIdentifierKeys(ISqlSugarClient client) =>
        Markers.TryGetValue(client, out var marker) && marker.Value;

    private sealed class Marker
    {
        public Marker(bool value) => Value = value;

        public bool Value { get; }
    }
}
