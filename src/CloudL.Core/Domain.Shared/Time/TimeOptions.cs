using System;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace CloudL.Domain.Shared.Time;

/// <summary>
/// 时间口径配置（配置节 <c>Time</c>）。
/// </summary>
/// <remarks>
/// <para>本框架按要求<strong>不存储时区</strong>：数据库列一律"不带时区"，库里存的就是墙上钟时间（wall clock）。
/// <see cref="Clock"/> 决定这个墙上钟取自哪里：</para>
/// <list type="bullet">
///   <item><c>Utc</c>（默认）：取 UTC；</item>
///   <item>固定偏移（如 <c>+08:00</c>）：取"UTC + 偏移"，<strong>与服务器时区无关</strong>；</item>
///   <item><c>Local</c>：取服务器本地时区（等价于 <c>DateTime.Now</c>）。</item>
/// </list>
/// <para>⚠️ 选 <c>Local</c> 时，若运行环境时区不一致（云端容器默认 UTC、开发机 +8），同一时刻会写出不同的
/// 墙上钟，数据里会混存两种时间。要可控就必须把运行环境时区钉死（容器设 <c>TZ=Asia/Shanghai</c>）。</para>
/// </remarks>
public sealed class TimeOptions : IValidatableObject
{
    /// <summary>配置节名称。</summary>
    public const string SectionName = "Time";

    /// <summary>时间口径：<c>Utc</c>（默认）、固定偏移（如 <c>+08:00</c>）或 <c>Local</c>。</summary>
    [Required]
    public string Clock { get; set; } = "Utc";

    /// <summary>
    /// 让 <c>ValidateDataAnnotations()</c> / <c>Validator.TryValidateObject</c> 在启动期发现无法解析的
    /// <c>Time:Clock</c>，而不是等到第一次写入实体时才抛异常。
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        try
        {
            ParseClock(Clock);
            return [];
        }
        catch (InvalidOperationException exception)
        {
            return [new ValidationResult(exception.Message, [nameof(Clock)])];
        }
    }

    /// <summary>当前的墙上钟时间（<c>Kind=Unspecified</c>，不带时区标识）。</summary>
    public DateTime Now() => Now(TimeProvider.System);

    /// <summary>
    /// 按指定的 <see cref="TimeProvider"/> 取当前墙上钟时间（用于可注入时钟与测试假时钟）。
    /// </summary>
    public DateTime Now(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsUtc(Clock))
            return DateTime.SpecifyKind(timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Unspecified);

        if (IsLocal(Clock))
            return DateTime.SpecifyKind(timeProvider.GetLocalNow().DateTime, DateTimeKind.Unspecified);

        return DateTime.SpecifyKind(timeProvider.GetUtcNow().UtcDateTime + ParseOffset(Clock), DateTimeKind.Unspecified);
    }

    /// <summary>把带偏移的时间换算成本口径的墙上钟时间。</summary>
    public DateTime ToWallClock(DateTimeOffset value) => ToWallClock(value, TimeProvider.System);

    /// <summary>
    /// 按指定 <see cref="TimeProvider"/> 的本地时区换算 <c>Local</c> 口径的墙上钟时间。
    /// </summary>
    public DateTime ToWallClock(DateTimeOffset value, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (IsUtc(Clock))
            return DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Unspecified);

        if (IsLocal(Clock))
        {
            return DateTime.SpecifyKind(
                TimeZoneInfo.ConvertTime(value, timeProvider.LocalTimeZone).DateTime,
                DateTimeKind.Unspecified);
        }

        return DateTime.SpecifyKind(value.UtcDateTime + ParseOffset(Clock), DateTimeKind.Unspecified);
    }

    /// <summary>
    /// 把 <see cref="DateTime"/> 换算成本口径的墙上钟时间。
    /// </summary>
    /// <remarks>
    /// <para><strong><see cref="DateTimeKind.Unspecified"/> 必须放在最前面判断</strong>：
    /// 它本身就是"墙上钟"（库里读回来的就是这种），直接原样返回即可。</para>
    /// <para>若把它交给 <c>new DateTimeOffset(value)</c>，会被<strong>当作服务器本地时间</strong>处理，
    /// 于是又套了一层偏移 —— 墙上钟就被算错了。只有 <c>Utc</c> / <c>Local</c> 才携带偏移信息、
    /// 可以交给 <see cref="ToWallClock(DateTimeOffset)"/> 做无损换算。</para>
    /// </remarks>
    public DateTime ToWallClock(DateTime value) => value.Kind switch
    {
        DateTimeKind.Unspecified => value,
        _ => ToWallClock(new DateTimeOffset(value))
    };

    /// <summary><see cref="Nullable{DateTime}"/> 版本。</summary>
    public DateTime? ToWallClock(DateTime? value) => value.HasValue ? ToWallClock(value.Value) : null;

    /// <summary>
    /// 解析固定偏移。
    /// </summary>
    /// <remarks>
    /// 注意：<c>TimeSpan.TryParse</c> <strong>不接受前导 <c>+</c></strong>（只接受 <c>-</c>），
    /// 而配置里最常见的写法恰恰是 <c>+08:00</c> —— 所以这里先剥掉 <c>+</c> 再解析，否则会直接抛异常。
    /// </remarks>
    private static TimeSpan ParseOffset(string value)
    {
        var trimmed = value.Trim();
        var normalized = trimmed.StartsWith('+') ? trimmed[1..] : trimmed;

        if (TimeSpan.TryParse(normalized, CultureInfo.InvariantCulture, out var offset))
            return offset;

        throw new InvalidOperationException(
            $"配置 Time:Clock 无法识别：'{value}'。支持 Utc、Local 或固定偏移（如 +08:00）。");
    }

    private static bool IsUtc(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || string.Equals(trimmed, "Utc", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLocal(string? value) =>
        string.Equals(value?.Trim(), "Local", StringComparison.OrdinalIgnoreCase);

    private static void ParseClock(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("配置 Time:Clock 不能为空。支持 Utc、Local 或固定偏移（如 +08:00）。");

        if (IsUtc(value) || IsLocal(value))
            return;

        ParseOffset(value);
    }
}

/// <summary>
/// 注入式时间口径：统一提供墙上钟当前时间与换算，不读写进程级配置。
/// </summary>
public interface ICloudLClock
{
    /// <summary>当前的墙上钟时间（<c>Kind=Unspecified</c>）。</summary>
    DateTime Now();

    /// <summary>把带偏移的时间换算成本口径的墙上钟时间。</summary>
    DateTime ToWallClock(DateTimeOffset value);

    /// <summary>把 <see cref="DateTime"/> 换算成本口径的墙上钟时间。</summary>
    DateTime ToWallClock(DateTime value);

    /// <summary><see cref="Nullable{DateTime}"/> 版本。</summary>
    DateTime? ToWallClock(DateTime? value);
}

/// <summary>
/// <see cref="ICloudLClock"/> 的默认实现：由 <see cref="TimeOptions"/> 与 <see cref="TimeProvider"/> 组成。
/// </summary>
public sealed class CloudLClock : ICloudLClock
{
    private readonly TimeOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// 框架内部用于“没有注入时钟”时的不可变回退（Utc + 系统时间）；不读取或写入任何可变静态配置。
    /// </summary>
    public static CloudLClock Default { get; } = new(new TimeOptions(), TimeProvider.System);

    /// <summary>使用指定的时间口径与时间源创建时钟；时间源缺省为系统时钟。</summary>
    public CloudLClock(TimeOptions options, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public DateTime Now() => _options.Now(_timeProvider);

    /// <inheritdoc />
    public DateTime ToWallClock(DateTimeOffset value) => _options.ToWallClock(value, _timeProvider);

    /// <inheritdoc />
    public DateTime ToWallClock(DateTime value) => value.Kind switch
    {
        DateTimeKind.Unspecified => value,
        _ => ToWallClock(new DateTimeOffset(value))
    };

    /// <inheritdoc />
    public DateTime? ToWallClock(DateTime? value) => value.HasValue ? ToWallClock(value.Value) : null;
}

/// <summary>
/// 已过时的静态时间门面，仅为旧代码源码兼容保留。<strong>框架内部（Web、持久化、迁移）已完全不再读取或配置它</strong>：
/// 请注入 <see cref="ICloudLClock"/>，或使用不可变的 <see cref="CloudLClock.Default"/>。
/// 计划在后续主版本移除。
/// </summary>
[Obsolete("CloudLTime 静态门面已不由框架使用，仅为旧代码兼容保留；请注入 ICloudLClock 或使用 CloudLClock.Default。")]
public static class CloudLTime
{
    private static TimeOptions _current = new();

    /// <summary>当前生效的配置。</summary>
    public static TimeOptions Current => _current;

    /// <summary>手工配置旧静态门面（Web 的 <c>AddCloudLTime</c> 已不再自动调用它；请优先注册 <see cref="ICloudLClock"/>）。</summary>
    public static void Configure(TimeOptions? options) => _current = options ?? new TimeOptions();

    /// <summary>当前的墙上钟时间。</summary>
    public static DateTime Now() => _current.Now();

    /// <summary>把带偏移的时间换算成当前口径的墙上钟时间。</summary>
    public static DateTime ToWallClock(DateTimeOffset value) => _current.ToWallClock(value);

    /// <summary>把 <see cref="DateTime"/> 换算成当前口径的墙上钟时间（<c>Unspecified</c> 原样返回）。</summary>
    public static DateTime ToWallClock(DateTime value) => _current.ToWallClock(value);

    /// <summary><see cref="Nullable{DateTime}"/> 版本。</summary>
    public static DateTime? ToWallClock(DateTime? value) => _current.ToWallClock(value);
}
