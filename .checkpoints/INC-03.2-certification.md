# INC-03.2 checkpoint: Jira Cloud certification

- Format version: 1
- Branch: `feature/INC-03-jira`
- Initial commit: `f0985817f1e017f0feee5bb88dfad02b0f3aab9f`
- Initial worktree: clean.
- No credentials, Jira customer data, or secret-bearing output recorded.

## Certification status

**BLOQUEADO_POR_CREDENCIALES** for all real Jira Cloud tests. No `DeveloperControlCenter:Jira:*` Windows Credential Manager target was found. No Jira request was made and no simulated result is presented as real certification.

`docs/verification/inc-03.2-jira-certification.md` records inspection evidence, local validation results, each real test's blocked/pass state, and the safe operator procedure.

## Local validation

- `dotnet build DeveloperControlCenter.sln --no-restore -m:1`: passed, no warnings or errors.
- `dotnet test DeveloperControlCenter.sln --no-restore -m:1`: 28 unit + 32 integration passed.
- `npm run build` and `npm run lint`: passed.
- React Doctor full scope: 100/100, zero findings.
- EF Core pending model changes: none; known tools/runtime version warning remains.
- `git diff --check`: passed after checkpoint write.

## Inspection

- Remote routes: GET `/myself`, GET `/issue/{issueIdOrKey}`, GET `/project/search`, POST `/search/jql` only.
- Issue pagination uses `nextPageToken`; project pagination uses `startAt`.
- Windows Credential Manager is the token adapter; Jira tables/migration have no token column.
- Local SQLite data files were not found in this repository.
- No code, dependencies, schema or retry policy changed during certification.

## Next operator action

Configure an authorized read-only Jira connection through the Jira UI; then follow `docs/verification/inc-03.2-jira-certification.md`. Never send the token to Codex or store it in code/files/logs. Do not claim certification until live `/myself`, authorized issue read, project/search pagination, sync, associations, offline/recovery and restart checks are recorded.

Do not merge this feature branch, alter `main`/`develop`, add remotes, push, or implement Jira writes.
