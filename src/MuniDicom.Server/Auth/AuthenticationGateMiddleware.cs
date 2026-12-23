using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;

namespace MuniDicom.Server.Auth;

/// <summary>
/// Enforces authentication according to <c>MuniDicom:Auth:Mode</c>. Endpoints marked with AllowAnonymous (health) are always open.
/// </summary>
public sealed class AuthenticationGateMiddleware(RequestDelegate next, IOptions<MuniDicomOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var scheme = SchemeFor(options.Value.Auth.Mode);
        if (scheme is null || context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            await next(context);
            return;
        }

        var result = await context.AuthenticateAsync(scheme);
        if (!result.Succeeded || result.Principal is null)
        {
            await context.ChallengeAsync(scheme);
            return;
        }

        context.User = result.Principal;
        await next(context);
    }

    public static string? SchemeFor(string mode) => mode.Trim().ToLowerInvariant() switch
    {
        "none" or "" => null,
        "apikey" => ApiKeyAuthenticationHandler.SchemeName,
        "jwt" => JwtBearerDefaults.AuthenticationScheme,
        _ => throw new InvalidOperationException($"Unsupported MuniDicom:Auth:Mode '{mode}'. Use None, ApiKey or Jwt."),
    };
}
