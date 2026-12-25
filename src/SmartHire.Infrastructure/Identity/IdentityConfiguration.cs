using Microsoft.Extensions.DependencyInjection;
using SmartHire.Application.Analytics;
using SmartHire.Application.Applications;
using SmartHire.Application.Assessments;
using SmartHire.Application.Candidates;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Application.Notifications;
using SmartHire.Application.Offers;
using SmartHire.Application.Onboarding;
using SmartHire.Application.Organizations;
using SmartHire.Application.Vacancies;
using SmartHire.Infrastructure.Analytics;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Assessments;
using SmartHire.Infrastructure.Candidates;
using SmartHire.Infrastructure.Communications;
using SmartHire.Infrastructure.Interviews;
using SmartHire.Infrastructure.Notifications;
using SmartHire.Infrastructure.Offers;
using SmartHire.Infrastructure.Onboardings;
using SmartHire.Infrastructure.Organizations;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Identity;

public static class IdentityConfiguration
{
    public static IServiceCollection AddSmartHireIdentity(this IServiceCollection services)
    {
        services.AddIdentityCore<SmartHireUser>(options =>
        {
            options.User.RequireUniqueEmail = true;
            options.Password.RequiredLength = 12;
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        }).AddEntityFrameworkStores<SmartHireDbContext>();

        services.AddScoped<DemoDataSeeder>();
        services.AddScoped<AuthPersistence>();
        services.AddScoped<AuthSessions>();
        services.AddScoped<IAuthSessions>(provider => provider.GetRequiredService<AuthSessions>());
        services.AddScoped<IAccountWorkflows, AccountWorkflows>();
        services.AddScoped<IAccountQueries, AccountQueries>();
        services.AddScoped<IMyTasks, MyTasks>();
        services.AddScoped<InterviewScheduling>();
        services.AddScoped<IInterviews>(provider => provider.GetRequiredService<InterviewScheduling>());
        services.AddScoped<IInterviewSlots, InterviewSlots>();
        services.AddScoped<IInterviewLifecycle, InterviewLifecycle>();
        services.AddScoped<InterviewPlans>();
        services.AddScoped<IInterviewPlans>(provider => provider.GetRequiredService<InterviewPlans>());
        services.AddScoped<IInterviewEvaluations, InterviewEvaluations>();
        services.AddScoped<IAssessmentTemplates, AssessmentTemplates>();
        services.AddScoped<IAssessments, Assessments.Assessments>();
        services.AddScoped<ICandidateComparison, CandidateComparison>();
        services.AddScoped<IOfferTemplates, OfferTemplates>();
        services.AddScoped<IMessageTemplates, MessageTemplates>();
        services.AddScoped<IApplicationMessages, ApplicationMessages>();
        services.AddScoped<IApplicationComments, ApplicationComments>();
        services.AddScoped<ICommunicationTimeline, CommunicationTimeline>();
        services.AddScoped<IHiringAnalytics, HiringAnalytics>();
        services.AddScoped<IOnboardings, OnboardingQueries>();
        services.AddScoped<IOnboardingChecklist, OnboardingChecklist>();
        services.AddScoped<IOnboardingTemplates, OnboardingTemplates>();
        services.AddSingleton<ApplicationEmailSender>();
        services.AddScoped<ApplicationEmailProcessor>();
        services.AddHostedService<ApplicationEmailWorker>();
        services.AddScoped<IOffers, Offers.Offers>();
        services.AddScoped<INotificationInbox, NotificationInbox>();
        services.AddScoped<IAccountProfile, AccountProfile>();
        services.AddScoped<IAccountConsents, AccountConsents>();
        services.AddScoped<IOrganizationStructure, OrganizationStructure>();
        services.AddScoped<IMembershipManagement, MembershipManagement>();
        services.AddScoped<IOrganizationCatalogs, OrganizationCatalogs>();
        services.AddScoped<IPublicVacancyCatalog, PublicVacancyCatalog>();
        services.AddScoped<IStaffVacancies, StaffVacancies>();
        services.AddScoped<IVacancyPublications, VacancyPublications>();
        services.AddScoped<IVacancyTemplates, VacancyTemplates>();
        services.AddScoped<IPipelineTemplates, PipelineTemplates>();
        services.AddScoped<IVacancyPipelines, VacancyPipelines>();
        services.AddScoped<ICandidateApplications, CandidateApplications>();
        services.AddScoped<IStaffApplications, StaffApplications>();
        services.AddScoped<IApplicationTransfers, ApplicationTransfers>();
        services.AddScoped<IApplicationTransitions, ApplicationTransitions>();
        services.AddScoped<IApplicationDecisions, ApplicationDecisions>();
        services.AddScoped<IStageAssignments, StageAssignments>();
        services.AddScoped<IStaffApplicationIntake, StaffApplicationIntake>();
        services.AddScoped<IRecruitingCandidates, RecruitingCandidates>();
        services.AddScoped<ICandidateClassification, CandidateClassification>();
        services.AddScoped<ICandidateSegments, CandidateSegments>();
        services.AddScoped<ICandidateDuplicates, CandidateDuplicates>();
        services.AddScoped<ICandidateMerge, CandidateMerge>();
        return services;
    }
}
