using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.Infrastructure.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace CloudL.UnitTests;

/// <summary>JWT 的 iat / exp 属于协议 UTC 时间，应使用注入的 TimeProvider 而不是业务墙上钟或系统时间。</summary>
public class JwtTokenServiceTests
{
    [Fact]
    public void GenerateAccessToken_ShouldUseInjectedUtcClock()
    {
        var clock = new MutableTimeProvider();
        clock.Advance(TimeSpan.FromDays(30));

        var options = Options.Create(new JwtOptions
        {
            SecretKey = new string('k', 48),
            Issuer = "clock-test",
            Audience = "clock-test",
            ExpirationHours = 8
        });
        var service = new JwtTokenService(options, clock);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(
            service.GenerateAccessToken(Guid.NewGuid(), "tester", "Tester"));
        var now = clock.GetUtcNow();

        Assert.Equal(now.UtcDateTime.AddHours(8), token.ValidTo);
        Assert.Equal(
            now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Iat).Value);
    }
}
