using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using SmartHire.Application.Offers;

namespace SmartHire.Api.Offers;

internal static class OfferOpenApi
{
    public static async Task DescribeDetailAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(OffersController) || action.ActionName != nameof(OffersController.Detail)
            || operation.Responses is null || !operation.Responses.TryGetValue("200", out var response) || response.Content is null)
        {
            return;
        }

        var type = typeof(CandidateOfferDetail);
        var schema = await context.GetOrCreateSchemaAsync(type, cancellationToken: cancellationToken);
        context.Document!.AddComponent(type.Name, schema);
        var reference = new OpenApiSchemaReference(type.Name, context.Document);
        foreach (var content in response.Content.Values)
        {
            if (content.Schema is { } staff)
            {
                content.Schema = new OpenApiSchema
                {
                    Description = "Assigned staff receive the internal offer card. Candidates receive the terms of their own delivered offer.",
                    AnyOf = [staff, reference]
                };
            }
        }
    }
}
