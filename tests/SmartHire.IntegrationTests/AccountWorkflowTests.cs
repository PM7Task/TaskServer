using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartHire.Application.Analytics;
using SmartHire.Application.Applications;
using SmartHire.Application.Assessments;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Documents;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Application.Notifications;
using SmartHire.Application.Offers;
using SmartHire.Application.Onboarding;
using SmartHire.Application.Organizations;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class AccountWorkflowTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static bool DatabaseAvailable => PostgresTestDatabase.IsAvailable;

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task ApplicationEmailRetriesAndExposesStatusOnlyToTheAssignedRecruiter()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        var sink = Path.Combine(mailbox.Path, "application-email");
        await File.WriteAllTextAsync(sink, "Temporary test failure", cancellation);
        await using var application = new WebApplicationFactory<Program>();
        await using var configured = Configure(application, postgres, mailbox);
        await using var factory = configured.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ApplicationEmail:Mode"] = "local",
                ["ApplicationEmail:Directory"] = sink
            })));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var foreignHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applicationId = (await ReadAsync<CandidateApplicationDetail>(submission, cancellation)).Id;
        Authorize(client, hr);
        const string subject = "Email delivery";
        const string body = "Synthetic application update only.";
        using var sent = await client.PostAsJsonAsync($"/api/v1/applications/{applicationId}/messages",
            new SendApplicationMessageRequest(null, subject, body, SendEmail: true), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var message = await ReadAsync<ApplicationMessage>(sent, cancellation);
        var deliveryPath = $"/api/v1/messages/{message.Id}/delivery";
        using var pending = await client.GetAsync(deliveryPath, cancellation);
        Assert.Equal(MessageEmailStatus.Pending, (await ReadAsync<ApplicationMessageDelivery>(pending, cancellation)).Email?.Status);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        async Task<bool> HasRetriedAsync() => await database.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM message_email_deliveries WHERE message_id = {message.Id}
                AND attempts = 1 AND next_attempt_at < now() + interval '90 seconds') AS "Value"
            """).SingleAsync(deadline.Token);
        while (!await HasRetriedAsync())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
        }

        File.Delete(sink);
        try
        {
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE message_email_deliveries SET next_attempt_at = now() WHERE message_id = {message.Id}
                """, deadline.Token);
            while (true)
            {
                using var status = await client.GetAsync(deliveryPath, deadline.Token);
                var email = (await ReadAsync<ApplicationMessageDelivery>(status, deadline.Token)).Email;
                if (email?.Status == MessageEmailStatus.Sent)
                {
                    Assert.NotNull(email.SentAt);
                    break;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
            }

            var file = Assert.Single(Directory.GetFiles(sink, "*.json"));
            using var mail = JsonDocument.Parse(await File.ReadAllTextAsync(file, cancellation));
            Assert.Equal("candidate@example.invalid", mail.RootElement.GetProperty("recipient").GetString());
            Assert.Equal(subject, mail.RootElement.GetProperty("subject").GetString());
            Assert.Equal(body, mail.RootElement.GetProperty("body").GetString());
            Authorize(client, candidate);
            using var candidateStatus = await client.GetAsync(deliveryPath, cancellation);
            Assert.Null((await ReadAsync<ApplicationMessageDelivery>(candidateStatus, cancellation)).Email);
            Authorize(client, foreignHr);
            using var foreignStatus = await client.GetAsync(deliveryPath, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, foreignStatus.StatusCode);

            Authorize(client, null);
            using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
                new RegisterRequest("applicant-unverified@example.invalid", password, "Unverified applicant"), Json, cancellation);
            var applicant = await ReadAsync<AuthResponse>(registration, cancellation);
            Authorize(client, applicant);
            using var secondSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
            var secondApplication = await ReadAsync<CandidateApplicationDetail>(secondSubmission, cancellation);
            Authorize(client, hr);
            using var unverified = await client.PostAsJsonAsync($"/api/v1/applications/{secondApplication.Id}/messages",
                new SendApplicationMessageRequest(null, subject, body, SendEmail: true), Json, cancellation);
            Assert.Equal(HttpStatusCode.Conflict, unverified.StatusCode);
            using var error = JsonDocument.Parse(await unverified.Content.ReadAsStringAsync(cancellation));
            Assert.Equal("candidate_email_unavailable", error.RootElement.GetProperty("code").GetString());
        }
        finally
        {
            if (Directory.Exists(sink))
            {
                foreach (var file in Directory.EnumerateFiles(sink))
                {
                    File.Delete(file);
                }

                Directory.Delete(sink);
            }
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task MessageFollowUpCanBeScheduledRescheduledAndCompletedByTheAssignedRecruiter()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var foreignHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applicationId = (await ReadAsync<CandidateApplicationDetail>(applied, cancellation)).Id;
        Authorize(client, hr);
        using var sent = await client.PostAsJsonAsync($"/api/v1/applications/{applicationId}/messages",
            new SendApplicationMessageRequest(null, "Follow up later", "Please confirm your availability."), Json, cancellation);
        var message = await ReadAsync<ApplicationMessage>(sent, cancellation);
        var path = $"/api/v1/messages/{message.Id}/follow-up";
        var due = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds());
        using var past = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(due.AddDays(-1)), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        using var created = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(due), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var original = await ReadAsync<MessageFollowUp>(created, cancellation);
        Assert.Equal(1, original.Version);
        using var duplicate = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(due), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var read = await client.GetAsync(path, cancellation);
        Assert.Equal(original, await ReadAsync<MessageFollowUp>(read, cancellation));
        using var myTasks = await client.GetAsync("/api/v1/me/tasks", cancellation);
        var task = Assert.Single((await ReadAsync<PagedResult<MyTask>>(myTasks, cancellation)).Items,
            row => row.Kind == MyTaskKind.FollowUpMessage);
        Assert.Equal(applicationId, task.EntityId);
        Assert.Equal(message.Id, task.MessageId);
        Assert.Equal(due, task.DueAt);

        Authorize(client, foreignHr);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Authorize(client, candidate);
        using var forbidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Authorize(client, hr);
        using var rescheduled = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(due.AddHours(1), 1), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<MessageFollowUp>(rescheduled, cancellation)).Version);
        using var stale = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(null, 1, Complete: true), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var completed = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(null, 2, Complete: true), Json, cancellation);
        var finished = await ReadAsync<MessageFollowUp>(completed, cancellation);
        Assert.Equal(3, finished.Version);
        Assert.NotNull(finished.CompletedAt);
        using var reopen = await client.PostAsJsonAsync(path, new SaveMessageFollowUpRequest(due, 3), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, reopen.StatusCode);
        using var after = await client.GetAsync("/api/v1/me/tasks", cancellation);
        Assert.DoesNotContain((await ReadAsync<PagedResult<MyTask>>(after, cancellation)).Items, row => row.Kind == MyTaskKind.FollowUpMessage);

        using var comment = await client.PostAsJsonAsync($"/api/v1/applications/{applicationId}/comments",
            new CreateApplicationCommentRequest("Private note", null), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);
        var timelinePath = $"/api/v1/applications/{applicationId}/communications/timeline";
        using var history = await client.GetAsync($"{timelinePath}?sort=occurredAt", cancellation);
        var timeline = await ReadAsync<PagedResult<CommunicationEvent>>(history, cancellation);
        Assert.Equal(new[]
        {
            CommunicationEventKind.MessageSent, CommunicationEventKind.FollowUpScheduled, CommunicationEventKind.FollowUpRescheduled,
            CommunicationEventKind.FollowUpCompleted, CommunicationEventKind.CommentAdded
        }, timeline.Items.Select(item => item.Kind));
        Assert.Equal(new int?[] { 1, 2, 3 }, timeline.Items.Where(row => row.Version.HasValue).Select(row => row.Version));
        using var paged = await client.GetAsync($"{timelinePath}?page=2&pageSize=1&sort=occurredAt", cancellation);
        var page = await ReadAsync<PagedResult<CommunicationEvent>>(paged, cancellation);
        Assert.Equal(5, page.Total);
        Assert.Equal(timeline.Items[1], Assert.Single(page.Items));
        Authorize(client, manager);
        using var managerHistory = await client.GetAsync(timelinePath, cancellation);
        Assert.Equal(CommunicationEventKind.CommentAdded,
            Assert.Single((await ReadAsync<PagedResult<CommunicationEvent>>(managerHistory, cancellation)).Items).Kind);
        Authorize(client, candidate);
        using var candidateHistory = await client.GetAsync(timelinePath, cancellation);
        var candidateEvent = Assert.Single((await ReadAsync<PagedResult<CommunicationEvent>>(candidateHistory, cancellation)).Items);
        Assert.Equal(message.Id, candidateEvent.ResourceId);
        Assert.Equal(CommunicationEventKind.MessageSent, candidateEvent.Kind);
        Assert.DoesNotContain("Private note", await candidateHistory.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);
        Authorize(client, foreignHr);
        using var foreignHistory = await client.GetAsync(timelinePath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignHistory.StatusCode);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InternalCommentsNotifyOnlyAssignedStaffAndNeverAppearInCandidateMessages()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var foreignHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applicationResponse = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applicationId = (await ReadAsync<CandidateApplicationDetail>(applicationResponse, cancellation)).Id;
        var path = $"/api/v1/applications/{applicationId}/comments";
        var managerId = manager.Context.MembershipId!.Value;
        const string note = "Internal review note for the hiring lead.";

        Authorize(client, hr);
        using var wrongTenant = await client.PostAsJsonAsync(path,
            new CreateApplicationCommentRequest(note, [managerId, foreignHr.Context.MembershipId!.Value]), Json, cancellation);
        using var unassigned = await client.PostAsJsonAsync(path,
            new CreateApplicationCommentRequest(note, [interviewer.Context.MembershipId!.Value]), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongTenant.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unassigned.StatusCode);
        using var created = await client.PostAsJsonAsync(path,
            new CreateApplicationCommentRequest(note, [managerId, managerId]), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var comment = await ReadAsync<ApplicationComment>(created, cancellation);
        Assert.Equal(hr.Context.MembershipId, comment.AuthorMembershipId);
        Assert.Equal(managerId, Assert.Single(comment.MentionMembershipIds));

        Authorize(client, manager);
        using var list = await client.GetAsync($"{path}?search=HIRING", cancellation);
        var page = await ReadAsync<PagedResult<ApplicationComment>>(list, cancellation);
        var listed = Assert.Single(page.Items);
        Assert.Equal(comment.Id, listed.Id);
        Assert.Equal(note, listed.Body);
        Assert.Equal(managerId, Assert.Single(listed.MentionMembershipIds));
        using var managerInbox = await client.GetAsync("/api/v1/notifications", cancellation);
        var notification = Assert.Single((await ReadAsync<PagedResult<Notification>>(managerInbox, cancellation)).Items);
        Assert.Equal(NotificationKind.ApplicationCommentMentioned, notification.Type);
        Assert.Equal(applicationId, notification.EntityId);
        Assert.DoesNotContain(note, notification.Body, StringComparison.Ordinal);
        using var managerComment = await client.PostAsJsonAsync(path, new CreateApplicationCommentRequest("Reviewed.", null), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, managerComment.StatusCode);

        Authorize(client, foreignHr);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Authorize(client, candidate);
        using var forbidden = await client.GetAsync(path, cancellation);
        using var forbiddenPost = await client.PostAsJsonAsync(path, new CreateApplicationCommentRequest("Candidate", null), Json, cancellation);
        using var candidateMessages = await client.GetAsync("/api/v1/me/messages", cancellation);
        using var candidateInbox = await client.GetAsync("/api/v1/notifications", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPost.StatusCode);
        Assert.Empty((await ReadAsync<PagedResult<ApplicationMessage>>(candidateMessages, cancellation)).Items);
        Assert.DoesNotContain((await ReadAsync<PagedResult<Notification>>(candidateInbox, cancellation)).Items,
            item => item.Type == NotificationKind.ApplicationCommentMentioned);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task ApplicationMessagesRenderOnceAndKeepRepliesInsideTheApplication()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var foreignHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        Authorize(client, null);
        const string name = "Name {{vacancyTitle}} <b>";
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("message-owner@example.invalid", password, name), Json, cancellation);
        var candidate = await ReadAsync<AuthResponse>(registration, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applicationId = (await ReadAsync<CandidateApplicationDetail>(submission, cancellation)).Id;
        var path = $"/api/v1/applications/{applicationId}/messages";
        Authorize(client, admin);
        const string templates = "/api/v1/templates/message";
        var draft = new MessageTemplateDraft("Contact", "Hello {{candidateName}}", "Role: {{vacancyTitle}}\nOrganization: {{organizationName}}");
        using var templateResponse = await client.PostAsJsonAsync(templates, draft, Json, cancellation);
        var template = await ReadAsync<MessageTemplateDetail>(templateResponse, cancellation);
        Authorize(client, hr);
        var request = new SendApplicationMessageRequest(new(template.Id, 1), null, null);
        using var emailUnavailable = await client.PostAsJsonAsync(path, request with { SendEmail = true }, Json, cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, emailUnavailable.StatusCode);
        using var wrongVersion = await client.PostAsJsonAsync(path, request with { Template = new(template.Id, 2) }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, wrongVersion.StatusCode);
        using var mixed = await client.PostAsJsonAsync(path, request with { Body = "Ignored text" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);
        using var sent = await client.PostAsJsonAsync(path, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        var message = await ReadAsync<ApplicationMessage>(sent, cancellation);
        Assert.Equal($"Hello {name}", message.Subject);
        Assert.StartsWith($"Role: {vacancy.Title}\nOrganization: ", message.Body);
        var deliveryPath = $"/api/v1/messages/{message.Id}/delivery";
        var replyPath = $"/api/v1/messages/{message.Id}/reply";
        using var delivery = await client.GetAsync(deliveryPath, cancellation);
        Assert.Equal(new(message.Id, "inApp", "delivered", message.CreatedAt),
            await ReadAsync<ApplicationMessageDelivery>(delivery, cancellation));
        using var sameDirection = await client.PostAsJsonAsync(replyPath, new ReplyToMessageRequest("Same direction"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, sameDirection.StatusCode);
        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{templates}/{template.Id}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);

        Authorize(client, outsider);
        using var outsidersInbox = await client.GetAsync("/api/v1/me/messages", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<ApplicationMessage>>(outsidersInbox, cancellation)).Items);
        using var outsidersReply = await client.PostAsJsonAsync(replyPath, new ReplyToMessageRequest("Outsider"), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, outsidersReply.StatusCode);
        Authorize(client, foreignHr);
        using var foreignList = await client.GetAsync(path, cancellation);
        using var foreignDelivery = await client.GetAsync(deliveryPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignList.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignDelivery.StatusCode);
        Authorize(client, manager);
        using var managerList = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerList.StatusCode);

        Authorize(client, candidate);
        using var inbox = await client.GetAsync("/api/v1/me/messages?search=hello", cancellation);
        Assert.Equal(message, Assert.Single((await ReadAsync<PagedResult<ApplicationMessage>>(inbox, cancellation)).Items));
        const string answer = "Thank you. I am available.";
        using var reply = await client.PostAsJsonAsync(replyPath, new ReplyToMessageRequest(answer), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, reply.StatusCode);
        var response = await ReadAsync<ApplicationMessage>(reply, cancellation);
        Assert.Equal(message.Id, response.ReplyToId);
        Assert.Equal(ApplicationMessageDirection.ToRecruiter, response.Direction);
        Assert.Equal(answer, response.Body);
        Authorize(client, hr);
        using var thread = await client.GetAsync($"{path}?sort=createdAt", cancellation);
        Assert.Equal(new[] { message, response }, (await ReadAsync<PagedResult<ApplicationMessage>>(thread, cancellation)).Items);
        using var follow = await client.PostAsJsonAsync($"/api/v1/messages/{response.Id}/reply",
            new ReplyToMessageRequest("See you there."), Json, cancellation);
        Assert.Equal(ApplicationMessageDirection.ToCandidate, (await ReadAsync<ApplicationMessage>(follow, cancellation)).Direction);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var sender = await database.Database.SqlQuery<Guid>($"""
            SELECT sender_membership_id AS "Value" FROM application_messages WHERE id = {message.Id}
            """).SingleAsync(cancellation);
        Assert.Equal(hr.Context.MembershipId, sender);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task MessageTemplatesPreserveVersionsAndRejectUnknownPlaceholdersAcrossTenantBoundaries()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        const string path = "/api/v1/templates/message";
        var draft = new MessageTemplateDraft("Screening invitation", "Hello {{candidateName}}",
            "{{organizationName}} would like to discuss {{vacancyTitle}}.");
        Authorize(client, admin);
        using var unknown = await client.PostAsJsonAsync(path, draft with { Body = "{{candidateEmail}}" }, Json, cancellation);
        using var unclosed = await client.PostAsJsonAsync(path, draft with { Subject = "{{candidateName" }, Json, cancellation);
        using var multiline = await client.PostAsJsonAsync(path, draft with { Subject = "Hello\nnext line" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unclosed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, multiline.StatusCode);
        using var created = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await ReadAsync<MessageTemplateDetail>(created, cancellation);
        Assert.Equal(1, first.Version);
        Assert.Equal(draft, first.Draft);
        var detailPath = $"{path}/{first.Id}";
        var revised = draft with { Subject = "Interview for {{vacancyTitle}}" };
        using var updated = await client.PatchAsJsonAsync(detailPath, new UpdateMessageTemplateRequest(1, revised), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<MessageTemplateDetail>(updated, cancellation)).Version);
        using var stale = await client.PatchAsJsonAsync(detailPath, new UpdateMessageTemplateRequest(1, draft), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        Authorize(client, hr);
        using var history = await client.GetAsync($"{detailPath}?version=1", cancellation);
        Assert.Equal(first, await ReadAsync<MessageTemplateDetail>(history, cancellation));
        using var list = await client.GetAsync($"{path}?pageSize=1&search=screening&sort=updatedAt", cancellation);
        Assert.Equal(first.Id, Assert.Single((await ReadAsync<PagedResult<MessageTemplateSummary>>(list, cancellation)).Items).Id);
        using var staffWrite = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, staffWrite.StatusCode);
        Authorize(client, outsider);
        using var hidden = await client.GetAsync(detailPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var foreignList = await client.GetAsync(path, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<MessageTemplateSummary>>(foreignList, cancellation)).Items);
        Authorize(client, candidate);
        using var denied = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{detailPath}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var archiveDetail = await client.GetAsync(detailPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, archiveDetail.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(3, await database.SecurityEvents.CountAsync(row => row.OrganizationId == admin.Context.OrganizationId
            && row.Code.StartsWith("message_template_"), cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateResumesStayInQuarantineAndMetadataIsVisibleOnlyToTheirOwner()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var configured = Configure(application, postgres, mailbox);
        var quarantine = new TestDocumentQuarantine();
        await using var factory = configured.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IDocumentQuarantine>(quarantine)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var otherHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        Authorize(client, null);
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("other-document-owner@example.invalid", password, "Other candidate"), Json, cancellation);
        var otherCandidate = await ReadAsync<AuthResponse>(registration, cancellation);
        var pdf = "%PDF-1.7\n%%EOF\n"u8.ToArray();

        async Task<HttpResponseMessage> UploadAsync(Guid ownerId, string fileName, byte[] bytes, string purpose = "resume")
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(bytes), "file", fileName);
            content.Add(new StringContent(ownerId.ToString()), "ownerId");
            content.Add(new StringContent(purpose), "purpose");
            return await client.PostAsync("/api/v1/documents", content, cancellation);
        }

        using var unauthenticated = await UploadAsync(candidate.User.Id, "resume.pdf", pdf);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Authorize(client, candidate);
        using var wrongOwner = await UploadAsync(otherCandidate.User.Id, "resume.pdf", pdf);
        using var wrongFormat = await UploadAsync(candidate.User.Id, "resume.docx", pdf);
        using var wrongPurpose = await UploadAsync(candidate.User.Id, "resume.pdf", pdf, "identity");
        var oversized = new byte[IDocuments.MaxFileSize + 1];
        using var tooLarge = await UploadAsync(candidate.User.Id, "resume.pdf", oversized);
        Assert.Equal(HttpStatusCode.Forbidden, wrongOwner.StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongFormat.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongPurpose.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Empty(quarantine.Objects);

        using var uploaded = await UploadAsync(candidate.User.Id, "resume.pdf", pdf);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var metadata = await ReadAsync<DocumentMetadata>(uploaded, cancellation);
        Assert.Equal(DocumentScanStatus.Pending, metadata.ScanStatus);
        Assert.Equal("application/pdf", metadata.MediaType);
        Assert.Equal(pdf.LongLength, metadata.Size);
        var item = Assert.Single(quarantine.Objects);
        Assert.NotEqual(metadata.Id, item.Key);
        Assert.Equal(pdf, item.Value);
        var location = Assert.IsType<Uri>(uploaded.Headers.Location);
        using var detail = await client.GetAsync(location, cancellation);
        Assert.Equal(metadata, await ReadAsync<DocumentMetadata>(detail, cancellation));
        Assert.True(detail.Headers.CacheControl?.NoStore);
        using var list = await client.GetAsync("/api/v1/me/documents?pageSize=1", cancellation);
        var page = await ReadAsync<PagedResult<DocumentMetadata>>(list, cancellation);
        Assert.Equal(metadata, Assert.Single(page.Items));
        Assert.Equal(1, page.Total);
        using var download = await client.GetAsync($"/api/v1/documents/{metadata.Id}/download", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, download.StatusCode);

        foreach (var outsider in new[] { otherCandidate, hr, otherHr })
        {
            Authorize(client, outsider);
            using var hidden = await client.GetAsync(location, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        using var staffUpload = await UploadAsync(otherHr.User.Id, "resume.pdf", pdf);
        Assert.Equal(HttpStatusCode.Forbidden, staffUpload.StatusCode);
        Authorize(client, otherCandidate);
        using var otherList = await client.GetAsync("/api/v1/me/documents", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<DocumentMetadata>>(otherList, cancellation)).Items);

        quarantine.IsAvailable = false;
        Authorize(client, candidate);
        using var unavailable = await UploadAsync(candidate.User.Id, "resume.pdf", pdf);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var auditActor = await database.Database.SqlQuery<Guid>($"""
            SELECT actor_id AS "Value" FROM document_events
            WHERE document_id = {metadata.Id} AND code = 'document_quarantined'
            """).SingleAsync(cancellation);
        Assert.Equal(candidate.User.Id, auditActor);
    }

    private sealed class TestDocumentQuarantine : IDocumentQuarantine
    {
        public bool IsAvailable { get; set; } = true;
        public bool CanDelete { get; set; } = true;
        public TaskCompletionSource FailedDelete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentDictionary<Guid, byte[]> Objects { get; } = [];

        public async Task<bool> StoreAsync(Guid key, Stream content, CancellationToken cancellationToken)
        {
            if (!IsAvailable)
            {
                return false;
            }

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            return Objects.TryAdd(key, buffer.ToArray());
        }

        public Task<byte[]?> ReadAsync(Guid key, int size, CancellationToken cancellationToken) =>
            Task.FromResult<byte[]?>(IsAvailable && Objects.TryGetValue(key, out var content) && content.Length == size ? content : null);

        public Task<bool> DeleteAsync(Guid key, CancellationToken cancellationToken)
        {
            if (!CanDelete)
            {
                FailedDelete.TrySetResult();
                return Task.FromResult(false);
            }

            Objects.TryRemove(key, out _);
            return Task.FromResult(true);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task DocumentWorkerUnlocksOnlyCleanBytesAndDownloadChecksOwnerAndIntegrity()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var configured = Configure(application, postgres, mailbox);
        var quarantine = new TestDocumentQuarantine();
        await using var factory = configured.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Documents:Scanner:Host"] = "test-scanner",
                ["Documents:ResumeRetentionDays"] = "90"
            }))
            .ConfigureServices(services =>
            {
                services.AddSingleton<IDocumentQuarantine>(quarantine);
                services.AddSingleton<IDocumentScanner, TestDocumentScanner>();
            }));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        Authorize(client, candidate);

        async Task<Uri> UploadAsync(string fileName, byte[] bytes)
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(bytes), "file", fileName);
            content.Add(new StringContent(candidate.User.Id.ToString()), "ownerId");
            content.Add(new StringContent("resume"), "purpose");
            using var uploaded = await client.PostAsync("/api/v1/documents", content, cancellation);
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            return Assert.IsType<Uri>(uploaded.Headers.Location);
        }

        var cleanBytes = "%PDF-1.7\nclean fixture\n"u8.ToArray();
        var rejectedBytes = "%PDF-1.7\nblocked fixture\n"u8.ToArray();
        var cleanPath = await UploadAsync("clean.pdf", cleanBytes);
        var blockedPath = await UploadAsync("blocked.pdf", rejectedBytes);
        async Task WaitForScanAsync(Uri path, DocumentScanStatus expected)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            while (true)
            {
                using var detail = await client.GetAsync(path, deadline.Token);
                var metadata = await ReadAsync<DocumentMetadata>(detail, deadline.Token);
                if (metadata.ScanStatus != DocumentScanStatus.Pending)
                {
                    Assert.Equal(expected, metadata.ScanStatus);
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
            }
        }

        await WaitForScanAsync(cleanPath, DocumentScanStatus.Clean);
        await WaitForScanAsync(blockedPath, DocumentScanStatus.Infected);
        using var blocked = await client.GetAsync($"{blockedPath}/download", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        using var download = await client.GetAsync($"{cleanPath}/download", cancellation);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(cleanBytes, await download.Content.ReadAsByteArrayAsync(cancellation));
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(download.Headers.CacheControl?.NoStore);
        Authorize(client, hr);
        using var forbidden = await client.GetAsync($"{cleanPath}/download", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        using var forbiddenDelete = await client.DeleteAsync(cleanPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, forbiddenDelete.StatusCode);
        Authorize(client, candidate);
        var cleanKey = quarantine.Objects.Single(item => item.Value.SequenceEqual(cleanBytes)).Key;
        quarantine.Objects[cleanKey] = new byte[cleanBytes.Length];
        using var corrupted = await client.GetAsync($"{cleanPath}/download", cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, corrupted.StatusCode);

        quarantine.CanDelete = false;
        using var deleted = await client.DeleteAsync(cleanPath, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var removed = await client.GetAsync(cleanPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
        Assert.Contains(cleanKey, quarantine.Objects.Keys);

        var blockedKey = quarantine.Objects.Single(item => item.Value.SequenceEqual(rejectedBytes)).Key;
        var cleanId = Guid.Parse(cleanPath.Segments[^1]);
        var blockedId = Guid.Parse(blockedPath.Segments[^1]);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        using var deleteDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deleteDeadline.CancelAfter(TimeSpan.FromSeconds(15));
        await quarantine.FailedDelete.Task.WaitAsync(deleteDeadline.Token);
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE documents SET created_at = now() - interval '91 days' WHERE id = {blockedId}
            """, cancellation);
        quarantine.CanDelete = true;
        while (quarantine.Objects.ContainsKey(cleanKey) || quarantine.Objects.ContainsKey(blockedKey))
        {
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE document_deletions SET next_attempt_at = now() WHERE document_id = {cleanId}
                    AND next_attempt_at > now() + interval '30 seconds'
                """, deleteDeadline.Token);
            await Task.Delay(TimeSpan.FromMilliseconds(200), deleteDeadline.Token);
        }

        using var expired = await client.GetAsync(blockedPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
    }

    private sealed class TestDocumentScanner : IDocumentScanner
    {
        public Task<DocumentScanStatus> ScanAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            Task.FromResult(content.Span.EndsWith("blocked fixture\n"u8)
                ? DocumentScanStatus.Infected : DocumentScanStatus.Clean);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InvitationMeAndAuditRespectRoleAndTenantBoundaries()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var demoPassword = Password();
        await PrepareAsync(factory, demoPassword, cancellation);
        using var client = factory.CreateClient();

        var roles = new[] { (UserRole.Candidate, "candidate"), (UserRole.Hr, "hr"), (UserRole.HiringManager, "manager"),
            (UserRole.Interviewer, "interviewer"), (UserRole.Admin, "admin") };
        var identities = new Dictionary<UserRole, AuthResponse>();
        foreach (var (role, account) in roles)
        {
            var identity = await LoginAsync(client, $"{account}@example.invalid", demoPassword, cancellation);
            identities[role] = identity;
            Authorize(client, identity);
            using var response = await client.GetAsync("/api/v1/me", cancellation);
            var me = await ReadAsync<MyAccount>(response, cancellation);
            Assert.Equal(identity.User, me.User);
            Assert.Equal(identity.Context.OrganizationId, me.Context.OrganizationId);
            Assert.Equal(identity.Context.MembershipId, me.Context.MembershipId);
            Assert.Equal(role, me.Context.Role);
            Assert.Equal(identity.Context.Permissions, me.Context.Permissions);
            Assert.Contains("session.logout", me.AllowedActions);
            Assert.True(response.Headers.CacheControl?.NoStore);

            using var organizations = await client.GetAsync("/api/v1/organizations", cancellation);
            using var audit = await client.GetAsync("/api/v1/security-events", cancellation);
            Assert.Equal(role == UserRole.Candidate ? HttpStatusCode.Forbidden : HttpStatusCode.OK, organizations.StatusCode);
            Assert.Equal(role == UserRole.Admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden, audit.StatusCode);
            if (role != UserRole.Candidate)
            {
                var page = await ReadAsync<PagedResult<OrganizationSummary>>(organizations, cancellation);
                Assert.Equal(me.Context.OrganizationId, Assert.Single(page.Items).Id);
            }
        }

        var second = await LoginAsync(client, "second-hr@example.invalid", demoPassword, cancellation);
        var org = identities[UserRole.Admin].Context.OrganizationId!.Value;
        var otherOrg = second.Context.OrganizationId!.Value;
        Assert.NotEqual(org, otherOrg);
        var invite = new InviteStaffRequest("new-staff@example.invalid", UserRole.Interviewer);

        Authorize(client, identities[UserRole.Hr]);
        using var forbidden = await client.PostAsJsonAsync($"/api/v1/organizations/{org}/invitations", invite, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Authorize(client, second);
        using var hidden = await client.GetAsync($"/api/v1/organizations/{org}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Authorize(client, identities[UserRole.Admin]);
        using var crossInvite = await client.PostAsJsonAsync($"/api/v1/organizations/{otherOrg}/invitations", invite, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, crossInvite.StatusCode);
        using var elevate = await client.PostAsJsonAsync($"/api/v1/organizations/{org}/invitations",
            invite with { Role = UserRole.Admin }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, elevate.StatusCode);
        Assert.Empty(mailbox.Messages());

        using var created = await client.PostAsJsonAsync($"/api/v1/organizations/{org}/invitations", invite, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var receipt = await ReadAsync<InvitationReceipt>(created, cancellation);
        var delivered = Assert.Single(mailbox.Messages());
        Assert.Equal(receipt.ExpiresAt, delivered.ExpiresAt);
        Assert.Equal(invite.Email, delivered.Recipient);

        Authorize(client, null);
        var request = new AcceptInvitationRequest(delivered.Token, Password(), "New Interviewer");
        var attempts = await Task.WhenAll(
            client.PostAsJsonAsync("/api/v1/auth/accept-invitation", request, cancellation),
            client.PostAsJsonAsync("/api/v1/auth/accept-invitation", request, cancellation));
        using var accepted = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.OK);
        using var rejected = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.BadRequest);
        var invited = await ReadAsync<AuthResponse>(accepted, cancellation);
        Assert.Equal(UserRole.Interviewer, invited.Context.Role);
        Assert.Equal(org, invited.Context.OrganizationId);
        Authorize(client, invited);
        using var list = await client.GetAsync("/api/v1/me/memberships", cancellation);
        Assert.Equal(org, Assert.Single((await ReadAsync<PagedResult<MembershipSummary>>(list, cancellation)).Items).OrganizationId);

        Authorize(client, identities[UserRole.Admin]);
        using var result = await client.GetAsync("/api/v1/security-events", cancellation);
        var events = (await ReadAsync<PagedResult<SecurityEventSummary>>(result, cancellation)).Items;
        Assert.Contains(events, row => row.Code == "invitation_created" && row.Succeeded && row.TraceId is { Length: 32 });
        Assert.Contains(events, row => row.Code == "invitation_accepted" && row.UserId == invited.User.Id);
        Assert.DoesNotContain(events, row => row.UserId == second.User.Id);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var grant = await database.AccountGrants.SingleAsync(cancellation);
        Assert.Equal(64, grant.Hash.Length);
        Assert.False(string.Equals(delivered.Token, grant.Hash, StringComparison.Ordinal));
        Assert.NotNull(grant.ConsumedAt);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task PasswordResetIsGenericAndOneTimeAndRevokesAllExistingSessions()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var demoPassword = Password();
        await PrepareAsync(factory, demoPassword, cancellation);
        using var client = factory.CreateClient();
        const string email = "candidate@example.invalid";

        var old = await LoginAsync(client, email, demoPassword, cancellation);
        using var unknown = await client.PostAsJsonAsync("/api/v1/auth/forgot-password",
            new ForgotPasswordRequest("unknown@example.invalid"), cancellation);
        Assert.Equal(HttpStatusCode.NoContent, unknown.StatusCode);
        Assert.Empty(mailbox.Messages());

        using var requested = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(email), cancellation);
        Assert.Equal(unknown.StatusCode, requested.StatusCode);
        var message = Assert.Single(mailbox.Messages());
        Assert.Equal("password_reset", message.Kind);
        var nextPassword = Password();
        var request = new ResetPasswordRequest(message.Token, nextPassword);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync("/api/v1/auth/reset-password", request, cancellation),
            client.PostAsJsonAsync("/api/v1/auth/reset-password", request, cancellation));
        using var accepted = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.NoContent);
        using var replay = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.BadRequest);

        Authorize(client, old);
        using var revoked = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Authorize(client, null);
        using var refresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(old.RefreshToken), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using var wrong = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, demoPassword), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(old.User.Id, (await LoginAsync(client, email, nextPassword, cancellation)).User.Id);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Single(await database.SecurityEvents.Where(row => row.Code == "password_reset_completed").ToArrayAsync(cancellation));
        Assert.Single(await database.SecurityEvents.Where(row => row.Code == "password_reset_rejected").ToArrayAsync(cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task DepartmentsEnforceTenantScopeHierarchyAndVersion()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();

        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var other = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var north = admin.Context.OrganizationId!.Value;
        var south = other.Context.OrganizationId!.Value;
        var southAdminId = Guid.NewGuid();
        var southMembershipId = Guid.NewGuid();
        await using (var setup = factory.Services.CreateAsyncScope())
        {
            var database = setup.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.Memberships.Add(new Membership(southAdminId, south, other.User.Id, UserRole.Admin));
            database.Memberships.Add(new Membership(southMembershipId, south, admin.User.Id, UserRole.Interviewer));
            await database.SaveChangesAsync(cancellation);
        }

        // An account with several memberships can enter with its least-privileged available role.
        var defaultContext = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        Assert.Equal(southMembershipId, defaultContext.Context.MembershipId);
        using var southLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest("second-hr@example.invalid", password, southAdminId), cancellation);
        var southAdmin = await ReadAsync<AuthResponse>(southLogin, cancellation);
        Authorize(client, southAdmin);
        var southParent = await CreateDepartmentAsync(south, "South parent", null);

        Authorize(client, admin);
        using var crossList = await client.GetAsync($"/api/v1/organizations/{south}/departments", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, crossList.StatusCode);
        using var foreignParent = await client.PostAsJsonAsync($"/api/v1/organizations/{north}/departments",
            new CreateDepartmentRequest("Foreign parent", southParent.Id), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, foreignParent.StatusCode);
        var root = await CreateDepartmentAsync(north, "North root", null);
        var child = await CreateDepartmentAsync(north, "North child", root.Id);

        var northDepartmentPath = $"/api/v1/organizations/{north}/departments";
        using var cycle = await client.PatchAsJsonAsync($"{northDepartmentPath}/{root.Id}",
            new UpdateDepartmentRequest("Cycle", child.Id, root.Version), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, cycle.StatusCode);
        Assert.Equal("department_cycle", (await cycle.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());

        var changes = await Task.WhenAll(
            client.PatchAsJsonAsync($"{northDepartmentPath}/{child.Id}",
                new UpdateDepartmentRequest("Changed first", root.Id, child.Version), cancellation),
            client.PatchAsJsonAsync($"{northDepartmentPath}/{child.Id}",
                new UpdateDepartmentRequest("Changed second", root.Id, child.Version), cancellation));
        using var updated = Assert.Single(changes, response => response.StatusCode == HttpStatusCode.OK);
        using var stale = Assert.Single(changes, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await ReadAsync<DepartmentSummary>(updated, cancellation)).Version);
        Assert.Equal("version_conflict", (await stale.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());

        using var organization = await client.PatchAsJsonAsync($"/api/v1/organizations/{north}",
            new UpdateOrganizationRequest("Renamed North", 1), cancellation);
        Assert.Equal(2, (await ReadAsync<OrganizationSummary>(organization, cancellation)).Version);

        using var switched = await client.PostAsJsonAsync("/api/v1/auth/switch-context", new SwitchContextRequest(southMembershipId), cancellation);
        var southContext = await ReadAsync<AuthResponse>(switched, cancellation);
        Assert.Equal(UserRole.Interviewer, southContext.Context.Role);
        using var rejectedOldContext = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, rejectedOldContext.StatusCode);
        Authorize(client, southContext);
        using var southList = await client.GetAsync($"/api/v1/organizations/{south}/departments", cancellation);
        Assert.Equal(southParent.Id, Assert.Single((await ReadAsync<PagedResult<DepartmentSummary>>(southList, cancellation)).Items).Id);
        using var forbidden = await client.PostAsJsonAsync($"/api/v1/organizations/{south}/departments",
            new CreateDepartmentRequest("Not allowed", null), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        async Task<DepartmentSummary> CreateDepartmentAsync(Guid organizationId, string name, Guid? parentId)
        {
            using var result = await client.PostAsJsonAsync($"/api/v1/organizations/{organizationId}/departments",
                new CreateDepartmentRequest(name, parentId), cancellation);
            Assert.Equal(HttpStatusCode.Created, result.StatusCode);
            return await ReadAsync<DepartmentSummary>(result, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task TenantCatalogsExposeOnlyScopedRecordsAndEnforceVersions()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();

        var administrator = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var home = administrator.Context.OrganizationId!.Value;
        var foreign = outsider.Context.OrganizationId!.Value;

        foreach (var category in new[] { "legal-entities", "brands", "regions" })
        {
            var path = $"/api/v1/organizations/{home}/{category}";
            Authorize(client, administrator);
            using var created = await client.PostAsJsonAsync(path, new CreateCatalogEntryRequest("Synthetic reference", "TEST"), cancellation);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var entry = await ReadAsync<CatalogEntrySummary>(created, cancellation);
            using var changed = await client.PatchAsJsonAsync($"{path}/{entry.Id}",
                new UpdateCatalogEntryRequest("Updated reference", null, entry.Version), cancellation);
            var revision = await ReadAsync<CatalogEntrySummary>(changed, cancellation);
            Assert.Equal(2, revision.Version);
            Assert.Null(revision.Code);
            using var stale = await client.PatchAsJsonAsync($"{path}/{entry.Id}",
                new UpdateCatalogEntryRequest("Stale reference", "IGNORED", entry.Version), cancellation);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

            Authorize(client, hr);
            using var visible = await client.GetAsync(path, cancellation);
            Assert.Equal(entry.Id, Assert.Single((await ReadAsync<PagedResult<CatalogEntrySummary>>(visible, cancellation)).Items).Id);
            using var denied = await client.PostAsJsonAsync(path, new CreateCatalogEntryRequest("Denied", null), cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

            Authorize(client, outsider);
            using var outsideList = await client.GetAsync(path, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, outsideList.StatusCode);
            using var ownEmpty = await client.GetAsync($"/api/v1/organizations/{foreign}/{category}", cancellation);
            Assert.Empty((await ReadAsync<PagedResult<CatalogEntrySummary>>(ownEmpty, cancellation)).Items);
        }

        Authorize(client, administrator);
        using var members = await client.GetAsync($"/api/v1/organizations/{home}/memberships", cancellation);
        var page = await ReadAsync<PagedResult<OrganizationMembershipSummary>>(members, cancellation);
        Assert.Equal(4, page.Total);
        Assert.DoesNotContain(page.Items, item => item.UserId == outsider.User.Id);
        using var unknownMembers = await client.GetAsync($"/api/v1/organizations/{foreign}/memberships", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unknownMembers.StatusCode);
        Authorize(client, hr);
        using var deniedMembers = await client.GetAsync($"/api/v1/organizations/{home}/memberships", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, deniedMembers.StatusCode);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task MembershipMutationsRevokeOnlyAffectedSessionsAndConstrainDepartmentReads()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();

        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var org = admin.Context.OrganizationId!.Value;
        var membership = hr.Context.MembershipId!.Value;
        var basePath = $"/api/v1/organizations/{org}";
        var outsideMembership = outsider.Context.MembershipId!.Value;

        Authorize(client, admin);
        using var foreign = await client.DeleteAsync($"{basePath}/memberships/{outsideMembership}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var outsideUser = await client.PostAsJsonAsync($"{basePath}/memberships",
            new CreateMembershipRequest(outsider.User.Id, UserRole.Interviewer), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, outsideUser.StatusCode);
        using var elevation = await client.PostAsJsonAsync($"{basePath}/memberships",
            new CreateMembershipRequest(hr.User.Id, UserRole.Admin), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, elevation.StatusCode);

        var ancestor = await CreateDepartment("Ancestor", null);
        var branch = await CreateDepartment("Scope", ancestor.Id);
        var leaf = await CreateDepartment("Descendant", branch.Id);
        await CreateDepartment("Sibling", ancestor.Id);

        using var grant = await client.PostAsJsonAsync($"{basePath}/memberships",
            new CreateMembershipRequest(hr.User.Id, UserRole.Interviewer), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, grant.StatusCode);
        using var duplicate = await client.PostAsJsonAsync($"{basePath}/memberships",
            new CreateMembershipRequest(hr.User.Id, UserRole.Interviewer), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var scopeChange = await client.PatchAsJsonAsync($"{basePath}/memberships/{membership}",
            new UpdateMembershipRequest(UserRole.Hr, branch.Id, 1), Json, cancellation);
        var updated = await ReadAsync<OrganizationMembershipSummary>(scopeChange, cancellation);
        Assert.Equal(branch.Id, updated.DepartmentId);
        Assert.Equal(2, updated.Version);
        using var stale = await client.PatchAsJsonAsync($"{basePath}/memberships/{membership}",
            new UpdateMembershipRequest(UserRole.Hr, null, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        Authorize(client, hr);
        using var oldAccess = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);
        Authorize(client, null);
        using var oldRefresh = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(hr.RefreshToken), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
        var scoped = await LoginAsync(client, "hr@example.invalid", password, cancellation, membership);
        Assert.Equal(branch.Id, scoped.Context.DepartmentId);
        Authorize(client, scoped);
        using var departments = await client.GetAsync($"{basePath}/departments", cancellation);
        var rows = (await ReadAsync<PagedResult<DepartmentSummary>>(departments, cancellation)).Items;
        Assert.Equal(2, rows.Count);
        Assert.Null(Assert.Single(rows, row => row.Id == branch.Id).ParentId);
        Assert.Equal(branch.Id, Assert.Single(rows, row => row.Id == leaf.Id).ParentId);

        Authorize(client, admin);
        using var issued = await client.PostAsJsonAsync($"{basePath}/invitations",
            new InviteStaffRequest("hr@example.invalid", UserRole.Hr), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var previousInvitation = Assert.Single(mailbox.Messages());

        using var revoked = await client.DeleteAsync($"{basePath}/memberships/{membership}", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Authorize(client, scoped);
        using var removedAccess = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, removedAccess.StatusCode);

        var otherRole = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        Assert.Equal(UserRole.Interviewer, otherRole.Context.Role);
        Authorize(client, otherRole);
        using var myMemberships = await client.GetAsync("/api/v1/me/memberships", cancellation);
        Assert.Equal(UserRole.Interviewer, Assert.Single((await ReadAsync<PagedResult<MembershipSummary>>(myMemberships, cancellation)).Items).Role);
        Authorize(client, null);
        using var retiredGrant = await client.PostAsJsonAsync("/api/v1/auth/accept-invitation",
            new AcceptInvitationRequest(previousInvitation.Token, password, "Demo HR"), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, retiredGrant.StatusCode);

        async Task<DepartmentSummary> CreateDepartment(string name, Guid? parentId)
        {
            using var response = await client.PostAsJsonAsync($"{basePath}/departments", new CreateDepartmentRequest(name, parentId), cancellation);
            return await ReadAsync<DepartmentSummary>(response, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task OnlyAnExplicitProvisionerCanCreateAnOrganizationAndEnterItsContext()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var defaultFactory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(defaultFactory, password, cancellation);
        using var defaultClient = defaultFactory.CreateClient();
        var admin = await LoginAsync(defaultClient, "admin@example.invalid", password, cancellation);
        Authorize(defaultClient, admin);
        using var denied = await defaultClient.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest("Not provisioned"), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        await using var factory = defaultFactory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OrganizationProvisioning:UserIds:0"] = admin.User.Id.ToString()
            })));
        using var client = factory.CreateClient();
        var provisioner = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        Assert.Contains(AccountPermissions.ProvisionOrganization, provisioner.Context.Permissions);
        Authorize(client, provisioner);
        using var created = await client.PostAsJsonAsync("/api/v1/organizations", new CreateOrganizationRequest("Provisioned Organization"), cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var organization = await ReadAsync<OrganizationSummary>(created, cancellation);
        using var outsideContext = await client.GetAsync($"/api/v1/organizations/{organization.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, outsideContext.StatusCode);
        using var memberships = await client.GetAsync("/api/v1/me/memberships", cancellation);
        var choices = await ReadAsync<PagedResult<MembershipSummary>>(memberships, cancellation);
        var newMembership = Assert.Single(choices.Items, row => row.OrganizationId == organization.Id);
        using var switched = await client.PostAsJsonAsync("/api/v1/auth/switch-context", new SwitchContextRequest(newMembership.Id), cancellation);
        var context = await ReadAsync<AuthResponse>(switched, cancellation);
        Assert.Equal(organization.Id, context.Context.OrganizationId);
        Assert.Equal(UserRole.Admin, context.Context.Role);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task UsersCanUpdateOnlyTheirOwnWhitelistedProfileAndPreferences()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();

        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        Authorize(client, candidate);
        using var unexpected = await client.PatchAsJsonAsync("/api/v1/me",
            new { displayName = "Attempted escalation", role = "admin", userId = hr.User.Id }, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, unexpected.StatusCode);

        using var changed = await client.PatchAsJsonAsync("/api/v1/me", new UpdateMyProfileRequest("  New Candidate Name  "), cancellation);
        var profile = await ReadAsync<MyAccount>(changed, cancellation);
        Assert.Equal("New Candidate Name", profile.User.DisplayName);
        Assert.Equal(candidate.User.Id, profile.User.Id);
        Assert.Equal(UserRole.Candidate, profile.Context.Role);
        Assert.Contains("profile.update", profile.AllowedActions);
        Assert.Contains("preferences.update", profile.AllowedActions);
        Assert.True(changed.Headers.CacheControl?.NoStore);

        using var defaultResponse = await client.GetAsync("/api/v1/me/preferences", cancellation);
        var defaults = await ReadAsync<MyPreferences>(defaultResponse, cancellation);
        Assert.Equal(new MyPreferences("ru", "Etc/UTC", false, false), defaults);
        using var invalid = await client.PatchAsJsonAsync("/api/v1/me/preferences",
            new UpdateMyPreferencesRequest(TimeZone: "Unknown/InvalidZone"), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var updates = await Task.WhenAll(
            client.PatchAsJsonAsync("/api/v1/me/preferences", new UpdateMyPreferencesRequest("kk", "Asia/Qyzylorda"), cancellation),
            client.PatchAsJsonAsync("/api/v1/me/preferences", new UpdateMyPreferencesRequest(PushEnabled: true), cancellation));
        using var localeUpdate = updates[0];
        using var pushUpdate = updates[1];
        Assert.Equal(HttpStatusCode.OK, localeUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, pushUpdate.StatusCode);
        using var currentResponse = await client.GetAsync("/api/v1/me/preferences", cancellation);
        Assert.Equal(new MyPreferences("kk", "Asia/Qyzylorda", true, false),
            await ReadAsync<MyPreferences>(currentResponse, cancellation));

        Authorize(client, hr);
        using var unaffected = await client.GetAsync("/api/v1/me/preferences", cancellation);
        Assert.Equal(defaults, await ReadAsync<MyPreferences>(unaffected, cancellation));
        using var hrProfile = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Equal(hr.User, (await ReadAsync<MyAccount>(hrProfile, cancellation)).User);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateMetadataAndConsentHistoryArePrivateAndRevocationIsIdempotent()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var baseFactory = Configure(application, postgres, mailbox);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConsentPolicies:recruitment"] = "v1" })));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);

        Authorize(client, candidate);
        using var missing = await client.PatchAsJsonAsync("/api/v1/me",
            new { candidateProfile = new { phone = "+77001234567" } }, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        var update = new UpdateMyProfileRequest(null, new CandidateProfileUpdate("+77001234567", "Synthetic resume"));
        using var profile = await client.PatchAsJsonAsync("/api/v1/me", update, cancellation);
        var own = await ReadAsync<MyAccount>(profile, cancellation);
        Assert.Equal(candidate.User.Id, own.User.Id);
        var saved = Assert.IsType<CandidateProfileSummary>(own.CandidateProfile);
        Assert.Equal("+77001234567", saved.Phone);
        Assert.Equal("Synthetic resume", saved.ResumeTitle);
        Assert.NotNull(saved.ResumeUpdatedAt);

        using var outdated = await client.PostAsJsonAsync("/api/v1/me/consents", new GrantConsentRequest("recruitment", "old"), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);
        var request = new GrantConsentRequest("recruitment", "v1");
        using var granted = await client.PostAsJsonAsync("/api/v1/me/consents", request, cancellation);
        Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        var consent = await ReadAsync<ConsentSummary>(granted, cancellation);
        using var duplicate = await client.PostAsJsonAsync("/api/v1/me/consents", request, cancellation);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Equal(consent.Id, (await ReadAsync<ConsentSummary>(duplicate, cancellation)).Id);

        Authorize(client, hr);
        using var foreignProfile = await client.PatchAsJsonAsync("/api/v1/me", update, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, foreignProfile.StatusCode);
        using var staffMe = await client.GetAsync("/api/v1/me", cancellation);
        Assert.Null((await ReadAsync<MyAccount>(staffMe, cancellation)).CandidateProfile);
        var revoke = $"/api/v1/me/consents/{consent.Id}/revoke";
        using var foreign = await client.PostAsync(revoke, null, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        Authorize(client, candidate);
        using var revoked = await client.PostAsync(revoke, null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        using var retry = await client.PostAsync(revoke, null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        using var history = await client.GetAsync("/api/v1/me/consents", cancellation);
        var recorded = Assert.Single((await ReadAsync<PagedResult<ConsentSummary>>(history, cancellation)).Items);
        Assert.Equal(consent.Id, recorded.Id);
        Assert.NotNull(recorded.RevokedAt);
        using var renewed = await client.PostAsJsonAsync("/api/v1/me/consents", request, cancellation);
        Assert.Equal(HttpStatusCode.Created, renewed.StatusCode);
        Assert.NotEqual(consent.Id, (await ReadAsync<ConsentSummary>(renewed, cancellation)).Id);

        await using var nextFactory = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConsentPolicies:recruitment"] = "v2" })));
        using var next = nextFactory.CreateClient();
        Authorize(next, candidate);
        using var revised = await next.PostAsJsonAsync("/api/v1/me/consents", new GrantConsentRequest("recruitment", "v2"), cancellation);
        Assert.Equal(HttpStatusCode.Created, revised.StatusCode);
        using var allHistory = await next.GetAsync("/api/v1/me/consents", cancellation);
        var grants = (await ReadAsync<PagedResult<ConsentSummary>>(allHistory, cancellation)).Items;
        Assert.Equal(3, grants.Count);
        Assert.Equal("v2", Assert.Single(grants, item => item.RevokedAt is null).PolicyVersion);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task StaffVacancyWorkflowEnforcesAssignmentsScopeAndVersion()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);

        var departmentId = Guid.NewGuid();
        var siblingId = Guid.NewGuid();
        var unrelatedManagerId = Guid.NewGuid();
        var incomingRecruiterId = Guid.NewGuid();
        var outOfScopeRecruiterId = Guid.NewGuid();
        Guid managerMembershipId;
        Guid interviewerMembershipId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            var hrUser = await database.Users.SingleAsync(row => row.Email == "hr@example.invalid", cancellation);
            var hrMembership = await database.Memberships.SingleAsync(row => row.UserId == hrUser.Id, cancellation);
            var managerUser = await database.Users.SingleAsync(row => row.Email == "manager@example.invalid", cancellation);
            var managerMembership = await database.Memberships.SingleAsync(row => row.UserId == managerUser.Id, cancellation);
            managerMembershipId = managerMembership.Id;
            var interviewer = await database.Users.SingleAsync(row => row.Email == "interviewer@example.invalid", cancellation);
            interviewerMembershipId = await database.Memberships.Where(row => row.UserId == interviewer.Id).Select(row => row.Id)
                .SingleAsync(cancellation);
            var root = new Department(Guid.NewGuid(), hrMembership.OrganizationId, "Hiring", null, DateTimeOffset.UtcNow);
            database.Departments.AddRange(root,
                new Department(departmentId, root.OrganizationId, "Delivery", root.Id, DateTimeOffset.UtcNow),
                new Department(siblingId, root.OrganizationId, "Finance", null, DateTimeOffset.UtcNow));
            await database.SaveChangesAsync(cancellation);
            hrMembership.Configure(UserRole.Hr, root.Id);
            managerMembership.Configure(UserRole.HiringManager, root.Id);
            database.Memberships.Add(new Membership(unrelatedManagerId, root.OrganizationId, interviewer.Id, UserRole.HiringManager, siblingId));
            database.Memberships.AddRange(new Membership(incomingRecruiterId, root.OrganizationId, interviewer.Id, UserRole.Hr, departmentId),
                new Membership(outOfScopeRecruiterId, root.OrganizationId, managerUser.Id, UserRole.Hr, siblingId));
            await database.SaveChangesAsync(cancellation);
        }

        using var client = factory.CreateClient();
        var recruiter = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation, managerMembershipId);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var unrelatedManager = await LoginAsync(client, "interviewer@example.invalid", password, cancellation, unrelatedManagerId);

        const string vacancies = "/api/v1/vacancies";
        using (var unauthenticated = await client.GetAsync(vacancies, cancellation))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        foreach (var email in new[] { "candidate@example.invalid", "interviewer@example.invalid", "admin@example.invalid" })
        {
            Authorize(client, await LoginAsync(client, email, password, cancellation,
                email.StartsWith("interviewer@", StringComparison.Ordinal) ? interviewerMembershipId : null));
            using var denied = await client.GetAsync(vacancies, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Authorize(client, recruiter);
        var request = new CreateVacancyRequest(manager.Context.MembershipId!.Value, "Support specialist", "Almaty", EmploymentType.FullTime,
            new VacancyContentRequest("Help customers", ["Kazakh"], ["Answer requests"], ["Clear writing"]), departmentId);
        using var wrongDepartment = await client.PostAsJsonAsync(vacancies, request with { DepartmentId = siblingId }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongDepartment.StatusCode);
        using var wrongManager = await client.PostAsJsonAsync(vacancies, request with { HiringManagerMembershipId = unrelatedManagerId }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongManager.StatusCode);
        using var wrongSalary = await client.PostAsJsonAsync(vacancies,
            request with { Content = request.Content! with { SalaryMinMinor = 20, SalaryMaxMinor = 10, Currency = "KZT" } }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongSalary.StatusCode);
        using var created = await client.PostAsJsonAsync(vacancies, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var vacancy = await ReadAsync<StaffVacancyDetail>(created, cancellation);
        var path = $"{vacancies}/{vacancy.Id}";
        var publicPath = $"/api/v1/public/vacancies/{vacancy.Id}";
        Assert.EndsWith(path, created.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Equal(VacancyStatus.Draft, vacancy.Status);
        Assert.Equal(departmentId, vacancy.DepartmentId);
        Assert.Contains(manager.Context.MembershipId.Value, vacancy.OwnerIds);
        using var draftPublication = await client.PostAsJsonAsync($"{path}/publications",
            new CreateVacancyPublicationRequest("job-board", "https://example.invalid/post"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, draftPublication.StatusCode);

        foreach (var auth in new[] { outsider, unrelatedManager })
        {
            Authorize(client, auth);
            using var hidden = await client.GetAsync(path, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            using var listResponse = await client.GetAsync(vacancies, cancellation);
            Assert.Empty((await ReadAsync<PagedResult<StaffVacancySummary>>(listResponse, cancellation)).Items);
        }

        Authorize(client, recruiter);
        using var submit = await client.PostAsJsonAsync($"{path}/submit", new VacancyVersionRequest(1), cancellation);
        vacancy = await ReadAsync<StaffVacancyDetail>(submit, cancellation);
        using var forbiddenApproval = await client.PostAsJsonAsync($"{path}/approve", new VacancyVersionRequest(vacancy.Version), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenApproval.StatusCode);
        using var prematurePublication = await client.PostAsJsonAsync($"{path}/publish", new VacancyVersionRequest(vacancy.Version), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, prematurePublication.StatusCode);

        Authorize(client, manager);
        using var pending = await client.GetAsync($"{vacancies}?status=pendingApproval&search=Support&pageSize=1", cancellation);
        Assert.Equal(vacancy.Id, Assert.Single((await ReadAsync<PagedResult<StaffVacancySummary>>(pending, cancellation)).Items).Id);
        using var rejection = await client.PostAsJsonAsync($"{path}/reject-approval",
            new RejectVacancyApprovalRequest(vacancy.Version, "Clarify responsibilities"), cancellation);
        vacancy = await ReadAsync<StaffVacancyDetail>(rejection, cancellation);
        Assert.Equal("Clarify responsibilities", vacancy.ApprovalRejectionReason);
        Assert.Equal(VacancyStatus.Draft, vacancy.Status);

        vacancy = await VacancyActionAsync(client, recruiter, path, "submit", vacancy.Version, cancellation);
        vacancy = await VacancyActionAsync(client, manager, path, "approve", vacancy.Version, cancellation);
        Assert.Equal(VacancyStatus.Approved, vacancy.Status);
        using var notPublic = await client.GetAsync(publicPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, notPublic.StatusCode);

        Authorize(client, recruiter);
        var edit = new ReviseVacancyRequest(vacancy.Version, Title: "Senior support specialist");
        var attempts = await Task.WhenAll(client.PatchAsJsonAsync(path, edit, Json, cancellation),
            client.PatchAsJsonAsync(path, edit, Json, cancellation));
        using var won = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
        using var lost = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Conflict);
        vacancy = await ReadAsync<StaffVacancyDetail>(won, cancellation);
        Assert.Equal(VacancyStatus.PendingApproval, vacancy.Status);
        Assert.Null(vacancy.ApprovedAt);

        vacancy = await VacancyActionAsync(client, manager, path, "approve", vacancy.Version, cancellation);
        vacancy = await VacancyActionAsync(client, recruiter, path, "publish", vacancy.Version, cancellation);
        Authorize(client, null);
        using var published = await client.GetAsync(publicPath, cancellation);
        Assert.Equal("Senior support specialist", (await ReadAsync<VacancyDetail>(published, cancellation)).Title);
        await CheckVacancyPublicationsAsync(client, recruiter, manager, outsider, path, vacancy, cancellation);

        var incoming = await LoginAsync(client, "interviewer@example.invalid", password, cancellation, incomingRecruiterId);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        vacancy = await CheckRecruiterReassignmentAsync(client, path, recruiter, incoming, admin, manager,
            outsider.Context.MembershipId!.Value, outOfScopeRecruiterId, cancellation);

        vacancy = await VacancyActionAsync(client, recruiter, path, "pause", vacancy.Version, cancellation);
        vacancy = await VacancyActionAsync(client, recruiter, path, "reopen", vacancy.Version, cancellation);
        Assert.Equal(VacancyStatus.Published, vacancy.Status);
        vacancy = await VacancyActionAsync(client, recruiter, path, "close", vacancy.Version, cancellation);
        vacancy = await VacancyActionAsync(client, recruiter, path, "archive", vacancy.Version, cancellation);
        Assert.Equal(VacancyStatus.Archived, vacancy.Status);
        using var archived = await client.PatchAsJsonAsync(path, new ReviseVacancyRequest(vacancy.Version, Title: "Readonly"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, archived.StatusCode);
        Authorize(client, admin);
        using var reassignArchived = await client.PatchAsJsonAsync(path,
            new ReviseVacancyRequest(vacancy.Version, RecruiterMembershipId: incomingRecruiterId), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, reassignArchived.StatusCode);

        await using var auditScope = factory.Services.CreateAsyncScope();
        var auditDatabase = auditScope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var versions = await auditDatabase.Database.SqlQuery<int>($"""
            SELECT version AS "Value" FROM vacancy_activity WHERE vacancy_id = {vacancy.Id} ORDER BY version
            """).ToArrayAsync(cancellation);
        Assert.Equal(Enumerable.Range(1, vacancy.Version), versions);
        var reasons = await auditDatabase.Database.SqlQuery<string>($"""
            SELECT reason AS "Value" FROM vacancy_activity WHERE vacancy_id = {vacancy.Id} AND reason IS NOT NULL
            """).ToArrayAsync(cancellation);
        Assert.Equal("Clarify responsibilities", Assert.Single(reasons));
        var assignees = await auditDatabase.Database.SqlQuery<Guid>($"""
            SELECT assigned_recruiter_membership_id AS "Value" FROM vacancy_activity
            WHERE vacancy_id = {vacancy.Id} AND action = 'reassign_recruiter' ORDER BY version
            """).ToArrayAsync(cancellation);
        Assert.Equal([incomingRecruiterId, recruiter.Context.MembershipId!.Value], assignees);
    }

    private static async Task<StaffVacancyDetail> CheckRecruiterReassignmentAsync(HttpClient client, string path,
        AuthResponse original, AuthResponse incoming, AuthResponse admin, AuthResponse manager, Guid foreignId, Guid outOfScopeId,
        CancellationToken cancellation)
    {
        Authorize(client, original);
        using var before = await client.GetAsync(path, cancellation);
        var vacancy = await ReadAsync<StaffVacancyDetail>(before, cancellation);
        var request = new ReviseVacancyRequest(vacancy.Version, RecruiterMembershipId: incoming.Context.MembershipId);
        Authorize(client, manager);
        using var managerDenied = await client.PatchAsJsonAsync(path, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerDenied.StatusCode);
        Authorize(client, original);
        foreach (var ineligible in new[] { foreignId, outOfScopeId, manager.Context.MembershipId!.Value })
        {
            using var badTarget = await client.PatchAsJsonAsync(path, request with { RecruiterMembershipId = ineligible }, Json, cancellation);
            Assert.Equal(HttpStatusCode.BadRequest, badTarget.StatusCode);
        }

        using var mixed = await client.PatchAsJsonAsync(path, request with { Title = "Unexpected title" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);
        using var transfer = await client.PatchAsJsonAsync(path, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, transfer.StatusCode);
        using var previousAccess = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, previousAccess.StatusCode);

        Authorize(client, incoming);
        using var incomingAccess = await client.GetAsync(path, cancellation);
        var assigned = await ReadAsync<StaffVacancyDetail>(incomingAccess, cancellation);
        Assert.Equal(vacancy.Version + 1, assigned.Version);
        Assert.Equal(vacancy.ApprovedAt, assigned.ApprovedAt);
        Assert.Equal(vacancy.PublishedAt, assigned.PublishedAt);
        Assert.Equal(VacancyStatus.Published, assigned.Status);
        Assert.Contains(incoming.Context.MembershipId!.Value, assigned.OwnerIds);
        using var publicationHistory = await client.GetAsync($"{path}/publications", cancellation);
        Assert.Equal(2, (await ReadAsync<PagedResult<VacancyPublicationSummary>>(publicationHistory, cancellation)).Total);

        Authorize(client, admin);
        var restore = new ReviseVacancyRequest(assigned.Version, RecruiterMembershipId: original.Context.MembershipId);
        using var stale = await client.PatchAsJsonAsync(path, restore with { Version = vacancy.Version }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var restored = await client.PatchAsJsonAsync(path, restore, Json, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        Assert.Empty(await restored.Content.ReadAsStringAsync(cancellation));
        using var sameAssignment = await client.PatchAsJsonAsync(path, restore with { Version = assigned.Version + 1 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, sameAssignment.StatusCode);
        Authorize(client, original);
        using var current = await client.GetAsync(path, cancellation);
        return await ReadAsync<StaffVacancyDetail>(current, cancellation);
    }

    private static async Task<StaffVacancyDetail> VacancyActionAsync(HttpClient client, AuthResponse auth, string path,
        string action, int version, CancellationToken cancellationToken)
    {
        Authorize(client, auth);
        using var response = await client.PostAsJsonAsync($"{path}/{action}", new VacancyVersionRequest(version), cancellationToken);
        return await ReadAsync<StaffVacancyDetail>(response, cancellationToken);
    }

    private static async Task CheckVacancyPublicationsAsync(HttpClient client, AuthResponse recruiter, AuthResponse manager,
        AuthResponse outsider, string path, StaffVacancyDetail vacancy, CancellationToken cancellation)
    {
        var publications = $"{path}/publications";
        Authorize(client, recruiter);
        var request = new CreateVacancyPublicationRequest("job-board", "https://example.invalid/listing", new PublicationCost(2000, "KZT"));
        using var invalid = await client.PostAsJsonAsync(publications, request with { Url = "ftp://example.invalid/listing" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var incompleteCost = await client.PostAsJsonAsync(publications, request with { Cost = new PublicationCost(null, "KZT") }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, incompleteCost.StatusCode);
        using var created = await client.PostAsJsonAsync(publications, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var publication = await ReadAsync<VacancyPublicationSummary>(created, cancellation);
        Assert.Equal(request.Cost, publication.Cost);
        Assert.Equal(vacancy.Id, publication.VacancyId);
        using var duplicate = await client.PostAsJsonAsync(publications, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var record = $"{publications}/{publication.Id}";
        Authorize(client, manager);
        using var managerList = await client.GetAsync(publications, cancellation);
        Assert.Equal(publication.Id, Assert.Single((await ReadAsync<PagedResult<VacancyPublicationSummary>>(managerList, cancellation)).Items).Id);
        using var denied = await client.PatchAsJsonAsync(record, new ReviseVacancyPublicationRequest(1, End: true), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, outsider);
        using var foreign = await client.GetAsync(publications, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Authorize(client, recruiter);
        using var end = await client.PatchAsJsonAsync(record,
            new ReviseVacancyPublicationRequest(1, Cost: new PublicationCost(null, null), End: true), Json, cancellation);
        var ended = await ReadAsync<VacancyPublicationSummary>(end, cancellation);
        Assert.NotNull(ended.EndedAt);
        Assert.Null(ended.Cost);
        using var stale = await client.PatchAsJsonAsync(record, new ReviseVacancyPublicationRequest(1, End: true), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var replacement = await client.PostAsJsonAsync(publications, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        Assert.NotEqual(publication.Id, (await ReadAsync<VacancyPublicationSummary>(replacement, cancellation)).Id);
        using var listed = await client.GetAsync($"{publications}?pageSize=1", cancellation);
        Assert.Equal(2, (await ReadAsync<PagedResult<VacancyPublicationSummary>>(listed, cancellation)).Total);
        using var unchanged = await client.GetAsync(path, cancellation);
        Assert.Equal(vacancy.Version, (await ReadAsync<StaffVacancyDetail>(unchanged, cancellation)).Version);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task VacancyTemplatesKeepRevisionsAndCopyOnlyWithinTheOrganization()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var foreign = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var foreignManagerId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.Memberships.Add(new Membership(foreignManagerId, foreign.Context.OrganizationId!.Value, manager.User.Id, UserRole.HiringManager));
            await database.SaveChangesAsync(cancellation);
        }

        const string templates = "/api/v1/templates/vacancy";
        const string vacancies = "/api/v1/vacancies";
        var draft = new VacancyTemplateDraft("Support template", "Support specialist", "Almaty", EmploymentType.FullTime,
            new VacancyContentRequest("Assist customers", ["Kazakh"], ["Answer requests"], ["Clear writing"], 2000, 3000, "KZT"));
        Authorize(client, hr);
        using var cannotCreate = await client.PostAsJsonAsync(templates, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, cannotCreate.StatusCode);

        Authorize(client, admin);
        using var created = await client.PostAsJsonAsync(templates, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await ReadAsync<VacancyTemplateDetail>(created, cancellation);
        Assert.Equal(1, first.Version);
        var path = $"{templates}/{first.Id}";
        var update = new UpdateVacancyTemplateRequest(1, draft with { Title = "Senior support specialist" });
        using var revised = await client.PatchAsJsonAsync(path, update, Json, cancellation);
        Assert.Equal(2, (await ReadAsync<VacancyTemplateDetail>(revised, cancellation)).Version);
        using var outdated = await client.PatchAsJsonAsync(path, update, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);

        Authorize(client, hr);
        using var list = await client.GetAsync($"{templates}?search=SUPPORT&pageSize=1&sort=name", cancellation);
        Assert.Equal(2, Assert.Single((await ReadAsync<PagedResult<VacancyTemplateSummary>>(list, cancellation)).Items).Version);
        using var previous = await client.GetAsync($"{path}?version=1", cancellation);
        Assert.Equal(draft.Title, (await ReadAsync<VacancyTemplateDetail>(previous, cancellation)).Draft.Title);
        var selection = new VacancyTemplateReference(first.Id, 1);
        var createFromTemplate = new { Template = selection, HiringManagerMembershipId = manager.Context.MembershipId };
        using var copied = await client.PostAsJsonAsync(vacancies, createFromTemplate, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, copied.StatusCode);
        var vacancy = await ReadAsync<StaffVacancyDetail>(copied, cancellation);
        Assert.Equal(selection, vacancy.Template);
        Assert.Equal(draft.Title, vacancy.Title);
        Assert.Equal(draft.Content.Criteria, vacancy.Criteria);
        Assert.Equal(draft.Content.SalaryMinMinor, vacancy.SalaryMinMinor);
        Assert.Equal(VacancyStatus.Draft, vacancy.Status);
        using var mixed = await client.PostAsJsonAsync(vacancies, new { Template = selection, Title = "Override", createFromTemplate.HiringManagerMembershipId },
            Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);

        Authorize(client, foreign);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var foreignList = await client.GetAsync(templates, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<VacancyTemplateSummary>>(foreignList, cancellation)).Items);
        using var foreignDraft = await client.PostAsJsonAsync(vacancies,
            new { Template = selection, HiringManagerMembershipId = foreignManagerId }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignDraft.StatusCode);

        Authorize(client, admin);
        using var staleArchive = await client.DeleteAsync($"{path}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, staleArchive.StatusCode);
        using var archive = await client.DeleteAsync($"{path}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        Authorize(client, hr);
        using var nowUnavailable = await client.PostAsJsonAsync(vacancies, createFromTemplate, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, nowUnavailable.StatusCode);
        using var originalDraft = await client.GetAsync($"{vacancies}/{vacancy.Id}", cancellation);
        Assert.Equal(selection, (await ReadAsync<StaffVacancyDetail>(originalDraft, cancellation)).Template);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidatesSubmitExactlyOnceAndSeeOnlyTheirApplicationHistory()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var secondHr = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("other-candidate@example.invalid", password, "Second candidate"), cancellation);
        var otherCandidate = await ReadAsync<AuthResponse>(registration, cancellation);

        var now = DateTimeOffset.UtcNow;
        var organization = hr.Context.OrganizationId!.Value;
        var published = BuildVacancy(organization, "Candidate support", now, published: true);
        var sameOrganization = BuildVacancy(organization, "Analyst", now, published: true);
        var otherOrganization = BuildVacancy(secondHr.Context.OrganizationId!.Value, "Interviewer", now, published: true);
        var draft = BuildVacancy(organization, "Private draft", now, published: false);
        var source = new VacancySource(Guid.NewGuid(), organization, "job-board");
        var publication = new VacancyPublication(Guid.NewGuid(), organization, published.Id, source, "https://example.invalid/job",
            null, null, hr.Context.MembershipId!.Value, now);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.AddRange(published, sameOrganization, otherOrganization, draft, source, publication);
            await database.SaveChangesAsync(cancellation);
        }

        const string applications = "/api/v1/applications";
        var request = new ApplyForVacancyRequest(published.Id, publication.Id);
        var key = Guid.NewGuid();
        Authorize(client, hr);
        using var staffDenied = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, staffDenied.StatusCode);
        Authorize(client, candidate);
        using var missingKey = await client.PostAsJsonAsync(applications, request, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        using var hidden = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(draft.Id), key, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        var parallel = await Task.WhenAll(SubmitApplicationAsync(client, request, key, cancellation),
            SubmitApplicationAsync(client, request, key, cancellation));
        using var firstResponse = parallel[0];
        using var secondResponse = parallel[1];
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        var first = await ReadAsync<CandidateApplicationDetail>(firstResponse, cancellation);
        var second = await ReadAsync<CandidateApplicationDetail>(secondResponse, cancellation);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.UpdatedAt, second.UpdatedAt);
        Assert.Equal(ApplicationStage.New, first.CanonicalStage);
        Assert.Equal("withdraw", Assert.Single(first.AllowedActions));
        using var duplicate = await SubmitApplicationAsync(client, request, Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var conflictingPayload = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(sameOrganization.Id), key, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, conflictingPayload.StatusCode);
        using var invalidSource = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(sameOrganization.Id, publication.Id), Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSource.StatusCode);
        using var otherTenant = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(otherOrganization.Id), key, cancellation);
        Assert.Equal(HttpStatusCode.Created, otherTenant.StatusCode);

        var path = $"{applications}/{first.Id}";
        using var detail = await client.GetAsync(path, cancellation);
        var publicShape = await ReadAsync<JsonElement>(detail, cancellation);
        Assert.False(publicShape.TryGetProperty("candidateId", out _));
        Assert.False(publicShape.TryGetProperty("organizationId", out _));
        Assert.False(publicShape.TryGetProperty("publicationId", out _));
        Authorize(client, otherCandidate);
        using var foreignTimeline = await client.GetAsync($"{path}/timeline", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignTimeline.StatusCode);
        using var foreignWithdraw = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawApplicationRequest(1), cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignWithdraw.StatusCode);

        Authorize(client, candidate);
        using var withdrawn = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawApplicationRequest(first.Version), cancellation);
        var after = await ReadAsync<CandidateApplicationDetail>(withdrawn, cancellation);
        Assert.Equal(ApplicationStage.Withdrawn, after.CanonicalStage);
        Assert.Empty(after.AllowedActions);
        using var stale = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawApplicationRequest(first.Version), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var ownTimeline = await client.GetAsync($"{path}/timeline", cancellation);
        var events = (await ReadAsync<PagedResult<CandidateApplicationEvent>>(ownTimeline, cancellation)).Items;
        Assert.Equal([ApplicationStage.New, ApplicationStage.Withdrawn], events.Select(item => item.CanonicalStage));
        using var ownList = await client.GetAsync("/api/v1/me/applications?stage=withdrawn&search=SUPPORT", cancellation);
        Assert.Equal(first.Id, Assert.Single((await ReadAsync<PagedResult<CandidateApplicationDetail>>(ownList, cancellation)).Items).Id);

        using var replay = await SubmitApplicationAsync(client, request, key, cancellation);
        var original = await ReadAsync<CandidateApplicationDetail>(replay, cancellation);
        Assert.Equal(first.Id, original.Id);
        Assert.Equal(first.Version, original.Version);
        Assert.Equal(ApplicationStage.New, original.CanonicalStage);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE application_submissions SET expires_at = {now.AddHours(-1)}
                WHERE organization_id = {organization} AND candidate_id = {candidate.User.Id} AND key = {key}
                """, cancellation);
        }

        using var newApplication = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(HttpStatusCode.Created, newApplication.StatusCode);
        Assert.NotEqual(first.Id, (await ReadAsync<CandidateApplicationDetail>(newApplication, cancellation)).Id);

        Authorize(client, otherCandidate);
        var simultaneous = await Task.WhenAll(SubmitApplicationAsync(client, request, key, cancellation),
            SubmitApplicationAsync(client, request, Guid.NewGuid(), cancellation));
        using var accepted = Assert.Single(simultaneous, response => response.StatusCode == HttpStatusCode.Created);
        using var rejected = Assert.Single(simultaneous, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.NotEqual(first.Id, (await ReadAsync<CandidateApplicationDetail>(accepted, cancellation)).Id);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task StaffApplicationReadsFollowVacancyAssignmentAndDepartmentScope()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);

        var now = DateTimeOffset.UtcNow;
        var organization = hr.Context.OrganizationId!.Value;
        var division = new Department(Guid.NewGuid(), organization, "Support", null, now);
        var department = new Department(Guid.NewGuid(), organization, "Client support", division.Id, now);
        var sibling = new Department(Guid.NewGuid(), organization, "Operations", null, now);
        var incoming = new Membership(Guid.NewGuid(), organization, interviewer.User.Id, UserRole.Hr);
        var hrId = hr.Context.MembershipId!.Value;
        var managerId = manager.Context.MembershipId!.Value;
        var scoped = BuildVacancy(organization, "Scoped role", now, published: false);
        var outsideDepartment = BuildVacancy(organization, "Other department", now, published: false);
        scoped.SetInitialAssignments(department.Id, hrId, managerId);
        outsideDepartment.SetInitialAssignments(sibling.Id, hrId, managerId);
        foreach (var vacancy in new[] { scoped, outsideDepartment })
        {
            vacancy.Submit(now);
            vacancy.Approve(now);
            vacancy.Publish(now);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.Departments.AddRange(division, department, sibling);
            database.Memberships.Add(incoming);
            await database.SaveChangesAsync(cancellation);
            var staff = await database.Memberships.Where(row => row.Id == hrId || row.Id == managerId).ToArrayAsync(cancellation);
            foreach (var membership in staff)
            {
                membership.Configure(membership.Role, division.Id);
            }

            database.AddRange(scoped, outsideDepartment);
            await database.SaveChangesAsync(cancellation);
        }

        hr = await LoginAsync(client, "hr@example.invalid", password, cancellation, hrId);
        manager = await LoginAsync(client, "manager@example.invalid", password, cancellation, managerId);
        var nextHr = await LoginAsync(client, "interviewer@example.invalid", password, cancellation, incoming.Id);
        Authorize(client, candidate);
        using var own = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(scoped.Id), Guid.NewGuid(), cancellation);
        using var outside = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(outsideDepartment.Id), Guid.NewGuid(), cancellation);
        var caseId = (await ReadAsync<CandidateApplicationDetail>(own, cancellation)).Id;
        var outsideId = (await ReadAsync<CandidateApplicationDetail>(outside, cancellation)).Id;
        const string route = "/api/v1/applications";
        var path = $"{route}/{caseId}";
        using var publicCard = await client.GetAsync(path, cancellation);
        Assert.False((await ReadAsync<JsonElement>(publicCard, cancellation)).TryGetProperty("candidateId", out _));
        using var removed = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawApplicationRequest(1), cancellation);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var manualId = await CheckCandidateCatalogAsync(client, hr, manager, outsider, candidate, scoped.Id, outsideDepartment.Id, caseId, cancellation);

        foreach (var staff in new[] { hr, manager })
        {
            Authorize(client, staff);
            using var list = await client.GetAsync($"{route}?stage=withdrawn&search={Uri.EscapeDataString(candidate.User.DisplayName)}&sort=updatedAt&pageSize=1", cancellation);
            var retrieved = Assert.Single((await ReadAsync<PagedResult<StaffApplicationDetail>>(list, cancellation)).Items);
            Assert.Equal(caseId, retrieved.Id);
            Assert.Equal(candidate.User.Id, retrieved.CandidateId);
            Assert.Equal(candidate.User.DisplayName, retrieved.CandidateDisplayName);
            using var card = await client.GetAsync(path, cancellation);
            var shape = await ReadAsync<JsonElement>(card, cancellation);
            Assert.False(shape.TryGetProperty("email", out _));
            Assert.False(shape.TryGetProperty("phone", out _));
            Assert.Empty(retrieved.AllowedActions);
            using var timeline = await client.GetAsync($"{path}/timeline?page=2&pageSize=1", cancellation);
            Assert.Equal(ApplicationStage.Withdrawn,
                Assert.Single((await ReadAsync<PagedResult<CandidateApplicationEvent>>(timeline, cancellation)).Items).CanonicalStage);
            using var outsideVacancy = await client.GetAsync($"{route}?vacancyId={outsideDepartment.Id}", cancellation);
            Assert.Equal(HttpStatusCode.NotFound, outsideVacancy.StatusCode);
            using var outsideApplication = await client.GetAsync($"{route}/{outsideId}", cancellation);
            Assert.Equal(HttpStatusCode.NotFound, outsideApplication.StatusCode);
        }

        foreach (var unassigned in new[] { outsider, nextHr })
        {
            Authorize(client, unassigned);
            using var hidden = await client.GetAsync($"{path}/timeline", cancellation);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            using var empty = await client.GetAsync(route, cancellation);
            Assert.Empty((await ReadAsync<PagedResult<StaffApplicationDetail>>(empty, cancellation)).Items);
        }

        foreach (var disallowed in new[] { interviewer, admin, candidate })
        {
            Authorize(client, disallowed);
            using var denied = await client.GetAsync(route, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        Authorize(client, admin);
        using var transferred = await client.PatchAsJsonAsync($"/api/v1/vacancies/{scoped.Id}",
            new ReviseVacancyRequest(scoped.Version, RecruiterMembershipId: incoming.Id), Json, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, transferred.StatusCode);
        Authorize(client, hr);
        using var lost = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, lost.StatusCode);
        using var lostCandidate = await client.GetAsync($"/api/v1/candidates/{candidate.User.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, lostCandidate.StatusCode);
        Authorize(client, nextHr);
        using var gained = await client.GetAsync(path, cancellation);
        Assert.Equal(caseId, (await ReadAsync<StaffApplicationDetail>(gained, cancellation)).Id);
        using var gainedCandidate = await client.GetAsync($"/api/v1/candidates/{candidate.User.Id}", cancellation);
        Assert.Equal(1, (await ReadAsync<RecruitingCandidateCard>(gainedCandidate, cancellation)).ApplicationCount);
        await using var classificationScope = factory.Services.CreateAsyncScope();
        var classificationDatabase = classificationScope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var intervals = await classificationDatabase.Set<CandidateReserveEntry>().Where(row => row.CandidateId == manualId).ToArrayAsync(cancellation);
        Assert.Equal(2, intervals.Length);
        Assert.Single(intervals, row => row.ExitedAt is null);
    }

    private static async Task<Guid> CheckCandidateCatalogAsync(HttpClient client, AuthResponse hr, AuthResponse manager, AuthResponse outsider,
        AuthResponse candidate, Guid visibleVacancy, Guid hiddenVacancy, Guid visibleApplication, CancellationToken cancellation)
    {
        const string route = "/api/v1/candidates";
        var detailPath = $"{route}/{candidate.User.Id}";
        Authorize(client, hr);
        using var manual = await client.PostAsJsonAsync(route,
            new CreateRecruitingCandidateRequest(visibleVacancy, "Manual% applicant", "candidate-catalog@example.invalid"), Json, cancellation);
        var manualId = (await ReadAsync<RecruitingCandidateReceipt>(manual, cancellation)).Id;
        using var initial = await client.GetAsync($"{route}?vacancyId={visibleVacancy}&sort=name&pageSize=1", cancellation);
        var page = await ReadAsync<PagedResult<RecruitingCandidateCard>>(initial, cancellation);
        Assert.Equal(2, page.Total);
        Assert.Single(page.Items);
        using var manualList = await client.GetAsync($"{route}?origin=staffIntake&search=%25", cancellation);
        var manuallyRegistered = Assert.Single((await ReadAsync<PagedResult<RecruitingCandidateCard>>(manualList, cancellation)).Items);
        Assert.Equal(manualId, manuallyRegistered.Id);
        Assert.Equal(0, manuallyRegistered.ApplicationCount);
        Assert.Null(manuallyRegistered.LastApplicationAt);
        using var onlyMatches = await client.GetAsync($"{route}?vacancyId={visibleVacancy}&origin=selfApplied&stage=withdrawn", cancellation);
        var linked = Assert.Single((await ReadAsync<PagedResult<RecruitingCandidateCard>>(onlyMatches, cancellation)).Items);
        Assert.Equal(candidate.User.Id, linked.Id);
        Assert.Equal(1, linked.ApplicationCount);
        using var notVisibleStage = await client.GetAsync($"{route}?stage=new&origin=selfApplied", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<RecruitingCandidateCard>>(notVisibleStage, cancellation)).Items);
        using var privateVacancy = await client.GetAsync($"{route}?vacancyId={hiddenVacancy}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, privateVacancy.StatusCode);
        using var invalidSort = await client.GetAsync($"{route}?sort=email", cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidSort.StatusCode);

        using var detail = await client.GetAsync(detailPath, cancellation);
        var shape = await ReadAsync<JsonElement>(detail, cancellation);
        Assert.False(shape.TryGetProperty("email", out _));
        Assert.False(shape.TryGetProperty("userId", out _));
        Assert.Equal(1, shape.GetProperty("applicationCount").GetInt64());
        using var history = await client.GetAsync($"{detailPath}/timeline?pageSize=1", cancellation);
        var events = await ReadAsync<PagedResult<RecruitingCandidateTimelineEntry>>(history, cancellation);
        Assert.Equal(2, events.Total);
        var first = Assert.Single(events.Items);
        Assert.Equal(visibleApplication, first.ApplicationId);
        Assert.Equal(visibleVacancy, first.VacancyId);
        Assert.Equal(ApplicationStage.Withdrawn, first.CanonicalStage);
        using var manualHistory = await client.GetAsync($"{route}/{manualId}/timeline", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<RecruitingCandidateTimelineEntry>>(manualHistory, cancellation)).Items);
        await CheckCandidateClassificationAsync(client, manualId, cancellation);

        Authorize(client, outsider);
        using var hidden = await client.GetAsync($"{detailPath}/timeline", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var hiddenReserve = await client.PostAsync($"{route}/{manualId}/reserve", null, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenReserve.StatusCode);
        Authorize(client, manager);
        using var denied = await client.GetAsync(route, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var deniedTag = await client.PostAsJsonAsync($"{route}/{manualId}/tags", new AddRecruitingCandidateTagRequest("Available"), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, deniedTag.StatusCode);
        return manualId;
    }

    private static async Task CheckCandidateClassificationAsync(HttpClient client, Guid candidateId, CancellationToken cancellation)
    {
        var path = $"/api/v1/candidates/{candidateId}";
        var parallel = await Task.WhenAll(client.PostAsJsonAsync($"{path}/tags", new AddRecruitingCandidateTagRequest("Available"), cancellation),
            client.PostAsJsonAsync($"{path}/tags", new AddRecruitingCandidateTagRequest("available"), cancellation));
        using var first = parallel[0];
        using var second = parallel[1];
        var tag = await ReadAsync<RecruitingCandidateTag>(first, cancellation);
        Assert.Equal(tag, await ReadAsync<RecruitingCandidateTag>(second, cancellation));
        using var entered = await client.PostAsync($"{path}/reserve", null, cancellation);
        using var repeat = await client.PostAsync($"{path}/reserve", null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeat.StatusCode);
        using var filtered = await client.GetAsync("/api/v1/candidates?tag=AVAILABLE&inReserve=true&pageSize=1", cancellation);
        var card = Assert.Single((await ReadAsync<PagedResult<RecruitingCandidateCard>>(filtered, cancellation)).Items);
        Assert.Equal(candidateId, card.Id);
        Assert.Equal(tag, Assert.Single(card.Tags));
        Assert.True(card.InReserve);

        using var left = await client.DeleteAsync($"{path}/reserve", cancellation);
        using var repeatedExit = await client.DeleteAsync($"{path}/reserve", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, repeatedExit.StatusCode);
        using var outsideReserve = await client.GetAsync("/api/v1/candidates?tag=available&inReserve=false", cancellation);
        Assert.Equal(candidateId, Assert.Single((await ReadAsync<PagedResult<RecruitingCandidateCard>>(outsideReserve, cancellation)).Items).Id);
        using var back = await client.PostAsync($"{path}/reserve", null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, back.StatusCode);
        using var removed = await client.DeleteAsync($"{path}/tags/{tag.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var detail = await client.GetAsync(path, cancellation);
        Assert.Empty((await ReadAsync<RecruitingCandidateCard>(detail, cancellation)).Tags);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task HrCanCreateAnUnlinkedCandidateAndSubmitOnlyToTheirAssignedVacancy()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var second = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);

        const string candidates = "/api/v1/candidates";
        var profile = new CreateRecruitingCandidateRequest(vacancy.Id, "Manual applicant", "Manual.Applicant@example.invalid");
        Authorize(client, manager);
        using var managerDenied = await client.PostAsJsonAsync(candidates, profile, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerDenied.StatusCode);
        Authorize(client, outsider);
        using var outsiderDenied = await client.PostAsJsonAsync(candidates, profile, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, outsiderDenied.StatusCode);

        Authorize(client, hr);
        using var created = await client.PostAsJsonAsync(candidates, profile, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdBody = await ReadAsync<JsonElement>(created, cancellation);
        Assert.False(createdBody.TryGetProperty("email", out _));
        var saved = Assert.IsType<RecruitingCandidateReceipt>(createdBody.Deserialize<RecruitingCandidateReceipt>(Json));
        using var duplicate = await client.PostAsJsonAsync(candidates, profile with { Email = profile.Email.ToLowerInvariant() }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);
        Assert.Equal(saved.Id, (await ReadAsync<RecruitingCandidateReceipt>(duplicate, cancellation)).Id);
        using var differentName = await client.PostAsJsonAsync(candidates, profile with { DisplayName = "Different applicant" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, differentName.StatusCode);
        using var separate = await client.PostAsJsonAsync(candidates, profile with { VacancyId = second.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, separate.StatusCode);

        var key = Guid.NewGuid();
        var request = new ApplyForVacancyRequest(vacancy.Id, CandidateId: saved.Id);
        using var wrongVacancy = await SubmitApplicationAsync(client, request with { VacancyId = second.Id }, key, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, wrongVacancy.StatusCode);
        using var submitted = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        var submittedBody = await submitted.Content.ReadAsStringAsync(cancellation);
        var result = Assert.IsType<StaffApplicationDetail>(JsonSerializer.Deserialize<StaffApplicationDetail>(submittedBody, Json));
        Assert.Equal(saved.Id, result.CandidateId);
        Assert.Equal(profile.DisplayName, result.CandidateDisplayName);
        using var repeat = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(submittedBody, await repeat.Content.ReadAsStringAsync(cancellation));
        using var conflicting = await SubmitApplicationAsync(client, request with { PublicationId = Guid.NewGuid() }, key, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
        using var duplicateApplication = await SubmitApplicationAsync(client, request, Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicateApplication.StatusCode);

        var path = $"/api/v1/applications/{result.Id}";
        Authorize(client, manager);
        using var managerRead = await client.GetAsync($"{path}/timeline", cancellation);
        Assert.Equal(ApplicationStage.New,
            Assert.Single((await ReadAsync<PagedResult<CandidateApplicationEvent>>(managerRead, cancellation)).Items).CanonicalStage);
        Authorize(client, candidate);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var cannotClaim = await SubmitApplicationAsync(client, request, Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, cannotClaim.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var normalizedEmail = profile.Email.ToUpperInvariant();
        Assert.False(await database.Users.AnyAsync(row => row.NormalizedEmail == normalizedEmail, cancellation));
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.Code == "application_created_by_hr" && row.UserId == hr.User.Id, cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateIntakeMigrationPreservesExistingApplicationAndIdempotencyKey()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        await database.Database.MigrateAsync("20261204214501_CandidateApplications", cancellation);
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var organizationId = hr.Context.OrganizationId!.Value;
        var applicationId = Guid.NewGuid();
        var key = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO applications (id, organization_id, vacancy_id, candidate_id, vacancy_title, stage_id,
                canonical_stage, version, created_at, updated_at)
            VALUES ({applicationId}, {organizationId}, {vacancy.Id}, {candidate.User.Id}, {vacancy.Title},
                {CandidateApplication.InitialStageId}, 'New', 1, {now}, {now});
            INSERT INTO application_submissions (organization_id, candidate_id, key, application_id, expires_at)
            VALUES ({organizationId}, {candidate.User.Id}, {key}, {applicationId}, {now.AddHours(1)});
            """, cancellation);

        await database.Database.MigrateAsync(cancellation);
        Authorize(client, candidate);
        using var result = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), key, cancellation);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        Assert.Equal(applicationId, (await ReadAsync<CandidateApplicationDetail>(result, cancellation)).Id);
        using var listed = await client.GetAsync("/api/v1/me/applications", cancellation);
        Assert.Equal(applicationId, Assert.Single((await ReadAsync<PagedResult<CandidateApplicationDetail>>(listed, cancellation)).Items).Id);
        Authorize(client, hr);
        using var staff = await client.GetAsync($"/api/v1/applications/{applicationId}", cancellation);
        Assert.Equal(candidate.User.Id, (await ReadAsync<StaffApplicationDetail>(staff, cancellation)).CandidateId);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateImportCommitsValidRowsAndReplaysThemWithoutDuplicates()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);

        const string route = "/api/v1/candidates/import";
        var key = Guid.NewGuid();
        var valid = new ImportRecruitingCandidateRow("Imported applicant", "IMPORTED@EXAMPLE.INVALID", key.ToString());
        var unknownSource = new ImportRecruitingCandidateRow("Invalid source", "missing-source@example.invalid", Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString());
        var another = new ImportRecruitingCandidateRow("Another applicant", "another-import@example.invalid", Guid.NewGuid().ToString());
        var request = new ImportRecruitingCandidatesRequest(vacancy.Id,
            [valid, null, unknownSource, valid with { IdempotencyKey = "bad" }, another, valid with { IdempotencyKey = Guid.NewGuid().ToString() }]);

        Authorize(client, manager);
        using var managerDenied = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerDenied.StatusCode);
        Authorize(client, outsider);
        using var hiddenVacancy = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenVacancy.StatusCode);

        Authorize(client, hr);
        using var empty = await client.PostAsJsonAsync(route, request with { Rows = [] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var oversized = await client.PostAsJsonAsync(route,
            request with { Rows = Enumerable.Repeat<ImportRecruitingCandidateRow?>(valid, 101).ToArray() }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);

        using var manualCandidateResponse = await client.PostAsJsonAsync("/api/v1/candidates",
            new CreateRecruitingCandidateRequest(vacancy.Id, "Manual record", "manual-before-import@example.invalid"), Json, cancellation);
        var manual = await ReadAsync<RecruitingCandidateReceipt>(manualCandidateResponse, cancellation);
        using var manualApplication = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id, CandidateId: manual.Id),
            key, cancellation);
        Assert.Equal(HttpStatusCode.Created, manualApplication.StatusCode);

        using var imported = await client.PostAsJsonAsync(route, request, Json, cancellation);
        var result = await ReadAsync<RecruitingCandidateImportResult>(imported, cancellation);
        Assert.Equal(2, result.Succeeded);
        Assert.Equal(4, result.Failed);
        Assert.Equal(Enumerable.Range(1, 6), result.Rows.Select(row => row.Row));
        Assert.NotNull(result.Rows[0].ApplicationId);
        Assert.Equal(["invalid_input", "invalid_publication", "invalid_idempotency_key", "application_exists"],
            result.Rows.Where(row => row.ErrorCode is not null).Select(row => row.ErrorCode));

        using var replayed = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(result.Rows, (await ReadAsync<RecruitingCandidateImportResult>(replayed, cancellation)).Rows);
        using var changed = await client.PostAsJsonAsync(route, request with { Rows = [valid with { DisplayName = "Changed" }] }, Json, cancellation);
        Assert.Equal("idempotency_conflict", Assert.Single((await ReadAsync<RecruitingCandidateImportResult>(changed, cancellation)).Rows).ErrorCode);

        await VacancyActionAsync(client, hr, $"/api/v1/vacancies/{vacancy.Id}", "pause", vacancy.Version, cancellation);
        using var paused = await client.PostAsJsonAsync(route, request with { Rows = [valid, unknownSource] }, Json, cancellation);
        var afterPause = await ReadAsync<RecruitingCandidateImportResult>(paused, cancellation);
        Assert.Equal(result.Rows[0], afterPause.Rows[0]);
        Assert.Equal("invalid_transition", afterPause.Rows[1].ErrorCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(3, await database.Set<RecruitingCandidate>().CountAsync(row => row.IntakeVacancyId == vacancy.Id, cancellation));
        Assert.Equal(3, await database.Set<CandidateApplication>().CountAsync(row => row.VacancyId == vacancy.Id, cancellation));
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.Code == "application_imported_by_hr" && row.UserId == hr.User.Id, cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateSegmentsKeepPersonalFiltersAndReevaluateVacancyAccess()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var other = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);

        const string route = "/api/v1/candidate-segments";
        var filters = new CandidateSegmentFilters(VacancyId: vacancy.Id, Origin: CandidateOrigin.StaffIntake, InReserve: true);
        var request = new CreateCandidateSegmentRequest("Reserve candidates", filters);
        Authorize(client, manager);
        using var forbidden = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Authorize(client, other);
        using var hiddenVacancy = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenVacancy.StatusCode);

        Authorize(client, hr);
        using var manual = await client.PostAsJsonAsync("/api/v1/candidates",
            new CreateRecruitingCandidateRequest(vacancy.Id, "Segment candidate", "segment@example.invalid"), Json, cancellation);
        var candidate = await ReadAsync<RecruitingCandidateReceipt>(manual, cancellation);
        using var created = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var segment = await ReadAsync<CandidateSegmentDetail>(created, cancellation);
        var path = $"{route}/{segment.Id}";
        using var before = await client.GetAsync($"{path}/candidates", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<RecruitingCandidateCard>>(before, cancellation)).Items);
        using var entered = await client.PostAsync($"/api/v1/candidates/{candidate.Id}/reserve", null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, entered.StatusCode);
        using var after = await client.GetAsync($"{path}/candidates?sort=name&pageSize=1", cancellation);
        Assert.Equal(candidate.Id, Assert.Single((await ReadAsync<PagedResult<RecruitingCandidateCard>>(after, cancellation)).Items).Id);
        using var update = await client.PatchAsJsonAsync(path, new UpdateCandidateSegmentRequest(1, "Priority reserve", filters), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<CandidateSegmentDetail>(update, cancellation)).Version);
        using var stale = await client.DeleteAsync($"{path}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var list = await client.GetAsync($"{route}?search=PRIORITY&pageSize=1", cancellation);
        Assert.Equal(segment.Id, Assert.Single((await ReadAsync<PagedResult<CandidateSegmentDetail>>(list, cancellation)).Items).Id);

        var replacementId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.Memberships.Add(new Membership(replacementId, hr.Context.OrganizationId!.Value, interviewer.User.Id, UserRole.Hr));
            await database.SaveChangesAsync(cancellation);
        }

        var replacement = await LoginAsync(client, "interviewer@example.invalid", password, cancellation, replacementId);
        Authorize(client, admin);
        using var transfer = await client.PatchAsJsonAsync($"/api/v1/vacancies/{vacancy.Id}",
            new ReviseVacancyRequest(vacancy.Version, RecruiterMembershipId: replacementId), Json, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, transfer.StatusCode);
        Authorize(client, replacement);
        using var notShared = await client.GetAsync($"{path}/candidates", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, notShared.StatusCode);
        Authorize(client, hr);
        using var revokedScope = await client.GetAsync($"{path}/candidates", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, revokedScope.StatusCode);
        using var removed = await client.DeleteAsync($"{path}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var remaining = await client.GetAsync(route, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateSegmentDetail>>(remaining, cancellation)).Items);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task DuplicateHintsMatchContactsAndNamesOnlyInsideRecruiterScope()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("phone-match@example.invalid", password, "Phone comparison"), Json, cancellation);
        var phoneMatch = await ReadAsync<AuthResponse>(registration, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        const string subjectName = "Duplicate_% Subject";
        foreach (var account in new[] { candidate, phoneMatch })
        {
            Authorize(client, account);
            using var profile = await client.PatchAsJsonAsync("/api/v1/me", new UpdateMyProfileRequest(account.User.Id == candidate.User.Id ? subjectName : null,
                new CandidateProfileUpdate("+77001234567", null)), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
            using var sent = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
            Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
        }

        var now = DateTimeOffset.UtcNow;
        var organization = hr.Context.OrganizationId!.Value;
        var hiddenVacancy = BuildVacancy(organization, "Unassigned", now, published: true);
        var otherVacancy = BuildVacancy(outsider.Context.OrganizationId!.Value, "Other organization", now, published: true);
        var emailMatch = new RecruitingCandidate(organization, Guid.NewGuid(), null, vacancy.Id, "Email comparison", "candidate@example.invalid", now);
        var nameMatch = new RecruitingCandidate(organization, Guid.NewGuid(), null, vacancy.Id, subjectName.ToLowerInvariant(),
            "name-match@example.invalid", now);
        var hidden = new RecruitingCandidate(organization, Guid.NewGuid(), null, hiddenVacancy.Id, subjectName, "candidate@example.invalid", now);
        var foreign = new RecruitingCandidate(otherVacancy.OrganizationId, Guid.NewGuid(), null, otherVacancy.Id, subjectName,
            "candidate@example.invalid", now);
        var unrelated = new RecruitingCandidate(organization, Guid.NewGuid(), null, vacancy.Id, "Duplicate_A Subject", "different@example.invalid", now);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            database.AddRange(hiddenVacancy, otherVacancy, emailMatch, nameMatch, hidden, foreign, unrelated);
            await database.SaveChangesAsync(cancellation);
        }

        const string route = "/api/v1/candidates/duplicates";
        var path = $"{route}?candidateId={candidate.User.Id}";
        Authorize(client, manager);
        using var wrongRole = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, wrongRole.StatusCode);
        Authorize(client, outsider);
        using var wrongOrganization = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, wrongOrganization.StatusCode);
        Authorize(client, hr);
        using var noId = await client.GetAsync(route, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, noId.StatusCode);
        using var unassigned = await client.GetAsync($"{route}?candidateId={hidden.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unassigned.StatusCode);
        using var response = await client.GetAsync(path, cancellation);
        var body = await ReadAsync<JsonElement>(response, cancellation);
        var page = Assert.IsType<PagedResult<CandidateDuplicateHint>>(body.Deserialize<PagedResult<CandidateDuplicateHint>>(Json));
        Assert.Equal(3, page.Total);
        Assert.Equal([DuplicateMatchReason.SameEmail], Assert.Single(page.Items, row => row.CandidateId == emailMatch.Id).Reasons);
        Assert.Equal([DuplicateMatchReason.SamePhone], Assert.Single(page.Items, row => row.CandidateId == phoneMatch.User.Id).Reasons);
        Assert.Equal([DuplicateMatchReason.SameDisplayName], page.Items[^1].Reasons);
        Assert.Equal(nameMatch.Id, page.Items[^1].CandidateId);
        Assert.All(body.GetProperty("items").EnumerateArray(), row =>
        {
            Assert.False(row.TryGetProperty("email", out _));
            Assert.False(row.TryGetProperty("phone", out _));
        });
        using var paged = await client.GetAsync($"{path}&page=3&pageSize=1", cancellation);
        Assert.Equal(nameMatch.Id, Assert.Single((await ReadAsync<PagedResult<CandidateDuplicateHint>>(paged, cancellation)).Items).CandidateId);
        using var none = await client.GetAsync($"{route}?candidateId={unrelated.Id}", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateDuplicateHint>>(none, cancellation)).Items);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task CandidateMergePreservesApplicationHistoryAndOriginalReplay()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var target = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var intake = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var second = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, target);
        using var existingApplication = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(second.Id), Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Created, existingApplication.StatusCode);

        Authorize(client, hr);
        var source = await AddManualCandidateAsync(client, intake.Id, "Manual source", "candidate@example.invalid", cancellation);
        var sameVacancy = await AddManualCandidateAsync(client, second.Id, "Conflicting source", "candidate@example.invalid", cancellation);
        var differentEmail = await AddManualCandidateAsync(client, intake.Id, "Different identity", "different-email@example.invalid", cancellation);
        var key = Guid.NewGuid();
        var sourceApplication = new ApplyForVacancyRequest(intake.Id, CandidateId: source);
        using var submission = await SubmitApplicationAsync(client, sourceApplication, key, cancellation);
        Assert.Equal(HttpStatusCode.Created, submission.StatusCode);
        var originalBody = await submission.Content.ReadAsStringAsync(cancellation);
        var versionOne = Assert.IsType<StaffApplicationDetail>(JsonSerializer.Deserialize<StaffApplicationDetail>(originalBody, Json));
        using var conflictApplication = await SubmitApplicationAsync(client,
            new ApplyForVacancyRequest(second.Id, CandidateId: sameVacancy), Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Created, conflictApplication.StatusCode);
        using var tag = await client.PostAsJsonAsync($"/api/v1/candidates/{source}/tags", new AddRecruitingCandidateTagRequest("Available"), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, tag.StatusCode);
        using var reserve = await client.PostAsync($"/api/v1/candidates/{source}/reserve", null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, reserve.StatusCode);

        const string route = "/api/v1/candidates/merge";
        var request = new MergeCandidatesRequest(source, target.User.Id, 1, 1, "Reviewed matching email");
        Authorize(client, manager);
        using var denied = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, outsider);
        using var crossTenant = await client.PostAsJsonAsync(route, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
        Authorize(client, hr);
        using var identity = await client.PostAsJsonAsync(route, request with { SourceId = differentEmail }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, identity.StatusCode);
        Assert.Equal("merge_identity_conflict", (await identity.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var active = await client.PostAsJsonAsync(route, request with { SourceId = sameVacancy }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, active.StatusCode);
        Assert.Equal("merge_application_conflict", (await active.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var stale = await client.PostAsJsonAsync(route, request with { TargetVersion = 2 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var merged = await client.PostAsJsonAsync(route, request, Json, cancellation);
        var receipt = await ReadAsync<CandidateMergeReceipt>(merged, cancellation);
        Assert.Equal(1, receipt.ApplicationsMoved);
        Assert.Equal(2, receipt.TargetVersion);
        using var archived = await client.GetAsync($"/api/v1/candidates/{source}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, archived.StatusCode);
        using var targetCard = await client.GetAsync($"/api/v1/candidates/{target.User.Id}", cancellation);
        var details = await ReadAsync<RecruitingCandidateCard>(targetCard, cancellation);
        Assert.Equal(2, details.ApplicationCount);
        Assert.Equal("Available", Assert.Single(details.Tags).Name);
        Assert.True(details.InReserve);
        using var replay = await SubmitApplicationAsync(client, sourceApplication, key, cancellation);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(originalBody, await replay.Content.ReadAsStringAsync(cancellation));
        using var noNewSubmission = await SubmitApplicationAsync(client, sourceApplication, Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Conflict, noNewSubmission.StatusCode);

        Authorize(client, target);
        using var moved = await client.GetAsync($"/api/v1/applications/{versionOne.Id}", cancellation);
        var candidateView = await ReadAsync<CandidateApplicationDetail>(moved, cancellation);
        Assert.Equal(versionOne.Id, candidateView.Id);
        Assert.Equal(versionOne.CanonicalStage, candidateView.CanonicalStage);
        Assert.Equal(2, candidateView.Version);
        using var history = await client.GetAsync($"/api/v1/applications/{versionOne.Id}/timeline", cancellation);
        var events = (await ReadAsync<PagedResult<CandidateApplicationEvent>>(history, cancellation)).Items;
        Assert.Equal([1, 2], events.Select(item => item.Version));
        Assert.Equal("candidate_merged", events[^1].StatusReason);

        var importVacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var import = new ImportRecruitingCandidatesRequest(importVacancy.Id,
            [new ImportRecruitingCandidateRow("Imported source", "candidate@example.invalid", Guid.NewGuid().ToString())]);
        Authorize(client, hr);
        using var imported = await client.PostAsJsonAsync("/api/v1/candidates/import", import, Json, cancellation);
        var importedRow = Assert.Single((await ReadAsync<RecruitingCandidateImportResult>(imported, cancellation)).Rows);
        using var mergedImport = await client.PostAsJsonAsync(route, request with { SourceId = importedRow.CandidateId!.Value, TargetVersion = 2 },
            Json, cancellation);
        Assert.Equal(3, (await ReadAsync<CandidateMergeReceipt>(mergedImport, cancellation)).TargetVersion);
        using var importReplay = await client.PostAsJsonAsync("/api/v1/candidates/import", import, Json, cancellation);
        Assert.Equal(importedRow, Assert.Single((await ReadAsync<RecruitingCandidateImportResult>(importReplay, cancellation)).Rows));

        var hidden = BuildVacancy(hr.Context.OrganizationId!.Value, "Unassigned posting", DateTimeOffset.UtcNow, published: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        database.Add(hidden);
        await database.SaveChangesAsync(cancellation);
        Authorize(client, target);
        using var hiddenApplication = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(hidden.Id), Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Created, hiddenApplication.StatusCode);
        Authorize(client, hr);
        using var inaccessibleHistory = await client.PostAsJsonAsync(route, request with { SourceId = sameVacancy, TargetVersion = 3 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, inaccessibleHistory.StatusCode);
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.Code == "candidates_merged" && row.UserId == hr.User.Id, cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task ApplicationTransferPreservesHistoryAndChecksBothVacancies()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var origin = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var destination = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var occupied = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var hidden = BuildVacancy(hr.Context.OrganizationId!.Value, "Unassigned vacancy", DateTimeOffset.UtcNow, published: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        database.Add(hidden);
        await database.SaveChangesAsync(cancellation);

        Authorize(client, candidate);
        var payload = new ApplyForVacancyRequest(origin.Id);
        var key = Guid.NewGuid();
        using var submission = await SubmitApplicationAsync(client, payload, key, cancellation);
        var originalBody = await submission.Content.ReadAsStringAsync(cancellation);
        var source = Assert.IsType<CandidateApplicationDetail>(JsonSerializer.Deserialize<CandidateApplicationDetail>(originalBody, Json));
        using var existing = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(occupied.Id), Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Created, existing.StatusCode);

        var route = $"/api/v1/applications/{source.Id}";
        var request = new TransferApplicationRequest(destination.Id, source.Version, "Candidate requested a different vacancy");
        using var candidateDenied = await client.PostAsJsonAsync($"{route}/transfer", request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateDenied.StatusCode);
        Authorize(client, manager);
        using var denied = await client.PostAsJsonAsync($"{route}/transfer", request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, outsider);
        using var otherOrganization = await client.PostAsJsonAsync($"{route}/transfer", request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, otherOrganization.StatusCode);
        Authorize(client, hr);
        using var unassigned = await client.PostAsJsonAsync($"{route}/transfer", request with { TargetVacancyId = hidden.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unassigned.StatusCode);
        using var conflict = await client.PostAsJsonAsync($"{route}/transfer", request with { TargetVacancyId = occupied.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("application_exists", (await conflict.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());

        using var transferred = await client.PostAsJsonAsync($"{route}/transfer", request, Json, cancellation);
        var receipt = await ReadAsync<ApplicationTransferReceipt>(transferred, cancellation);
        Assert.Equal((source.Id, 2, destination.Id, 1), (receipt.SourceApplicationId, receipt.SourceVersion, receipt.TargetVacancyId, receipt.TargetVersion));
        Assert.NotEqual(source.Id, receipt.TargetApplicationId);
        using var stale = await client.PostAsJsonAsync($"{route}/transfer", request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("version_conflict", (await stale.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());

        Authorize(client, candidate);
        using var detail = await client.GetAsync($"/api/v1/applications/{receipt.TargetApplicationId}", cancellation);
        var target = await ReadAsync<CandidateApplicationDetail>(detail, cancellation);
        Assert.Equal((destination.Id, ApplicationStage.New, "application_received_by_transfer"), (target.VacancyId, target.CanonicalStage, target.StatusReason));
        using var history = await client.GetAsync($"{route}/timeline", cancellation);
        var events = (await ReadAsync<PagedResult<CandidateApplicationEvent>>(history, cancellation)).Items;
        Assert.Equal([1, 2], events.Select(row => row.Version));
        Assert.Equal(source.CanonicalStage, events[^1].CanonicalStage);
        Assert.Equal("application_transferred", events[^1].StatusReason);
        using var withdraw = await client.PostAsJsonAsync($"{route}/withdraw", new WithdrawApplicationRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, withdraw.StatusCode);
        using var replay = await SubmitApplicationAsync(client, payload, key, cancellation);
        Assert.Equal(originalBody, await replay.Content.ReadAsStringAsync(cancellation));
        using var reapply = await SubmitApplicationAsync(client, payload, Guid.NewGuid(), cancellation);
        Assert.Equal(HttpStatusCode.Created, reapply.StatusCode);
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.Code == "application_transferred" && row.UserId == hr.User.Id, cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task PipelineTemplatesKeepAnOrderedGraphAndIndependentTenantRevisions()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var first = new PipelineStageDraft(Guid.NewGuid(), "Received", ApplicationStage.New, 24, UserRole.Hr);
        var second = new PipelineStageDraft(Guid.NewGuid(), "Recruiter review", ApplicationStage.Screening, 48, UserRole.Hr);
        var third = new PipelineStageDraft(Guid.NewGuid(), "Manager review", ApplicationStage.Screening, 24, UserRole.HiringManager);
        var last = new PipelineStageDraft(Guid.NewGuid(), "Rejected", ApplicationStage.Rejected, null, null);
        var draft = new PipelineTemplateDraft("Standard hiring", [first, second, third, last],
            [new(first.Id, second.Id), new(second.Id, third.Id), new(third.Id, last.Id)]);
        const string route = "/api/v1/templates/pipeline";

        Authorize(client, hr);
        using var denied = await client.PostAsJsonAsync(route, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, admin);
        using var unreachable = await client.PostAsJsonAsync(route, draft with { Transitions = [new(first.Id, second.Id)] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, unreachable.StatusCode);
        Assert.Equal("invalid_pipeline", (await unreachable.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var missingCanonical = await client.PostAsJsonAsync(route, draft with { Stages = [first with { CanonicalStage = null }, second, third, last] },
            Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, missingCanonical.StatusCode);
        using var created = await client.PostAsJsonAsync(route, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var versionOne = await ReadAsync<PipelineTemplateDetail>(created, cancellation);
        var detailPath = $"{route}/{versionOne.Id}";
        Assert.Equal(detailPath, created.Headers.Location!.AbsolutePath);
        Assert.Equal(1, versionOne.Version);

        var update = new UpdatePipelineTemplateRequest(1, draft with { Name = "Updated hiring", Stages = [first, second, third with { SlaHours = 72 }, last] });
        using var revised = await client.PatchAsJsonAsync(detailPath, update, Json, cancellation);
        Assert.Equal(2, (await ReadAsync<PipelineTemplateDetail>(revised, cancellation)).Version);
        using var stale = await client.PatchAsJsonAsync(detailPath, update, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        Authorize(client, hr);
        using var previous = await client.GetAsync($"{detailPath}?version=1", cancellation);
        var old = await ReadAsync<PipelineTemplateDetail>(previous, cancellation);
        Assert.Equal(draft.Stages, old.Draft.Stages);
        Assert.Equal(versionOne.Draft.Transitions, old.Draft.Transitions);
        using var latest = await client.GetAsync(detailPath, cancellation);
        var current = await ReadAsync<PipelineTemplateDetail>(latest, cancellation);
        Assert.Equal(72, current.Draft.Stages[2].SlaHours);
        Assert.Equal(UserRole.HiringManager, current.Draft.Stages[2].AssigneeRole);
        using var list = await client.GetAsync(route, cancellation);
        Assert.Equal(2, Assert.Single((await ReadAsync<PagedResult<PipelineTemplateSummary>>(list, cancellation)).Items).Version);

        Authorize(client, outsider);
        using var hidden = await client.GetAsync(detailPath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var foreignList = await client.GetAsync(route, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<PipelineTemplateSummary>>(foreignList, cancellation)).Items);
        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{detailPath}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var archivedVersion = await client.GetAsync($"{detailPath}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, archivedVersion.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(3, await database.SecurityEvents.CountAsync(row => row.Code.StartsWith("pipeline_template_") && row.UserId == admin.User.Id,
            cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task VacancyPipelineKeepsTheEntryStageAcrossReassignmentAndReplays()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var origin = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var target = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var path = $"/api/v1/vacancies/{origin.Id}/pipeline";
        var targetPath = $"/api/v1/vacancies/{target.Id}/pipeline";
        const string templates = "/api/v1/templates/pipeline";
        var first = new PipelineStageDraft(Guid.NewGuid(), "Received", ApplicationStage.New, 24, UserRole.Hr);
        var second = first with { Id = Guid.NewGuid(), Name = "Inbox" };
        Authorize(client, admin);
        using var created = await client.PostAsJsonAsync(templates, new PipelineTemplateDraft("Hiring", [first], []), Json, cancellation);
        var template = await ReadAsync<PipelineTemplateDetail>(created, cancellation);
        using var revised = await client.PatchAsJsonAsync($"{templates}/{template.Id}",
            new UpdatePipelineTemplateRequest(1, new PipelineTemplateDraft("Hiring", [second], [])), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<PipelineTemplateDetail>(revised, cancellation)).Version);

        Authorize(client, manager);
        using var empty = await client.GetAsync(path, cancellation);
        Assert.Equal(new VacancyPipelineDetail(origin.Id, 0, null, null), await ReadAsync<VacancyPipelineDetail>(empty, cancellation));
        var assignFirst = new AssignVacancyPipelineRequest(0, template.Id, 1);
        using var denied = await client.PatchAsJsonAsync(path, assignFirst, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, outsider);
        using var foreign = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var foreignWrite = await client.PatchAsJsonAsync(path, assignFirst, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignWrite.StatusCode);

        Authorize(client, hr);
        using var assigned = await client.PatchAsJsonAsync(path, assignFirst, Json, cancellation);
        var pinned = await ReadAsync<VacancyPipelineDetail>(assigned, cancellation);
        Assert.Equal((1, 1), (pinned.Version, pinned.Template!.Version));
        using var targetAssigned = await client.PatchAsJsonAsync(targetPath, assignFirst with { TemplateVersion = 2 }, Json, cancellation);
        Assert.Equal(2, (await ReadAsync<VacancyPipelineDetail>(targetAssigned, cancellation)).Template!.Version);

        var manualCandidate = await AddManualCandidateAsync(client, origin.Id, "Manual pipeline applicant", "pipeline-manual@example.invalid", cancellation);
        var manualPayload = new ApplyForVacancyRequest(origin.Id, CandidateId: manualCandidate);
        var manualKey = Guid.NewGuid();
        using var manual = await SubmitApplicationAsync(client, manualPayload, manualKey, cancellation);
        var manualBody = await manual.Content.ReadAsStringAsync(cancellation);
        Assert.Equal(first.Id, Assert.IsType<StaffApplicationDetail>(JsonSerializer.Deserialize<StaffApplicationDetail>(manualBody, Json)).StageId);

        Authorize(client, candidate);
        var payload = new ApplyForVacancyRequest(origin.Id);
        var key = Guid.NewGuid();
        using var applicationResponse = await SubmitApplicationAsync(client, payload, key, cancellation);
        var original = await applicationResponse.Content.ReadAsStringAsync(cancellation);
        var submitted = Assert.IsType<CandidateApplicationDetail>(JsonSerializer.Deserialize<CandidateApplicationDetail>(original, Json));
        Assert.Equal(first.Id, submitted.StageId);

        Authorize(client, hr);
        using var stale = await client.PatchAsJsonAsync(path, assignFirst with { TemplateVersion = 2 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var reassigned = await client.PatchAsJsonAsync(path, assignFirst with { Version = 1, TemplateVersion = 2 }, Json, cancellation);
        Assert.Equal(2, (await ReadAsync<VacancyPipelineDetail>(reassigned, cancellation)).Version);
        using var manualReplay = await SubmitApplicationAsync(client, manualPayload, manualKey, cancellation);
        Assert.Equal(manualBody, await manualReplay.Content.ReadAsStringAsync(cancellation));
        using var imported = await client.PostAsJsonAsync("/api/v1/candidates/import", new ImportRecruitingCandidatesRequest(origin.Id,
            [new ImportRecruitingCandidateRow("Imported applicant", "pipeline-import@example.invalid", Guid.NewGuid().ToString())]), Json, cancellation);
        var importedRow = Assert.Single((await ReadAsync<RecruitingCandidateImportResult>(imported, cancellation)).Rows);
        using var importedDetail = await client.GetAsync($"/api/v1/applications/{importedRow.ApplicationId}", cancellation);
        Assert.Equal(second.Id, (await ReadAsync<StaffApplicationDetail>(importedDetail, cancellation)).StageId);

        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{templates}/{template.Id}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        Authorize(client, manager);
        using var pipeline = await client.GetAsync(targetPath, cancellation);
        Assert.Equal(second.Id, Assert.Single((await ReadAsync<VacancyPipelineDetail>(pipeline, cancellation)).Template!.Draft.Stages).Id);

        Authorize(client, hr);
        using var transfer = await client.PostAsJsonAsync($"/api/v1/applications/{submitted.Id}/transfer",
            new TransferApplicationRequest(target.Id, 1, "Candidate requested another role"), Json, cancellation);
        var transferReceipt = await ReadAsync<ApplicationTransferReceipt>(transfer, cancellation);
        using var moved = await client.GetAsync($"/api/v1/applications/{transferReceipt.TargetApplicationId}", cancellation);
        Assert.Equal(second.Id, (await ReadAsync<StaffApplicationDetail>(moved, cancellation)).StageId);

        Authorize(client, candidate);
        using var replay = await SubmitApplicationAsync(client, payload, key, cancellation);
        Assert.Equal(original, await replay.Content.ReadAsStringAsync(cancellation));
        using var newSubmission = await SubmitApplicationAsync(client, payload, Guid.NewGuid(), cancellation);
        Assert.Equal(second.Id, (await ReadAsync<CandidateApplicationDetail>(newSubmission, cancellation)).StageId);
        using var timeline = await client.GetAsync($"/api/v1/applications/{submitted.Id}/timeline", cancellation);
        Assert.All((await ReadAsync<PagedResult<CandidateApplicationEvent>>(timeline, cancellation)).Items, entry => Assert.Equal(first.Id, entry.StageId));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task ApplicationTransitionUsesThePinnedGraphAndKeepsStaffReasonsPrivate()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var fallback = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var pipelinePath = $"/api/v1/vacancies/{vacancy.Id}/pipeline";
        var entry = new PipelineStageDraft(Guid.NewGuid(), "Received", ApplicationStage.New, 24, UserRole.Hr);
        var interview = new PipelineStageDraft(Guid.NewGuid(), "Panel", ApplicationStage.Interview, 48, UserRole.HiringManager);
        var rejection = new PipelineStageDraft(Guid.NewGuid(), "Rejected", ApplicationStage.Rejected, null, null);
        var draft = new PipelineTemplateDraft("Interview pipeline", [entry, interview, rejection],
            [new(entry.Id, interview.Id), new(interview.Id, rejection.Id)]);
        const string templates = "/api/v1/templates/pipeline";
        Authorize(client, admin);
        using var templateResponse = await client.PostAsJsonAsync(templates, draft, Json, cancellation);
        var template = await ReadAsync<PipelineTemplateDetail>(templateResponse, cancellation);
        var revisedDraft = draft with { Stages = [entry, rejection], Transitions = [new(entry.Id, rejection.Id)] };
        using var revised = await client.PatchAsJsonAsync($"{templates}/{template.Id}", new UpdatePipelineTemplateRequest(1, revisedDraft), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<PipelineTemplateDetail>(revised, cancellation)).Version);

        Authorize(client, hr);
        using var assigned = await client.PatchAsJsonAsync(pipelinePath, new AssignVacancyPipelineRequest(0, template.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var initial = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        using var fallbackSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(fallback.Id), Guid.NewGuid(), cancellation);
        var baseline = await ReadAsync<CandidateApplicationDetail>(fallbackSubmission, cancellation);
        var detailsPath = $"/api/v1/applications/{initial.Id}";
        var path = $"{detailsPath}/transition";
        var move = new TransitionApplicationRequest(interview.Id, 1, "Panel review arranged");
        using var candidateDenied = await client.PostAsJsonAsync(path, move, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateDenied.StatusCode);
        Authorize(client, manager);
        using var managerDenied = await client.PostAsJsonAsync(path, move, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerDenied.StatusCode);
        Authorize(client, outsider);
        using var hidden = await client.PostAsJsonAsync(path, move, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        Authorize(client, hr);
        using var reassigned = await client.PatchAsJsonAsync(pipelinePath, new AssignVacancyPipelineRequest(1, template.Id, 2), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        using var beforeResponse = await client.GetAsync(detailsPath, cancellation);
        var before = await ReadAsync<StaffApplicationDetail>(beforeResponse, cancellation);
        Assert.Equal(initial.CreatedAt.AddHours(24), before.StageDueAt);
        Assert.Equal(UserRole.Hr, before.StageAssigneeRole);
        Assert.Equal(interview.Id, Assert.Single(before.TransitionTargets!).Id);
        using var skipped = await client.PostAsJsonAsync(path, move with { StageId = rejection.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, skipped.StatusCode);
        using var advanced = await client.PostAsJsonAsync(path, move, Json, cancellation);
        var receipt = await ReadAsync<ApplicationTransitionReceipt>(advanced, cancellation);
        Assert.Equal((2, ApplicationStage.Interview, interview.Id), (receipt.Version, receipt.CanonicalStage, receipt.StageId));
        Assert.Equal(receipt.UpdatedAt.AddHours(48), receipt.StageDueAt);
        Assert.Equal(UserRole.HiringManager, receipt.StageAssigneeRole);
        using var stale = await client.PostAsJsonAsync(path, move, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("version_conflict", (await stale.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var noReason = await client.PostAsJsonAsync(path, new TransitionApplicationRequest(rejection.Id, 2), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        const string privateReason = "Internal panel feedback";
        using var rejected = await client.PostAsJsonAsync(path, new TransitionApplicationRequest(rejection.Id, 2, privateReason), Json, cancellation);
        var rejectedReceipt = await ReadAsync<ApplicationTransitionReceipt>(rejected, cancellation);
        Assert.Equal(ApplicationStage.Rejected, rejectedReceipt.CanonicalStage);
        Assert.Null(rejectedReceipt.StageDueAt);
        using var staffResponse = await client.GetAsync(detailsPath, cancellation);
        var staff = await ReadAsync<StaffApplicationDetail>(staffResponse, cancellation);
        Assert.Empty(staff.TransitionTargets!);
        Assert.Equal(privateReason, staff.RejectionReason);
        using var baselineResponse = await client.GetAsync($"/api/v1/applications/{baseline.Id}", cancellation);
        var defaultInterview = (await ReadAsync<StaffApplicationDetail>(baselineResponse, cancellation)).TransitionTargets!
            .Single(stage => stage.CanonicalStage == ApplicationStage.Interview);
        using var defaultAdvanced = await client.PostAsJsonAsync($"/api/v1/applications/{baseline.Id}/transition",
            new TransitionApplicationRequest(defaultInterview.Id, 1), Json, cancellation);
        Assert.Equal(ApplicationStage.Interview, (await ReadAsync<ApplicationTransitionReceipt>(defaultAdvanced, cancellation)).CanonicalStage);

        Authorize(client, candidate);
        using var candidateView = await client.GetAsync(detailsPath, cancellation);
        var candidateBody = await candidateView.Content.ReadAsStringAsync(cancellation);
        Assert.DoesNotContain(privateReason, candidateBody, StringComparison.Ordinal);
        Assert.DoesNotContain("stageAssigneeRole", candidateBody, StringComparison.Ordinal);
        using var historyResponse = await client.GetAsync($"{detailsPath}/timeline", cancellation);
        var history = (await ReadAsync<PagedResult<CandidateApplicationEvent>>(historyResponse, cancellation)).Items;
        Assert.Equal([1, 2, 3], history.Select(row => row.Version));
        Assert.Equal([entry.Id, interview.Id, rejection.Id], history.Select(row => row.StageId));
        Assert.Equal("application_rejected", history[^1].StatusReason);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(3, await database.SecurityEvents.CountAsync(row => row.Code == "application_stage_changed" && row.UserId == hr.User.Id, cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task AssignedManagerShortlistsAndRejectsWithoutExposingReasonsToCandidates()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var unrelatedManager = new Membership(Guid.NewGuid(), hr.Context.OrganizationId!.Value, interviewer.User.Id, UserRole.HiringManager);
        var foreignManager = new Membership(Guid.NewGuid(), outsider.Context.OrganizationId!.Value, manager.User.Id, UserRole.HiringManager);
        database.AddRange(unrelatedManager, foreignManager);
        await database.SaveChangesAsync(cancellation);
        var unassigned = await LoginAsync(client, "interviewer@example.invalid", password, cancellation, unrelatedManager.Id);
        var foreign = await LoginAsync(client, "manager@example.invalid", password, cancellation, foreignManager.Id);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var entry = await ReadAsync<CandidateApplicationDetail>(submission, cancellation);
        var detail = $"/api/v1/applications/{entry.Id}";
        var action = $"{detail}/decision";
        var list = $"/api/v1/applications?vacancyId={vacancy.Id}&shortlisted=true";
        var shortlist = new ApplicationDecisionRequest(ApplicationDecision.Shortlist, 2, "Internal shortlist note");
        Authorize(client, manager);
        using var early = await client.PostAsJsonAsync(action, shortlist with { Version = 1 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Authorize(client, hr);
        using var options = await client.GetAsync(detail, cancellation);
        var screening = (await ReadAsync<StaffApplicationDetail>(options, cancellation)).TransitionTargets!.Single(stage =>
            stage.CanonicalStage == ApplicationStage.Screening);
        using var advanced = await client.PostAsJsonAsync($"{detail}/transition", new TransitionApplicationRequest(screening.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, advanced.StatusCode);
        using var hrDenied = await client.PostAsJsonAsync(action, shortlist, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hrDenied.StatusCode);
        Authorize(client, unassigned);
        using var unrelated = await client.PostAsJsonAsync(action, shortlist, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
        Authorize(client, foreign);
        using var crossTenant = await client.PostAsJsonAsync(action, shortlist, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);

        Authorize(client, manager);
        using var blank = await client.PostAsJsonAsync(action, shortlist with { Reason = " " }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        using var shortlisted = await client.PostAsJsonAsync(action, shortlist, Json, cancellation);
        var receipt = await ReadAsync<ApplicationDecisionReceipt>(shortlisted, cancellation);
        Assert.Equal((3, screening.Id), (receipt.Version, receipt.StageId));
        using var stale = await client.PostAsJsonAsync(action, shortlist, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var duplicate = await client.PostAsJsonAsync(action, shortlist with { Version = 3 }, Json, cancellation);
        Assert.Equal("already_shortlisted", (await duplicate.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var shortlistList = await client.GetAsync(list, cancellation);
        Assert.Equal(entry.Id, Assert.Single((await ReadAsync<PagedResult<StaffApplicationDetail>>(shortlistList, cancellation)).Items).Id);
        using var staffDetail = await client.GetAsync(detail, cancellation);
        var staff = await ReadAsync<StaffApplicationDetail>(staffDetail, cancellation);
        Assert.Equal(shortlist.Reason, staff.ShortlistReason);
        Assert.Equal(["reject"], staff.AllowedActions);
        var rejection = Assert.Single(staff.DecisionTargets!);
        var reject = new ApplicationDecisionRequest(ApplicationDecision.Reject, 3, "Internal rejection note", rejection.Id);
        using var rejected = await client.PostAsJsonAsync(action, reject, Json, cancellation);
        Assert.Equal(ApplicationStage.Rejected, (await ReadAsync<ApplicationDecisionReceipt>(rejected, cancellation)).CanonicalStage);
        using var closedList = await client.GetAsync(list, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<StaffApplicationDetail>>(closedList, cancellation)).Items);

        Authorize(client, candidate);
        using var candidateDetail = await client.GetAsync(detail, cancellation);
        var body = await candidateDetail.Content.ReadAsStringAsync(cancellation);
        Assert.DoesNotContain("Internal", body, StringComparison.Ordinal);
        Assert.DoesNotContain("shortlisted", body, StringComparison.OrdinalIgnoreCase);
        using var candidateHistory = await client.GetAsync($"{detail}/timeline", cancellation);
        var events = (await ReadAsync<PagedResult<CandidateApplicationEvent>>(candidateHistory, cancellation)).Items;
        Assert.Equal([1, 2, 4], events.Select(row => row.Version));
        Assert.Equal("application_rejected", events[^1].StatusReason);
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == manager.User.Id
            && (row.Code == "application_shortlisted" || row.Code == "application_rejected_by_manager"), cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task StageAssigneeFollowsMembershipScopeAndClearsOnStageChange()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var organization = hr.Context.OrganizationId!.Value;
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var department = new Department(Guid.NewGuid(), organization, "Other unit", null, DateTimeOffset.UtcNow);
        var colleague = new Membership(Guid.NewGuid(), organization, interviewer.User.Id, UserRole.Hr);
        var scopedHr = new Membership(Guid.NewGuid(), organization, manager.User.Id, UserRole.Hr, department.Id);
        database.AddRange(department, colleague, scopedHr);
        await database.SaveChangesAsync(cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var entry = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        var detail = $"/api/v1/applications/{entry.Id}";
        var route = $"{detail}/stage-assignee";
        var change = new AssignApplicationStageRequest(2, colleague.Id, "Coordinate candidate review");

        Authorize(client, hr);
        using var starter = await client.GetAsync(detail, cancellation);
        var screening = (await ReadAsync<StaffApplicationDetail>(starter, cancellation)).TransitionTargets!
            .Single(stage => stage.CanonicalStage == ApplicationStage.Screening);
        using var entered = await client.PostAsJsonAsync($"{detail}/transition", new TransitionApplicationRequest(screening.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, entered.StatusCode);
        using var wrongRole = await client.PatchAsJsonAsync(route, change with { MembershipId = manager.Context.MembershipId }, Json, cancellation);
        Assert.Equal("invalid_assignee", (await wrongRole.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var wrongScope = await client.PatchAsJsonAsync(route, change with { MembershipId = scopedHr.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongScope.StatusCode);
        using var wrongTenant = await client.PatchAsJsonAsync(route, change with { MembershipId = outsider.Context.MembershipId }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, wrongTenant.StatusCode);
        using var assigned = await client.PatchAsJsonAsync(route, change, Json, cancellation);
        var receipt = await ReadAsync<StageAssignmentReceipt>(assigned, cancellation);
        Assert.Equal((3, screening.Id, colleague.Id), (receipt.Version, receipt.StageId, receipt.MembershipId));
        using var stale = await client.PatchAsJsonAsync(route, change, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var unchanged = await client.PatchAsJsonAsync(route, change with { Version = 3 }, Json, cancellation);
        Assert.Equal(3, (await ReadAsync<StageAssignmentReceipt>(unchanged, cancellation)).Version);

        Authorize(client, manager);
        using var visible = await client.GetAsync(detail, cancellation);
        Assert.Equal(colleague.Id, (await ReadAsync<StaffApplicationDetail>(visible, cancellation)).StageAssigneeMembershipId);
        using var denied = await client.PatchAsJsonAsync(route, change with { Version = 3 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, outsider);
        using var hiddenHistory = await client.GetAsync(route, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenHistory.StatusCode);
        Authorize(client, candidate);
        using var candidateHistory = await client.GetAsync(route, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateHistory.StatusCode);
        using var candidateCard = await client.GetAsync(detail, cancellation);
        Assert.DoesNotContain("stageAssigneeMembershipId", await candidateCard.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);

        colleague.Revoke(DateTimeOffset.UtcNow);
        await database.SaveChangesAsync(cancellation);
        Authorize(client, hr);
        using var inactive = await client.GetAsync(detail, cancellation);
        var current = await ReadAsync<StaffApplicationDetail>(inactive, cancellation);
        Assert.Null(current.StageAssigneeMembershipId);
        using var cleared = await client.PatchAsJsonAsync(route, change with { Version = 3, MembershipId = null }, Json, cancellation);
        Assert.Null((await ReadAsync<StageAssignmentReceipt>(cleared, cancellation)).MembershipId);
        using var reassigned = await client.PatchAsJsonAsync(route, change with { Version = 4, MembershipId = hr.Context.MembershipId }, Json, cancellation);
        Assert.Equal(5, (await ReadAsync<StageAssignmentReceipt>(reassigned, cancellation)).Version);
        var next = current.TransitionTargets!.Single(stage => stage.CanonicalStage == ApplicationStage.Interview);
        using var advanced = await client.PostAsJsonAsync($"{detail}/transition", new TransitionApplicationRequest(next.Id, 5), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, advanced.StatusCode);
        using var nextDetail = await client.GetAsync(detail, cancellation);
        Assert.Null((await ReadAsync<StaffApplicationDetail>(nextDetail, cancellation)).StageAssigneeMembershipId);
        using var history = await client.GetAsync(route, cancellation);
        var events = (await ReadAsync<PagedResult<StageAssignmentEvent>>(history, cancellation)).Items;
        Assert.Equal([3, 4, 5], events.Select(row => row.Version));
        Assert.Equal(colleague.Id, events[1].PreviousMembershipId);
        Assert.All(events, row => Assert.Equal(screening.Id, row.StageId));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task BulkTransitionKeepsPerItemResultsAndCommitsOnlyOnce()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var first = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var second = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var foreignVacancy = BuildVacancy(outsider.Context.OrganizationId!.Value, "Other tenant", DateTimeOffset.UtcNow, published: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var organization = hr.Context.OrganizationId!.Value;
        var replacement = new Membership(Guid.NewGuid(), organization, interviewer.User.Id, UserRole.Hr);
        database.AddRange(foreignVacancy, replacement);
        await database.SaveChangesAsync(cancellation);

        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(first.Id), Guid.NewGuid(), cancellation);
        var success = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        using var staleSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(second.Id), Guid.NewGuid(), cancellation);
        var stale = await ReadAsync<CandidateApplicationDetail>(staleSubmission, cancellation);
        using var foreignSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(foreignVacancy.Id), Guid.NewGuid(), cancellation);
        var foreign = await ReadAsync<CandidateApplicationDetail>(foreignSubmission, cancellation);
        Authorize(client, hr);
        var manualId = await AddManualCandidateAsync(client, first.Id, "Bulk review", "bulk-review@example.invalid", cancellation);
        using var manualSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(first.Id, CandidateId: manualId),
            Guid.NewGuid(), cancellation);
        var manual = await ReadAsync<StaffApplicationDetail>(manualSubmission, cancellation);
        var targets = DefaultApplicationPipeline.NextStages(ApplicationStage.New);
        var interview = targets.Single(stage => stage.CanonicalStage == ApplicationStage.Interview).Id;
        var reject = targets.Single(stage => stage.CanonicalStage == ApplicationStage.Rejected).Id;
        var key = Guid.NewGuid();
        var batch = new BulkApplicationTransitionRequest([
            new(success.Id, interview, 1),
            new(stale.Id, interview, 30),
            new(foreign.Id, interview, 1),
            new(manual.Id, reject, 1),
            new(Guid.NewGuid(), Guid.Empty, 1)
        ]);
        Authorize(client, manager);
        using var forbidden = await SendAsync(batch, key);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Authorize(client, hr);
        using var invalid = await SendAsync(new BulkApplicationTransitionRequest([batch.Items[0], batch.Items[0]]), key);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var concurrent = await Task.WhenAll(SendAsync(batch, key), SendAsync(batch, key));
        using var firstResult = concurrent[0];
        using var sameResult = concurrent[1];
        Assert.Equal(HttpStatusCode.OK, firstResult.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sameResult.StatusCode);
        var body = await firstResult.Content.ReadAsStringAsync(cancellation);
        Assert.Equal(body, await sameResult.Content.ReadAsStringAsync(cancellation));
        var result = Assert.IsType<BulkApplicationTransitionReceipt>(JsonSerializer.Deserialize<BulkApplicationTransitionReceipt>(body, Json));
        Assert.Equal(batch.Items.Select(item => item.ApplicationId), result.Items.Select(item => item.ApplicationId));
        Assert.Equal([null, "version_conflict", "not_found", "rejection_reason_required", "invalid_input"], result.Items.Select(item => item.Code));
        Assert.Equal(ApplicationStage.Interview, result.Items[0].Transition!.CanonicalStage);
        Assert.All(result.Items.Skip(1), item => Assert.Null(item.Transition));
        using var conflicting = await SendAsync(new BulkApplicationTransitionRequest([batch.Items[0] with { Reason = "Changed payload" }]), key);
        Assert.Equal(HttpStatusCode.Conflict, conflicting.StatusCode);
        Assert.Equal("idempotency_conflict", (await conflicting.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var timeline = await client.GetAsync($"/api/v1/applications/{success.Id}/timeline", cancellation);
        Assert.Equal([1, 2], (await ReadAsync<PagedResult<CandidateApplicationEvent>>(timeline, cancellation)).Items.Select(row => row.Version));
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "application_stage_changed", cancellation));

        var vacancy = await database.Set<Vacancy>().SingleAsync(row => row.Id == first.Id, cancellation);
        vacancy.ReassignRecruiter(replacement.Id, DateTimeOffset.UtcNow);
        await database.SaveChangesAsync(cancellation);
        using var revokedScope = await SendAsync(batch, key);
        Assert.Equal(HttpStatusCode.NotFound, revokedScope.StatusCode);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE bulk_application_transitions SET expires_at = {past} WHERE organization_id = {organization} AND idempotency_key = {key}",
            cancellation);
        using var reused = await SendAsync(new BulkApplicationTransitionRequest([new(stale.Id, interview, 1)]), key);
        var fresh = Assert.Single((await ReadAsync<BulkApplicationTransitionReceipt>(reused, cancellation)).Items);
        Assert.Equal(2, fresh.Transition!.Version);

        async Task<HttpResponseMessage> SendAsync(BulkApplicationTransitionRequest request, Guid idempotencyKey)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/applications/bulk-transition")
            {
                Content = JsonContent.Create(request, options: Json)
            };
            message.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
            return await client.SendAsync(message, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task ApplicationOutboxPersistsAcrossRestartAndRetriesWithoutDuplicates()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();

        var request = new ApplyForVacancyRequest(vacancy.Id);
        var key = Guid.NewGuid();
        Authorize(client, candidate);
        await database.Database.ExecuteSqlRawAsync(
            "ALTER TABLE outbox_messages ADD CONSTRAINT test_block_submission CHECK (event <> 'Submitted') NOT VALID", cancellation);
        using var failedSubmission = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(HttpStatusCode.InternalServerError, failedSubmission.StatusCode);
        Assert.False(await database.Set<CandidateApplication>().AnyAsync(row => row.VacancyId == vacancy.Id, cancellation));
        Assert.False(await database.SecurityEvents.AnyAsync(row => row.UserId == candidate.User.Id && row.Code == "application_submitted", cancellation));
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE outbox_messages DROP CONSTRAINT test_block_submission", cancellation);
        using var submitted = await SubmitApplicationAsync(client, request, key, cancellation);
        var accepted = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        using var replay = await SubmitApplicationAsync(client, request, key, cancellation);
        Assert.Equal(accepted.Id, (await ReadAsync<CandidateApplicationDetail>(replay, cancellation)).Id);
        Authorize(client, hr);
        var screening = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(stage => stage.CanonicalStage == ApplicationStage.Screening);
        var route = $"/api/v1/applications/{accepted.Id}";
        using var transitioned = await client.PostAsJsonAsync($"{route}/transition", new TransitionApplicationRequest(screening.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, transitioned.StatusCode);
        Authorize(client, candidate);
        using var withdrawn = await client.PostAsJsonAsync($"{route}/withdraw", new WithdrawApplicationRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        Assert.Equal(3, await CountAsync($"SELECT count(*)::int AS \"Value\" FROM outbox_messages WHERE application_id = {accepted.Id} AND processed_at IS NULL"));
        Assert.Equal(0, await CountAsync($"SELECT count(*)::int AS \"Value\" FROM notifications WHERE application_id = {accepted.Id}"));
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == candidate.User.Id
            && (row.Code == "application_submitted" || row.Code == "application_withdrawn"), cancellation));

        await database.Database.ExecuteSqlRawAsync(
            "ALTER TABLE notifications ADD CONSTRAINT test_block_status CHECK (type <> 'ApplicationStatusChanged') NOT VALID", cancellation);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE outbox_messages SET attempts = 4 WHERE application_id = {accepted.Id} AND version = 3", cancellation);
        await using var firstWorker = Configure(application, postgres, mailbox, enableOutbox: true);
        await using var secondWorker = Configure(application, postgres, mailbox, enableOutbox: true);
        using var firstHost = firstWorker.CreateClient();
        using var secondHost = secondWorker.CreateClient();
        await WaitForAsync(async () =>
            await CountAsync($"SELECT count(*)::int AS \"Value\" FROM outbox_messages WHERE application_id = {accepted.Id} AND dead_lettered_at IS NOT NULL") == 1
            && await CountAsync($"SELECT count(*)::int AS \"Value\" FROM outbox_messages WHERE application_id = {accepted.Id} AND version = 2 AND attempts > 0") == 1
            && await CountAsync($"SELECT count(*)::int AS \"Value\" FROM notifications WHERE application_id = {accepted.Id} AND user_id = {hr.User.Id} AND membership_id = {hr.Context.MembershipId} AND type = 'NewApplication'") == 1);
        await database.Database.ExecuteSqlRawAsync("ALTER TABLE notifications DROP CONSTRAINT test_block_status", cancellation);
        await database.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE outbox_messages SET available_at = now() WHERE application_id = {accepted.Id} AND version = 2", cancellation);
        await WaitForAsync(async () =>
            await CountAsync($"SELECT count(*)::int AS \"Value\" FROM notifications WHERE application_id = {accepted.Id} AND user_id = {candidate.User.Id} AND membership_id IS NULL AND type = 'ApplicationStatusChanged' AND stage = 'Screening'") == 1);
        Assert.Equal(2, await CountAsync($"SELECT count(*)::int AS \"Value\" FROM notifications WHERE application_id = {accepted.Id}"));
        Assert.Equal(2, await CountAsync($"SELECT count(*)::int AS \"Value\" FROM outbox_messages WHERE application_id = {accepted.Id} AND processed_at IS NOT NULL"));

        Task<int> CountAsync(FormattableString sql) => database.Database.SqlQuery<int>(sql).SingleAsync(cancellation);

        async Task WaitForAsync(Func<Task<bool>> predicate)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            while (!await predicate())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            }
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task MyTasksReevaluateAllRolesWithoutWideningObjectAccess()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        const string feed = "/api/v1/me/tasks";

        Authorize(client, null);
        using var anonymous = await client.GetAsync(feed, cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(MyTaskKind.CompleteResume, Assert.Single((await TasksAsync(candidate)).Items).Kind);
        using var complete = await client.PatchAsJsonAsync("/api/v1/me",
            new UpdateMyProfileRequest(null, new CandidateProfileUpdate(null, "Reviewed resume")), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Empty((await TasksAsync(candidate)).Items);
        var setup = Assert.Single((await TasksAsync(admin)).Items);
        Assert.Equal(MyTaskKind.CreateDepartment, setup.Kind);
        using var department = await client.PostAsJsonAsync($"/api/v1/organizations/{setup.EntityId}/departments",
            new CreateDepartmentRequest("HR operations", null), Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, department.StatusCode);
        Assert.Empty((await TasksAsync(admin)).Items);

        Authorize(client, hr);
        var vacancyRequest = new CreateVacancyRequest(manager.Context.MembershipId!.Value, "Task feed vacancy", "Almaty", EmploymentType.FullTime,
            new VacancyContentRequest("Task feed", [], [], []));
        using var created = await client.PostAsJsonAsync("/api/v1/vacancies", vacancyRequest, Json, cancellation);
        var vacancy = await ReadAsync<StaffVacancyDetail>(created, cancellation);
        var vacancyPath = $"/api/v1/vacancies/{vacancy.Id}";
        var submit = Assert.Single((await TasksAsync(hr, "?page=1&pageSize=1")).Items);
        Assert.Equal((MyTaskKind.SubmitVacancy, vacancy.Id), (submit.Kind, submit.EntityId));
        Assert.Empty((await TasksAsync(hr, "?page=2&pageSize=1")).Items);
        var pending = await VacancyActionAsync(client, hr, vacancyPath, "submit", vacancy.Version, cancellation);
        var approval = Assert.Single((await TasksAsync(manager)).Items);
        Assert.Equal((MyTaskKind.ApproveVacancy, vacancy.Id), (approval.Kind, approval.EntityId));
        Assert.Empty((await TasksAsync(outsider)).Items);
        var approved = await VacancyActionAsync(client, manager, vacancyPath, "approve", pending.Version, cancellation);
        Assert.Equal(MyTaskKind.PublishVacancy, Assert.Single((await TasksAsync(hr)).Items).Kind);
        await VacancyActionAsync(client, hr, vacancyPath, "publish", approved.Version, cancellation);
        Assert.Empty((await TasksAsync(manager)).Items);

        var entry = new PipelineStageDraft(Guid.NewGuid(), "New", ApplicationStage.New, null, UserRole.Hr);
        var interview = new PipelineStageDraft(Guid.NewGuid(), "Interview review", ApplicationStage.Interview, 24, UserRole.Interviewer);
        Authorize(client, admin);
        using var templateResponse = await client.PostAsJsonAsync("/api/v1/templates/pipeline",
            new PipelineTemplateDraft("Tasks pipeline", [entry, interview], [new(entry.Id, interview.Id)]), Json, cancellation);
        var template = await ReadAsync<PipelineTemplateDetail>(templateResponse, cancellation);
        Authorize(client, hr);
        using var attached = await client.PatchAsJsonAsync($"{vacancyPath}/pipeline", new AssignVacancyPipelineRequest(0, template.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, attached.StatusCode);
        Authorize(client, candidate);
        using var applicationResponse = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var item = await ReadAsync<CandidateApplicationDetail>(applicationResponse, cancellation);
        var review = Assert.Single((await TasksAsync(hr)).Items);
        Assert.Equal((MyTaskKind.ReviewApplication, item.Id), (review.Kind, review.EntityId));
        using var transitioned = await client.PostAsJsonAsync($"/api/v1/applications/{item.Id}/transition",
            new TransitionApplicationRequest(interview.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, transitioned.StatusCode);
        Assert.Empty((await TasksAsync(interviewer)).Items);
        Authorize(client, hr);
        using var assigned = await client.PatchAsJsonAsync($"/api/v1/applications/{item.Id}/stage-assignee",
            new AssignApplicationStageRequest(2, interviewer.Context.MembershipId, "Prepare panel"), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        await database.Database.ExecuteSqlInterpolatedAsync($"UPDATE applications SET stage_due_at = {yesterday} WHERE id = {item.Id}", cancellation);
        var interviewerTask = Assert.Single((await TasksAsync(interviewer, "?overdueOnly=true")).Items);
        Assert.Equal(MyTaskKind.PrepareInterview, interviewerTask.Kind);
        Assert.True(interviewerTask.Overdue);
        Assert.Null(interviewerTask.EntityId);
        using var forbidden = await client.GetAsync($"/api/v1/applications/{item.Id}", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(MyTaskKind.DecideApplication, Assert.Single((await TasksAsync(manager, "?overdueOnly=true")).Items).Kind);
        Assert.Empty((await TasksAsync(candidate)).Items);
        Assert.Empty((await TasksAsync(outsider, "?overdueOnly=true")).Items);
        Authorize(client, candidate);
        using var withdrawn = await client.PostAsJsonAsync($"/api/v1/applications/{item.Id}/withdraw", new WithdrawApplicationRequest(3), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        Assert.Empty((await TasksAsync(interviewer)).Items);
        Assert.Empty((await TasksAsync(manager)).Items);

        async Task<PagedResult<MyTask>> TasksAsync(AuthResponse actor, string query = "")
        {
            Authorize(client, actor);
            using var response = await client.GetAsync(feed + query, cancellation);
            return await ReadAsync<PagedResult<MyTask>>(response, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InterviewScheduleRejectsOverlapsAndScopesPanelAndCandidateViews()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var organization = hr.Context.OrganizationId!.Value;
        var coInterviewer = new Membership(Guid.NewGuid(), organization, manager.User.Id, UserRole.Interviewer);
        var unassigned = new Membership(Guid.NewGuid(), organization, admin.User.Id, UserRole.Interviewer);
        var foreign = new Membership(Guid.NewGuid(), outsider.Context.OrganizationId!.Value, interviewer.User.Id, UserRole.Interviewer);
        database.AddRange(coInterviewer, unassigned, foreign);
        await database.SaveChangesAsync(cancellation);
        var unassignedAuth = await LoginAsync(client, "admin@example.invalid", password, cancellation, unassigned.Id);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applied = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds());
        const string interviews = "/api/v1/interviews";
        var panel = new[] { interviewer.Context.MembershipId!.Value, coInterviewer.Id };
        var schedule = new ScheduleInterviewRequest(applied.Id, start.ToOffset(TimeSpan.FromHours(5)), start.AddHours(1),
            InterviewMode.Online, "https://meet.example.invalid/panel", panel);
        Authorize(client, hr);
        using var premature = await client.PostAsJsonAsync(interviews, schedule, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
        var interviewStage = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(stage => stage.CanonicalStage == ApplicationStage.Interview);
        using var changed = await client.PostAsJsonAsync($"/api/v1/applications/{applied.Id}/transition",
            new TransitionApplicationRequest(interviewStage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var invalidPanel = await client.PostAsJsonAsync(interviews, schedule with { InterviewerMembershipIds = [foreign.Id] }, Json, cancellation);
        Assert.Equal("invalid_participant", (await invalidPanel.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var invalidUrl = await client.PostAsJsonAsync(interviews, schedule with { LocationOrJoinUrl = "http://meet.example.invalid" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidUrl.StatusCode);

        var attempts = await Task.WhenAll(client.PostAsJsonAsync(interviews, schedule, Json, cancellation),
            client.PostAsJsonAsync(interviews, schedule, Json, cancellation));
        using var success = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Created);
        using var collision = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("schedule_conflict", (await collision.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        var detail = await ReadAsync<StaffInterviewDetail>(success, cancellation);
        Assert.Equal(start, detail.StartAt);
        Assert.Equal(TimeSpan.Zero, detail.StartAt!.Value.Offset);
        Assert.Equal(panel.Order(), detail.InterviewerMembershipIds);
        var path = $"/api/v1/interviews/{detail.Id}";
        Assert.Equal(path, success.Headers.Location!.AbsolutePath);
        using var candidateBusy = await client.PostAsJsonAsync(interviews, schedule with { InterviewerMembershipIds = [unassigned.Id] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, candidateBusy.StatusCode);
        var manualId = await AddManualCandidateAsync(client, vacancy.Id, "Another interview candidate", "another-panel@example.invalid", cancellation);
        using var manualSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id, CandidateId: manualId),
            Guid.NewGuid(), cancellation);
        var manual = await ReadAsync<StaffApplicationDetail>(manualSubmission, cancellation);
        using var manualChanged = await client.PostAsJsonAsync($"/api/v1/applications/{manual.Id}/transition",
            new TransitionApplicationRequest(interviewStage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, manualChanged.StatusCode);
        using var interviewerBusy = await client.PostAsJsonAsync(interviews, schedule with { ApplicationId = manual.Id }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, interviewerBusy.StatusCode);
        using var adjacent = await client.PostAsJsonAsync(interviews, schedule with
        {
            StartAt = start.AddHours(1),
            EndAt = start.AddHours(2),
            InterviewerMembershipIds = [interviewer.Context.MembershipId!.Value]
        }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, adjacent.StatusCode);

        Authorize(client, manager);
        using var managerDetail = await client.GetAsync(path, cancellation);
        Assert.Equal(detail.InterviewerMembershipIds, (await ReadAsync<StaffInterviewDetail>(managerDetail, cancellation)).InterviewerMembershipIds);
        using var managerWrite = await client.PostAsJsonAsync(interviews, schedule, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerWrite.StatusCode);
        Authorize(client, outsider);
        using var remote = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, remote.StatusCode);
        Authorize(client, unassignedAuth);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Authorize(client, interviewer);
        using var panelDetail = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.OK, panelDetail.StatusCode);
        Assert.DoesNotContain("interviewerMembershipIds", await panelDetail.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);
        using var calendar = await client.GetAsync(interviews, cancellation);
        Assert.Equal(2, (await ReadAsync<PagedResult<InterviewDetail>>(calendar, cancellation)).Total);
        Authorize(client, candidate);
        using var own = await client.GetAsync($"/api/v1/me/interviews?to={Uri.EscapeDataString(start.AddHours(1).ToString("O", CultureInfo.InvariantCulture))}", cancellation);
        Assert.Equal(detail.Id, Assert.Single((await ReadAsync<PagedResult<InterviewDetail>>(own, cancellation)).Items).Id);
        using var candidateDetail = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.OK, candidateDetail.StatusCode);
        Assert.DoesNotContain("interviewerMembershipIds", await candidateDetail.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);
        using var staffOnly = await client.GetAsync(interviews, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, staffOnly.StatusCode);
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "interview_scheduled", cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InterviewSlotsEnforceOwnershipAndReplayOneBooking()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        Authorize(client, null);
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("different-candidate@example.invalid", password, "Different candidate"), Json, cancellation);
        var otherCandidate = await ReadAsync<AuthResponse>(registered, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var entry = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        Authorize(client, hr);
        var stageId = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(stage => stage.CanonicalStage == ApplicationStage.Interview).Id;
        using var advanced = await client.PostAsJsonAsync($"/api/v1/applications/{entry.Id}/transition", new TransitionApplicationRequest(stageId, 1),
            Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, advanced.StatusCode);
        var draft = new ScheduleInterviewRequest(entry.Id, null, null, InterviewMode.Online, "https://meet.example.invalid/slots",
            [interviewer.Context.MembershipId!.Value]);
        const string route = "/api/v1/interviews";
        using var scheduled = await client.PostAsJsonAsync(route, draft, Json, cancellation);
        var interview = await ReadAsync<StaffInterviewDetail>(scheduled, cancellation);
        Assert.Null(interview.StartAt);
        Assert.Null(interview.EndAt);
        var path = $"{route}/{interview.Id}";
        var slots = $"{path}/slots";
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds());
        var offered = new PublishInterviewSlotRequest(start, start.AddHours(1));
        using var firstSlot = await client.PostAsJsonAsync(slots, offered, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, firstSlot.StatusCode);
        var blocked = await ReadAsync<InterviewSlotDetail>(firstSlot, cancellation);
        using var duplicate = await client.PostAsJsonAsync(slots, offered, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var nextSlot = await client.PostAsJsonAsync(slots, new PublishInterviewSlotRequest(start.AddHours(1), start.AddHours(2)), Json, cancellation);
        var free = await ReadAsync<InterviewSlotDetail>(nextSlot, cancellation);
        using var fixedTime = await client.PostAsJsonAsync(route, draft with { StartAt = start, EndAt = start.AddHours(1) }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, fixedTime.StatusCode);

        Authorize(client, outsider);
        using var foreign = await client.GetAsync(slots, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Authorize(client, otherCandidate);
        using var wrongOwner = await BookAsync(free.Id, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, wrongOwner.StatusCode);
        Authorize(client, candidate);
        using var listed = await client.GetAsync(slots, cancellation);
        var options = (await ReadAsync<PagedResult<InterviewSlotDetail>>(listed, cancellation)).Items;
        Assert.Equal([false, true], options.Select(slot => slot.Available));
        using var busy = await BookAsync(blocked.Id, Guid.NewGuid());
        Assert.Equal("slot_taken", (await busy.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var stillUnscheduled = await client.GetAsync(path, cancellation);
        var awaitingBooking = await ReadAsync<InterviewDetail>(stillUnscheduled, cancellation);
        Assert.Null(awaitingBooking.StartAt);
        Assert.Contains("book", awaitingBooking.AllowedActions);

        var key = Guid.NewGuid();
        var parallel = await Task.WhenAll(BookAsync(free.Id, key), BookAsync(free.Id, key));
        using var booked = parallel[0];
        using var replay = parallel[1];
        var receipt = await ReadAsync<InterviewBookingReceipt>(booked, cancellation);
        Assert.Equal(receipt, await ReadAsync<InterviewBookingReceipt>(replay, cancellation));
        Assert.Equal((interview.Id, free.Id, free.StartAt, 2), (receipt.InterviewId, receipt.SlotId, receipt.StartAt, receipt.Version));
        using var differentPayload = await BookAsync(blocked.Id, key);
        Assert.Equal("idempotency_conflict", (await differentPayload.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var secondKey = await BookAsync(free.Id, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, secondKey.StatusCode);
        using var exact = await client.GetAsync(path, cancellation);
        var bookedDetail = await ReadAsync<InterviewDetail>(exact, cancellation);
        Assert.Equal(free.StartAt, bookedDetail.StartAt);
        Assert.Equal(["confirm", "cancel"], bookedDetail.AllowedActions);
        using var after = await client.GetAsync(slots, cancellation);
        Assert.All((await ReadAsync<PagedResult<InterviewSlotDetail>>(after, cancellation)).Items, item => Assert.False(item.Available));

        using var confirmed = await client.PostAsJsonAsync($"{path}/confirm", new ConfirmInterviewRequest(2), Json, cancellation);
        var confirmation = await ReadAsync<InterviewLifecycleReceipt>(confirmed, cancellation);
        Assert.Equal((InterviewStatus.Confirmed, 3), (confirmation.Status, confirmation.Version));
        using var staleCancel = await client.PostAsJsonAsync($"{path}/cancel", new CancelInterviewRequest(2, "Candidate requested cancellation"), Json,
            cancellation);
        Assert.Equal(HttpStatusCode.Conflict, staleCancel.StatusCode);
        Authorize(client, manager);
        using var denied = await client.PostAsJsonAsync($"{path}/cancel", new CancelInterviewRequest(3, "Internal change"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Authorize(client, hr);
        var reschedule = new RescheduleInterviewRequest(3, start, start.AddHours(1), "Move after panel request");
        using var colliding = await client.PostAsJsonAsync($"{path}/reschedule", reschedule, Json, cancellation);
        Assert.Equal("schedule_conflict", (await colliding.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var moved = await client.PostAsJsonAsync($"{path}/reschedule", reschedule with { StartAt = start.AddHours(2), EndAt = start.AddHours(3) },
            Json, cancellation);
        var changed = await ReadAsync<InterviewLifecycleReceipt>(moved, cancellation);
        Assert.Equal((InterviewStatus.Scheduled, 4, start.AddHours(2)), (changed.Status, changed.Version, changed.StartAt));
        using var reuse = await client.PostAsJsonAsync(route, draft with { StartAt = free.StartAt, EndAt = free.EndAt }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, reuse.StatusCode);

        Authorize(client, candidate);
        using var cancelled = await client.PostAsJsonAsync($"{path}/cancel", new CancelInterviewRequest(4, "Candidate schedule changed"), Json,
            cancellation);
        Assert.Equal(InterviewStatus.Cancelled, (await ReadAsync<InterviewLifecycleReceipt>(cancelled, cancellation)).Status);
        Authorize(client, hr);
        using var afterCancel = await client.PostAsJsonAsync(route, draft with { StartAt = changed.StartAt, EndAt = changed.EndAt }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, afterCancel.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == candidate.User.Id && row.Code == "interview_booked", cancellation));
        Assert.Equal(3, await database.Database.SqlQuery<int>(
            $"SELECT count(*)::int AS \"Value\" FROM interview_activity WHERE interview_id = {interview.Id}").SingleAsync(cancellation));

        async Task<HttpResponseMessage> BookAsync(Guid slotId, Guid key)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"{path}/book") { Content = JsonContent.Create(new BookInterviewRequest(slotId), options: Json) };
            message.Headers.Add("Idempotency-Key", key.ToString());
            return await client.SendAsync(message, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InterviewOutcomesRequireElapsedTimeAndKeepNoShowReasonInternal()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var application = new WebApplicationFactory<Program>();
        await using var configured = Configure(application, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var applied = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        Authorize(client, hr);
        var stage = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(row => row.CanonicalStage == ApplicationStage.Interview);
        using var advanced = await client.PostAsJsonAsync($"/api/v1/applications/{applied.Id}/transition",
            new TransitionApplicationRequest(stage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, advanced.StatusCode);

        var start = clock.GetUtcNow().AddMinutes(2);
        var draft = new ScheduleInterviewRequest(applied.Id, start, start.AddMinutes(1), InterviewMode.InPerson, "Meeting room",
            [interviewer.Context.MembershipId!.Value]);
        using var first = await client.PostAsJsonAsync("/api/v1/interviews", draft, Json, cancellation);
        using var second = await client.PostAsJsonAsync("/api/v1/interviews", draft with
        {
            StartAt = start.AddMinutes(1),
            EndAt = start.AddMinutes(2)
        }, Json, cancellation);
        var attendance = await ReadAsync<StaffInterviewDetail>(first, cancellation);
        var absence = await ReadAsync<StaffInterviewDetail>(second, cancellation);
        var attendancePath = $"/api/v1/interviews/{attendance.Id}";
        var absencePath = $"/api/v1/interviews/{absence.Id}";
        using var early = await client.PostAsJsonAsync($"{attendancePath}/complete", new CompleteInterviewRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Authorize(client, candidate);
        using var confirmed = await client.PostAsJsonAsync($"{attendancePath}/confirm", new ConfirmInterviewRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(5));
        using var forbidden = await client.PostAsJsonAsync($"{attendancePath}/complete", new CompleteInterviewRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Authorize(client, interviewer);
        using var panelForbidden = await client.PostAsJsonAsync($"{absencePath}/no-show", new InterviewNoShowRequest(1, "Panel observation"), Json,
            cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, panelForbidden.StatusCode);
        Authorize(client, outsider);
        using var foreign = await client.PostAsJsonAsync($"{absencePath}/no-show", new InterviewNoShowRequest(1, "Foreign context"), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        Authorize(client, hr);
        using var choices = await client.GetAsync(absencePath, cancellation);
        Assert.Equal(["complete", "noShow"], (await ReadAsync<StaffInterviewDetail>(choices, cancellation)).AllowedActions);
        using var stale = await client.PostAsJsonAsync($"{attendancePath}/complete", new CompleteInterviewRequest(1), Json, cancellation);
        Assert.Equal("version_conflict", (await stale.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var completed = await client.PostAsJsonAsync($"{attendancePath}/complete", new CompleteInterviewRequest(2), Json, cancellation);
        var outcome = await ReadAsync<InterviewLifecycleReceipt>(completed, cancellation);
        Assert.Equal((InterviewStatus.Completed, 3), (outcome.Status, outcome.Version));
        using var blank = await client.PostAsJsonAsync($"{absencePath}/no-show", new InterviewNoShowRequest(1, " "), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        const string internalReason = "No contact at the appointment";
        using var noShow = await client.PostAsJsonAsync($"{absencePath}/no-show", new InterviewNoShowRequest(1, internalReason), Json, cancellation);
        Assert.Equal(InterviewStatus.NoShow, (await ReadAsync<InterviewLifecycleReceipt>(noShow, cancellation)).Status);
        using var terminal = await client.PostAsJsonAsync($"{absencePath}/complete", new CompleteInterviewRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, terminal.StatusCode);
        Authorize(client, manager);
        using var staffView = await client.GetAsync(absencePath, cancellation);
        Assert.Equal(internalReason, (await ReadAsync<StaffInterviewDetail>(staffView, cancellation)).NoShowReason);
        Authorize(client, candidate);
        using var candidateView = await client.GetAsync(absencePath, cancellation);
        var body = await candidateView.Content.ReadAsStringAsync(cancellation);
        Assert.DoesNotContain(internalReason, body, StringComparison.Ordinal);
        Assert.DoesNotContain("noShowReason", body, StringComparison.OrdinalIgnoreCase);
        using var applicationView = await client.GetAsync($"/api/v1/applications/{applied.Id}", cancellation);
        Assert.Equal(ApplicationStage.Interview, (await ReadAsync<CandidateApplicationDetail>(applicationView, cancellation)).CanonicalStage);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id
            && (row.Code == "interview_completed" || row.Code == "interview_no_show"), cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InterviewPlanPreservesRevisionsAndExposesOnlyOwnCriteria()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outside = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var organization = hr.Context.OrganizationId!.Value;
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var second = new Membership(Guid.NewGuid(), organization, manager.User.Id, UserRole.Interviewer);
        var unrelated = new Membership(Guid.NewGuid(), organization, admin.User.Id, UserRole.Interviewer);
        database.AddRange(second, unrelated);
        await database.SaveChangesAsync(cancellation);
        var panelTwo = await LoginAsync(client, "manager@example.invalid", password, cancellation, second.Id);
        var nonPanel = await LoginAsync(client, "admin@example.invalid", password, cancellation, unrelated.Id);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        Authorize(client, hr);
        var stage = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(row => row.CanonicalStage == ApplicationStage.Interview);
        using var advanced = await client.PostAsJsonAsync($"/api/v1/applications/{application.Id}/transition",
            new TransitionApplicationRequest(stage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, advanced.StatusCode);
        var now = clock.GetUtcNow();
        var primary = interviewer.Context.MembershipId!.Value;
        using var scheduled = await client.PostAsJsonAsync("/api/v1/interviews",
            new ScheduleInterviewRequest(application.Id, now.AddMinutes(3), now.AddMinutes(4), InterviewMode.InPerson, "Meeting room",
                [primary, second.Id]), Json, cancellation);
        var interview = await ReadAsync<StaffInterviewDetail>(scheduled, cancellation);
        Assert.Contains("editPlan", interview.AllowedActions);
        var detail = $"/api/v1/interviews/{interview.Id}";
        var path = $"{detail}/plan";
        using var initial = await client.GetAsync(path, cancellation);
        Assert.Null((await ReadAsync<StaffInterviewPlan>(initial, cancellation)).PlanVersion);
        var systemDesign = new InterviewCriterion(Guid.NewGuid(), "System design", [primary]);
        var collaboration = new InterviewCriterion(Guid.NewGuid(), "Collaboration", [second.Id]);
        var draft = new InterviewPlanDraft([" First question ", "Second question"], [systemDesign, collaboration]);
        using var invalid = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(1, draft with
        {
            Criteria = [new InterviewCriterion(systemDesign.Id, systemDesign.Name, [unrelated.Id])]
        }), Json, cancellation);
        Assert.Equal("invalid_participant", (await invalid.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var changed = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(1, draft), Json, cancellation);
        var result = await ReadAsync<StaffInterviewPlan>(changed, cancellation);
        Assert.Equal(2, result.InterviewVersion);
        Assert.Equal(["First question", "Second question"], result.Questions);
        using var stale = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(1, draft), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Authorize(client, interviewer);
        using var primaryPlan = await client.GetAsync(path, cancellation);
        Assert.Equal(systemDesign.Id, Assert.Single((await ReadAsync<InterviewerPlan>(primaryPlan, cancellation)).Criteria).Id);
        var raw = await primaryPlan.Content.ReadAsStringAsync(cancellation);
        Assert.DoesNotContain("Collaboration", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("interviewerMembershipIds", raw, StringComparison.Ordinal);
        Authorize(client, panelTwo);
        using var secondaryPlan = await client.GetAsync(path, cancellation);
        Assert.Equal(collaboration.Id, Assert.Single((await ReadAsync<InterviewerPlan>(secondaryPlan, cancellation)).Criteria).Id);
        Authorize(client, manager);
        using var managerPlan = await client.GetAsync(path, cancellation);
        Assert.Equal(2, (await ReadAsync<StaffInterviewPlan>(managerPlan, cancellation)).Criteria.Length);
        using var managerWrite = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(2, draft), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerWrite.StatusCode);
        Authorize(client, nonPanel);
        using var noPanel = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, noPanel.StatusCode);
        Authorize(client, outside);
        using var foreign = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Authorize(client, candidate);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        using var confirmed = await client.PostAsJsonAsync($"{detail}/confirm", new ConfirmInterviewRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        Authorize(client, hr);
        using var revised = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(3, draft with { Questions = ["Revised question"] }),
            Json, cancellation);
        Assert.Equal(4, (await ReadAsync<StaffInterviewPlan>(revised, cancellation)).PlanVersion);
        clock.Advance(TimeSpan.FromMinutes(5));
        using var frozen = await client.PatchAsJsonAsync(detail, new UpdateInterviewPlanRequest(4, draft), Json, cancellation);
        Assert.Equal("invalid_transition", (await frozen.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        var revisions = await database.Database.SqlQuery<int>(
            $"SELECT version AS \"Value\" FROM interview_question_plans WHERE interview_id = {interview.Id} ORDER BY version").ToArrayAsync(cancellation);
        Assert.Equal([2, 4], revisions);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task InterviewRemindersFollowTheCurrentBookingAndReachOnlyItsParticipants()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        var clock = new AdvancingClock();
        var password = Password();
        await using var configured = Configure(host, postgres, mailbox);
        await using var factory = WithClock(configured);
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        using var anonymous = await client.GetAsync("/api/v1/notifications", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        Authorize(client, hr);
        var stage = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(row => row.CanonicalStage == ApplicationStage.Interview);
        using var moved = await client.PostAsJsonAsync($"/api/v1/applications/{application.Id}/transition",
            new TransitionApplicationRequest(stage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var start = clock.GetUtcNow().AddHours(24).AddMinutes(4);
        var participants = new[] { interviewer.Context.MembershipId!.Value };
        using var scheduled = await client.PostAsJsonAsync("/api/v1/interviews",
            new ScheduleInterviewRequest(application.Id, start, start.AddHours(1), InterviewMode.Online, "https://meet.example.invalid/private",
                participants), Json, cancellation);
        var interview = await ReadAsync<StaffInterviewDetail>(scheduled, cancellation);
        using var unscheduled = await client.PostAsJsonAsync("/api/v1/interviews",
            new ScheduleInterviewRequest(application.Id, null, null, InterviewMode.InPerson, "Room A", participants), Json, cancellation);
        var slotInterview = await ReadAsync<StaffInterviewDetail>(unscheduled, cancellation);
        var slotPath = $"/api/v1/interviews/{slotInterview.Id}";
        var path = $"/api/v1/interviews/{interview.Id}";

        await using var workerConfig = Configure(host, postgres, mailbox, enableOutbox: true);
        await using var workerOne = WithClock(workerConfig);
        await using var workerTwo = WithClock(workerConfig);
        using var firstRunner = workerOne.CreateClient();
        using var secondRunner = workerTwo.CreateClient();
        await PollAsync(() => ReadNoticeAsync(candidate, NotificationKind.ApplicationStatusChanged, application.Id));
        Assert.Null(await ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id));
        clock.Advance(TimeSpan.FromMinutes(5));
        var firstCandidateNotice = await PollAsync(() => ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id));
        var firstInterviewerNotice = await PollAsync(() => ReadNoticeAsync(interviewer, NotificationKind.InterviewReminder, interview.Id));
        Assert.NotEqual(firstCandidateNotice.Id, firstInterviewerNotice.Id);
        Assert.Equal("interview", firstInterviewerNotice.EntityType);
        Assert.DoesNotContain("meet.example.invalid", firstInterviewerNotice.Body, StringComparison.Ordinal);
        Assert.Null(await ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, slotInterview.Id));
        Assert.Null(await ReadNoticeAsync(hr, NotificationKind.InterviewReminder, interview.Id));
        Assert.Null(await ReadNoticeAsync(manager, NotificationKind.InterviewReminder, interview.Id));
        Assert.Null(await ReadNoticeAsync(outsider, NotificationKind.InterviewReminder, interview.Id));

        Authorize(client, candidate);
        using var confirmed = await client.PostAsJsonAsync($"{path}/confirm", new ConfirmInterviewRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(firstCandidateNotice.Id, (await ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id))!.Id);
        Authorize(client, hr);
        var later = clock.GetUtcNow().AddHours(24).AddMinutes(1);
        using var rescheduled = await client.PostAsJsonAsync($"{path}/reschedule",
            new RescheduleInterviewRequest(2, later, later.AddHours(1), "Test reschedule"), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, rescheduled.StatusCode);
        Assert.Null(await ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id));
        Assert.Null(await ReadNoticeAsync(interviewer, NotificationKind.InterviewReminder, interview.Id));
        clock.Advance(TimeSpan.FromMinutes(2));
        var secondCandidateNotice = await PollAsync(() => ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id));
        var secondInterviewerNotice = await PollAsync(() => ReadNoticeAsync(interviewer, NotificationKind.InterviewReminder, interview.Id));
        Assert.NotEqual(firstCandidateNotice.Id, secondCandidateNotice.Id);
        Assert.NotEqual(firstInterviewerNotice.Id, secondInterviewerNotice.Id);
        Authorize(client, hr);
        using var cancelled = await client.PostAsJsonAsync($"{path}/cancel", new CancelInterviewRequest(3, "Test cancellation"), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Null(await ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, interview.Id));
        Assert.Null(await ReadNoticeAsync(interviewer, NotificationKind.InterviewReminder, interview.Id));

        Authorize(client, hr);
        var slotStart = clock.GetUtcNow().AddHours(1);
        using var slotCreated = await client.PostAsJsonAsync($"{slotPath}/slots",
            new PublishInterviewSlotRequest(slotStart, slotStart.AddHours(1)), Json, cancellation);
        var slot = await ReadAsync<InterviewSlotDetail>(slotCreated, cancellation);
        Authorize(client, candidate);
        using var booking = new HttpRequestMessage(HttpMethod.Post, $"{slotPath}/book")
        {
            Content = JsonContent.Create(new BookInterviewRequest(slot.Id), options: Json)
        };
        booking.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var booked = await client.SendAsync(booking, cancellation);
        Assert.Equal(HttpStatusCode.OK, booked.StatusCode);
        await PollAsync(() => ReadNoticeAsync(candidate, NotificationKind.InterviewReminder, slotInterview.Id));
        await PollAsync(() => ReadNoticeAsync(interviewer, NotificationKind.InterviewReminder, slotInterview.Id));
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var count = await database.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM notifications WHERE interview_id = {interview.Id} OR interview_id = {slotInterview.Id}
            """).SingleAsync(cancellation);
        Assert.Equal(6, count);

        WebApplicationFactory<Program> WithClock(WebApplicationFactory<Program> factoryToConfigure) =>
            factoryToConfigure.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));

        async Task<Notification?> ReadNoticeAsync(AuthResponse recipient, NotificationKind kind, Guid entityId)
        {
            Authorize(client, recipient);
            using var response = await client.GetAsync("/api/v1/notifications", cancellation);
            var inbox = await ReadAsync<PagedResult<Notification>>(response, cancellation);
            return inbox.Items.SingleOrDefault(row => row.Type == kind && row.EntityId == entityId);
        }

        async Task<Notification> PollAsync(Func<Task<Notification?>> read)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            Notification? item;
            while ((item = await read()) is null)
            {
                await Task.Delay(100, timeout.Token);
            }

            return item;
        }
    }

    [Theory(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterviewEvaluationsStayPrivateUntilARecordedRoundDecision(bool allowMissing)
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var first = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        var outside = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var organization = hr.Context.OrganizationId!.Value;
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var secondSeat = new Membership(Guid.NewGuid(), organization, admin.User.Id, UserRole.Interviewer);
        database.Add(secondSeat);
        await database.SaveChangesAsync(cancellation);
        var second = await LoginAsync(client, "admin@example.invalid", password, cancellation, secondSeat.Id);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var submitted = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(submitted, cancellation);
        Authorize(client, hr);
        var stage = DefaultApplicationPipeline.NextStages(ApplicationStage.New).Single(row => row.CanonicalStage == ApplicationStage.Interview);
        using var transition = await client.PostAsJsonAsync($"/api/v1/applications/{application.Id}/transition",
            new TransitionApplicationRequest(stage.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, transition.StatusCode);
        var start = clock.GetUtcNow().AddMinutes(3);
        var firstMember = first.Context.MembershipId!.Value;
        using var scheduled = await client.PostAsJsonAsync("/api/v1/interviews",
            new ScheduleInterviewRequest(application.Id, start, start.AddMinutes(1), InterviewMode.InPerson, "Room B", [firstMember, secondSeat.Id]),
            Json, cancellation);
        var interview = await ReadAsync<StaffInterviewDetail>(scheduled, cancellation);
        var firstCriterion = Guid.NewGuid();
        var secondCriterion = Guid.NewGuid();
        var path = $"/api/v1/interviews/{interview.Id}";
        var evaluations = $"{path}/evaluations";
        var close = $"{path}/close-evaluation-round";
        using var planned = await client.PatchAsJsonAsync(path, new UpdateInterviewPlanRequest(1,
            new InterviewPlanDraft([], [new(firstCriterion, "Analysis", [firstMember]), new(secondCriterion, "Communication", [secondSeat.Id])])),
            Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, planned.StatusCode);

        Authorize(client, first);
        using var tooEarly = await client.PostAsJsonAsync(evaluations, new EvaluationDraft([], null), Json, cancellation);
        await ExpectAsync(tooEarly, HttpStatusCode.Conflict, "invalid_transition");
        clock.Advance(TimeSpan.FromMinutes(5));
        using var crossAssigned = await client.PostAsJsonAsync(evaluations,
            new EvaluationDraft([new(secondCriterion, 4)], "Outside allocation"), Json, cancellation);
        await ExpectAsync(crossAssigned, HttpStatusCode.BadRequest, "invalid_evaluation");
        var duplicates = await Task.WhenAll(
            client.PostAsJsonAsync(evaluations, new EvaluationDraft([], null), Json, cancellation),
            client.PostAsJsonAsync(evaluations, new EvaluationDraft([], null), Json, cancellation));
        using var created = Assert.Single(duplicates, row => row.StatusCode == HttpStatusCode.Created);
        using var duplicate = Assert.Single(duplicates, row => row.StatusCode == HttpStatusCode.Conflict);
        await ExpectAsync(duplicate, HttpStatusCode.Conflict, "evaluation_exists");
        var draft = await ReadAsync<Evaluation>(created, cancellation);
        var firstPath = $"{evaluations}/{draft.Id}";
        using var incomplete = await client.PostAsJsonAsync($"{firstPath}/submit", new SubmitEvaluationRequest(1), Json, cancellation);
        await ExpectAsync(incomplete, HttpStatusCode.Conflict, "evaluation_incomplete");
        var firstContent = new EvaluationDraft([new(firstCriterion, 4)], "Independent first assessment");
        using var revised = await client.PatchAsJsonAsync(firstPath, new UpdateEvaluationRequest(1, firstContent), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<Evaluation>(revised, cancellation)).Version);
        using var stale = await client.PostAsJsonAsync($"{firstPath}/submit", new SubmitEvaluationRequest(1), Json, cancellation);
        await ExpectAsync(stale, HttpStatusCode.Conflict, "version_conflict");
        using var firstSubmit = await client.PostAsJsonAsync($"{firstPath}/submit", new SubmitEvaluationRequest(2), Json, cancellation);
        Assert.Equal(EvaluationStatus.Submitted, (await ReadAsync<Evaluation>(firstSubmit, cancellation)).Status);

        Authorize(client, second);
        using var other = await client.PatchAsJsonAsync(firstPath, new UpdateEvaluationRequest(3, firstContent), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        using var secondDraft = await client.PostAsJsonAsync(evaluations, new EvaluationDraft([new(secondCriterion, 5)], "Second private comment"),
            Json, cancellation);
        var secondEvaluation = await ReadAsync<Evaluation>(secondDraft, cancellation);
        Assert.Equal(secondEvaluation.Id, Assert.Single((await SummaryAsync(second)).Items).Id);
        Assert.Equal(draft.Id, Assert.Single((await SummaryAsync(first)).Items).Id);
        Assert.Empty((await SummaryAsync(manager)).Items);
        Assert.Empty((await SummaryAsync(hr)).Items);

        foreach (var (role, expected) in new[] { (candidate, HttpStatusCode.Forbidden), (admin, HttpStatusCode.Forbidden),
                     (outside, HttpStatusCode.NotFound) })
        {
            Authorize(client, role);
            using var hidden = await client.GetAsync(evaluations, cancellation);
            Assert.Equal(expected, hidden.StatusCode);
        }

        Authorize(client, manager);
        var decision = new CloseEvaluationRoundRequest(1, InterviewRoundDecision.Advance, "Continue to next stage");
        using var unfinished = await client.PostAsJsonAsync(close, decision, Json, cancellation);
        await ExpectAsync(unfinished, HttpStatusCode.Conflict, "invalid_transition");
        Authorize(client, hr);
        using var completed = await client.PostAsJsonAsync($"{path}/complete", new CompleteInterviewRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        using var hrClose = await client.PostAsJsonAsync(close, decision, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hrClose.StatusCode);
        Authorize(client, manager);
        using var missing = await client.PostAsJsonAsync(close, decision, Json, cancellation);
        await ExpectAsync(missing, HttpStatusCode.Conflict, "evaluations_missing");
        if (allowMissing)
        {
            decision = decision with { OverrideReason = "Panel member unavailable" };
        }
        else
        {
            Authorize(client, second);
            using var secondSubmission = await client.PostAsJsonAsync($"{evaluations}/{secondEvaluation.Id}/submit",
                new SubmitEvaluationRequest(1), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, secondSubmission.StatusCode);
        }

        Authorize(client, manager);
        using var closed = await client.PostAsJsonAsync(close, decision, Json, cancellation);
        var summary = await ReadAsync<InterviewEvaluationSummary>(closed, cancellation);
        Assert.Equal(2, summary.Version);
        Assert.Equal(2, summary.PlanVersion);
        Assert.Equal(InterviewRoundDecision.Advance, summary.Outcome!.Decision);
        Assert.Equal(allowMissing ? [secondSeat.Id] : Array.Empty<Guid>(), summary.Outcome.MissingEvaluatorMembershipIds);
        Assert.Equal(allowMissing ? 1 : 2, summary.Items.Length);
        Assert.All(summary.Items, row => Assert.Equal(EvaluationStatus.Locked, row.Status));
        Assert.Equal(summary.Items.Length, (await SummaryAsync(hr)).Items.Length);
        Authorize(client, manager);
        using var staleClose = await client.PostAsJsonAsync(close, decision, Json, cancellation);
        await ExpectAsync(staleClose, HttpStatusCode.Conflict, "version_conflict");
        Assert.Equal(summary.Items.Length + (allowMissing ? 1 : 0), (await SummaryAsync(second)).Items.Length);

        Authorize(client, first);
        var correction = new UpdateEvaluationRequest(4, firstContent with { CriteriaScores = [new(firstCriterion, 5)] });
        using var noReason = await client.PatchAsJsonAsync(firstPath, correction, Json, cancellation);
        await ExpectAsync(noReason, HttpStatusCode.BadRequest, "invalid_evaluation");
        using var corrected = await client.PatchAsJsonAsync(firstPath, correction with { RevisionReason = "Correct scoring transcription" },
            Json, cancellation);
        Assert.Equal(5, (await ReadAsync<Evaluation>(corrected, cancellation)).Version);
        Assert.Equal(5, Assert.Single((await SummaryAsync(manager)).Items.Single(row => row.Id == draft.Id).CriteriaScores).Score);
        var previous = await database.Database.SqlQuery<string>($"""
            SELECT previous_content::text AS "Value" FROM evaluation_revisions WHERE evaluation_id = {draft.Id} AND previous_version = 4
            """).SingleAsync(cancellation);
        using var archived = JsonDocument.Parse(previous);
        Assert.Equal(4, archived.RootElement.GetProperty("CriteriaScores")[0].GetProperty("Score").GetInt32());
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.OrganizationId == organization && row.UserId == first.User.Id
            && row.Code == "interview_evaluation_corrected", cancellation));
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.OrganizationId == organization && row.UserId == manager.User.Id
            && row.Code == "interview_evaluation_round_closed", cancellation));

        async Task<InterviewEvaluationSummary> SummaryAsync(AuthResponse actor)
        {
            Authorize(client, actor);
            using var response = await client.GetAsync(evaluations, cancellation);
            return await ReadAsync<InterviewEvaluationSummary>(response, cancellation);
        }

        async Task ExpectAsync(HttpResponseMessage response, HttpStatusCode status, string code)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task AssessmentTemplatesPreserveRevisionsAndStayWithinTheActiveOrganization()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var factory = Configure(host, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        const string path = "/api/v1/templates/assessment";
        var first = new AssessmentOption(Guid.NewGuid(), " First ");
        var second = new AssessmentOption(Guid.NewGuid(), " Second ");
        var question = new AssessmentQuestion(Guid.NewGuid(), " Choose an answer ", AssessmentQuestionType.SingleChoice, true, [first, second]);
        var criterion = new AssessmentCriterion(Guid.NewGuid(), "Precision", 20);
        var draft = new AssessmentTemplateDraft(" SQL 100% ", AssessmentType.Test, new AssessmentTemplateContent(" Instructions ",
            [question, new(Guid.NewGuid(), "Explain your choice", AssessmentQuestionType.FreeText, false)], [criterion]));

        Authorize(client, hr);
        using var forbiddenWrite = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWrite.StatusCode);
        Authorize(client, admin);
        using var duplicateOption = await client.PostAsJsonAsync(path,
            draft with { Content = draft.Content with { Questions = [question with { Options = [first, first] }] } }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, duplicateOption.StatusCode);
        using var invalidScale = await client.PostAsJsonAsync(path,
            draft with { Content = draft.Content with { Criteria = [criterion with { MaxScore = 101 }] } }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidScale.StatusCode);
        using var created = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var template = await ReadAsync<AssessmentTemplateDetail>(created, cancellation);
        var resource = $"{path}/{template.Id}";
        Assert.EndsWith(resource, created.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, template.Version);
        Assert.Equal("SQL 100%", template.Draft.Name);
        Assert.Equal("Instructions", template.Draft.Content.Instructions);
        Assert.Equal(["First", "Second"], template.Draft.Content.Questions[0].Options!.Select(row => row.Text));
        Assert.Empty(template.Draft.Content.Questions[1].Options!);

        foreach (var type in new[] { AssessmentType.Questionnaire, AssessmentType.Case, AssessmentType.PracticalTask })
        {
            var other = draft with
            {
                Name = $"SQL 100X {type}",
                Type = type,
                Content = draft.Content with { Questions = [question with { Type = AssessmentQuestionType.MultipleChoice }] }
            };
            using var response = await client.PostAsJsonAsync(path, other, Json, cancellation);
            Assert.Equal(type, (await ReadAsync<AssessmentTemplateDetail>(response, cancellation)).Draft.Type);
        }

        Authorize(client, hr);
        using var listed = await client.GetAsync($"{path}?search=%25&type=test&pageSize=1&sort=name", cancellation);
        var list = await ReadAsync<PagedResult<AssessmentTemplateSummary>>(listed, cancellation);
        Assert.Equal(1, list.Total);
        Assert.Equal(template.Id, Assert.Single(list.Items).Id);
        Authorize(client, outsider);
        using var foreign = await client.GetAsync(resource, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var foreignList = await client.GetAsync(path, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<AssessmentTemplateSummary>>(foreignList, cancellation)).Items);
        foreach (var user in new[] { candidate, manager })
        {
            Authorize(client, user);
            using var hidden = await client.GetAsync(resource, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        }

        Authorize(client, admin);
        var changed = draft with { Content = draft.Content with { Criteria = [criterion with { MaxScore = 40 }] } };
        var writes = await Task.WhenAll(
            client.PatchAsJsonAsync(resource, new UpdateAssessmentTemplateRequest(1, changed), Json, cancellation),
            client.PatchAsJsonAsync(resource, new UpdateAssessmentTemplateRequest(1, changed), Json, cancellation));
        using var revised = Assert.Single(writes, row => row.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(writes, row => row.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await ReadAsync<AssessmentTemplateDetail>(revised, cancellation)).Version);
        using var original = await client.GetAsync($"{resource}?version=1", cancellation);
        Assert.Equal(20, Assert.Single((await ReadAsync<AssessmentTemplateDetail>(original, cancellation)).Draft.Content.Criteria).MaxScore);
        using var current = await client.GetAsync(resource, cancellation);
        Assert.Equal(40, Assert.Single((await ReadAsync<AssessmentTemplateDetail>(current, cancellation)).Draft.Content.Criteria).MaxScore);
        using var staleArchive = await client.DeleteAsync($"{resource}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, staleArchive.StatusCode);
        using var archived = await client.DeleteAsync($"{resource}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var unavailable = await client.GetAsync($"{resource}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var versions = await database.Database.SqlQuery<int>(
            $"SELECT version AS \"Value\" FROM assessment_template_versions WHERE template_id = {template.Id} ORDER BY version").ToArrayAsync(cancellation);
        Assert.Equal([1, 2], versions);
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.OrganizationId == admin.Context.OrganizationId && row.UserId == admin.User.Id
            && row.Code == "assessment_template_archived", cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task AssessmentAssignmentsPinRevisionsAndKeepStaffFieldsPrivate()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outside = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        Authorize(client, null);
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("other-assessment@example.invalid", password, "Other candidate"), Json, cancellation);
        var otherCandidate = await ReadAsync<AuthResponse>(registered, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        Authorize(client, admin);
        const string templates = "/api/v1/templates/assessment";
        const string assignments = "/api/v1/assessments";
        const string mine = "/api/v1/me/assessments";
        var original = new AssessmentTemplateDraft("Technical assessment", AssessmentType.Case,
            new AssessmentTemplateContent("Original instructions",
                [new(Guid.NewGuid(), "Describe the solution", AssessmentQuestionType.FreeText, true)],
                [new(Guid.NewGuid(), "Internal rubric", 10)]));
        using var saved = await client.PostAsJsonAsync(templates, original, Json, cancellation);
        var template = await ReadAsync<AssessmentTemplateDetail>(saved, cancellation);
        var newContent = original.Content with { Instructions = "Updated instructions", Criteria = [original.Content.Criteria[0] with { MaxScore = 20 }] };
        using var templateUpdate = await client.PatchAsJsonAsync($"{templates}/{template.Id}",
            new UpdateAssessmentTemplateRequest(1, original with { Content = newContent }), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, templateUpdate.StatusCode);
        var request = new AssignAssessmentRequest(application.Id, template.Id, 1, clock.GetUtcNow().AddMinutes(3).ToOffset(TimeSpan.FromHours(5)));
        Authorize(client, manager);
        using var managerWrite = await client.PostAsJsonAsync(assignments, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerWrite.StatusCode);
        Authorize(client, outside);
        using var foreignWrite = await client.PostAsJsonAsync(assignments, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignWrite.StatusCode);
        Authorize(client, hr);
        using var badDeadline = await client.PostAsJsonAsync(assignments, request with { DueAt = clock.GetUtcNow().AddSeconds(-1) }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, badDeadline.StatusCode);
        using var unknownRevision = await client.PostAsJsonAsync(assignments, request with { TemplateVersion = 99 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unknownRevision.StatusCode);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(assignments, request, Json, cancellation),
            client.PostAsJsonAsync(assignments, request, Json, cancellation));
        using var accepted = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.Created);
        using var duplicate = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.Conflict);
        var first = await ReadAsync<StaffAssessmentDetail>(accepted, cancellation);
        Assert.Equal(1, first.TemplateVersion);
        Assert.Equal(AssessmentStatus.Assigned, first.Assessment.Status);
        Assert.Equal(TimeSpan.Zero, first.Assessment.DueAt.Offset);
        Assert.Equal(10, Assert.Single(first.Criteria).MaxScore);
        var path = $"{assignments}/{first.Assessment.Id}";
        Assert.EndsWith(path, accepted.Headers.Location?.ToString(), StringComparison.Ordinal);

        Authorize(client, candidate);
        using var own = await client.GetAsync($"{mine}?applicationId={application.Id}&status=assigned&search=Technical", cancellation);
        Assert.Equal(first.Assessment.Id, Assert.Single((await ReadAsync<PagedResult<AssessmentSummary>>(own, cancellation)).Items).Id);
        using var publicResponse = await client.GetAsync(path, cancellation);
        var raw = await publicResponse.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal("Original instructions", raw.GetProperty("instructions").GetString());
        Assert.False(raw.TryGetProperty("criteria", out _));
        Assert.False(raw.TryGetProperty("templateId", out _));
        using var staffList = await client.GetAsync(assignments, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, staffList.StatusCode);
        foreach (var reader in new[] { otherCandidate, outside })
        {
            Authorize(client, reader);
            using var hidden = await client.GetAsync(path, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        Authorize(client, manager);
        using var staffRead = await client.GetAsync(path, cancellation);
        Assert.Equal("Internal rubric", Assert.Single((await ReadAsync<StaffAssessmentDetail>(staffRead, cancellation)).Criteria).Name);
        clock.Advance(TimeSpan.FromMinutes(4));
        Authorize(client, candidate);
        using var expiredList = await client.GetAsync($"{mine}?status=expired", cancellation);
        Assert.Equal(AssessmentStatus.Expired, Assert.Single((await ReadAsync<PagedResult<AssessmentSummary>>(expiredList, cancellation)).Items).Status);
        Authorize(client, hr);
        using var expiredCancel = await client.PostAsJsonAsync($"{path}/cancel", new CancelAssessmentRequest(1, "Past deadline"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, expiredCancel.StatusCode);
        request = request with { TemplateVersion = 2, DueAt = clock.GetUtcNow().AddHours(1) };
        using var reassigned = await client.PostAsJsonAsync(assignments, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, reassigned.StatusCode);
        var second = await ReadAsync<StaffAssessmentDetail>(reassigned, cancellation);
        Assert.Equal(2, second.TemplateVersion);
        Assert.Equal("Updated instructions", second.Instructions);
        var secondPath = $"{assignments}/{second.Assessment.Id}";
        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{templates}/{template.Id}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        Authorize(client, hr);
        using var stale = await client.PostAsJsonAsync($"{secondPath}/cancel", new CancelAssessmentRequest(2, "Stale version"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var cancelled = await client.PostAsJsonAsync($"{secondPath}/cancel", new CancelAssessmentRequest(1, "Internal cancellation"), Json, cancellation);
        Assert.Equal(AssessmentStatus.Cancelled, (await ReadAsync<AssessmentSummary>(cancelled, cancellation)).Status);
        using var noArchiveReuse = await client.PostAsJsonAsync(assignments, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, noArchiveReuse.StatusCode);
        Authorize(client, candidate);
        using var cancelledDetail = await client.GetAsync(secondPath, cancellation);
        var detail = await cancelledDetail.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal("Updated instructions", detail.GetProperty("instructions").GetString());
        Assert.False(detail.TryGetProperty("cancellationReason", out _));
        using var unchanged = await client.GetAsync($"/api/v1/applications/{application.Id}", cancellation);
        Assert.Equal(ApplicationStage.New, (await ReadAsync<CandidateApplicationDetail>(unchanged, cancellation)).CanonicalStage);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var stored = await database.Set<AssessmentAssignment>().AsNoTracking().SingleAsync(row => row.Id == first.Assessment.Id, cancellation);
        Assert.Equal(AssessmentStatus.Expired, stored.Status);
        Assert.Equal(2, stored.Version);
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.UserId == hr.User.Id && row.Code == "assessment_cancelled", cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task AssessmentResponsesUsePinnedQuestionsAndKeepReviewsInternal()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outside = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("assessment-answer-owner@example.invalid", password, "Other candidate"), Json, cancellation);
        var other = await ReadAsync<AuthResponse>(registered, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        var text = new AssessmentQuestion(Guid.NewGuid(), "Explain your solution", AssessmentQuestionType.FreeText, true);
        var options = new[] { new AssessmentOption(Guid.NewGuid(), "Option A"), new AssessmentOption(Guid.NewGuid(), "Option B") };
        var single = new AssessmentQuestion(Guid.NewGuid(), "Select one", AssessmentQuestionType.SingleChoice, true, options);
        var multiple = new AssessmentQuestion(Guid.NewGuid(), "Select relevant items", AssessmentQuestionType.MultipleChoice, true, options);
        var accuracy = new AssessmentCriterion(Guid.NewGuid(), "Accuracy", 10);
        var coverage = new AssessmentCriterion(Guid.NewGuid(), "Coverage", 5);
        var draft = new AssessmentTemplateDraft("Engineering task", AssessmentType.Test,
            new AssessmentTemplateContent("Answer all questions", [text, single, multiple], [accuracy, coverage]));
        Authorize(client, admin);
        using var created = await client.PostAsJsonAsync("/api/v1/templates/assessment", draft, Json, cancellation);
        var template = await ReadAsync<AssessmentTemplateDetail>(created, cancellation);
        Authorize(client, hr);
        var assignmentRequest = new AssignAssessmentRequest(application.Id, template.Id, 1, clock.GetUtcNow().AddMinutes(3));
        using var assigned = await client.PostAsJsonAsync("/api/v1/assessments", assignmentRequest, Json, cancellation);
        var assignment = await ReadAsync<StaffAssessmentDetail>(assigned, cancellation);
        var originalPath = $"/api/v1/assessments/{assignment.Assessment.Id}";
        var submitPath = $"{originalPath}/submit";
        var reviewPath = $"{originalPath}/review";
        Authorize(client, admin);
        var revised = draft.Content with
        {
            Questions = [text with { Prompt = "Changed question", Id = Guid.NewGuid() }],
            Criteria = [accuracy with { MaxScore = 20 }, coverage]
        };
        using var templateUpdate = await client.PatchAsJsonAsync($"/api/v1/templates/assessment/{template.Id}",
            new UpdateAssessmentTemplateRequest(1, draft with { Content = revised }), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, templateUpdate.StatusCode);

        var answers = new[] { new AssessmentAnswer(text.Id, "  Candidate explanation  ", null), new(single.Id, null, [options[0].Id]),
            new(multiple.Id, null, [options[0].Id, options[1].Id]) };
        var submit = new SubmitAssessmentRequest(1, answers);
        var review = new ReviewAssessmentRequest(2, [new(accuracy.Id, 0), new(coverage.Id, 4)], " Internal comments ");
        Authorize(client, other);
        using var wrongCandidate = await client.PostAsJsonAsync(submitPath, submit, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, wrongCandidate.StatusCode);
        Authorize(client, hr);
        using var hrSubmit = await client.PostAsJsonAsync(submitPath, submit, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hrSubmit.StatusCode);
        using var premature = await client.PostAsJsonAsync(reviewPath, review with { Version = 1 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
        Authorize(client, candidate);
        using var missing = await client.PostAsJsonAsync(submitPath, submit with { Answers = [answers[0], answers[1]] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var invalidChoice = await client.PostAsJsonAsync(submitPath,
            submit with { Answers = [answers[0], answers[1] with { OptionIds = [options[0].Id, options[1].Id] }, answers[2]] },
            Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidChoice.StatusCode);
        var submits = await Task.WhenAll(client.PostAsJsonAsync(submitPath, submit, Json, cancellation),
            client.PostAsJsonAsync(submitPath, submit, Json, cancellation));
        using var response = Assert.Single(submits, row => row.StatusCode == HttpStatusCode.OK);
        using var duplicate = Assert.Single(submits, row => row.StatusCode == HttpStatusCode.Conflict);
        var submitted = await ReadAsync<AssessmentSummary>(response, cancellation);
        Assert.Equal(AssessmentStatus.Submitted, submitted.Status);
        Assert.Equal(2, submitted.Version);
        Assert.NotNull(submitted.SubmittedAt);
        using var candidateReview = await client.PostAsJsonAsync(reviewPath, review, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateReview.StatusCode);
        Authorize(client, outside);
        using var foreignReview = await client.PostAsJsonAsync(reviewPath, review, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignReview.StatusCode);
        Authorize(client, manager);
        using var scoreTooHigh = await client.PostAsJsonAsync(reviewPath,
            review with { Scores = [new(accuracy.Id, 11), new(coverage.Id, 4)] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, scoreTooHigh.StatusCode);
        var reviews = await Task.WhenAll(client.PostAsJsonAsync(reviewPath, review, Json, cancellation),
            client.PostAsJsonAsync(reviewPath, review, Json, cancellation));
        using var accepted = Assert.Single(reviews, row => row.StatusCode == HttpStatusCode.OK);
        using var duplicateReview = Assert.Single(reviews, row => row.StatusCode == HttpStatusCode.Conflict);
        var reviewed = await ReadAsync<StaffAssessmentDetail>(accepted, cancellation);
        Assert.Equal(AssessmentStatus.Reviewed, reviewed.Assessment.Status);
        Assert.Equal(3, reviewed.Assessment.Version);
        Assert.Equal("Internal comments", reviewed.Review!.Comment);
        Assert.Contains(reviewed.Review.Scores, row => row.CriterionId == accuracy.Id && row.MaxScore == 10 && row.Score == 0);
        Assert.Contains(reviewed.Answers!, row => row.QuestionId == text.Id && row.Text == "Candidate explanation");
        using var staffDetail = await client.GetAsync(originalPath, cancellation);
        Assert.Equal(2, (await ReadAsync<StaffAssessmentDetail>(staffDetail, cancellation)).Review!.Scores.Length);
        Authorize(client, candidate);
        using var candidateDetail = await client.GetAsync(originalPath, cancellation);
        var raw = await candidateDetail.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal("reviewed", raw.GetProperty("assessment").GetProperty("status").GetString());
        Assert.Equal(3, raw.GetProperty("answers").GetArrayLength());
        Assert.False(raw.TryGetProperty("review", out _));
        Assert.False(raw.TryGetProperty("criteria", out _));
        using var candidature = await client.GetAsync($"/api/v1/applications/{application.Id}", cancellation);
        Assert.Equal(ApplicationStage.New, (await ReadAsync<CandidateApplicationDetail>(candidature, cancellation)).CanonicalStage);

        Authorize(client, other);
        using var otherApplied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var otherApplication = await ReadAsync<CandidateApplicationDetail>(otherApplied, cancellation);
        Authorize(client, hr);
        using var otherAssigned = await client.PostAsJsonAsync("/api/v1/assessments",
            assignmentRequest with { ApplicationId = otherApplication.Id, TemplateVersion = 2 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, otherAssigned.StatusCode);
        var comparisonPath = $"/api/v1/vacancies/{vacancy.Id}/candidate-comparison?templateId={template.Id}&templateVersion=";
        Authorize(client, manager);
        using var comparison = await client.GetAsync($"{comparisonPath}1", cancellation);
        var compared = await ReadAsync<CandidateComparisonPage>(comparison, cancellation);
        Assert.Equal(2, compared.Total);
        Assert.Equal(10, compared.Criteria[0].MaxScore);
        var scored = Assert.Single(compared.Items, row => row.ApplicationId == application.Id);
        Assert.Equal(AssessmentStatus.Reviewed, scored.AssessmentStatus);
        Assert.Equal(0, Assert.Single(scored.Scores, row => row.CriterionId == accuracy.Id).Score);
        var unassigned = Assert.Single(compared.Items, row => row.ApplicationId == otherApplication.Id);
        Assert.Null(unassigned.AssessmentId);
        Assert.All(unassigned.Scores, row => Assert.Null(row.Score));
        using var filtered = await client.GetAsync($"{comparisonPath}2&search=Other%20candidate&pageSize=1&sort=-name", cancellation);
        var pending = await ReadAsync<CandidateComparisonPage>(filtered, cancellation);
        Assert.Equal(20, pending.Criteria[0].MaxScore);
        Assert.Equal(1, pending.Total);
        Assert.Equal(AssessmentStatus.Assigned, Assert.Single(pending.Items).AssessmentStatus);
        Assert.All(pending.Items[0].Scores, row => Assert.Null(row.Score));
        Authorize(client, outside);
        using var hiddenComparison = await client.GetAsync($"{comparisonPath}1", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenComparison.StatusCode);
        Authorize(client, candidate);
        using var candidateComparison = await client.GetAsync($"{comparisonPath}1", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateComparison.StatusCode);

        Authorize(client, hr);
        using var second = await client.PostAsJsonAsync("/api/v1/assessments", assignmentRequest, Json, cancellation);
        var late = await ReadAsync<StaffAssessmentDetail>(second, cancellation);
        clock.Advance(TimeSpan.FromMinutes(4));
        Authorize(client, candidate);
        using var expired = await client.PostAsJsonAsync($"/api/v1/assessments/{late.Assessment.Id}/submit", submit, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        Authorize(client, hr);
        using var comparisonAfterRetake = await client.GetAsync($"{comparisonPath}1", cancellation);
        var latest = Assert.Single((await ReadAsync<CandidateComparisonPage>(comparisonAfterRetake, cancellation)).Items,
            row => row.ApplicationId == application.Id);
        Assert.Equal(late.Assessment.Id, latest.AssessmentId);
        Assert.Equal(AssessmentStatus.Expired, latest.AssessmentStatus);
        Assert.All(latest.Scores, row => Assert.Null(row.Score));
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.UserId == candidate.User.Id && row.Code == "assessment_submitted", cancellation));
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.UserId == manager.User.Id && row.Code == "assessment_reviewed", cancellation));

    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task OfferTemplatesPreserveExactCompensationAndTenantScopedRevisions()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var factory = Configure(host, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var interviewer = await LoginAsync(client, "interviewer@example.invalid", password, cancellation);
        const string path = "/api/v1/templates/offer";
        var draft = new OfferTemplateDraft(" Engineering % ", 9_007_199_254_740_993L, "KZT", " Base compensation and benefits ");
        Authorize(client, hr);
        using var forbiddenWrite = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWrite.StatusCode);
        Authorize(client, admin);
        using var invalidMoney = await client.PostAsJsonAsync(path, draft with { CompensationMinor = 0 }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidMoney.StatusCode);
        using var invalidCurrency = await client.PostAsJsonAsync(path, draft with { Currency = "kzt" }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCurrency.StatusCode);
        using var created = await client.PostAsJsonAsync(path, draft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var template = await ReadAsync<OfferTemplateDetail>(created, cancellation);
        var resource = $"{path}/{template.Id}";
        Assert.EndsWith(resource, created.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, template.Version);
        Assert.Equal(draft.CompensationMinor, template.Draft.CompensationMinor);
        Assert.Equal("Engineering %", template.Draft.Name);
        Assert.Equal("Base compensation and benefits", template.Draft.Conditions);

        Authorize(client, hr);
        using var listed = await client.GetAsync($"{path}?search=%25&pageSize=1&sort=name", cancellation);
        var list = await ReadAsync<PagedResult<OfferTemplateSummary>>(listed, cancellation);
        Assert.Equal(template.Id, Assert.Single(list.Items).Id);
        Assert.Equal(1, list.Total);
        Authorize(client, outsider);
        using var foreign = await client.GetAsync(resource, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using var foreignList = await client.GetAsync(path, cancellation);
        Assert.Empty((await ReadAsync<PagedResult<OfferTemplateSummary>>(foreignList, cancellation)).Items);
        foreach (var actor in new[] { candidate, manager, interviewer })
        {
            Authorize(client, actor);
            using var hidden = await client.GetAsync(resource, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        }

        Authorize(client, admin);
        var revised = draft with { Conditions = "Revised terms", CompensationMinor = 45_000_000L };
        var update = new UpdateOfferTemplateRequest(1, revised);
        var attempts = await Task.WhenAll(client.PatchAsJsonAsync(resource, update, Json, cancellation),
            client.PatchAsJsonAsync(resource, update, Json, cancellation));
        using var accepted = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.OK);
        using var conflict = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await ReadAsync<OfferTemplateDetail>(accepted, cancellation)).Version);
        Authorize(client, hr);
        using var original = await client.GetAsync($"{resource}?version=1", cancellation);
        Assert.Equal(draft.CompensationMinor, (await ReadAsync<OfferTemplateDetail>(original, cancellation)).Draft.CompensationMinor);
        using var latest = await client.GetAsync(resource, cancellation);
        Assert.Equal(revised.Conditions, (await ReadAsync<OfferTemplateDetail>(latest, cancellation)).Draft.Conditions);
        Authorize(client, admin);
        using var stale = await client.DeleteAsync($"{resource}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var archived = await client.DeleteAsync($"{resource}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var unavailable = await client.GetAsync($"{resource}?version=1", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var versions = await database.Database.SqlQuery<int>(
            $"SELECT version AS \"Value\" FROM offer_template_versions WHERE template_id = {template.Id} ORDER BY version").ToArrayAsync(cancellation);
        Assert.Equal([1, 2], versions);
        Assert.True(await database.SecurityEvents.AnyAsync(row => row.OrganizationId == admin.Context.OrganizationId && row.UserId == admin.User.Id
            && row.Code == "offer_template_archived", cancellation));
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task OfferDraftsKeepTermsHistoryAndRemainPrivateToAssignedStaff()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var factory = Configure(host, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var admin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        Authorize(client, admin);
        var templateDraft = new OfferTemplateDraft("Engineering", 45_000_000, "KZT", "Original benefits");
        using var created = await client.PostAsJsonAsync("/api/v1/templates/offer", templateDraft, Json, cancellation);
        var template = await ReadAsync<OfferTemplateDetail>(created, cancellation);
        var templatePath = $"/api/v1/templates/offer/{template.Id}";
        using var newer = await client.PatchAsJsonAsync(templatePath, new UpdateOfferTemplateRequest(1,
            templateDraft with { CompensationMinor = 49_000_000 }), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, newer.StatusCode);
        const string offers = "/api/v1/offers";
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);
        var templateReference = new OfferTemplateReference(template.Id, 1);
        var request = new CreateOfferRequest(application.Id, start, DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(5)), templateReference);
        var draftKey = Guid.NewGuid();
        Authorize(client, manager);
        using var managerCreate = await CreateDraftAsync(request, draftKey);
        Assert.Equal(HttpStatusCode.Forbidden, managerCreate.StatusCode);
        Authorize(client, hr);
        using var badStart = await CreateDraftAsync(request with { StartDate = start.AddDays(-11) }, draftKey);
        Assert.Equal(HttpStatusCode.BadRequest, badStart.StatusCode);
        using var badExpiry = await CreateDraftAsync(request with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }, draftKey);
        Assert.Equal(HttpStatusCode.BadRequest, badExpiry.StatusCode);
        var creates = await Task.WhenAll(CreateDraftAsync(request, draftKey), CreateDraftAsync(request, draftKey));
        using var accepted = creates[0];
        using var replay = creates[1];
        Assert.All(creates, row => Assert.Equal(HttpStatusCode.Created, row.StatusCode));
        var draft = await ReadAsync<StaffOfferDetail>(accepted, cancellation);
        Assert.Equal(draft.Id, (await ReadAsync<StaffOfferDetail>(replay, cancellation)).Id);
        using var duplicate = await CreateDraftAsync(request, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var changedRequest = await CreateDraftAsync(request with { StartDate = start.AddDays(1) }, draftKey);
        Assert.Equal("idempotency_conflict", (await changedRequest.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        var path = $"{offers}/{draft.Id}";
        Assert.EndsWith(path, accepted.Headers.Location?.ToString(), StringComparison.Ordinal);
        Assert.Equal(OfferStatus.Draft, draft.Status);
        Assert.Equal(45_000_000, draft.CompensationMinor);
        Assert.Equal(templateReference, draft.Template);
        Assert.Equal(TimeSpan.Zero, draft.ExpiresAt!.Value.Offset);
        Assert.Equal(["editDraft", "submit", "withdraw"], draft.AllowedActions);
        Authorize(client, candidate);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var hiddenHistory = await client.GetAsync($"{path}/versions", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenHistory.StatusCode);
        Authorize(client, outsider);
        using var foreign = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Authorize(client, manager);
        using var list = await client.GetAsync($"{offers}?applicationId={application.Id}&status=draft&pageSize=1", cancellation);
        Assert.Empty(Assert.Single((await ReadAsync<PagedResult<StaffOfferDetail>>(list, cancellation)).Items).AllowedActions);
        var update = new UpdateOfferRequest(1, start.AddDays(1), request.ExpiresAt, new OfferTermsRequest(47_000_000, "KZT", "Updated benefits"));
        using var managerPatch = await client.PatchAsJsonAsync(path, update, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerPatch.StatusCode);
        Authorize(client, admin);
        using var archived = await client.DeleteAsync($"{templatePath}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        Authorize(client, hr);
        var edits = await Task.WhenAll(client.PatchAsJsonAsync(path, update, Json, cancellation), client.PatchAsJsonAsync(path, update, Json, cancellation));
        using var updated = Assert.Single(edits, row => row.StatusCode == HttpStatusCode.OK);
        using var stale = Assert.Single(edits, row => row.StatusCode == HttpStatusCode.Conflict);
        var current = await ReadAsync<StaffOfferDetail>(updated, cancellation);
        Assert.Equal((2, 2, 47_000_000L), (current.Version, current.Revision, current.CompensationMinor));
        using var history = await client.GetAsync($"{path}/versions", cancellation);
        var versions = await ReadAsync<PagedResult<OfferRevisionDetail>>(history, cancellation);
        Assert.Equal([47_000_000L, 45_000_000L], versions.Items.Select(row => row.CompensationMinor));
        Assert.All(versions.Items, row => Assert.Equal(templateReference, row.Template));
        Assert.Equal(start, versions.Items[1].StartDate);
        using var replayAfterEdit = await CreateDraftAsync(request, draftKey);
        Assert.Equal(1, (await ReadAsync<StaffOfferDetail>(replayAfterEdit, cancellation)).Version);
        Authorize(client, candidate);
        using var unchanged = await client.GetAsync($"/api/v1/applications/{application.Id}", cancellation);
        Assert.Equal(ApplicationStage.New, (await ReadAsync<CandidateApplicationDetail>(unchanged, cancellation)).CanonicalStage);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id
            && (row.Code == "offer_draft_created" || row.Code == "offer_draft_revised"), cancellation));

        async Task<HttpResponseMessage> CreateDraftAsync(CreateOfferRequest payload, Guid key)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, offers) { Content = JsonContent.Create(payload, options: Json) };
            message.Headers.Add("Idempotency-Key", key.ToString());
            return await client.SendAsync(message, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task OfferApprovalLocksTheSubmittedRevisionAndRequiresIndependentDecisions()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var factory = Configure(host, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var outsider = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        var terms = new OfferTermsRequest(42_000_000, "KZT", "Base conditions");
        Authorize(client, hr);
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/offers")
        {
            Content = JsonContent.Create(new CreateOfferRequest(application.Id, start, Terms: terms), options: Json)
        };
        create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var created = await client.SendAsync(create, cancellation);
        var offer = await ReadAsync<StaffOfferDetail>(created, cancellation);
        Assert.Null(offer.Template);
        var path = $"/api/v1/offers/{offer.Id}";
        var submit = $"{path}/submit";
        var approve = $"{path}/approve";
        var reject = $"{path}/reject-approval";
        using var sentForApproval = await client.PostAsJsonAsync(submit, new OfferApprovalRequest(1), Json, cancellation);
        var pending = await ReadAsync<StaffOfferDetail>(sentForApproval, cancellation);
        Assert.Equal((OfferStatus.PendingApproval, 2, 1), (pending.Status, pending.Version, pending.Revision));
        Assert.Equal(OfferApprovalAction.Submitted, pending.LastApproval!.Action);
        using var blockedEdit = await client.PatchAsJsonAsync(path, new UpdateOfferRequest(2, start), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, blockedEdit.StatusCode);
        using var hrApprove = await client.PostAsJsonAsync(approve, new OfferApprovalRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hrApprove.StatusCode);
        Authorize(client, outsider);
        using var foreign = await client.PostAsJsonAsync(submit, new OfferApprovalRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var hrManager = new Membership(Guid.NewGuid(), hr.Context.OrganizationId!.Value, hr.User.Id, UserRole.HiringManager);
        database.Add(hrManager);
        await database.SaveChangesAsync(cancellation);
        var sameUser = await LoginAsync(client, "hr@example.invalid", password, cancellation, hrManager.Id);
        await AssignManagerAsync(hrManager.Id);
        Authorize(client, sameUser);
        using var ownDetail = await client.GetAsync(path, cancellation);
        Assert.Empty((await ReadAsync<StaffOfferDetail>(ownDetail, cancellation)).AllowedActions);
        using var selfApproval = await client.PostAsJsonAsync(approve, new OfferApprovalRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, selfApproval.StatusCode);
        await AssignManagerAsync(manager.Context.MembershipId!.Value);

        Authorize(client, manager);
        using var managerDetail = await client.GetAsync(path, cancellation);
        Assert.Equal(["approve", "rejectApproval"], (await ReadAsync<StaffOfferDetail>(managerDetail, cancellation)).AllowedActions);
        using var stale = await client.PostAsJsonAsync(approve, new OfferApprovalRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var emptyReason = await client.PostAsJsonAsync(reject, new RejectOfferApprovalRequest(2, " "), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, emptyReason.StatusCode);
        using var rejected = await client.PostAsJsonAsync(reject, new RejectOfferApprovalRequest(2, " Adjust compensation "), Json, cancellation);
        var returned = await ReadAsync<StaffOfferDetail>(rejected, cancellation);
        Assert.Equal((OfferStatus.Draft, 3, 1), (returned.Status, returned.Version, returned.Revision));
        Assert.Equal("Adjust compensation", returned.LastApproval!.Reason);
        Authorize(client, hr);
        using var unchangedSubmission = await client.PostAsJsonAsync(submit, new OfferApprovalRequest(3), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, unchangedSubmission.StatusCode);
        using var adjusted = await client.PatchAsJsonAsync(path, new UpdateOfferRequest(3, start, Terms: terms with { CompensationMinor = 45_000_000 }),
            Json, cancellation);
        Assert.Equal(2, (await ReadAsync<StaffOfferDetail>(adjusted, cancellation)).Revision);
        using var resubmitted = await client.PostAsJsonAsync(submit, new OfferApprovalRequest(4), Json, cancellation);
        Assert.Equal(5, (await ReadAsync<StaffOfferDetail>(resubmitted, cancellation)).Version);
        Authorize(client, manager);
        var decisions = await Task.WhenAll(client.PostAsJsonAsync(approve, new OfferApprovalRequest(5), Json, cancellation),
            client.PostAsJsonAsync(approve, new OfferApprovalRequest(5), Json, cancellation));
        using var approved = Assert.Single(decisions, row => row.StatusCode == HttpStatusCode.OK);
        using var duplicate = Assert.Single(decisions, row => row.StatusCode == HttpStatusCode.Conflict);
        var final = await ReadAsync<StaffOfferDetail>(approved, cancellation);
        Assert.Equal((OfferStatus.Approved, 6, 2), (final.Status, final.Version, final.Revision));
        using var history = await client.GetAsync($"{path}/versions", cancellation);
        var versions = (await ReadAsync<PagedResult<OfferRevisionDetail>>(history, cancellation)).Items;
        Assert.Equal([OfferApprovalAction.Submitted, OfferApprovalAction.Approved], versions[0].Approvals.Select(row => row.Action));
        Assert.Equal([OfferApprovalAction.Submitted, OfferApprovalAction.Rejected], versions[1].Approvals.Select(row => row.Action));
        Assert.Equal("Adjust compensation", versions[1].Approvals[1].Reason);
        Authorize(client, hr);
        using var approvedEdit = await client.PatchAsJsonAsync(path, new UpdateOfferRequest(6, start), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, approvedEdit.StatusCode);
        Authorize(client, candidate);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == manager.User.Id && row.Code == "offer_approved", cancellation));

        Task<int> AssignManagerAsync(Guid membershipId) => database.Set<Vacancy>().Where(row => row.Id == vacancy.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.HiringManagerMembershipId, membershipId), cancellation);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task SentOffersReachOnlyTheirCandidateAndExpireAtTheDeadline()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var outside = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("other-offer-recipient@example.invalid", password, "Other offer recipient"), Json, cancellation);
        var other = await ReadAsync<AuthResponse>(registered, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        var start = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(7);
        var terms = new OfferTermsRequest(42_000_000, "KZT", "Candidate-visible conditions");
        var draft = new CreateOfferRequest(application.Id, start, clock.GetUtcNow().AddMinutes(3), Terms: terms);
        Authorize(client, hr);
        var offer = await CreateDraftAsync(draft);
        var path = $"/api/v1/offers/{offer.Id}";
        using var tooEarly = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, tooEarly.StatusCode);
        using var submitted = await client.PostAsJsonAsync($"{path}/submit", new OfferApprovalRequest(1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Authorize(client, manager);
        using var approval = await client.PostAsJsonAsync($"{path}/approve", new OfferApprovalRequest(2), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        using var managerSend = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(3), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerSend.StatusCode);
        Authorize(client, outside);
        using var outsideSend = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(3), Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, outsideSend.StatusCode);
        Authorize(client, candidate);
        using var hidden = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        using var empty = await client.GetAsync("/api/v1/me/offers", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateOfferDetail>>(empty, cancellation)).Items);

        Authorize(client, hr);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(3), Json, cancellation),
            client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(3), Json, cancellation));
        using var delivered = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.OK);
        using var duplicate = Assert.Single(attempts, row => row.StatusCode == HttpStatusCode.Conflict);
        var sent = await ReadAsync<StaffOfferDetail>(delivered, cancellation);
        Assert.Equal((OfferStatus.Sent, 4, 1), (sent.Status, sent.Version, sent.Revision));
        var sentAt = Assert.IsType<DateTimeOffset>(sent.SentAt);
        using var frozen = await client.PatchAsJsonAsync(path, new UpdateOfferRequest(4, start), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
        Authorize(client, candidate);
        using var mine = await client.GetAsync($"/api/v1/me/offers?applicationId={application.Id}&status=sent&pageSize=1", cancellation);
        var item = Assert.Single((await ReadAsync<PagedResult<CandidateOfferDetail>>(mine, cancellation)).Items);
        Assert.Equal((offer.Id, sentAt, terms.Conditions), (item.Id, item.SentAt, item.Conditions));
        using var candidateDetail = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.OK, candidateDetail.StatusCode);
        var body = await candidateDetail.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal(42_000_000, body.GetProperty("compensationMinor").GetInt64());
        Assert.False(body.TryGetProperty("lastApproval", out _));
        Assert.False(body.TryGetProperty("template", out _));
        using var timeline = await client.GetAsync($"{path}/versions", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, timeline.StatusCode);
        Authorize(client, other);
        using var wrongRecipient = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, wrongRecipient.StatusCode);
        using var foreignList = await client.GetAsync("/api/v1/me/offers", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateOfferDetail>>(foreignList, cancellation)).Items);

        clock.Advance(TimeSpan.FromMinutes(4));
        Authorize(client, candidate);
        using var expired = await client.GetAsync("/api/v1/me/offers?status=expired", cancellation);
        Assert.Equal(OfferStatus.Expired, Assert.Single((await ReadAsync<PagedResult<CandidateOfferDetail>>(expired, cancellation)).Items).Status);
        Authorize(client, hr);
        using var staffExpired = await client.GetAsync("/api/v1/offers?status=expired", cancellation);
        Assert.Equal(OfferStatus.Expired, Assert.Single((await ReadAsync<PagedResult<StaffOfferDetail>>(staffExpired, cancellation)).Items).Status);
        var replacement = await CreateDraftAsync(draft with { ExpiresAt = clock.GetUtcNow().AddHours(1) });
        Assert.NotEqual(offer.Id, replacement.Id);
        Authorize(client, candidate);
        using var saved = await client.GetAsync(path, cancellation);
        Assert.Equal(5, (await ReadAsync<CandidateOfferDetail>(saved, cancellation)).Version);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "offer_sent", cancellation));

        async Task<StaffOfferDetail> CreateDraftAsync(CreateOfferRequest request)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/offers") { Content = JsonContent.Create(request, options: Json) };
            message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var response = await client.SendAsync(message, cancellation);
            return await ReadAsync<StaffOfferDetail>(response, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task OfferResponsesAreIdempotentAndOnlyAcceptanceCreatesOnboarding()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var configured = Configure(host, postgres, mailbox);
        var clock = new AdvancingClock();
        await using var factory = configured.WithWebHostBuilder(builder => builder
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Documents:Scanner:Host"] = "test-scanner" }))
            .ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IDocumentQuarantine>(new TestDocumentQuarantine());
                services.AddSingleton<IDocumentScanner, TestDocumentScanner>();
            }));
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var foreign = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var templateAdmin = await LoginAsync(client, "admin@example.invalid", password, cancellation);
        using var registration = await client.PostAsJsonAsync("/api/v1/auth/register",
            new RegisterRequest("other-response@example.invalid", password, "Another candidate"), Json, cancellation);
        var other = await ReadAsync<AuthResponse>(registration, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        var publicationsPath = $"/api/v1/vacancies/{vacancy.Id}/publications";
        Authorize(client, hr);
        using var usdPublication = await client.PostAsJsonAsync(publicationsPath,
            new CreateVacancyPublicationRequest("job-board", "https://example.invalid/usd", new PublicationCost(2000, "USD")), Json, cancellation);
        var usd = await ReadAsync<VacancyPublicationSummary>(usdPublication, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id, usd.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        var start = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(7);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var expired = await SendOfferAsync(clock.GetUtcNow().AddMinutes(2));
        clock.Advance(TimeSpan.FromMinutes(3));
        Authorize(client, candidate);
        using var late = await ReplyAsync(expired.Id, new OfferResponseRequest(expired.Version, OfferDecision.Accept), Guid.NewGuid());
        Assert.Equal("invalid_transition", (await late.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());

        var first = await SendOfferAsync(null);
        Authorize(client, candidate);
        using var noReason = await ReplyAsync(first.Id, new OfferResponseRequest(first.Version, OfferDecision.Decline), Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using var declined = await ReplyAsync(first.Id, new OfferResponseRequest(first.Version, OfferDecision.Decline, " Different timing "), Guid.NewGuid());
        var declinedReceipt = await ReadAsync<OfferResponseReceipt>(declined, cancellation);
        Assert.Equal(OfferStatus.Declined, declinedReceipt.Status);
        Assert.Equal("Different timing", declinedReceipt.Reason);
        Assert.Null(declinedReceipt.OnboardingId);
        Assert.Empty(await database.Set<Onboarding>().AsNoTracking().ToArrayAsync(cancellation));
        Authorize(client, hr);
        using var declinedDetail = await client.GetAsync($"/api/v1/offers/{first.Id}", cancellation);
        Assert.Equal("Different timing", (await ReadAsync<StaffOfferDetail>(declinedDetail, cancellation)).Response!.Reason);

        var second = await SendOfferAsync(null);
        var response = new OfferResponseRequest(second.Version, OfferDecision.Accept);
        var key = Guid.NewGuid();
        Authorize(client, other);
        using var forbidden = await ReplyAsync(second.Id, response, key);
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        Authorize(client, hr);
        using var hrResponse = await ReplyAsync(second.Id, response, key);
        Assert.Equal(HttpStatusCode.Forbidden, hrResponse.StatusCode);
        Authorize(client, candidate);
        using var stale = await ReplyAsync(second.Id, response with { Version = second.Version - 1 }, key);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var replies = await Task.WhenAll(ReplyAsync(second.Id, response, key), ReplyAsync(second.Id, response, key));
        using var accepted = replies[0];
        using var replayed = replies[1];
        var receipt = await ReadAsync<OfferResponseReceipt>(accepted, cancellation);
        Assert.Equal(receipt, await ReadAsync<OfferResponseReceipt>(replayed, cancellation));
        Assert.Equal((OfferStatus.Accepted, second.Version + 1, second.Revision), (receipt.Status, receipt.Version, receipt.Revision));
        var onboarding = Assert.Single(await database.Set<Onboarding>().AsNoTracking().ToArrayAsync(cancellation));
        Assert.Equal(receipt.OnboardingId, onboarding.Id);
        Assert.Equal((second.Id, application.Id, start, OnboardingStatus.Planned),
            (onboarding.OfferId, onboarding.ApplicationId, onboarding.StartDate, onboarding.Status));
        using var conflict = await ReplyAsync(second.Id, response with { Decision = OfferDecision.Decline, Reason = "Changed response" }, key);
        Assert.Equal("idempotency_conflict", (await conflict.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var auditScope = await client.GetAsync($"/api/v1/applications/{application.Id}", cancellation);
        Assert.Equal(ApplicationStage.New, (await ReadAsync<CandidateApplicationDetail>(auditScope, cancellation)).CanonicalStage);
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == candidate.User.Id && row.Code == "offer_accepted", cancellation));
        var pending = await database.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM offer_responses WHERE offer_id = {second.Id} AND notified_at IS NULL
            """).SingleAsync(cancellation);
        Assert.Equal(1, pending);

        using var myOnboarding = await client.GetAsync("/api/v1/me/onboarding?status=planned&pageSize=1", cancellation);
        var candidateOnboarding = Assert.Single((await ReadAsync<PagedResult<CandidateOnboarding>>(myOnboarding, cancellation)).Items);
        Assert.Equal((onboarding.Id, application.Id, start), (candidateOnboarding.Id, candidateOnboarding.ApplicationId, candidateOnboarding.StartDate));
        Assert.DoesNotContain("offerId", await myOnboarding.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);
        using var staffDenied = await client.GetAsync($"/api/v1/onboardings/{onboarding.Id}", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, staffDenied.StatusCode);
        Authorize(client, other);
        using var stranger = await client.GetAsync("/api/v1/me/onboarding", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateOnboarding>>(stranger, cancellation)).Items);
        Authorize(client, foreign);
        using var hidden = await client.GetAsync($"/api/v1/onboardings/{onboarding.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Authorize(client, hr);
        using var staffList = await client.GetAsync("/api/v1/onboardings?search=intake&status=planned&sort=startDate", cancellation);
        Assert.Equal(onboarding.Id, Assert.Single((await ReadAsync<PagedResult<StaffOnboarding>>(staffList, cancellation)).Items).Id);
        Authorize(client, manager);
        using var staffCard = await client.GetAsync($"/api/v1/onboardings/{onboarding.Id}", cancellation);
        var card = await ReadAsync<StaffOnboarding>(staffCard, cancellation);
        Assert.Equal((onboarding.Id, second.Id, 1), (card.Id, card.OfferId, card.Version));
        var onboardingDocument = await VerifyOnboardingDocumentsAsync(onboarding.Id);

        var checklist = $"/api/v1/onboardings/{onboarding.Id}/tasks";
        var request = new CreateOnboardingTaskRequest("Confirm first-day access", manager.Context.MembershipId!.Value, true, start);
        using var managerCreate = await client.PostAsJsonAsync(checklist, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerCreate.StatusCode);
        Authorize(client, hr);
        using var foreignAssignment = await client.PostAsJsonAsync(checklist,
            request with { AssigneeMembershipId = foreign.Context.MembershipId!.Value }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, foreignAssignment.StatusCode);
        using var createdTask = await client.PostAsJsonAsync(checklist, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, createdTask.StatusCode);
        var task = await ReadAsync<OnboardingTaskDetail>(createdTask, cancellation);
        Assert.True(task.Required);
        using var activeCard = await client.GetAsync($"/api/v1/onboardings/{onboarding.Id}", cancellation);
        Assert.Equal(OnboardingStatus.InProgress, (await ReadAsync<StaffOnboarding>(activeCard, cancellation)).Status);
        using var optional = await client.PostAsJsonAsync(checklist,
            new CreateOnboardingTaskRequest("Read introduction", hr.Context.MembershipId!.Value, false), Json, cancellation);
        var optionalTask = await ReadAsync<OnboardingTaskDetail>(optional, cancellation);
        Authorize(client, manager);
        using var forbiddenTask = await client.PatchAsJsonAsync($"{checklist}/{optionalTask.Id}",
            new CompleteOnboardingTaskRequest(1, true), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenTask.StatusCode);
        using var listedTasks = await client.GetAsync($"{checklist}?search=first-day", cancellation);
        Assert.Equal(task.Id, Assert.Single((await ReadAsync<PagedResult<OnboardingTaskDetail>>(listedTasks, cancellation)).Items).Id);
        var taskPath = $"{checklist}/{task.Id}";
        using var completedTask = await client.PatchAsJsonAsync(taskPath, new CompleteOnboardingTaskRequest(1, true), Json, cancellation);
        var completed = await ReadAsync<OnboardingTaskDetail>(completedTask, cancellation);
        Assert.Equal(2, completed.Version);
        Assert.NotNull(completed.CompletedAt);
        using var staleTask = await client.PatchAsJsonAsync(taskPath, new CompleteOnboardingTaskRequest(1, false), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, staleTask.StatusCode);
        Authorize(client, candidate);
        using var ready = await client.GetAsync("/api/v1/me/onboarding?status=ready", cancellation);
        Assert.Equal(onboarding.Id, Assert.Single((await ReadAsync<PagedResult<CandidateOnboarding>>(ready, cancellation)).Items).Id);
        using var privateTasks = await client.GetAsync(checklist, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, privateTasks.StatusCode);
        Authorize(client, foreign);
        using var foreignTasks = await client.GetAsync(checklist, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignTasks.StatusCode);
        Authorize(client, hr);
        using var reopened = await client.PatchAsJsonAsync(taskPath, new CompleteOnboardingTaskRequest(2, false), Json, cancellation);
        Assert.Null((await ReadAsync<OnboardingTaskDetail>(reopened, cancellation)).CompletedAt);
        using var reopenedCard = await client.GetAsync($"/api/v1/onboardings/{onboarding.Id}", cancellation);
        var reopenedOnboarding = await ReadAsync<StaffOnboarding>(reopenedCard, cancellation);
        Assert.Equal(OnboardingStatus.InProgress, reopenedOnboarding.Status);

        const string templates = "/api/v1/templates/onboarding";
        var templateDraft = new OnboardingTemplateDraft("First day",
        [
            new("Prepare workstation", OnboardingTemplateOwner.Hr, true, -1),
            new("Meet the team", OnboardingTemplateOwner.HiringManager, false, 0)
        ]);
        using var hrTemplateWrite = await client.PostAsJsonAsync(templates, templateDraft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, hrTemplateWrite.StatusCode);
        Authorize(client, templateAdmin);
        using var templateCreated = await client.PostAsJsonAsync(templates, templateDraft, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, templateCreated.StatusCode);
        var template = await ReadAsync<OnboardingTemplateDetail>(templateCreated, cancellation);
        var templatePath = $"{templates}/{template.Id}";
        var revisedDraft = templateDraft with { Tasks = [new("New version", OnboardingTemplateOwner.Hr, true, null)] };
        using var templateRevised = await client.PatchAsJsonAsync(templatePath, new UpdateOnboardingTemplateRequest(1, revisedDraft), Json, cancellation);
        Assert.Equal(2, (await ReadAsync<OnboardingTemplateDetail>(templateRevised, cancellation)).Version);
        Authorize(client, foreign);
        using var foreignTemplate = await client.GetAsync(templatePath, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignTemplate.StatusCode);
        Authorize(client, hr);
        using var templateList = await client.GetAsync($"{templates}?search=first", cancellation);
        Assert.Equal(template.Id, Assert.Single((await ReadAsync<PagedResult<OnboardingTemplateSummary>>(templateList, cancellation)).Items).Id);
        using var templateHistory = await client.GetAsync($"{templatePath}?version=1", cancellation);
        Assert.Equal("Prepare workstation", (await ReadAsync<OnboardingTemplateDetail>(templateHistory, cancellation)).Draft.Tasks[0].Title);
        var applyPath = $"{checklist}/apply-template";
        var templateApplication = new ApplyOnboardingTemplateRequest(template.Id, 1, reopenedOnboarding.Version);
        using var appliedTemplate = await client.PostAsJsonAsync(applyPath, templateApplication, Json, cancellation);
        Assert.Equal(HttpStatusCode.Created, appliedTemplate.StatusCode);
        var appliedChecklist = await ReadAsync<OnboardingTemplateResult>(appliedTemplate, cancellation);
        Assert.Equal(reopenedOnboarding.Version + 1, appliedChecklist.OnboardingVersion);
        Assert.Collection(appliedChecklist.Tasks,
            created => Assert.Equal(("Prepare workstation", hr.Context.MembershipId!.Value, (DateOnly?)start.AddDays(-1)),
                (created.Title, created.AssigneeMembershipId, created.DueDate)),
            created => Assert.Equal(("Meet the team", manager.Context.MembershipId!.Value, (DateOnly?)start),
                (created.Title, created.AssigneeMembershipId, created.DueDate)));
        using var repeated = await client.PostAsJsonAsync(applyPath,
            templateApplication with { OnboardingVersion = appliedChecklist.OnboardingVersion }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        Authorize(client, templateAdmin);
        using var archived = await client.DeleteAsync($"{templatePath}?version=2", cancellation);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        Authorize(client, hr);
        using var persistedTasks = await client.GetAsync(checklist, cancellation);
        Assert.Equal(4, (await ReadAsync<PagedResult<OnboardingTaskDetail>>(persistedTasks, cancellation)).Total);

        var onboardingPath = $"/api/v1/onboardings/{onboarding.Id}";
        var details = new UpdateOnboardingRequest(appliedChecklist.OnboardingVersion, start.AddDays(3),
            [new(" Welcome Team ", "welcome@example.invalid", "+7 123 456"), new("First-day desk", null, "123")]);
        using var invalidContact = await client.PatchAsJsonAsync(onboardingPath,
            details with { Contacts = [new("Welcome Team", null, "...")] }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidContact.StatusCode);
        using var updatedDetails = await client.PatchAsJsonAsync(onboardingPath, details, Json, cancellation);
        var updatedOnboarding = await ReadAsync<StaffOnboarding>(updatedDetails, cancellation);
        Assert.Equal(details.Version + 1, updatedOnboarding.Version);
        Assert.Equal(details.StartDate, updatedOnboarding.StartDate);
        Assert.Collection(updatedOnboarding.Contacts,
            contact => Assert.Equal(new OnboardingContactResponse("Welcome Team", "welcome@example.invalid", "+7 123 456"), contact),
            contact => Assert.Equal(new OnboardingContactResponse("First-day desk", null, "123"), contact));
        using var staleDetails = await client.PatchAsJsonAsync(onboardingPath, details, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, staleDetails.StatusCode);
        Assert.Equal("version_conflict", (await staleDetails.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var unchanged = await client.PatchAsJsonAsync(onboardingPath,
            details with { Version = updatedOnboarding.Version }, Json, cancellation);
        Assert.Equal(updatedOnboarding.Version, (await ReadAsync<StaffOnboarding>(unchanged, cancellation)).Version);
        var dateOnly = new UpdateOnboardingRequest(updatedOnboarding.Version, start.AddDays(4));
        using var updatedDate = await client.PatchAsJsonAsync(onboardingPath, dateOnly, Json, cancellation);
        var latest = await ReadAsync<StaffOnboarding>(updatedDate, cancellation);
        Assert.Equal(updatedOnboarding.Contacts, latest.Contacts);
        using var listWithContacts = await client.GetAsync("/api/v1/onboardings", cancellation);
        Assert.Equal(latest.Contacts, Assert.Single((await ReadAsync<PagedResult<StaffOnboarding>>(listWithContacts, cancellation)).Items).Contacts);
        using var scheduledTasks = await client.GetAsync(checklist, cancellation);
        Assert.Equal(start, Assert.Single((await ReadAsync<PagedResult<OnboardingTaskDetail>>(scheduledTasks, cancellation)).Items,
            item => item.Id == task.Id).DueDate);
        Authorize(client, manager);
        using var managerEdit = await client.PatchAsJsonAsync(onboardingPath, dateOnly, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerEdit.StatusCode);
        Authorize(client, foreign);
        using var foreignEdit = await client.PatchAsJsonAsync(onboardingPath, dateOnly, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignEdit.StatusCode);
        Authorize(client, other);
        using var otherContacts = await client.GetAsync("/api/v1/me/onboarding", cancellation);
        Assert.Empty((await ReadAsync<PagedResult<CandidateOnboarding>>(otherContacts, cancellation)).Items);
        Authorize(client, candidate);
        using var candidateEdit = await client.PatchAsJsonAsync(onboardingPath, dateOnly, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateEdit.StatusCode);
        using var myContacts = await client.GetAsync("/api/v1/me/onboarding", cancellation);
        var myLatest = Assert.Single((await ReadAsync<PagedResult<CandidateOnboarding>>(myContacts, cancellation)).Items);
        Assert.Equal(latest.StartDate, myLatest.StartDate);
        Assert.Equal(latest.Contacts, myLatest.Contacts);
        Authorize(client, hr);
        using var cleared = await client.PatchAsJsonAsync(onboardingPath,
            new UpdateOnboardingRequest(latest.Version, Contacts: []), Json, cancellation);
        Assert.Empty((await ReadAsync<StaffOnboarding>(cleared, cancellation)).Contacts);
        using var clearedDetails = await client.GetAsync(onboardingPath, cancellation);
        var clearedCard = await ReadAsync<StaffOnboarding>(clearedDetails, cancellation);
        Assert.Empty(clearedCard.Contacts);
        Assert.Equal(3, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "onboarding_details_updated", cancellation));

        var noShowPath = $"{onboardingPath}/no-show";
        const string noShowReason = "The candidate did not arrive";
        var noShow = new OnboardingNoShowRequest(clearedCard.Version, $" {noShowReason} ");
        using var missingReason = await client.PostAsJsonAsync(noShowPath, noShow with { Reason = " " }, Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        Authorize(client, manager);
        using var forbiddenNoShow = await client.PostAsJsonAsync(noShowPath, noShow, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenNoShow.StatusCode);
        Authorize(client, foreign);
        using var hiddenNoShow = await client.PostAsJsonAsync(noShowPath, noShow, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hiddenNoShow.StatusCode);
        Authorize(client, hr);
        using var staleNoShow = await client.PostAsJsonAsync(noShowPath, noShow with { Version = noShow.Version - 1 }, Json, cancellation);
        Assert.Equal("version_conflict", (await staleNoShow.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var earlyNoShow = await client.PostAsJsonAsync(noShowPath, noShow, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, earlyNoShow.StatusCode);
        using var dateCorrection = await client.PatchAsJsonAsync(onboardingPath,
            new UpdateOnboardingRequest(noShow.Version, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)), Json, cancellation);
        noShow = noShow with { Version = (await ReadAsync<StaffOnboarding>(dateCorrection, cancellation)).Version };
        using var recordedNoShow = await client.PostAsJsonAsync(noShowPath, noShow, Json, cancellation);
        var closed = await ReadAsync<StaffOnboarding>(recordedNoShow, cancellation);
        Assert.Equal((OnboardingStatus.NoShow, noShowReason, noShow.Version + 1), (closed.Status, closed.NoShowReason, closed.Version));
        Assert.NotNull(closed.NoShowAt);
        using var closedDocument = await client.GetAsync(onboardingDocument, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, closedDocument.StatusCode);
        using var repeatedNoShow = await client.PostAsJsonAsync(noShowPath, noShow with { Version = closed.Version }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, repeatedNoShow.StatusCode);
        Assert.Equal("invalid_transition", (await repeatedNoShow.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        using var closedEdit = await client.PatchAsJsonAsync(onboardingPath, dateOnly with { Version = closed.Version }, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, closedEdit.StatusCode);
        using var closedChecklist = await client.PostAsJsonAsync(checklist, request, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, closedChecklist.StatusCode);
        Authorize(client, manager);
        using var closedCard = await client.GetAsync(onboardingPath, cancellation);
        Assert.Equal(noShowReason, (await ReadAsync<StaffOnboarding>(closedCard, cancellation)).NoShowReason);
        Authorize(client, candidate);
        using var myClosed = await client.GetAsync("/api/v1/me/onboarding?status=noShow", cancellation);
        Assert.Equal(OnboardingStatus.NoShow,
            Assert.Single((await ReadAsync<PagedResult<CandidateOnboarding>>(myClosed, cancellation)).Items).Status);
        Assert.DoesNotContain("noShowReason", await myClosed.Content.ReadAsStringAsync(cancellation), StringComparison.Ordinal);
        using var retainedDocument = await client.GetAsync(onboardingDocument, cancellation);
        Assert.Equal(HttpStatusCode.OK, retainedDocument.StatusCode);
        using var unchangedApplication = await client.GetAsync($"/api/v1/applications/{application.Id}", cancellation);
        Assert.Equal(ApplicationStage.New, (await ReadAsync<CandidateApplicationDetail>(unchangedApplication, cancellation)).CanonicalStage);
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "onboarding_no_show", cancellation));

        var entryStage = new PipelineStageDraft(Guid.NewGuid(), "Received", ApplicationStage.New, 24, UserRole.Hr);
        var hiredStage = new PipelineStageDraft(Guid.NewGuid(), "Confirmed hire", ApplicationStage.Hired, null, null);
        Authorize(client, templateAdmin);
        using var hireTemplate = await client.PostAsJsonAsync("/api/v1/templates/pipeline",
            new PipelineTemplateDraft("Hire pipeline", [entryStage, hiredStage], [new(entryStage.Id, hiredStage.Id)]), Json, cancellation);
        var hiringPipeline = await ReadAsync<PipelineTemplateDetail>(hireTemplate, cancellation);
        Authorize(client, hr);
        using var assignPipeline = await client.PatchAsJsonAsync($"/api/v1/vacancies/{vacancy.Id}/pipeline",
            new AssignVacancyPipelineRequest(0, hiringPipeline.Id, 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, assignPipeline.StatusCode);
        using var endUsd = await client.PatchAsJsonAsync($"{publicationsPath}/{usd.Id}",
            new ReviseVacancyPublicationRequest(usd.Version, End: true), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, endUsd.StatusCode);
        using var kztPublication = await client.PostAsJsonAsync(publicationsPath,
            new CreateVacancyPublicationRequest("job-board", "https://example.invalid/kzt", new PublicationCost(5000, "KZT")), Json, cancellation);
        var kzt = await ReadAsync<VacancyPublicationSummary>(kztPublication, cancellation);
        Authorize(client, other);
        using var otherSubmission = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id, kzt.Id), Guid.NewGuid(), cancellation);
        var applicant = await ReadAsync<CandidateApplicationDetail>(otherSubmission, cancellation);
        var applicantPath = $"/api/v1/applications/{applicant.Id}";
        Authorize(client, hr);
        using var prematureHire = await client.PostAsJsonAsync($"{applicantPath}/transition",
            new TransitionApplicationRequest(hiredStage.Id, applicant.Version), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, prematureHire.StatusCode);
        var hiringOffer = await SendOfferAsync(null, applicant.Id);
        Authorize(client, other);
        using var acceptance = await ReplyAsync(hiringOffer.Id, new OfferResponseRequest(hiringOffer.Version, OfferDecision.Accept), Guid.NewGuid());
        var hiringOnboardingId = (await ReadAsync<OfferResponseReceipt>(acceptance, cancellation)).OnboardingId;
        var hirePath = $"/api/v1/onboardings/{hiringOnboardingId}";
        var confirm = new ConfirmOnboardingStartRequest(1);
        using var candidateStart = await client.PostAsJsonAsync($"{hirePath}/start", confirm, Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateStart.StatusCode);
        Authorize(client, foreign);
        using var foreignStart = await client.PostAsJsonAsync($"{hirePath}/start", confirm, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignStart.StatusCode);
        Authorize(client, hr);
        using var earlyStart = await client.PostAsJsonAsync($"{hirePath}/start", confirm, Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, earlyStart.StatusCode);
        using var hiringDate = await client.PatchAsJsonAsync(hirePath, new UpdateOnboardingRequest(confirm.Version,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)), Json, cancellation);
        var hiringCard = await ReadAsync<StaffOnboarding>(hiringDate, cancellation);
        using var requiredTask = await client.PostAsJsonAsync($"{hirePath}/tasks", request, Json, cancellation);
        var startTask = await ReadAsync<OnboardingTaskDetail>(requiredTask, cancellation);
        using var incomplete = await client.PostAsJsonAsync($"{hirePath}/start", new ConfirmOnboardingStartRequest(hiringCard.Version + 1), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, incomplete.StatusCode);
        using var completion = await client.PatchAsJsonAsync($"{hirePath}/tasks/{startTask.Id}", new CompleteOnboardingTaskRequest(startTask.Version, true),
            Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, completion.StatusCode);
        confirm = new ConfirmOnboardingStartRequest(hiringCard.Version + 2);
        var starts = await Task.WhenAll(client.PostAsJsonAsync($"{hirePath}/start", confirm, Json, cancellation),
            client.PostAsJsonAsync($"{hirePath}/start", confirm, Json, cancellation));
        using var confirmed = Assert.Single(starts, response => response.StatusCode == HttpStatusCode.OK);
        using var staleStart = Assert.Single(starts, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("version_conflict", (await staleStart.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        var started = await ReadAsync<StaffOnboarding>(confirmed, cancellation);
        Assert.Equal((OnboardingStatus.Started, confirm.Version + 1), (started.Status, started.Version));
        Assert.NotNull(started.StartedAt);
        Authorize(client, other);
        using var candidateStarted = await client.GetAsync("/api/v1/me/onboarding?status=started", cancellation);
        Assert.Equal(started.StartedAt,
            Assert.Single((await ReadAsync<PagedResult<CandidateOnboarding>>(candidateStarted, cancellation)).Items).StartedAt);
        using var hired = await client.GetAsync(applicantPath, cancellation);
        var hiredApplication = await ReadAsync<CandidateApplicationDetail>(hired, cancellation);
        Assert.Equal((ApplicationStage.Hired, hiredStage.Id, applicant.Version + 1),
            (hiredApplication.CanonicalStage, hiredApplication.StageId, hiredApplication.Version));
        using var hireHistory = await client.GetAsync($"{applicantPath}/timeline", cancellation);
        var events = await ReadAsync<PagedResult<CandidateApplicationEvent>>(hireHistory, cancellation);
        Assert.Equal(1, events.Items.Count(item => item.CanonicalStage == ApplicationStage.Hired));
        Assert.Equal(1, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id && row.Code == "onboarding_started", cancellation));

        const string analyticsPath = "/api/v1/analytics";
        var from = Uri.EscapeDataString(started.StartedAt!.Value.AddDays(-1).ToString("O", CultureInfo.InvariantCulture));
        var to = Uri.EscapeDataString(started.StartedAt.Value.AddDays(1).ToString("O", CultureInfo.InvariantCulture));
        var scopeQuery = $"from={from}&to={to}&vacancyId={vacancy.Id}";
        using var candidateAnalytics = await client.GetAsync($"{analyticsPath}/overview?{scopeQuery}", cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, candidateAnalytics.StatusCode);
        Authorize(client, hr);
        using var overviewResponse = await client.GetAsync($"{analyticsPath}/overview?{scopeQuery}", cancellation);
        var overview = await ReadAsync<AnalyticsOverview>(overviewResponse, cancellation);
        Assert.Equal((2L, 1L, 0.5m), (overview.Applications, overview.Hired, overview.HireRate!.Value));
        using var sourceResponse = await client.GetAsync($"{analyticsPath}/sources?{scopeQuery}", cancellation);
        var bySource = Assert.Single((await ReadAsync<AnalyticsSources>(sourceResponse, cancellation)).Sources);
        Assert.Equal(("job-board", 2L, 1L, 0.5m), (bySource.SourceCode, bySource.Applications, bySource.Hired, bySource.HireRate));
        Assert.Equal(0, bySource.ApplicationsWithoutCost);
        Assert.NotNull(bySource.Costs);
        Assert.Collection(bySource.Costs,
            cost => Assert.Equal(new AnalyticsSourceCost("KZT", 5000, 1, 1, 5000, 5000), cost),
            cost => Assert.Equal(new AnalyticsSourceCost("USD", 2000, 1, 0, 2000, null), cost));
        using var byId = await client.GetAsync($"{analyticsPath}/sources?{scopeQuery}&sourceId={bySource.SourceId}", cancellation);
        var filtered = Assert.Single((await ReadAsync<AnalyticsSources>(byId, cancellation)).Sources);
        Assert.Equal(bySource.Costs, filtered.Costs);
        using var clearCost = await client.PatchAsJsonAsync($"{publicationsPath}/{kzt.Id}",
            new ReviseVacancyPublicationRequest(kzt.Version, Cost: new PublicationCost(null, null)), Json, cancellation);
        Assert.Equal(HttpStatusCode.OK, clearCost.StatusCode);
        using var incompleteCosts = await client.GetAsync($"{analyticsPath}/sources?{scopeQuery}", cancellation);
        var partiallyPriced = Assert.Single((await ReadAsync<AnalyticsSources>(incompleteCosts, cancellation)).Sources);
        Assert.Equal((1L, 1L), (partiallyPriced.ApplicationsWithoutCost, partiallyPriced.HiresWithoutCost));
        Assert.NotNull(partiallyPriced.Costs);
        Assert.Equal("USD", Assert.Single(partiallyPriced.Costs).Currency);
        Authorize(client, manager);
        using var funnelResponse = await client.GetAsync($"{analyticsPath}/funnel?{scopeQuery}", cancellation);
        var funnel = await ReadAsync<AnalyticsFunnel>(funnelResponse, cancellation);
        Assert.Equal(2, funnel.Stages[0].Reached);
        var terminal = Assert.Single(funnel.Stages, row => row.Stage == ApplicationStage.Hired);
        Assert.Equal(1, terminal.Reached);
        Assert.Equal(0, terminal.PreviousReached);
        Assert.Null(terminal.ConversionFromPrevious);
        Authorize(client, templateAdmin);
        var exclusive = Uri.EscapeDataString(started.StartedAt.Value.ToString("O", CultureInfo.InvariantCulture));
        using var cutoff = await client.GetAsync($"{analyticsPath}/overview?from={from}&to={exclusive}&vacancyId={vacancy.Id}", cancellation);
        Assert.Equal(0, (await ReadAsync<AnalyticsOverview>(cutoff, cancellation)).Hired);
        using var unmatchedSource = await client.GetAsync($"{analyticsPath}/overview?{scopeQuery}&sourceId={Guid.NewGuid()}", cancellation);
        Assert.Null((await ReadAsync<AnalyticsOverview>(unmatchedSource, cancellation)).HireRate);
        using var reversedRange = await client.GetAsync($"{analyticsPath}/overview?from={to}&to={from}", cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, reversedRange.StatusCode);
        Authorize(client, foreign);
        using var hiddenAnalytics = await client.GetAsync($"{analyticsPath}/overview?{scopeQuery}", cancellation);
        Assert.Equal(0, (await ReadAsync<AnalyticsOverview>(hiddenAnalytics, cancellation)).Applications);
        using var hiddenSources = await client.GetAsync($"{analyticsPath}/sources?{scopeQuery}", cancellation);
        Assert.Empty((await ReadAsync<AnalyticsSources>(hiddenSources, cancellation)).Sources);

        async Task<Uri> VerifyOnboardingDocumentsAsync(Guid onboardingId)
        {
            var bytes = "%PDF-1.7\nclean onboarding fixture\n"u8.ToArray();
            Authorize(client, other);
            using var unrelated = await UploadAsync(other.User.Id);
            Assert.Equal(HttpStatusCode.NotFound, unrelated.StatusCode);
            Authorize(client, candidate);
            using var uploaded = await UploadAsync(candidate.User.Id);
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            var metadata = await ReadAsync<DocumentMetadata>(uploaded, cancellation);
            Assert.Equal((DocumentPurpose.Onboarding, onboardingId, DocumentScanStatus.Pending),
                (metadata.Purpose, metadata.OnboardingId, metadata.ScanStatus));
            var documentPath = Assert.IsType<Uri>(uploaded.Headers.Location);
            using var myDocuments = await client.GetAsync("/api/v1/me/documents", cancellation);
            Assert.Equal(metadata.Id, Assert.Single((await ReadAsync<PagedResult<DocumentMetadata>>(myDocuments, cancellation)).Items).Id);
            var listPath = $"/api/v1/onboardings/{onboardingId}/documents";
            Authorize(client, manager);
            using var managerList = await client.GetAsync(listPath, cancellation);
            Assert.Equal(HttpStatusCode.Forbidden, managerList.StatusCode);
            Authorize(client, foreign);
            using var foreignList = await client.GetAsync(listPath, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, foreignList.StatusCode);
            using var foreignDocument = await client.GetAsync(documentPath, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, foreignDocument.StatusCode);
            Authorize(client, hr);
            using var hrList = await client.GetAsync(listPath, cancellation);
            Assert.Equal(metadata.Id, Assert.Single((await ReadAsync<PagedResult<DocumentMetadata>>(hrList, cancellation)).Items).Id);
            using var staffDelete = await client.DeleteAsync(documentPath, cancellation);
            Assert.Equal(HttpStatusCode.NotFound, staffDelete.StatusCode);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            while (true)
            {
                using var download = await client.GetAsync($"{documentPath}/download", deadline.Token);
                if (download.StatusCode == HttpStatusCode.OK)
                {
                    Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync(deadline.Token));
                    break;
                }

                Assert.Equal(HttpStatusCode.Conflict, download.StatusCode);
                await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
            }

            Authorize(client, manager);
            return documentPath;

            async Task<HttpResponseMessage> UploadAsync(Guid ownerId)
            {
                using var content = new MultipartFormDataContent();
                content.Add(new ByteArrayContent(bytes), "file", "onboarding.pdf");
                content.Add(new StringContent(ownerId.ToString()), "ownerId");
                content.Add(new StringContent("onboarding"), "purpose");
                content.Add(new StringContent(onboardingId.ToString()), "onboardingId");
                return await client.PostAsync("/api/v1/documents", content, cancellation);
            }
        }

        async Task<StaffOfferDetail> SendOfferAsync(DateTimeOffset? expiresAt, Guid? targetApplicationId = null)
        {
            var terms = new OfferTermsRequest(45_000_000, "KZT", "Employment conditions");
            Authorize(client, hr);
            using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/offers")
            {
                Content = JsonContent.Create(new CreateOfferRequest(targetApplicationId ?? application.Id, start, expiresAt, Terms: terms), options: Json)
            };
            create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using var created = await client.SendAsync(create, cancellation);
            var offer = await ReadAsync<StaffOfferDetail>(created, cancellation);
            var path = $"/api/v1/offers/{offer.Id}";
            using var submitted = await client.PostAsJsonAsync($"{path}/submit", new OfferApprovalRequest(1), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
            Authorize(client, manager);
            using var approved = await client.PostAsJsonAsync($"{path}/approve", new OfferApprovalRequest(2), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Authorize(client, hr);
            using var sent = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(3), Json, cancellation);
            return await ReadAsync<StaffOfferDetail>(sent, cancellation);
        }

        async Task<HttpResponseMessage> ReplyAsync(Guid id, OfferResponseRequest payload, Guid idempotencyKey)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/offers/{id}/respond")
            {
                Content = JsonContent.Create(payload, options: Json)
            };
            message.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
            return await client.SendAsync(message, cancellation);
        }
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task RevisingSentOffersHidesNewTermsUntilResentAndWithdrawalStopsResponses()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        using var mailbox = new TestMailbox();
        await using var host = new WebApplicationFactory<Program>();
        await using var factory = Configure(host, postgres, mailbox);
        var password = Password();
        await PrepareAsync(factory, password, cancellation);
        using var client = factory.CreateClient();
        var hr = await LoginAsync(client, "hr@example.invalid", password, cancellation);
        var manager = await LoginAsync(client, "manager@example.invalid", password, cancellation);
        var candidate = await LoginAsync(client, "candidate@example.invalid", password, cancellation);
        var foreign = await LoginAsync(client, "second-hr@example.invalid", password, cancellation);
        var vacancy = await CreatePublishedVacancyAsync(client, hr, manager, cancellation);
        Authorize(client, candidate);
        using var applied = await SubmitApplicationAsync(client, new ApplyForVacancyRequest(vacancy.Id), Guid.NewGuid(), cancellation);
        var application = await ReadAsync<CandidateApplicationDetail>(applied, cancellation);
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        var terms = new OfferTermsRequest(45_000_000, "KZT", "Original conditions");
        Authorize(client, hr);
        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/offers")
        {
            Content = JsonContent.Create(new CreateOfferRequest(application.Id, start, Terms: terms), options: Json)
        };
        create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var created = await client.SendAsync(create, cancellation);
        var draft = await ReadAsync<StaffOfferDetail>(created, cancellation);
        var path = $"/api/v1/offers/{draft.Id}";
        var first = await ApproveAndSendAsync(1);
        Assert.Equal((4, 1), (first.Version, first.Revision));

        var revisedTerms = terms with { CompensationMinor = 48_000_000, Conditions = "Revised conditions" };
        var change = new UpdateOfferRequest(4, start.AddDays(1), Terms: revisedTerms);
        Authorize(client, foreign);
        using var foreignChange = await client.PostAsJsonAsync($"{path}/revise", change, Json, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, foreignChange.StatusCode);
        Authorize(client, manager);
        using var managerWithdraw = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawOfferRequest(4, "Wrong role"), Json, cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, managerWithdraw.StatusCode);
        Authorize(client, hr);
        using var revisedResponse = await client.PostAsJsonAsync($"{path}/revise", change, Json, cancellation);
        var revised = await ReadAsync<StaffOfferDetail>(revisedResponse, cancellation);
        Assert.Equal((OfferStatus.Draft, 5, 2), (revised.Status, revised.Version, revised.Revision));
        using var prematureSend = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(5), Json, cancellation);
        Assert.Equal(HttpStatusCode.Conflict, prematureSend.StatusCode);
        Authorize(client, candidate);
        using var superseded = await client.GetAsync(path, cancellation);
        var old = await ReadAsync<CandidateOfferDetail>(superseded, cancellation);
        Assert.Equal((OfferStatus.Withdrawn, 1, terms.CompensationMinor), (old.Status, old.Revision, old.CompensationMinor));
        Assert.Empty(old.AllowedActions);
        using var listed = await client.GetAsync("/api/v1/me/offers?status=withdrawn", cancellation);
        Assert.Equal(draft.Id, Assert.Single((await ReadAsync<PagedResult<CandidateOfferDetail>>(listed, cancellation)).Items).Id);
        using var stale = await ReplyAsync(4);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var resent = await ApproveAndSendAsync(5);
        Assert.Equal((8, 2), (resent.Version, resent.Revision));
        Authorize(client, candidate);
        using var replacement = await client.GetAsync(path, cancellation);
        var current = await ReadAsync<CandidateOfferDetail>(replacement, cancellation);
        Assert.Equal((OfferStatus.Sent, 2, revisedTerms.CompensationMinor), (current.Status, current.Revision, current.CompensationMinor));
        Assert.Equal(["respond"], current.AllowedActions);
        Authorize(client, hr);
        using var emptyReason = await client.PostAsJsonAsync($"{path}/withdraw", new WithdrawOfferRequest(8, " "), Json, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, emptyReason.StatusCode);
        var requests = await Task.WhenAll(
            client.PostAsJsonAsync($"{path}/withdraw", new WithdrawOfferRequest(8, " Internal reason "), Json, cancellation),
            client.PostAsJsonAsync($"{path}/withdraw", new WithdrawOfferRequest(8, " Internal reason "), Json, cancellation));
        using var withdrawn = Assert.Single(requests, row => row.StatusCode == HttpStatusCode.OK);
        using var duplicate = Assert.Single(requests, row => row.StatusCode == HttpStatusCode.Conflict);
        var closed = await ReadAsync<StaffOfferDetail>(withdrawn, cancellation);
        Assert.Equal((OfferStatus.Withdrawn, 9, "Internal reason"), (closed.Status, closed.Version, closed.WithdrawalReason));
        using var history = await client.GetAsync($"{path}/versions", cancellation);
        var versions = (await ReadAsync<PagedResult<OfferRevisionDetail>>(history, cancellation)).Items;
        Assert.Equal([48_000_000L, 45_000_000L], versions.Select(row => row.CompensationMinor));
        Assert.All(versions, row => Assert.NotNull(row.SentAt));
        Assert.Equal(terms.Conditions, versions[1].Conditions);
        Authorize(client, candidate);
        using var closedDetail = await client.GetAsync(path, cancellation);
        var payload = await closedDetail.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal("withdrawn", payload.GetProperty("status").GetString());
        Assert.False(payload.TryGetProperty("withdrawalReason", out _));
        using var invalid = await ReplyAsync(9);
        Assert.Equal("invalid_transition", (await invalid.Content.ReadFromJsonAsync<JsonElement>(cancellation)).GetProperty("code").GetString());
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        Assert.Equal(2, await database.SecurityEvents.CountAsync(row => row.UserId == hr.User.Id
            && (row.Code == "offer_withdrawn" || row.Code == "offer_revised"), cancellation));

        async Task<StaffOfferDetail> ApproveAndSendAsync(int version)
        {
            Authorize(client, hr);
            using var submitted = await client.PostAsJsonAsync($"{path}/submit", new OfferApprovalRequest(version), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
            Authorize(client, manager);
            using var approved = await client.PostAsJsonAsync($"{path}/approve", new OfferApprovalRequest(version + 1), Json, cancellation);
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            Authorize(client, hr);
            using var sent = await client.PostAsJsonAsync($"{path}/send", new OfferApprovalRequest(version + 2), Json, cancellation);
            return await ReadAsync<StaffOfferDetail>(sent, cancellation);
        }

        async Task<HttpResponseMessage> ReplyAsync(int version)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{path}/respond")
            {
                Content = JsonContent.Create(new OfferResponseRequest(version, OfferDecision.Accept), options: Json)
            };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return await client.SendAsync(request, cancellation);
        }
    }

    private sealed class AdvancingClock : TimeProvider
    {
        private long offsetTicks;

        public void Advance(TimeSpan offset) => Interlocked.Add(ref offsetTicks, offset.Ticks);

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref offsetTicks));
    }

    private static async Task<Guid> AddManualCandidateAsync(HttpClient client, Guid vacancyId, string displayName, string email,
        CancellationToken cancellation)
    {
        using var result = await client.PostAsJsonAsync("/api/v1/candidates", new CreateRecruitingCandidateRequest(vacancyId, displayName, email),
            Json, cancellation);
        return (await ReadAsync<RecruitingCandidateReceipt>(result, cancellation)).Id;
    }

    private static async Task<StaffVacancyDetail> CreatePublishedVacancyAsync(HttpClient client, AuthResponse hr, AuthResponse manager,
        CancellationToken cancellation)
    {
        Authorize(client, hr);
        var request = new CreateVacancyRequest(manager.Context.MembershipId!.Value, "Intake role", "Almaty", EmploymentType.FullTime,
            new VacancyContentRequest("Intake", [], [], []));
        using var created = await client.PostAsJsonAsync("/api/v1/vacancies", request, Json, cancellation);
        var initial = await ReadAsync<StaffVacancyDetail>(created, cancellation);
        var path = $"/api/v1/vacancies/{initial.Id}";
        var submitted = await VacancyActionAsync(client, hr, path, "submit", initial.Version, cancellation);
        var approved = await VacancyActionAsync(client, manager, path, "approve", submitted.Version, cancellation);
        return await VacancyActionAsync(client, hr, path, "publish", approved.Version, cancellation);
    }

    private static Vacancy BuildVacancy(Guid organizationId, string title, DateTimeOffset now, bool published)
    {
        var vacancy = new Vacancy(Guid.NewGuid(), organizationId, title, "Almaty", EmploymentType.FullTime, now);
        if (published)
        {
            vacancy.Submit(now);
            vacancy.Approve(now);
            vacancy.Publish(now);
        }

        return vacancy;
    }

    private static async Task<HttpResponseMessage> SubmitApplicationAsync(HttpClient client, ApplyForVacancyRequest payload, Guid key,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/applications") { Content = JsonContent.Create(payload, options: Json) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return await client.SendAsync(request, cancellationToken);
    }

    private static WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> application, PostgresTestDatabase postgres,
        TestMailbox mailbox, bool enableOutbox = false)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = postgres.ConnectionString,
            ["Auth:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["AuthDelivery:Directory"] = mailbox.Path,
            ["Outbox:Enabled"] = enableOutbox.ToString()
        };
        return application.WithWebHostBuilder(builder => builder.UseEnvironment("Testing")
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(values)));
    }

    private static async Task PrepareAsync(WebApplicationFactory<Program> factory, string password, CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SmartHireDbContext>().Database.MigrateAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(password, cancellationToken);
    }

    private static async Task<AuthResponse> LoginAsync(HttpClient client, string email, string password, CancellationToken cancellationToken,
        Guid? membershipId = null)
    {
        Authorize(client, null);
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, membershipId), cancellationToken);
        return await ReadAsync<AuthResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken));
    }

    private static void Authorize(HttpClient client, AuthResponse? auth) =>
        client.DefaultRequestHeaders.Authorization = auth is null ? null : new AuthenticationHeaderValue("Bearer", auth.AccessToken);

    private static string Password() => $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(20))}";

    private sealed class TestMailbox : IDisposable
    {
        private static readonly EnumerationOptions FilesOnly = new();
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("smarthire-mailbox-");

        public string Path => directory.FullName;

        public AccountDelivery[] Messages() => directory.EnumerateFiles("*.json", FilesOnly)
            .Select(file => JsonSerializer.Deserialize<AccountDelivery>(File.ReadAllText(file.FullName), Json)!).ToArray();

        public void Dispose()
        {
            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }
}
