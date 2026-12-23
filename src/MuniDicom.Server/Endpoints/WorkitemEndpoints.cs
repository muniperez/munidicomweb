using Microsoft.Net.Http.Headers;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>UPS-RS worklist service (push/pull; subscriptions are not supported).</summary>
public static class WorkitemEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/workitems", CreateAsync);
        app.MapGet("/workitems", SearchAsync);
        app.MapGet("/workitems/{workitem}", RetrieveAsync);
        app.MapPost("/workitems/{workitem}", UpdateAsync);
        app.MapPut("/workitems/{workitem}/state", ChangeStateAsync);
        app.MapPost("/workitems/{workitem}/cancelrequest", CancelAsync);

        app.MapMethods("/workitems/{workitem}/subscribers/{aeTitle}", ["POST", "DELETE"], NotSupported);
        app.MapPost("/workitems/1.2.840.10008.5.1.4.34.5/subscribers/{aeTitle}/suspend", NotSupported);
        app.MapGet("/subscribers/{aeTitle}", NotSupported);
    }

    private static IResult NotSupported() =>
        throw new DicomServiceException(System.Net.HttpStatusCode.NotImplemented, "UPS-RS subscriptions (Watch/Event SOP classes) are not supported by munidicom.");

    private static async Task<IResult> CreateAsync(HttpContext ctx, WorkitemService svc)
    {
        EnsureDicomJsonContent(ctx.Request);
        var uid = BareQueryValue(ctx.Request, "AffectedSOPInstanceUID", "workitem");
        var entity = await svc.CreateAsync(ctx.GetPartitionName(), uid, await ReadBodyAsync(ctx), ctx.RequestAborted);
        var location = $"{ctx.GetResourceBaseUrl()}/workitems/{entity.WorkitemUid}";
        ctx.Response.Headers.ContentLocation = location;
        return Results.Created(location, null);
    }

    private static async Task<IResult> SearchAsync(HttpContext ctx, WorkitemService svc)
    {
        AcceptNegotiator.EnsureJson(ctx.Request);
        var results = await svc.SearchAsync(ctx.GetPartitionName(), ctx.Request.QueryPairs(), ctx.RequestAborted);
        return results.Count == 0 ? Results.NoContent() : DicomJsonResult.Array(results);
    }

    private static async Task<IResult> RetrieveAsync(HttpContext ctx, string workitem, WorkitemService svc)
    {
        AcceptNegotiator.EnsureJson(ctx.Request);
        return DicomJsonResult.Dataset(await svc.RetrieveAsync(ctx.GetPartitionName(), workitem, ctx.RequestAborted));
    }

    private static async Task<IResult> UpdateAsync(HttpContext ctx, string workitem, WorkitemService svc)
    {
        EnsureDicomJsonContent(ctx.Request);
        var transactionUid = BareQueryValue(ctx.Request, "TransactionUID", "transaction");
        await svc.UpdateAsync(ctx.GetPartitionName(), workitem, transactionUid, await ReadBodyAsync(ctx), ctx.RequestAborted);
        return Results.Ok();
    }

    private static async Task<IResult> ChangeStateAsync(HttpContext ctx, string workitem, WorkitemService svc)
    {
        EnsureDicomJsonContent(ctx.Request);
        var transition = await svc.ChangeStateAsync(ctx.GetPartitionName(), workitem, await ReadBodyAsync(ctx), ctx.RequestAborted);
        if (transition.Warning is not null)
        {
            ctx.Response.Headers.Warning = transition.Warning;
        }

        return Results.Ok();
    }

    private static async Task<IResult> CancelAsync(HttpContext ctx, string workitem, WorkitemService svc)
    {
        var body = await ReadBodyAsync(ctx);
        if (!string.IsNullOrWhiteSpace(body))
        {
            EnsureDicomJsonContent(ctx.Request);
        }

        var transition = await svc.RequestCancellationAsync(ctx.GetPartitionName(), workitem, body, ctx.RequestAborted);
        if (transition.Warning is not null)
        {
            ctx.Response.Headers.Warning = transition.Warning;
        }

        return Results.Accepted();
    }

    /// <summary>Supports both the Azure form (<c>?{uid}</c>) and named parameters (<c>?AffectedSOPInstanceUID={uid}</c>).</summary>
    private static string? BareQueryValue(HttpRequest request, params string[] names)
    {
        foreach (var name in names)
        {
            if (request.Query.TryGetValue(name, out var named) && !string.IsNullOrWhiteSpace(named))
            {
                return named.ToString();
            }
        }

        var raw = request.QueryString.Value;
        if (string.IsNullOrEmpty(raw) || raw.Length <= 1)
        {
            return null;
        }

        var first = Uri.UnescapeDataString(raw[1..].Split('&')[0]);
        return first.Contains('=') ? null : first;
    }

    private static void EnsureDicomJsonContent(HttpRequest request)
    {
        if (MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            && contentType.MediaType.Value?.ToLowerInvariant() is "application/dicom+json" or "application/json")
        {
            return;
        }

        throw DicomServiceException.UnsupportedMediaType("The Content-Type must be application/dicom+json.");
    }

    private static async Task<string> ReadBodyAsync(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body);
        return await reader.ReadToEndAsync(ctx.RequestAborted);
    }
}
