using System.Globalization;
using System.Text.Json;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>Extended query tag management (Azure non-standard API).</summary>
public static class ExtendedQueryTagEndpoints
{
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/extendedquerytags", AddAsync);
        app.MapGet("/extendedquerytags", ListAsync);
        app.MapGet("/extendedquerytags/{tag}", GetAsync);
        app.MapDelete("/extendedquerytags/{tag}", DeleteAsync);
        app.MapMethods("/extendedquerytags/{tag}", ["PATCH"], PatchAsync);
        app.MapGet("/extendedquerytags/{tag}/errors", ErrorsAsync);
    }

    private static async Task<IResult> AddAsync(HttpContext ctx, ExtendedQueryTagService svc, OperationService operations)
    {
        List<AddExtendedQueryTagRequest>? requests;
        try
        {
            requests = await JsonSerializer.DeserializeAsync<List<AddExtendedQueryTagRequest>>(ctx.Request.Body, ReadOptions, ctx.RequestAborted);
        }
        catch (JsonException)
        {
            throw DicomServiceException.BadRequest("The request body must be a JSON array of extended query tag entries.");
        }

        var operation = await svc.AddAsync(requests ?? [], ctx.RequestAborted);
        return Results.Json(OperationEndpoints.Reference(ctx, operation), statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> ListAsync(HttpContext ctx, ExtendedQueryTagService svc)
    {
        var (limit, offset) = Paging(ctx.Request);
        var tags = await svc.ListAsync(limit, offset, ctx.RequestAborted);
        return Results.Json(tags.Select(t => ToResponse(ctx, t)));
    }

    private static async Task<IResult> GetAsync(HttpContext ctx, string tag, ExtendedQueryTagService svc) =>
        Results.Json(ToResponse(ctx, await svc.GetAsync(tag, ctx.RequestAborted)));

    private static async Task<IResult> DeleteAsync(HttpContext ctx, string tag, ExtendedQueryTagService svc)
    {
        await svc.DeleteAsync(tag, ctx.RequestAborted);
        return Results.NoContent();
    }

    private static async Task<IResult> PatchAsync(HttpContext ctx, string tag, ExtendedQueryTagService svc)
    {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);
        return Results.Json(ToResponse(ctx, await svc.UpdateQueryStatusAsync(tag, body, ctx.RequestAborted)));
    }

    private static async Task<IResult> ErrorsAsync(HttpContext ctx, string tag, ExtendedQueryTagService svc)
    {
        var (limit, offset) = Paging(ctx.Request);
        var errors = await svc.GetErrorsAsync(tag, limit, offset, ctx.RequestAborted);
        return Results.Json(errors.Select(e => new
        {
            studyInstanceUid = e.StudyInstanceUid,
            seriesInstanceUid = e.SeriesInstanceUid,
            sopInstanceUid = e.SopInstanceUid,
            createdTime = e.CreatedTime,
            errorMessage = e.ErrorMessage,
        }));
    }

    private static Dictionary<string, object?> ToResponse(HttpContext ctx, ExtendedQueryTagEntity tag)
    {
        var response = new Dictionary<string, object?>
        {
            ["path"] = tag.Path,
            ["vr"] = tag.VR,
            ["level"] = tag.Level.ToString(),
            ["status"] = tag.Status.ToString(),
            ["queryStatus"] = tag.QueryStatus.ToString(),
        };
        if (tag.PrivateCreator is not null)
        {
            response["privateCreator"] = tag.PrivateCreator;
        }

        if (tag.ErrorCount > 0)
        {
            response["errors"] = new { count = tag.ErrorCount, href = $"{ctx.GetVersionBaseUrl()}/extendedquerytags/{tag.Path}/errors" };
        }

        if (tag.OperationId is { } operationId)
        {
            response["operation"] = new { id = operationId.ToString("N"), href = $"{ctx.GetVersionBaseUrl()}/operations/{operationId:N}" };
        }

        return response;
    }

    private static (int Limit, int Offset) Paging(HttpRequest request)
    {
        var limit = 100;
        var offset = 0;
        if (request.Query.TryGetValue("limit", out var l) && (!int.TryParse(l, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > 200))
        {
            throw DicomServiceException.BadRequest("The limit must be between 1 and 200.");
        }

        if (request.Query.TryGetValue("offset", out var o) && (!int.TryParse(o, NumberStyles.Integer, CultureInfo.InvariantCulture, out offset) || offset < 0))
        {
            throw DicomServiceException.BadRequest("The offset must be a non-negative integer.");
        }

        return (limit, offset);
    }
}
