using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace SmartHire.Api.Documents;

internal static class DocumentOpenApi
{
    public static Task DescribeAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(DocumentsController))
        {
            return Task.CompletedTask;
        }

        if (action.ActionName == nameof(DocumentsController.Upload)
            && operation.RequestBody?.Content?.TryGetValue("multipart/form-data", out var media) == true
            && media.Schema is OpenApiSchema schema)
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "file", "purpose", "ownerId" };
            if (schema.Properties?["purpose"] is OpenApiSchema purpose)
            {
                purpose.Enum = [System.Text.Json.Nodes.JsonValue.Create("resume")!];
            }
        }

        if (action.ActionName == nameof(DocumentsController.Download)
            && operation.Responses?.TryGetValue("200", out var response) == true && response.Content is not null)
        {
            foreach (var content in response.Content.Values)
            {
                content.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" };
            }
        }

        return Task.CompletedTask;
    }
}
