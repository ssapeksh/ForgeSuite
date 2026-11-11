# Gate 3 · All four modules (Phases 1–4)

> **Question:** do all four modules meet the definition of done? ([Implementation Plan](../ForgeSuite_Implementation_Plan.md), Phase 4)
> **Reviewed:** 2026-11-10, on `main` at `d0e923f` (Phase 4 complete), then closed on `feature/gate-3-closeout`.
> **Verdict:** **passes once CI is green** on the merge of `feature/gate-3-closeout`. Every acceptance criterion is met; the gaps found are closed below.

FlowForge is reviewed formally here for the first time: Gates 0 and 1 weren't written up as reports. StockPilot passed [Gate 2](Gate-2-StockPilot.md) and is re-checked only for what changed since (the external stock endpoint, P4-2).

## 1. What each phase had to deliver

| Module | Plan steps | Delivered in | Status |
|---|---|---|---|
| **FlowForge** (Phase 1) | Lifecycle state machine, approvals, concurrency, history | A, O1, B1, B2, C, D ([ADR-004](../adr/ADR-004-optimistic-concurrency.md), [009](../adr/ADR-009-organization-model.md), [010](../adr/ADR-010-configurable-approval-flows.md), [013](../adr/ADR-013-request-visibility.md)) | ✅ |
| **StockPilot** (Phase 2) | S1–S8 | P2-0 … P2-6b, [Gate 2](Gate-2-StockPilot.md) | ✅ |
| **IncidentHub** (Phase 3) | I1 transition table incl. reopen · I2 SLA policy + deadlines (24/7, UTC, TimeProvider) · I3 assign, status, history · I4 overdue and approaching · I5 escalation service, unique index · I6 tests | P3-1a, P3-1b, P3-2, P3-3 ([ADR-017](../adr/ADR-017-incident-lifecycle-and-sla.md)) | ✅ |
| **DevGate** (Phase 4) | D1 key format · D2 clients, key shown once · D3 revoke, rotate with grace · D4 scopes, `ApiKey` scheme beside JWT · D5 per-client rate limits, 429 · D6 buffered usage, retention · D7 security tests | P4-1 … P4-4 ([ADR-006](../adr/ADR-006-api-key-format-and-storage.md), [ADR-018](../adr/ADR-018-external-api-authentication-and-rate-limits.md)) | ✅ |

The scope's example endpoints all exist, with two deliberate differences:

- **IncidentHub** has one action per transition (`/assign`, `/start`, `/resolve`, `/reopen`, `/close`, `/triage`) instead of a generic `POST /status` (P3-1b decision 1a): each command has its own rules, notes and `If-Match`.
- **DevGate** has no cross-client `GET /api/usage` (decided at this gate, 2a). Per-client reports (`GET /api/clients/{id}/usage`, the Usage tab) and a client's own usage (`GET /external/v1/usage`, scope `usage.read`) cover every acceptance criterion; an all-clients overview is added when an administrator needs one. **Closed in P6-3:** `GET /api/usage` (this month across every client) now backs the admin Dashboard's usage tile (ISSUE-080).

## 2. Acceptance criteria: the evidence

Integration tests run against a real SQL Server: LocalDB on a developer machine, a SQL Server 2022 container in CI.

### FlowForge (scope §4)

| Criterion | Evidence |
|---|---|
| Invalid transitions are rejected even when the UI is bypassed | Domain: `BusinessRequestTests` (16, e.g. `Approve_ADraft_IsAConflict`, `UpdateDraft_AfterSubmit_IsAConflict`, `Approve_ByTheCreator_IsForbidden_EvenIfTheyHoldTheApproverPosition`). HTTP: `RequestLifecycleTests.UpdateDraft_ByTheCreatorWorks_BySomeoneElse404ThenAfterSubmit403_ByTheCreatorAfterSubmit409` |
| Missing ids return 404 | `RequestsEndpointTests.GetById_UnknownId_Returns404`, `RequestLifecycleTests.Submit_AnUnknownRequest_Returns404`, `RequestHistoryTests.History_OfAnUnknownRequest_Is404`; a hidden request looks exactly like a missing one (`RequestVisibilityTests.AHiddenRequest_LooksExactlyLikeOneThatDoesntExist`) |
| Invalid payloads return consistent validation responses | `RequestsEndpointTests.Create_BlankTitle_ReturnsValidationProblem`, `RequestLifecycleTests.Create_WithAnUnknownRequestType_Returns400`, `RequestHistoryTests.Reject_WithoutAComment_Is400_WithACode_AndNothingChanges`, `Title_UpTo200Characters_IsAccepted_201IsNot` |
| Pagination validates page and page size and caps page size | `Paging.IsValid` (page ≥ 1, 1 ≤ pageSize ≤ 100) on both request lists; `RequestsEndpointTests.List_InvalidPaging_ReturnsValidationProblem` (incl. 101) |
| Read-only queries avoid unnecessary tracking | Every read endpoint projects to DTOs with `Select` (EF never tracks projections) or uses `AsNoTracking`; entities are loaded tracked only by commands that change them |
| Unit tests cover the state machine | `FlowForge.UnitTests` (90): `BusinessRequestTests`, `ApprovalRoutingTests`, `ApprovalFlowTests`, `ApprovalFlowRuleTests`, `RequestHistoryTests` |
| Integration tests verify API and database behaviour | `ForgeSuite.IntegrationTests/FlowForge` (56): lifecycle, flow configuration, visibility, history, and concurrency (`ApproveAndRejectAtTheSameMoment_ExactlyOneWins_AndTheStoredStateIsTheWinners`, `TwoAdminsSavingTheSameFlowAtOnce_CreateExactlyOneNewVersion`) |

### StockPilot (scope §5)

All five criteria were proved at [Gate 2](Gate-2-StockPilot.md) §2–§3 and the tests still pass. New since then: `GET /external/v1/stock/balances` (P4-2) reads through the same visibility rules (`ExternalApiTests.StockBalances_ShowWhatIsAvailable_ForActiveProductsInActiveWarehouses_BySkuAndCode`) and validates paging (`pageSize=101` → 400).

### IncidentHub (scope §6)

| Criterion | Evidence |
|---|---|
| SLA calculations use UTC timestamps and documented policies | ADR-017 §2 (24/7, UTC, snapshot at report, category override); `SlaPolicyTests`; `IncidentTests.Report_SetsTheDeadlinesFromThePolicy_ANumber_AndAnETag`, `ThePolicy_IsTheCategorysOverride_ElseThePrioritysDefault`, `ReferenceData_ComesFromTheMigration`, `TheDatabase_RefusesHalfAnSla`; `IncidentLifecycleTests.Triage_RecalculatesTheDeadlines_FromTheReportTime` |
| Repeated background checks don't duplicate escalations | Unique index (IncidentId, TargetType, Stage) + insert-or-skip; `EscalationTests.TheJob_RecordsTheDueStages_UpTheReportingChain_AndNeverTwice`, `TwoJobsAtOnce_LikeTwoApiInstances_RecordEachStageOnce` |
| Status and assignment changes are auditable | Status and assignment history tables written with every command, with actor and time; `IncidentLifecycleTests.TheWholeLifecycle_RecordsEveryStep`, `TwoAgentsGrabbingTheSameIncident_OnlyOneWins`; `Incident` is `IAuditable` |
| Overdue queries and background logic are tested | `EscalationTests.TheQueues_OverdueAndApproaching`, `IncidentTests.Filters_Combine_AndOverdueMeansOpenAndPastADeadline`, `EscalationScheduleTests` |
| Background job: configurable interval, logs failures, safe retries | Interval and batch size from configuration (ADR-016). **Gap found, closed:** nothing proved that a failing run is logged and the next one still happens. New test `PeriodicJobHostTests.AFailingRun_IsLogged_AndTheJobRunsAgainAtTheNextInterval` (red-proved: with the catch narrowed, the job ran once and stopped) |

### DevGate (scope §7)

| Criterion | Evidence |
|---|---|
| A newly issued key is shown only once | `ClientsAndKeysTests.AnIssuedKey_IsShownOnce_AndIsNowhereElse_OnlyItsHmacIsStored` (`Cache-Control: no-store`); web: the key dialog's tests (gone from the DOM, the query cache and the mutation cache) |
| Expired and revoked keys are rejected | `ApiKeyCheckTests` (every accept and refuse case); `ExternalApiTests.EveryRefusedKey_Gets401_WithTheSameAnswer_AndTheApiKeyChallenge` (9 kinds), `ARotatedKey_KeepsWorkingThroughItsGracePeriod_BesideItsReplacement`, `DeactivatingAClient_StopsItsKeysAtOnce_AndReactivatingBringsThemBack` |
| Missing scopes cause access denial | `ExternalApiTests.AMissingScope_Gets403_NamingIt_AndGrantingItOpensTheEndpoint`; `AccessGateTests.EveryControllerEndpoint_HasExactlyOneGate`; `TheSchemesDontCross_ATokenOpensNoExternalEndpoint_AndAKeyNoInternalOne` |
| Rate limits are consistently enforced | `ClientRateLimitsTests` (each algorithm refuses at its limit without queueing; Retry-After pinned); `ExternalApiTests.OverTheLimit_Gets429_WithRetryAfter_OtherClientsCarryOn_AndAPlanChangeAppliesAtOnce`, `ABrandNewKey_SharesItsClientsCounter_SoRotatingDoesntDoubleTheLimit`. Per instance (ADR-018, accepted below) |
| Usage records never contain plaintext credentials | `UsageTests.EachServedCall_IsOneRow_WithTheRouteTemplate_NeverTheUrl` (the template, never the URL or query string); no key column exists in `ApiUsageRecords` |
| Tests cover key lifecycle, scopes and rate limiting | `DevGate.UnitTests` (50) and `ForgeSuite.IntegrationTests/DevGate` (32) |

Security requirements (scope §7): keys come from `RandomNumberGenerator` (256-bit secret); only an HMAC-SHA256 with a pepper is stored, compared with `FixedTimeEquals`; the API won't start outside Development without a pepper; no real keys are committed; a key in the URL is refused with 400 (`AKeyInTheQueryString_IsRefused_With400_EvenAlongsideTheHeader`); no secret reaches the logs (`NoSecret_EverReachesTheLogs`, `NoSecret_ReachesTheLogs_WhenKeysAreUsed_ButTheRefusalReasonDoes`). HTTPS: the API redirects HTTP to HTTPS; HSTS belongs with TLS termination in Phase 7 (below).

## 3. Quality gate checklist (§9), across all modules

| Item | Result | Notes |
|---|---|---|
| Business rules documented and enforced | ✅ | 17 ADRs Accepted (ADR-008 is planned for Phase 5); rules live in the domain (state machines, transition tables) and in guarded SQL, with database constraints behind them |
| Validation returns consistent ProblemDetails | ✅ | Domain errors carry a `code`; validation errors are `ValidationProblemDetails`; key, scope and rate-limit refusals carry `api_key.invalid`, `scope.missing`, `rate_limit.exceeded`. **Gap found, closed:** nothing proved that a refused token (401) or a missing role (403), which have no domain code, also answer as ProblemDetails (they rely on `UseStatusCodePages`). New test `AuthenticationTests.NoToken_AndAMissingRole_StillAnswerWithProblemDetails` (red-proved: without `UseStatusCodePages` the body is empty) |
| Status codes correct | ✅ | 200 / 201 / 400 / 401 / 403 / 404 / 409 / 412 / 422 / 428 / 429 as designed. No 204: commands return 200 with the changed resource so the client gets its new `ETag` (ADR-004) |
| Transactions and concurrency verified on real SQL Server | ✅ | FlowForge: approve vs reject, two flow admins, two-tab edits. StockPilot: Gate 2 §2. IncidentHub: two agents taking one incident, thirty parallel reports get thirty numbers, two escalation jobs. DevGate: two admins revoking one key. Core: re-parenting lock (P2-0) |
| Unit tests cover the invariants | ✅ | Core 53, FlowForge 90, StockPilot 69, IncidentHub 63, DevGate 50 |
| Integration tests cover API and database paths | ✅ | 242 in `ForgeSuite.IntegrationTests`, a throwaway database per run; 17 architecture tests keep the modules apart |
| Authorization enforced on the server | ✅ | One gate per endpoint (`ApplyAccessGates`, tested): the active-user gate (default and fallback policy) or the API-key gate. Roles for capabilities, the hierarchy for approvals, object-level visibility answering 404 (ADR-013, IncidentHub), admins only for DevGate administration |
| Logs structured, no secrets | ✅ | Message templates everywhere (no interpolated log messages); correlation id in every log scope and response; the only key-related value logged is the public key id; DevGate's "no secret" tests capture every log line |
| OpenAPI and README updated | ✅ | Web app document: 401/403 on every protected operation (Gate 2); contract snapshot checked in CI. External document: the `ApiKey` scheme and 400/401/403/429 on each operation (`OpenApiDocumentTests.TheExternalApi_HasItsOwnDocument_AndIsNotInTheWebAppsOne`). **Gap found, closed:** the root `README.md` still said IncidentHub and DevGate were placeholders, and the `backend/README.md` tree listed three modules as placeholders and missed three test projects |
| CI is green | ⏳ | Green on `main` at `d0e923f` (2026-11-10). This gate passes once the run for the close-out merge is green |

**Local run at this review:** backend 584 tests (582 + 2 new), 0 failed; frontend 92 tests plus format, lint, typecheck, `check:api`, build and `npm audit --omit=dev`, all clean.

## 4. Accepted limitations (carried forward)

- **Rate limits are kept per API instance** (N instances → N × the limit; reset on restart), and bad keys and 403s aren't limited (ADR-018). They move to a shared store or the gateway in Phase 7.
- **Monthly quotas are reported, not enforced** (Phase 4 decision 9a); usage is telemetry, buffered, and up to ~2 s can be lost on a crash (P4-3 decision 2a).
- **No HSTS yet:** the API redirects to HTTPS; HSTS is set where TLS terminates (gateway or host) in Phase 7.
- **Escalations are recorded, not notified** (P3-2 decision 6a).
- **Background jobs run in-process, with no leader election**; guarded writes make duplicate runs harmless (ADR-016).
- **Core org entities and FlowForge flows have no audit columns or row versions** (ADR-004 known gap); add them with the org-editing screens.
- **A position that becomes vacant after submit** keeps its requests waiting until an admin fills it (a later "re-route" feature).
- **Small lists are not paged:** reference data, organisation and flow configuration, a single record's history, comments or keys, `/api/users` (U5 decision 2a) and `/api/clients`. Everything that grows with business activity is paged and capped at 100.
- **No request forms in the browser yet:** the Dashboard lists requests; creating and approving them in the web app is Phase 6.
- From Gate 2: instant transfers, expiry up to one job interval late, `5` vs `5.0` idempotency fingerprints.

## 5. Next

Phase 5: cross-module integration (an approved request reserves stock, ADR-008), then Phase 6 (the remaining screens, starting with requests; revisit visibility first) and Phase 7 (delivery: Docker, gateway, BFF, HSTS).
