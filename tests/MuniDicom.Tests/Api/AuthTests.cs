using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

public sealed class AuthTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ApiKeyMode_RequiresKey_ExceptForHealth()
    {
        await using var factory = MuniDicomFactory.WithSettings(new Dictionary<string, string?>
        {
            ["MuniDicom:Auth:Mode"] = "ApiKey",
            ["MuniDicom:Auth:ApiKeys:0"] = "config-key",
            ["MUNIDICOM_API_KEYS"] = "env-key-1, env-key-2",
        });
        var http = factory.CreateClient();

        using (var health = await http.GetAsync("/health", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }

        using (var healthCheck = await http.GetAsync("/health/check", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, healthCheck.StatusCode);
        }

        using (var anonymous = await http.GetAsync("/v2/studies", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal("Bearer", anonymous.Headers.WwwAuthenticate.Single().Scheme);
        }

        using (var wrong = await Send(http, "/v2/studies", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "nope")))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using (var bearer = await Send(http, "/v2/studies", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "config-key")))
        {
            Assert.Equal(HttpStatusCode.NoContent, bearer.StatusCode);
        }

        using (var header = await Send(http, "/v2/partitions", r => r.Headers.Add("X-Api-Key", "env-key-2")))
        {
            Assert.Equal(HttpStatusCode.OK, header.StatusCode);
        }

        // The real client works when the HttpClient carries the key.
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "env-key-1");
        var client = new Microsoft.Health.Dicom.Client.DicomWebClient(http, "v2");
        using var stored = await client.StoreAsync(TestDicom.Create(), null, "tenant-auth", Ct);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
    }

    [Fact]
    public async Task JwtMode_ValidatesBearerTokens()
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("munidicom-test-signing-key-0123456789-abcdef"));
        await using var factory = MuniDicomFactory.WithSettings(
            new Dictionary<string, string?>
            {
                ["MuniDicom:Auth:Mode"] = "Jwt",
                ["MuniDicom:Auth:Jwt:Audience"] = "api://munidicom",
                ["MuniDicom:Auth:Jwt:RequireHttpsMetadata"] = "false",
            },
            services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
            {
                o.TokenValidationParameters.ValidIssuer = "https://issuer.test";
                o.TokenValidationParameters.IssuerSigningKey = key;
            }));
        var http = factory.CreateClient();

        string Token(string audience) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://issuer.test",
            Audience = audience,
            Subject = new ClaimsIdentity([new Claim("sub", "vetcore")]),
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });

        using (var anonymous = await http.GetAsync("/v2/studies", Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using (var wrongAudience = await Send(http, "/v2/studies", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("api://other"))))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrongAudience.StatusCode);
        }

        using (var ok = await Send(http, "/v2/studies", r => r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("api://munidicom"))))
        {
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var health = await http.GetAsync("/health", Ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task NoneMode_AllowsAnonymousAccess()
    {
        await using var factory = new MuniDicomFactory();
        using var response = await factory.CreateClient().GetAsync("/v2/partitions", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> Send(HttpClient http, string path, Action<HttpRequestMessage> configure)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        configure(request);
        return http.SendAsync(request, Ct);
    }
}
