using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace SmartHire.Api.Documents;

internal static class DocumentOpenApi
{
    public static Task DescribeUploadAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is ControllerActionDescriptor action
            && action.ControllerTypeInfo.AsType() == typeof(DocumentsController)
            && action.ActionName == nameof(DocumentsController.Upload)
            && operation.RequestBody?.Content?.TryGetValue("multipart/form-data", out var media) == true
            && media.Schema is OpenApiSchema schema)
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "file", "purpose", "ownerId" };
            if (schema.Properties?["purpose"] is OpenApiSchema purpose)
            {
                purpose.Enum = [System.Text.Json.Nodes.JsonValue.Create("resume")!];
            }
        }

        return Task.CompletedTask;
    }
}
