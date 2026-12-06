using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using SmartHire.Application.Interviews;

namespace SmartHire.Api.Interviews;

internal static class InterviewOpenApi
{
    public static async Task DescribeDetailAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(InterviewsController) || action.ActionName != nameof(InterviewsController.Detail)
            || operation.Responses is null || !operation.Responses.TryGetValue("200", out var response) || response.Content is null)
        {
            return;
        }

        const string staffSchema = nameof(StaffInterviewDetail);
        var staff = await context.GetOrCreateSchemaAsync(typeof(StaffInterviewDetail), cancellationToken: cancellationToken);
        context.Document!.AddComponent(staffSchema, staff);
        var staffReference = new OpenApiSchemaReference(staffSchema, context.Document);
        foreach (var content in response.Content.Values)
        {
            if (content.Schema is { } participant)
            {
                content.Schema = new OpenApiSchema
                {
                    Description = "Assigned HR and hiring managers receive the panel roster. Candidates and interviewers receive the participant response.",
                    AnyOf = [participant, staffReference]
                };
            }
        }
    }
}
