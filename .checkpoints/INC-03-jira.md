# INC-03 checkpoint: Jira Cloud read-only

- Format version: 1
- Branch: `feature/INC-03-jira`
- Base: `b32cef5` (`develop`, local merge of INC-02)
- Scope: Jira Cloud read-only integration. No Jira credentials or real customer data are stored here.

## Implemented

- Added Jira domain models, EF Core persistence and migration `20261118161742_JiraIntegration`.
- Added Application contracts/orchestration, local Windows Credential Manager adapter, Jira REST v3 client, API routes and local sync scheduler.
- Added React Jira connection, task search/detail, filtering and local associations.
- Added simulated HTTP contract tests and an SQLite-backed API/persistence test.
- Added ADR 0004 and Jira integration architecture/use documentation.

## Validation status

- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: passed; NuGet vulnerability metadata warning `NU1900` due inaccessible nuget.org.
- Jira HTTP simulated tests: 5 passed.
- `dotnet test DeveloperControlCenter.sln --no-restore -m:1`: 28 unit + 32 integration tests passed.
- Jira HTTP contract tests cover auth modes, `/myself`, enhanced JQL `nextPageToken`, project `startAt`, no legacy endpoint, redirects, 429 retry, unsafe persisted host, and offline error sanitization.
- Jira API/SQLite integration test covers migration/restart, token absent from SQLite schema/API response, pagination, idempotent cache, project/repository associations and removals, and offline recovery.
- `npm run build` and `npm run lint`: passed.
- React Doctor: score 73/100; six findings were in `src/App.tsx` and INC-02 `WorkSessionsPage.tsx`, outside Jira feature changes.
- `dotnet ef migrations has-pending-model-changes`: no pending changes.
- `git diff --check`: passed.
- Real Jira authorized read: pending; no credential configured or included in repository.

## Security and continuation

- API tokens belong only in Windows Credential Manager via the UI.
- Never paste tokens in chat, write them to SQLite, or include them in logs/checkpoints.
- Remote calls remain read-only; review `/api/jira` locally and confirm only `search/jql` POST is sent remotely.
- After validation, commit INC-03 locally on this feature branch. Do not merge into develop until requested; do not modify main or add remotes.
- No work on INC-04.
