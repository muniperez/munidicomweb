using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>Non-standard DELETE transaction (Azure compatible).</summary>
public static class DeleteEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapDelete("/studies/{study}", (HttpContext ctx, string study, DeleteService svc) => DeleteAsync(ctx, study, null, null, svc));
        app.MapDelete("/studies/{study}/series/{series}", (HttpContext ctx, string study, string series, DeleteService svc) => DeleteAsync(ctx, study, series, null, svc));
        app.MapDelete("/studies/{study}/series/{series}/instances/{instance}", (HttpContext ctx, string study, string series, string instance, DeleteService svc) => DeleteAsync(ctx, study, series, instance, svc));
    }

    private static async Task<IResult> DeleteAsync(HttpContext ctx, string study, string? series, string? instance, DeleteService svc)
    {
        await svc.DeleteAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestAborted);
        return Results.NoContent();
    }
}
