using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Server.Auth;
using MuniDicom.Server.Endpoints;
using MuniDicom.Server.Hosting;
using MuniDicom.Server.Http;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel((context, kestrel) =>
{
    kestrel.Limits.MaxRequestBodySize = context.Configuration.GetValue<long?>("MuniDicom:Limits:MaxRequestBodySize") ?? new LimitsOptions().MaxRequestBodySize;
});

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});
builder.Services.AddMuniDicom(builder.Configuration);

var app = builder.Build();
await app.InitializeMuniDicomAsync();

if (app.Services.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Server.UseForwardedHeaders)
{
    app.UseForwardedHeaders();
}

app.UseMiddleware<ErrorHandlingMiddleware>();
app.UseMiddleware<ApiPathMiddleware>();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<AuthenticationGateMiddleware>();
app.UseAuthorization();

SystemEndpoints.Map(app);
StoreEndpoints.Map(app);
OperationEndpoints.Map(app);
RetrieveEndpoints.Map(app);
QueryEndpoints.Map(app);
DeleteEndpoints.Map(app);
ChangeFeedEndpoints.Map(app);
ExtendedQueryTagEndpoints.Map(app);
WorkitemEndpoints.Map(app);

await app.RunAsync();

/// <summary>Entry point (public for WebApplicationFactory in tests).</summary>
public partial class Program;
