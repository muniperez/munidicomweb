using System.Text.Json;
using System.Text.Json.Nodes;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>Bulk update (<c>$bulkUpdate</c>) and long-running operation status.</summary>
public static class OperationEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/studies/$bulkUpdate", BulkUpdateAsync);
        app.MapGet("/operations/{operationId}", GetAsync);
    }

    public static object Reference(HttpContext ctx, OperationEntity operation) => new
    {
        id = operation.Id.ToString("N"),
        href = $"{ctx.GetVersionBaseUrl()}/operations/{operation.Id:N}",
    };

    private static async Task<IResult> BulkUpdateAsync(HttpContext ctx, UpdateService svc)
    {
        using var reader = new StreamReader(ctx.Request.Body);
        var body = await reader.ReadToEndAsync(ctx.RequestAborted);
        var operation = await svc.StartAsync(ctx.GetPartitionName(), body, ctx.RequestAborted);
        return Results.Json(Reference(ctx, operation), statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> GetAsync(HttpContext ctx, string operationId, OperationService svc)
    {
        if (!Guid.TryParse(operationId, out var id))
        {
            throw DicomServiceException.NotFound("The specified operation cannot be found.");
        }

        var operation = await svc.GetAsync(id, ctx.RequestAborted) ?? throw DicomServiceException.NotFound("The specified operation cannot be found.");
        var body = new JsonObject
        {
            ["operationId"] = operation.Id.ToString("N"),
            ["type"] = operation.Type,
            ["createdTime"] = operation.CreatedTime,
            ["lastUpdatedTime"] = operation.LastUpdatedTime,
            ["status"] = operation.Status,
            ["percentComplete"] = operation.Status is OperationStatuses.Succeeded or OperationStatuses.Failed ? 100 : operation.PercentComplete,
        };
        if (operation.ResourcesJson is not null)
        {
            var resources = JsonSerializer.Deserialize<List<string>>(operation.ResourcesJson) ?? [];
            body["resources"] = new JsonArray(resources.Select(r => (JsonNode)JsonValue.Create($"{ctx.GetVersionBaseUrl()}/{r}")!).ToArray());
        }

        if (operation.ResultsJson is not null)
        {
            body["results"] = JsonNode.Parse(operation.ResultsJson);
        }

        var status = OperationStatuses.IsInProgress(operation.Status) ? StatusCodes.Status202Accepted : StatusCodes.Status200OK;
        return Results.Json(body, statusCode: status);
    }
}
