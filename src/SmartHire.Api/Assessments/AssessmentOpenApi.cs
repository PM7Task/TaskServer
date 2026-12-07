using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using SmartHire.Application.Assessments;

namespace SmartHire.Api.Assessments;

internal static class AssessmentOpenApi
{
    public static async Task DescribeDetailAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(AssessmentsController) || action.ActionName != nameof(AssessmentsController.Detail)
            || operation.Responses is null || !operation.Responses.TryGetValue("200", out var response) || response.Content is null)
        {
            return;
        }

        var staffType = typeof(StaffAssessmentDetail);
        var staff = await context.GetOrCreateSchemaAsync(staffType, cancellationToken: cancellationToken);
        context.Document!.AddComponent(staffType.Name, staff);
        var reference = new OpenApiSchemaReference(staffType.Name, context.Document);
        foreach (var content in response.Content.Values)
        {
            if (content.Schema is { } candidate)
            {
                content.Schema = new OpenApiSchema
                {
                    Description = "Candidates receive their own task instructions and questions. Assigned HR and hiring managers also see the scoring rubric.",
                    AnyOf = [candidate, reference]
                };
            }
        }
    }
}
