# Трассировка требований

Ожидаемые сценарии приведены по [общему контракту](SHARED_CONTRACT.md). Результаты и доказательства появляются после проверки соответствующего требования целиком.

| Требование | Задачи, включая общую приёмку BE-030 | План проверки | Файлы и коммиты | Статус |
|---|---|---|---|---|
| FR01 | BE-001, BE-005, BE-006, BE-012 | E2E01 | `821393b`, `AuthSessionTests` | IN_PROGRESS |
| FR02 | BE-007, BE-008 | E2E01 | `PublicVacanciesController`, `StaffVacanciesController`, `VacancyPublicationsController`, `VacancyTemplatesController`, `PublicVacancyTests`, `AccountWorkflowTests` | IN_PROGRESS |
| FR03 | BE-007, BE-009, BE-010, BE-017 | E2E01, E2E02, E2E05 | `AccountProfile`, `CandidateApplicationsController`, `StaffApplicationIntake`, `RecruitingCandidatesController`, `CandidateSegmentsController`, `CandidateDuplicates`, `CandidateMerge`, `ApplicationTransfers`, `AccountWorkflowTests` | IN_PROGRESS |
| FR04 | BE-009, BE-011 | E2E01, E2E03, E2E06 | `CandidateApplicationsController`, `PipelineTemplatesController`, `VacancyPipelinesController`, `ApplicationTransitions`, `StageAssignments`, `AccountWorkflowTests.PipelineTemplatesKeepAnOrderedGraphAndIndependentTenantRevisions`, `AccountWorkflowTests.VacancyPipelineKeepsTheEntryStageAcrossReassignmentAndReplays`, `AccountWorkflowTests.ApplicationTransitionUsesThePinnedGraphAndKeepsStaffReasonsPrivate`, `AccountWorkflowTests.StageAssigneeFollowsMembershipScopeAndClearsOnStageChange` | IN_PROGRESS |
| FR05 | BE-013, BE-014 | E2E01, E2E03 | `InterviewsController`, `InterviewScheduling`, `InterviewSlots`, `InterviewLifecycle`, `InterviewPlans`, `InterviewReminderProcessor`, `InterviewEvaluations`, `AccountWorkflowTests.InterviewPlanPreservesRevisionsAndExposesOnlyOwnCriteria`, `AccountWorkflowTests.InterviewEvaluationsStayPrivateUntilARecordedRoundDecision` | IN_PROGRESS |
| FR06 | BE-014, BE-015 | E2E01, E2E02 | `InterviewEvaluations`, `AssessmentTemplatesController`, `AssessmentsController`, `CandidateComparison`, `AccountWorkflowTests.AssessmentTemplatesPreserveRevisionsAndStayWithinTheActiveOrganization`, `AccountWorkflowTests.AssessmentAssignmentsPinRevisionsAndKeepStaffFieldsPrivate`, `AccountWorkflowTests.AssessmentResponsesUsePinnedQuestionsAndKeepReviewsInternal` | IN_PROGRESS |
| FR07 | BE-018 | E2E01, E2E06 | — | TODO |
| FR08 | BE-016 | E2E01, E2E03 | `OfferTemplatesController`, `OffersController`, `AccountWorkflowTests.OfferApprovalLocksTheSubmittedRevisionAndRequiresIndependentDecisions`, `AccountWorkflowTests.OfferResponsesAreIdempotentAndOnlyAcceptanceCreatesOnboarding`, `AccountWorkflowTests.RevisingSentOffersHidesNewTermsUntilResentAndWithdrawalStopsResponses` | IN_PROGRESS |
| FR09 | BE-016, BE-017, BE-019 | E2E01, E2E05 | `OfferResponseConfiguration`, `AccountWorkflowTests.OfferResponsesAreIdempotentAndOnlyAcceptanceCreatesOnboarding`, `AccountWorkflowTests.CandidateResumesStayInQuarantineAndMetadataIsVisibleOnlyToTheirOwner` | IN_PROGRESS |
| FR10 | BE-019, BE-020 | E2E06 | — | TODO |
| FR11 | BE-012, BE-013, BE-021, BE-025 | E2E01, E2E06 | `ApplicationOutboxProcessor`, `InterviewReminderProcessor`, `NotificationsController`, `AccountWorkflowTests.ApplicationOutboxPersistsAcrossRestartAndRetriesWithoutDuplicates`, `AccountWorkflowTests.InterviewRemindersFollowTheCurrentBookingAndReachOnlyItsParticipants` | IN_PROGRESS |
| FR12 | BE-003, BE-005, BE-006, BE-017, BE-022, BE-026, BE-029 | E2E02, E2E04, E2E05, E2E06 | `AuthSessionTests`, `PostgresMigrationTests` | IN_PROGRESS |
| FR13 | BE-001, BE-002, BE-003, BE-012, BE-023, BE-024, BE-025, BE-027, BE-028, BE-029 | E2E01, E2E06 | `3f1ebe0`, `d087baf`, `b248745`, `ApplicationOutboxWorker` | IN_PROGRESS |
| FR14 | BE-007, BE-012 | E2E01 | `MyTasksController`, `AccountWorkflowTests.MyTasksReevaluateAllRolesWithoutWideningObjectAccess` | IN_PROGRESS |
| FR15 | BE-004, BE-006, BE-011, BE-020, BE-022, BE-023, BE-024, BE-028 | E2E02, E2E06 | `821393b`, `DemoSeedTests`, `ApplicationDecisions`, `ApplicationTransitions.BulkTransitionAsync`, `AccountWorkflowTests.AssignedManagerShortlistsAndRejectsWithoutExposingReasonsToCandidates`, `AccountWorkflowTests.BulkTransitionKeepsPerItemResultsAndCommitsOnlyOnce` | IN_PROGRESS |
| FR16 | BE-010, BE-020 | E2E06 | `CandidateClassification`, `CandidateReserveEntry`, `AccountWorkflowTests` | IN_PROGRESS |
