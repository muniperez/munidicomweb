using Microsoft.Health.Dicom.Client;
using Microsoft.Health.Dicom.Client.Models;
using Microsoft.Health.Operations;

namespace MuniDicom.Tests.Infrastructure;

public static class Polling
{
    public static async Task<IOperationState<DicomOperation>> WaitForOperationAsync(DicomWebClient client, Guid id, CancellationToken ct)
    {
        for (var i = 0; i < 200; i++)
        {
            using var response = await client.GetOperationStateAsync(id, ct);
            var state = await response.GetValueAsync();
            if (state.Status is not (OperationStatus.NotStarted or OperationStatus.Running))
            {
                return state;
            }

            await Task.Delay(100, ct);
        }

        throw new TimeoutException($"Operation {id} did not complete.");
    }
}
