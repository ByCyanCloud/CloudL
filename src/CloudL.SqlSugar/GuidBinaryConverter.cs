using System.Data;
using SqlSugar;
using DbType = System.Data.DbType;

namespace CloudL.SqlSugar;

/// <summary>
/// SqlSugar 的 16 字节 Guid 转换器：统一使用 RFC 4122 大端字节序，保证 C# 属性仍是 <see cref="Guid"/>。
/// </summary>
/// <remarks>
/// <para>达梦以 <c>RAW(16)</c> 声明列（数据字典中归一为 <c>VARBINARY(16)</c>），
/// 写入 <see cref="Guid.ToByteArray(bool)"/> 的 <c>bigEndian: true</c> 结果，读取时用
/// <c>new Guid(bytes, bigEndian: true)</c> 还原。不要使用 .NET 默认的小端布局，
/// 否则同一串 UUID 会得到不同的字节与值。</para>
/// <para>该类型由 <see cref="SqlSugarGuidStorageOptions"/> 自动挂到列上，业务代码通常不需要直接引用；
/// 在 raw SQL 标量查询等场景需要手动转换时，可用 <see cref="ToBytes"/> / <see cref="FromBytes"/>。</para>
/// </remarks>
public sealed class GuidBinaryConverter : ISugarDataConverter
{
    /// <summary>16 字节二进制 Guid 的固定字节数。</summary>
    public const int ByteLength = 16;

    internal const string ParameterPrefix = "@__guid_";

    /// <inheritdoc />
    public SugarParameter ParameterConverter<T>(object columnValue, int columnIndex)
    {
        var name = ParameterPrefix + columnIndex;

        if (columnValue is null or DBNull)
            return new SugarParameter(name, null) { DbType = DbType.Binary, Size = ByteLength };

        var bytes = columnValue switch
        {
            Guid value => ToBytes(value),
            string text => ToBytes(Guid.Parse(text)),
            byte[] raw => RequireSixteenBytes(raw),
            _ => throw new InvalidOperationException(
                $"GuidBinaryConverter 无法把 {columnValue.GetType().FullName} 转换为 16 字节 UUID。")
        };

        return new SugarParameter(name, bytes) { DbType = DbType.Binary, Size = ByteLength };
    }

    /// <inheritdoc />
    public T QueryConverter<T>(IDataRecord dataRecord, int dataRecordIndex)
    {
        var value = dataRecord.GetValue(dataRecordIndex);
        if (value is null or DBNull)
            return default!;

        var guid = value switch
        {
            byte[] bytes => FromBytes(bytes),
            Guid existing => existing,
            string text => Guid.Parse(text),
            _ => throw new InvalidOperationException(
                $"GuidBinaryConverter 无法把 {value.GetType().FullName} 读取为 Guid。")
        };

        return (T)(object)guid;
    }

    /// <summary>把 Guid 转成 RFC 4122 大端序的 16 字节。</summary>
    public static byte[] ToBytes(Guid value) => value.ToByteArray(bigEndian: true);

    /// <summary>把 16 字节 RFC 4122 大端序数据还原为 Guid。</summary>
    public static Guid FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteLength)
            throw new ArgumentException(
                $"GuidBinaryConverter 需要 {ByteLength} 字节，实际为 {bytes.Length} 字节。",
                nameof(bytes));

        return new Guid(bytes, bigEndian: true);
    }

    private static byte[] RequireSixteenBytes(byte[] bytes)
    {
        if (bytes.Length != ByteLength)
            throw new InvalidOperationException(
                $"GuidBinaryConverter 需要 {ByteLength} 字节，实际为 {bytes.Length} 字节。");

        return bytes;
    }
}
