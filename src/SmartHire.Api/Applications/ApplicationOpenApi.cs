using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using SmartHire.Application.Applications;

namespace SmartHire.Api.Applications;

internal static class ApplicationOpenApi
{
    public static async Task DescribeDetailAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(CandidateApplicationsController)
            || action.ActionName is not (nameof(CandidateApplicationsController.Detail) or nameof(CandidateApplicationsController.Apply)))
        {
            return;
        }

        var status = action.ActionName == nameof(CandidateApplicationsController.Apply) ? "201" : "200";
        if (operation.Responses is null || !operation.Responses.TryGetValue(status, out var response) || response.Content is null)
        {
            return;
        }

        var staff = await context.GetOrCreateSchemaAsync(typeof(StaffApplicationDetail), cancellationToken: cancellationToken);
        const string staffSchema = nameof(StaffApplicationDetail);
        context.Document!.AddComponent(staffSchema, staff);
        var staffReference = new OpenApiSchemaReference(staffSchema, context.Document);
        foreach (var content in response.Content.Values)
        {
            if (content.Schema is { } candidate)
            {
                content.Schema = new OpenApiSchema
                {
                    Description = status == "201" ? "Candidates receive their own response. Assigned HR receives the staff response."
                        : "Candidates receive their own response. Assigned HR and hiring managers receive the staff response.",
                    OneOf = [candidate, staffReference]
                };
            }
        }
    }
}
