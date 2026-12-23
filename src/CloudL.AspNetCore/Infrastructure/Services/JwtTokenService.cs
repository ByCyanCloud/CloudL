using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CloudL.Application.Contracts.IServices;
using CloudL.AspNetCore.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CloudL.AspNetCore.Infrastructure.Services;

/// <summary>
/// JWT 令牌生成服务。签名凭据在构造时创建一次并复用。
/// </summary>
public class JwtTokenService : IJwtTokenService
{
    private readonly JwtOptions _options;
    private readonly SigningCredentials _signingCredentials;
    private readonly JwtSecurityTokenHandler _tokenHandler = new();
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(IOptions<JwtOptions> options)
        : this(options, TimeProvider.System)
    {
    }

    /// <summary>DI 激活使用的构造：协议时间（iat/exp）使用注入的 UTC 时钟，而非业务墙上钟。</summary>
    [ActivatorUtilitiesConstructor]
    public JwtTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _timeProvider = timeProvider;
        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SecretKey)),
            SecurityAlgorithms.HmacSha256Signature);
    }

    /// <inheritdoc />
    public int AccessTokenExpirationHours => _options.ExpirationHours;

    /// <inheritdoc />
    public int RefreshTokenExpirationDays => _options.RefreshTokenExpirationDays;

    /// <inheritdoc />
    public string GenerateAccessToken(
        Guid userId,
        string userCode,
        string userName,
        IEnumerable<string>? roles = null,
        string? organizationCode = null)
    {
        var now = _timeProvider.GetUtcNow();
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Name, userName),
            new("code", userCode),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(
                JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64)
        };

        if (roles is not null)
        {
            claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        }

        if (!string.IsNullOrWhiteSpace(organizationCode))
        {
            claims.Add(new Claim("organization_code", organizationCode));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            // NotBefore / IssuedAt 也必须取自同一个注入时钟；否则 JwtSecurityTokenHandler 会用系统当前时间填 nbf，
            // 在假时钟/时钟回拨场景下出现 nbf 晚于 exp 的非法令牌。
            NotBefore = now.UtcDateTime,
            IssuedAt = now.UtcDateTime,
            Expires = now.UtcDateTime.AddHours(_options.ExpirationHours),
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            SigningCredentials = _signingCredentials
        };

        var token = _tokenHandler.CreateToken(descriptor);
        return _tokenHandler.WriteToken(token);
    }

    /// <inheritdoc />
    public string GenerateRefreshToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
}
