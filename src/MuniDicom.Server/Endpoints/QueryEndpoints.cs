using MuniDicom.Core.Query;
using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>QIDO-RS search endpoints.</summary>
public static class QueryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/studies", (HttpContext ctx, QueryService svc) => QueryAsync(ctx, QueryLevel.Study, null, null, svc));
        app.MapGet("/series", (HttpContext ctx, QueryService svc) => QueryAsync(ctx, QueryLevel.Series, null, null, svc));
        app.MapGet("/instances", (HttpContext ctx, QueryService svc) => QueryAsync(ctx, QueryLevel.Instance, null, null, svc));
        app.MapGet("/studies/{study}/series", (HttpContext ctx, string study, QueryService svc) => QueryAsync(ctx, QueryLevel.Series, study, null, svc));
        app.MapGet("/studies/{study}/instances", (HttpContext ctx, string study, QueryService svc) => QueryAsync(ctx, QueryLevel.Instance, study, null, svc));
        app.MapGet("/studies/{study}/series/{series}/instances", (HttpContext ctx, string study, string series, QueryService svc) => QueryAsync(ctx, QueryLevel.Instance, study, series, svc));
        app.MapGet("/series/{series}/instances", (HttpContext ctx, string series, QueryService svc) => QueryAsync(ctx, QueryLevel.Instance, null, series, svc));
    }

    private static async Task<IResult> QueryAsync(HttpContext ctx, QueryLevel level, string? study, string? series, QueryService svc)
    {
        AcceptNegotiator.EnsureJson(ctx.Request);
        var query = await svc.ParseAsync(level, study, series, ctx.Request.QueryPairs(), ctx.RequestAborted);
        var result = await svc.QueryAsync(ctx.GetPartitionName(), query, ctx.RequestAborted);
        if (result.ErroneousTags.Count > 0)
        {
            ctx.Response.Headers["erroneous-dicom-attributes"] = string.Join(',', result.ErroneousTags);
        }

        return result.Datasets.Count == 0 ? Results.NoContent() : DicomJsonResult.Array(result.Datasets);
    }
}
