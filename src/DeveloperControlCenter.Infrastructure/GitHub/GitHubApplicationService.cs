using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Infrastructure.GitHub;

public sealed class GitHubApplicationService(ControlCenterDbContext database, IGitHubPrivateKeyStore keyStore,
    IGitHubRemoteClientFactory remoteFactory, TimeProvider timeProvider) : IGitHubApplicationService
{
    private static readonly Regex JiraKeyPattern = new(@"(?<![A-Z0-9])([A-Z][A-Z0-9]+-\d{1,10})(?![A-Z0-9])", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static readonly Regex SecretPattern = new(@"\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,})\b|\b(?:access[_-]?token|password|secret)\s*[:=]\s*[^\s,;]+|-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));

    public async Task<IReadOnlyList<GitHubInstallationView>> GetInstallationsAsync(CancellationToken cancellationToken)
    {
        var installations = await database.GitHubInstallations.AsNoTracking().Include(x => x.Repositories).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        return installations.Select(View).ToArray();
    }

    public async Task<GitHubInstallationView> SaveInstallationAsync(GitHubInstallationInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 160) throw new ArgumentException("El nombre debe contener entre 1 y 160 caracteres.");
        if (input.AppId <= 0 || input.InstallationId <= 0) throw new ArgumentException("App ID e Installation ID deben ser positivos.");
        if (input.PrivateKeyPem is null || input.PrivateKeyPem.Length is < 100 or > 16_384 || !input.PrivateKeyPem.Contains("PRIVATE KEY", StringComparison.Ordinal)) throw new ArgumentException("La clave privada PEM no es válida.");
        using (var rsa = RSA.Create()) { try { rsa.ImportFromPem(input.PrivateKeyPem); } catch (Exception ex) when (ex is ArgumentException or CryptographicException) { throw new ArgumentException("La clave privada PEM no es válida."); } }
        var installation = await database.GitHubInstallations.SingleOrDefaultAsync(x => x.AppId == input.AppId && x.InstallationId == input.InstallationId, cancellationToken);
        var isNew = installation is null;
        installation ??= new GitHubInstallation { Name = input.Name.Trim(), AppId = input.AppId, InstallationId = input.InstallationId };
        installation.Name = input.Name.Trim(); installation.State = GitHubConnectionState.NotTested; installation.LastError = null;
        if (isNew) database.GitHubInstallations.Add(installation);
        var previousKey = isNew ? null : await keyStore.ReadAsync(installation.Id, cancellationToken);
        await keyStore.StoreAsync(installation.Id, input.PrivateKeyPem, cancellationToken);
        remoteFactory.Invalidate(input.AppId, input.InstallationId);
        try { await database.SaveChangesAsync(cancellationToken); }
        catch
        {
            if (previousKey is null) await keyStore.DeleteAsync(installation.Id, CancellationToken.None);
            else await keyStore.StoreAsync(installation.Id, previousKey, CancellationToken.None);
            throw;
        }
        return View(installation);
    }

    public async Task DeleteInstallationAsync(Guid id, CancellationToken cancellationToken)
    {
        var installation = await database.GitHubInstallations.FindAsync([id], cancellationToken) ?? throw new KeyNotFoundException();
        database.GitHubInstallations.Remove(installation);
        await database.SaveChangesAsync(cancellationToken);
        await keyStore.DeleteAsync(id, cancellationToken);
        remoteFactory.Invalidate(installation.AppId, installation.InstallationId);
    }

    public async Task<GitHubInstallationView> TestInstallationAsync(Guid id, CancellationToken cancellationToken)
    {
        var installation = await GetInstallationAsync(id, cancellationToken);
        try
        {
            var repos = await (await ClientAsync(installation, cancellationToken)).GetInstallationRepositoriesAsync(cancellationToken);
            installation.AccountLogin = repos.FirstOrDefault()?.Owner;
            installation.State = GitHubConnectionState.Connected; installation.LastError = null; installation.LastTestedAtUtc = timeProvider.GetUtcNow();
            await UpsertRepositoriesAsync(installation, repos, cancellationToken); await database.SaveChangesAsync(cancellationToken);
        }
        catch (GitHubRemoteException ex) { installation.State = ex.State; installation.LastError = ex.PublicMessage; installation.LastTestedAtUtc = timeProvider.GetUtcNow(); installation.RateLimitResetAtUtc = ex.ResetAtUtc; await database.SaveChangesAsync(cancellationToken); throw; }
        return View(installation);
    }

    public async Task<GitHubSyncResult> SynchronizeAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await SynchronizeCoreAsync(id, GitHubSyncRunMode.Full, null, cancellationToken);
        return new(result.InstallationId, result.RepositoriesRequested, result.ItemsProcessed, result.CompletedAtUtc, result.HasStaleRepositories, result.Message);
    }

    public Task<GitHubRecoveryResult> RetryRepositoryAsync(Guid installationId, long githubRepositoryId, CancellationToken cancellationToken) =>
        RetryRepositoriesAsync(installationId, [githubRepositoryId], cancellationToken);

    public async Task<GitHubRecoveryResult> RetryRepositoriesAsync(Guid installationId, IReadOnlyList<long> githubRepositoryIds, CancellationToken cancellationToken)
    {
        if (githubRepositoryIds is null || githubRepositoryIds.Count is 0 or > 300 || githubRepositoryIds.Any(id => id <= 0))
            throw new ArgumentException("Selecciona entre 1 y 300 identificadores de repositorio válidos.");
        var ids = githubRepositoryIds.Distinct().Order().ToArray();
        var installation = await GetInstallationAsync(installationId, cancellationToken);
        var ownedCount = await database.GitHubRepositories.CountAsync(repository => repository.InstallationId == installationId && ids.Contains(repository.GitHubId), cancellationToken);
        if (ownedCount != ids.Length) throw new KeyNotFoundException();
        return await SynchronizeCoreAsync(installation, GitHubSyncRunMode.SelectedRepositories, ids, cancellationToken);
    }

    public async Task<GitHubRecoveryResult> RetryStaleRepositoriesAsync(Guid installationId, CancellationToken cancellationToken)
    {
        var installation = await GetInstallationAsync(installationId, cancellationToken);
        var staleQuery = database.GitHubRepositories.AsNoTracking()
            .Where(repository => repository.InstallationId == installationId && (repository.LastError != null || repository.Items.Any(item => item.IsStale)))
            .OrderBy(repository => repository.GitHubId);
        if (await staleQuery.CountAsync(cancellationToken) > 300) throw new ArgumentException("Hay más de 300 repositorios stale; usa una selección explícita de hasta 300.");
        var ids = await staleQuery.Select(repository => repository.GitHubId).ToArrayAsync(cancellationToken);
        return await SynchronizeCoreAsync(installation, GitHubSyncRunMode.StaleRepositories, ids, cancellationToken);
    }

    public async Task<GitHubSyncStatusView?> GetSyncStatusAsync(Guid installationId, CancellationToken cancellationToken)
    {
        var installation = await database.GitHubInstallations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == installationId, cancellationToken);
        if (installation is null) return null;
        var runs = database.GitHubSyncRuns.AsNoTracking().Where(run => run.InstallationId == installationId);
        var lastGlobal = await runs.Where(run => run.Mode == GitHubSyncRunMode.Full).OrderByDescending(run => run.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
        var lastRecovery = await runs.Where(run => run.Mode != GitHubSyncRunMode.Full && run.State != GitHubSyncRunState.Running).OrderByDescending(run => run.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
        var isRunning = await runs.AnyAsync(run => run.State == GitHubSyncRunState.Running, cancellationToken);
        var staleCount = await database.GitHubRepositories.CountAsync(repository => repository.InstallationId == installationId && (repository.LastError != null || repository.Items.Any(item => item.IsStale)), cancellationToken);
        return new GitHubSyncStatusView(installationId, installation.State.ToString(), installation.LastTestedAtUtc, lastGlobal?.State.ToString(), lastGlobal?.StartedAtUtc, installation.LastSuccessfulSyncAtUtc, lastRecovery?.State.ToString(), lastRecovery?.CompletedAtUtc, staleCount, isRunning, installation.RateLimitResetAtUtc);
    }

    private async Task<GitHubRecoveryResult> SynchronizeCoreAsync(Guid installationId, GitHubSyncRunMode mode, IReadOnlyList<long>? targetIds, CancellationToken cancellationToken) =>
        await SynchronizeCoreAsync(await GetInstallationAsync(installationId, cancellationToken), mode, targetIds, cancellationToken);

    private async Task<GitHubRecoveryResult> SynchronizeCoreAsync(GitHubInstallation installation, GitHubSyncRunMode mode, IReadOnlyList<long>? targetIds, CancellationToken cancellationToken)
    {
        var id = installation.Id;
        if (await database.GitHubSyncRuns.AnyAsync(run => run.InstallationId == id && run.State == GitHubSyncRunState.Running, cancellationToken)) throw new GitHubSyncConflictException();
        if (targetIds is { Count: > 0 } && installation.RateLimitResetAtUtc is { } resetAt && resetAt > timeProvider.GetUtcNow()) throw new GitHubRateLimitActiveException(resetAt);

        var startedAt = timeProvider.GetUtcNow(); var timer = Stopwatch.StartNew();
        var run = new GitHubSyncRun { InstallationId = id, CorrelationId = Guid.NewGuid().ToString("N"), Mode = mode, TargetRepositoryIdsJson = targetIds is null ? null : System.Text.Json.JsonSerializer.Serialize(targetIds), StartedAtUtc = startedAt };
        database.GitHubSyncRuns.Add(run);
        try { await database.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException)
        {
            database.ChangeTracker.Clear();
            if (await database.GitHubSyncRuns.AnyAsync(existing => existing.InstallationId == id && existing.State == GitHubSyncRunState.Running, cancellationToken)) throw new GitHubSyncConflictException();
            throw;
        }

        var attempts = new Dictionary<(long? RepositoryId, string Operation), OperationAccumulator>();
        void Record(GitHubHttpAttempt attempt)
        {
            var key = (attempt.GitHubRepositoryId, attempt.Operation);
            if (!attempts.TryGetValue(key, out var value)) attempts[key] = value = new OperationAccumulator(attempt.Operation, attempt.GitHubRepositoryId, attempt.HttpMethod);
            value.Add(attempt); run.HttpRequestCount++;
        }
        void Flush(long? repositoryId)
        {
            foreach (var pair in attempts.Where(x => x.Key.RepositoryId == repositoryId).ToArray()) { database.GitHubSyncOperationResults.Add(pair.Value.ToEntity(run.Id)); attempts.Remove(pair.Key); }
        }
        void FlushAll() { Flush(null); foreach (var repoId in attempts.Keys.Select(x => x.RepositoryId).Distinct().ToArray()) Flush(repoId); }
        void AddFailure(long? repoId, string operation, GitHubSyncErrorCategory category, string message) =>
            attempts[(repoId, operation)] = OperationAccumulator.Failure(operation, repoId, "LOCAL", category, message, null);

        var targetSet = targetIds?.ToHashSet();
        var itemCount = 0;
        if (mode != GitHubSyncRunMode.Full && targetIds is { Count: 0 })
        {
            run.State = GitHubSyncRunState.Succeeded; run.SafeMessage = "No hay repositorios stale que recuperar.";
            CompleteRun(run, timer); await database.SaveChangesAsync(cancellationToken);
            return new GitHubRecoveryResult(id, run.Id, run.State.ToString(), 0, 0, 0, 0, false, timeProvider.GetUtcNow(), run.SafeMessage);
        }
        try
        {
            IGitHubRemoteClient client;
            IReadOnlyList<RemoteGitHubRepository> allRemoteRepositories;
            try
            {
                client = await ClientAsync(installation, cancellationToken, Record, run.CorrelationId);
                allRemoteRepositories = await client.GetInstallationRepositoriesAsync(cancellationToken);
            }
            catch (GitHubRemoteException ex)
            {
                installation.State = ex.State; installation.LastError = ex.PublicMessage; installation.RateLimitResetAtUtc = ex.ResetAtUtc; installation.LastTestedAtUtc = timeProvider.GetUtcNow();
                var affectedIds = mode == GitHubSyncRunMode.Full ? null : targetIds;
                var repos = database.GitHubRepositories.Where(repository => repository.InstallationId == id);
                if (affectedIds is not null) repos = repos.Where(repository => affectedIds.Contains(repository.GitHubId));
                await repos.ExecuteUpdateAsync(update => update.SetProperty(repository => repository.LastError, ex.PublicMessage).SetProperty(repository => repository.LastErrorAtUtc, timeProvider.GetUtcNow()), cancellationToken);
                var cachedItems = database.GitHubItems.Where(item => item.GitHubRepository!.InstallationId == id);
                if (affectedIds is not null) cachedItems = cachedItems.Where(item => affectedIds.Contains(item.GitHubRepositoryId));
                await cachedItems.ExecuteUpdateAsync(update => update.SetProperty(item => item.IsStale, true), cancellationToken);
                if (attempts.Count == 0) AddFailure(null, ex.Operation ?? "LoadCredential", ex.Category, ex.PublicMessage); else EnsureFailure(attempts, null, ex);
                run.RepositoriesDiscovered = targetIds?.Count ?? installation.Repositories.Count;
                run.RepositoriesFailed = run.RepositoriesDiscovered;
                run.State = GitHubSyncRunState.Failed; run.SafeMessage = SanitizeDiagnostic(ex.PublicMessage); FlushAll(); CompleteRun(run, timer);
                await database.SaveChangesAsync(cancellationToken); throw;
            }

            installation.State = GitHubConnectionState.Connected; installation.LastError = null; installation.LastTestedAtUtc = timeProvider.GetUtcNow(); installation.RateLimitResetAtUtc = null;
            installation.AccountLogin = allRemoteRepositories.FirstOrDefault()?.Owner;
            IReadOnlyList<RemoteGitHubRepository> remoteRepositories;
            if (mode == GitHubSyncRunMode.Full)
            {
                remoteRepositories = allRemoteRepositories;
                run.RepositoriesDiscovered = remoteRepositories.Count;
                await UpsertRepositoriesAsync(installation, remoteRepositories, cancellationToken);
            }
            else
            {
                var selectedRemote = allRemoteRepositories.Where(repository => targetSet!.Contains(repository.Id)).ToArray();
                remoteRepositories = selectedRemote;
                run.RepositoriesDiscovered = targetIds!.Count;
                await UpsertRepositoriesAsync(installation, selectedRemote, cancellationToken);
                var foundIds = selectedRemote.Select(repository => repository.Id).ToHashSet();
                foreach (var missingId in targetIds!.Where(repositoryId => !foundIds.Contains(repositoryId)))
                {
                    run.RepositoriesFailed++;
                    var message = "El repositorio no está disponible en la lista autorizada de esta instalación.";
                    var cached = await database.GitHubRepositories.SingleAsync(repository => repository.InstallationId == id && repository.GitHubId == missingId, cancellationToken);
                    cached.LastError = message; cached.LastErrorAtUtc = timeProvider.GetUtcNow();
                    await database.GitHubItems.Where(item => item.GitHubRepositoryId == missingId).ExecuteUpdateAsync(update => update.SetProperty(item => item.IsStale, true), cancellationToken);
                    AddFailure(missingId, "ValidateInstallationAccess", GitHubSyncErrorCategory.NotFoundOrInaccessible, message);
                    Flush(missingId);
                }
            }
            await database.SaveChangesAsync(cancellationToken);

            foreach (var remote in remoteRepositories)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var cachedRepository = await database.GitHubRepositories.Include(x => x.LocalLinks).SingleAsync(x => x.GitHubId == remote.Id && x.InstallationId == id, cancellationToken);
                try
                {
                    var items = await client.GetRepositoryItemsAsync(remote.Owner, remote.Name, cancellationToken, remote.Id);
                    var now = timeProvider.GetUtcNow();
                    foreach (var item in items)
                    {
                        var cached = await database.GitHubItems.SingleOrDefaultAsync(x => x.GitHubRepositoryId == remote.Id && x.Kind == item.Kind && x.ExternalKey == item.Key, cancellationToken);
                        if (cached is null) { cached = new GitHubItem { GitHubRepositoryId = remote.Id, Kind = item.Kind, ExternalKey = item.Key }; database.GitHubItems.Add(cached); }
                        cached.Title = SafeText(item.Title, 1000); cached.State = Limit(item.State, 100); cached.Sha = Limit(item.Sha, 128); cached.Branch = SafeText(item.Branch, 512); cached.Url = Limit(item.Url, 2048); cached.RemoteUpdatedAtUtc = item.UpdatedAtUtc; cached.SyncedAtUtc = now; cached.IsStale = false; itemCount++;
                    }
                    cachedRepository.SyncedAtUtc = now; cachedRepository.LastSuccessfulSyncAtUtc = now; cachedRepository.LastError = null; cachedRepository.LastErrorAtUtc = null;
                    await DiscoverJiraSuggestionsAsync(cachedRepository.GitHubId, items, cancellationToken);
                    run.RepositoriesSucceeded++;
                }
                catch (GitHubRemoteException ex)
                {
                    run.RepositoriesFailed++; cachedRepository.LastError = ex.PublicMessage; cachedRepository.LastErrorAtUtc = timeProvider.GetUtcNow();
                    await database.GitHubItems.Where(x => x.GitHubRepositoryId == remote.Id).ExecuteUpdateAsync(update => update.SetProperty(x => x.IsStale, true), cancellationToken);
                    installation.RateLimitResetAtUtc = ex.ResetAtUtc ?? installation.RateLimitResetAtUtc;
                    if (ex.State is GitHubConnectionState.InvalidCredentials or GitHubConnectionState.InsufficientPermissions)
                    {
                        installation.State = ex.State;
                        installation.LastError = ex.PublicMessage;
                    }
                    EnsureFailure(attempts, remote.Id, ex);
                }
                Flush(remote.Id); run.ItemsProcessed = itemCount; await database.SaveChangesAsync(cancellationToken);
            }

            var hasFailures = run.RepositoriesFailed > 0;
            run.State = !hasFailures
                ? GitHubSyncRunState.Succeeded
                : run.RepositoriesSucceeded > 0 || mode == GitHubSyncRunMode.Full
                    ? GitHubSyncRunState.PartialSuccess
                    : GitHubSyncRunState.Failed;
            if (hasFailures) run.SafeMessage = "Algunos repositorios conservaron su caché anterior; consulta los diagnósticos de la ejecución.";
            else run.SafeMessage = mode == GitHubSyncRunMode.Full ? null : "Los repositorios seleccionados se recuperaron correctamente.";
            var completedAt = timeProvider.GetUtcNow();
            if (mode == GitHubSyncRunMode.Full)
            {
                installation.LastFullSyncAtUtc = completedAt;
                if (!hasFailures) installation.LastSuccessfulSyncAtUtc = completedAt;
            }
            FlushAll(); CompleteRun(run, timer); await database.SaveChangesAsync(cancellationToken);
            return new GitHubRecoveryResult(id, run.Id, run.State.ToString(), run.RepositoriesDiscovered, run.RepositoriesSucceeded, run.RepositoriesFailed, itemCount, hasFailures, completedAt, run.SafeMessage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            FlushAll(); run.State = GitHubSyncRunState.Cancelled; run.SafeMessage = "La sincronización fue cancelada."; CompleteRun(run, timer);
            await database.SaveChangesAsync(CancellationToken.None); throw;
        }
        catch (DbUpdateException)
        {
            var safeMessage = "Ocurrió un error al persistir el diagnóstico o la caché local.";
            database.ChangeTracker.Clear();
            try
            {
                var persistedRun = await database.GitHubSyncRuns.SingleOrDefaultAsync(x => x.Id == run.Id, CancellationToken.None);
                if (persistedRun is not null)
                {
                    persistedRun.State = GitHubSyncRunState.Failed; persistedRun.SafeMessage = safeMessage;
                    persistedRun.CompletedAtUtc = timeProvider.GetUtcNow(); persistedRun.DurationMilliseconds = (long)timer.Elapsed.TotalMilliseconds;
                    database.GitHubSyncOperationResults.Add(OperationAccumulator.Failure("Persistence", null, "LOCAL", GitHubSyncErrorCategory.PersistenceError, safeMessage, null).ToEntity(run.Id));
                    await database.SaveChangesAsync(CancellationToken.None);
                }
            }
            catch (DbUpdateException) { /* The local store is unavailable; the failed run remains diagnosable as incomplete. */ }
            throw;
        }
    }

    public async Task<IReadOnlyList<GitHubSyncRunView>> GetSyncRunsAsync(Guid installationId, int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 100);
        var rows = await database.GitHubSyncRuns.AsNoTracking().Where(x => x.InstallationId == installationId).OrderByDescending(x => x.StartedAtUtc).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return rows.Select(RunView).ToArray();
    }

    public async Task<GitHubSyncRunView?> GetSyncRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await database.GitHubSyncRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == runId, cancellationToken);
        return run is null ? null : RunView(run);
    }

    public async Task<GitHubSyncOperationPage?> GetSyncRunOperationsAsync(Guid runId, int page, int pageSize, string? category, CancellationToken cancellationToken)
    {
        if (!await database.GitHubSyncRuns.AnyAsync(x => x.Id == runId, cancellationToken)) return null;
        page = Math.Max(page, 1); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = database.GitHubSyncOperationResults.AsNoTracking().Where(x => x.RunId == runId);
        if (Enum.TryParse<GitHubSyncErrorCategory>(category, true, out var parsed)) query = query.Where(x => x.ErrorCategory == parsed);
        else if (!string.IsNullOrWhiteSpace(category)) query = query.Where(x => false);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(x => x.ErrorCategory != null).ThenBy(x => x.GitHubRepositoryId).ThenBy(x => x.Operation).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var repoIds = rows.Where(x => x.GitHubRepositoryId != null).Select(x => x.GitHubRepositoryId!.Value).Distinct().ToArray();
        var names = await database.GitHubRepositories.AsNoTracking().Where(x => repoIds.Contains(x.GitHubId)).ToDictionaryAsync(x => x.GitHubId, x => x.FullName, cancellationToken);
        return new GitHubSyncOperationPage(rows.Select(row => OperationView(row, row.GitHubRepositoryId is { } repo && names.TryGetValue(repo, out var name) ? name : null)).ToArray(), page, pageSize, total);
    }

    public async Task<GitHubSyncDiagnosticsSummary?> GetSyncDiagnosticsSummaryAsync(Guid installationId, CancellationToken cancellationToken)
    {
        if (!await database.GitHubInstallations.AnyAsync(x => x.Id == installationId, cancellationToken)) return null;
        var runs = database.GitHubSyncRuns.AsNoTracking().Where(x => x.InstallationId == installationId);
        var runCount = await runs.CountAsync(cancellationToken);
        var partialCount = await runs.CountAsync(x => x.State == GitHubSyncRunState.PartialSuccess, cancellationToken);
        var failedCount = await runs.CountAsync(x => x.State == GitHubSyncRunState.Failed, cancellationToken);
        var repositoryFailures = await runs.SumAsync(x => (int?)x.RepositoriesFailed, cancellationToken) ?? 0;
        var httpRequests = await runs.SumAsync(x => (int?)x.HttpRequestCount, cancellationToken) ?? 0;
        var errors = await database.GitHubSyncOperationResults.AsNoTracking().Where(x => x.ErrorCategory != null && x.Result == "Failed" && x.Run!.InstallationId == installationId)
            .GroupBy(x => x.ErrorCategory!.Value).Select(group => new { Category = group.Key, Count = group.Count() }).ToListAsync(cancellationToken);
        return new(installationId, runCount, partialCount, failedCount, repositoryFailures, httpRequests, errors.ToDictionary(x => x.Category.ToString(), x => x.Count));
    }

    public async Task<IReadOnlyList<GitHubRepositoryView>> GetRepositoriesAsync(GitHubRepositoryFilter filter, CancellationToken cancellationToken)
    {
        var query = database.GitHubRepositories.AsNoTracking().AsSplitQuery().Include(x => x.LocalLinks).Include(x => x.Items).AsQueryable();
        if (filter.InstallationId is { } installationId) query = query.Where(repository => repository.InstallationId == installationId);
        if (!filter.IncludeStale) query = query.Where(x => x.LastError == null && !x.Items.Any(item => item.IsStale));
        if (filter.LocalRepositoryId is { } localId) query = query.Where(x => x.LocalLinks.Any(link => link.RepositoryId == localId));
        if (!string.IsNullOrWhiteSpace(filter.Search)) query = query.Where(x => x.FullName.Contains(filter.Search) || x.Items.Any(item => (item.Title != null && item.Title.Contains(filter.Search)) || item.ExternalKey.Contains(filter.Search)));
        var repositories = await query.OrderBy(x => x.FullName).ToListAsync(cancellationToken);
        return repositories.Select(repository => new GitHubRepositoryView(repository.GitHubId, repository.OwnerLogin, repository.Name, repository.FullName, repository.IsPrivate, repository.DefaultBranch, repository.SyncedAtUtc, repository.LastSuccessfulSyncAtUtc, repository.LastError is not null || repository.Items.Any(x => x.IsStale), repository.LocalLinks.Select(x => x.RepositoryId).ToArray(), repository.Items.Where(x => filter.Kind is null || x.Kind == filter.Kind).OrderByDescending(x => x.RemoteUpdatedAtUtc).Select(x => new GitHubItemView(x.Kind, x.ExternalKey, x.Title, x.State, x.Sha, x.Branch, x.Url, x.RemoteUpdatedAtUtc, x.IsStale)).ToArray())).ToArray();
    }

    public async Task LinkRepositoryAsync(Guid localRepositoryId, long gitHubRepositoryId, bool remove, CancellationToken cancellationToken)
    {
        if (!await database.Repositories.AnyAsync(x => x.Id == localRepositoryId, cancellationToken)) throw new KeyNotFoundException("No existe el repositorio local.");
        if (!await database.GitHubRepositories.AnyAsync(x => x.GitHubId == gitHubRepositoryId, cancellationToken)) throw new KeyNotFoundException("No existe el repositorio GitHub en la caché.");
        var link = await database.RepositoryGitHubLinks.FindAsync([localRepositoryId, gitHubRepositoryId], cancellationToken);
        if (remove) { if (link is not null) database.RepositoryGitHubLinks.Remove(link); }
        else if (link is null) database.RepositoryGitHubLinks.Add(new RepositoryGitHubLink { RepositoryId = localRepositoryId, GitHubRepositoryId = gitHubRepositoryId, IsManuallyConfirmed = true, LinkedAtUtc = timeProvider.GetUtcNow() });
        else { link.IsManuallyConfirmed = true; link.LinkedAtUtc = timeProvider.GetUtcNow(); }
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<GitHubJiraAssociation>> GetJiraAssociationsAsync(long gitHubRepositoryId, CancellationToken cancellationToken) =>
        await database.GitHubJiraAssociations.AsNoTracking().Include(x => x.JiraIssue).Where(x => x.GitHubRepositoryId == gitHubRepositoryId).OrderBy(x => x.JiraKey).ToListAsync(cancellationToken);

    public async Task SetJiraAssociationAsync(long gitHubRepositoryId, GitHubJiraLinkRequest request, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(request.State)) throw new ArgumentException("El estado de asociación no es válido.");
        if (!await database.GitHubRepositories.AnyAsync(x => x.GitHubId == gitHubRepositoryId, cancellationToken)) throw new KeyNotFoundException("No existe el repositorio GitHub.");
        if (!await database.JiraIssues.AnyAsync(x => x.Id == request.JiraIssueId, cancellationToken)) throw new KeyNotFoundException("No existe la tarea Jira.");
        var issue = await database.JiraIssues.FindAsync([request.JiraIssueId], cancellationToken);
        var link = await database.GitHubJiraAssociations.SingleOrDefaultAsync(x => x.GitHubRepositoryId == gitHubRepositoryId && x.JiraIssueId == request.JiraIssueId, cancellationToken);
        if (link is null) database.GitHubJiraAssociations.Add(new GitHubJiraAssociation { GitHubRepositoryId = gitHubRepositoryId, JiraIssueId = request.JiraIssueId, JiraKey = issue!.IssueKey, State = request.State, Evidence = "manual", UpdatedAtUtc = timeProvider.GetUtcNow() });
        else { link.State = request.State; link.Evidence = "manual"; link.UpdatedAtUtc = timeProvider.GetUtcNow(); }
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task DiscoverJiraSuggestionsAsync(long githubId, IReadOnlyList<RemoteGitHubItem> items, CancellationToken cancellationToken)
    {
        var candidates = items.SelectMany(item => JiraKeyPattern.Matches($"{item.Title} {item.Branch}")
                .Select(match => (Key: match.Value.ToUpperInvariant(), Source: $"{item.Kind}:{item.Key}")))
            .GroupBy(candidate => candidate.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Key: group.Key, Evidence: string.Join(", ", group.Select(x => x.Source).Distinct().Take(8))))
            .ToArray();
        foreach (var candidate in candidates)
        {
            var issueIds = await database.JiraIssues.Where(x => x.IssueKey.ToUpper() == candidate.Key).Select(x => x.Id).ToListAsync(cancellationToken);
            foreach (var issueId in issueIds)
            {
                var existing = await database.GitHubJiraAssociations.SingleOrDefaultAsync(x => x.GitHubRepositoryId == githubId && x.JiraIssueId == issueId, cancellationToken);
                if (existing is not null) continue; // preserve confirmed and dismissed decisions
                database.GitHubJiraAssociations.Add(new GitHubJiraAssociation { GitHubRepositoryId = githubId, JiraIssueId = issueId, JiraKey = candidate.Key, State = GitHubAssociationState.Suggested, Evidence = Limit(candidate.Evidence, 500)!, UpdatedAtUtc = timeProvider.GetUtcNow() });
            }
        }
    }

    private async Task UpsertRepositoriesAsync(GitHubInstallation installation, IReadOnlyList<RemoteGitHubRepository> remotes, CancellationToken cancellationToken)
    {
        foreach (var remote in remotes)
        {
            var repository = await database.GitHubRepositories.Include(x => x.LocalLinks).SingleOrDefaultAsync(x => x.GitHubId == remote.Id, cancellationToken);
            if (repository is null) { repository = new GitHubRepository { GitHubId = remote.Id, InstallationId = installation.Id, OwnerLogin = remote.Owner, Name = remote.Name, FullName = remote.FullName, IsPrivate = remote.IsPrivate, SyncedAtUtc = timeProvider.GetUtcNow() }; database.GitHubRepositories.Add(repository); }
            repository.InstallationId = installation.Id; repository.OwnerLogin = remote.Owner; repository.Name = remote.Name; repository.FullName = remote.FullName; repository.IsPrivate = remote.IsPrivate; repository.DefaultBranch = remote.DefaultBranch; repository.RemoteUpdatedAtUtc = remote.UpdatedAtUtc; repository.SyncedAtUtc = timeProvider.GetUtcNow();
            var localRepositories = await database.Repositories.Include(x => x.Remotes).Where(x => x.RemoteUrl != null || x.Remotes.Any()).ToListAsync(cancellationToken);
            foreach (var local in localRepositories.Where(local => local.Remotes.Any(item => MatchesGitHub(item.Url, remote.Owner, remote.Name)) || local.RemoteUrl is not null && MatchesGitHub(local.RemoteUrl, remote.Owner, remote.Name)))
            {
                var link = await database.RepositoryGitHubLinks.FindAsync([local.Id, remote.Id], cancellationToken);
                if (link is null) database.RepositoryGitHubLinks.Add(new RepositoryGitHubLink { RepositoryId = local.Id, GitHubRepositoryId = remote.Id, IsManuallyConfirmed = false, LinkedAtUtc = timeProvider.GetUtcNow() });
            }
        }
        installation.LastTestedAtUtc ??= timeProvider.GetUtcNow();
    }

    private async Task<IGitHubRemoteClient> ClientAsync(GitHubInstallation installation, CancellationToken cancellationToken, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null)
    {
        var key = await keyStore.ReadAsync(installation.Id, cancellationToken);
        if (string.IsNullOrWhiteSpace(key)) throw new GitHubRemoteException(GitHubConnectionState.InvalidCredentials, "No se encontró la clave privada en Windows Credential Manager.", category: GitHubSyncErrorCategory.AuthenticationFailed, operation: "LoadCredential");
        return remoteFactory.Create(installation.AppId, installation.InstallationId, key, diagnostics, correlationId);
    }

    private async Task<GitHubInstallation> GetInstallationAsync(Guid id, CancellationToken cancellationToken) => await database.GitHubInstallations.Include(x => x.Repositories).SingleOrDefaultAsync(x => x.Id == id, cancellationToken) ?? throw new KeyNotFoundException();
    private static GitHubInstallationView View(GitHubInstallation x) => new(x.Id, x.Name, x.AppId, x.InstallationId, x.AccountLogin, x.State, x.LastError, x.LastTestedAtUtc, x.LastSuccessfulSyncAtUtc, x.RateLimitResetAtUtc, x.Repositories.Count);
    private static GitHubSyncRunView RunView(GitHubSyncRun x) => new(x.Id, x.InstallationId, x.CorrelationId, x.Mode.ToString(), x.TargetRepositoryIdsJson is null ? [] : System.Text.Json.JsonSerializer.Deserialize<long[]>(x.TargetRepositoryIdsJson) ?? [], x.StartedAtUtc, x.CompletedAtUtc, x.DurationMilliseconds, x.State.ToString(), x.RepositoriesDiscovered, x.RepositoriesSucceeded, x.RepositoriesFailed, x.ItemsProcessed, x.HttpRequestCount, x.SafeMessage);
    private static GitHubSyncOperationView OperationView(GitHubSyncOperationResult x, string? repositoryName) => new(x.Id, x.GitHubRepositoryId, repositoryName, x.Operation, x.HttpMethod, x.RequestCount, x.RetryCount, x.DurationMilliseconds, x.Result, x.HttpStatusCode, x.ErrorCategory?.ToString(), x.SafeMessage, x.GitHubRequestId, x.RateLimitLimit, x.RateLimitRemaining, x.RateLimitResetAtUtc, x.RateLimitUsed, x.RateLimitResource, x.RetryAfterSeconds);
    private void CompleteRun(GitHubSyncRun run, Stopwatch timer)
    {
        timer.Stop(); run.CompletedAtUtc = timeProvider.GetUtcNow(); run.DurationMilliseconds = (long)timer.Elapsed.TotalMilliseconds;
    }
    private static string SanitizeDiagnostic(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Error de sincronización GitHub.";
        return Limit(SecretPattern.Replace(value, "[redacted]"), 500) ?? "Error de sincronización GitHub.";
    }
    private static void EnsureFailure(Dictionary<(long? RepositoryId, string Operation), OperationAccumulator> attempts, long? repositoryId, GitHubRemoteException exception)
    {
        var operation = exception.Operation ?? "Unknown"; var key = (repositoryId, operation);
        if (!attempts.TryGetValue(key, out var accumulator)) attempts[key] = accumulator = OperationAccumulator.Failure(operation, repositoryId, "GET", exception.Category, exception.PublicMessage, exception.HttpStatusCode);
        else accumulator.Fail(exception.Category, exception.PublicMessage, exception.HttpStatusCode);
    }
    private sealed class OperationAccumulator(string operation, long? repositoryId, string method)
    {
        private int? _status; private GitHubSyncErrorCategory? _category; private string? _message; private string? _requestId;
        private long? _limit; private long? _remaining; private DateTimeOffset? _reset; private long? _used; private string? _resource; private int? _retryAfter;
        public int RequestCount { get; private set; }
        public int RetryCount { get; private set; }
        public long DurationMilliseconds { get; private set; }
        public string Result { get; private set; } = "Succeeded";
        public void Add(GitHubHttpAttempt attempt)
        {
            RequestCount++; if (attempt.Result == "Retried") RetryCount++; DurationMilliseconds += attempt.DurationMilliseconds;
            Result = attempt.Result == "Retried" ? "Retrying" : attempt.Result;
            if (attempt.HttpStatusCode is not null) _status = attempt.HttpStatusCode;
            if (attempt.ErrorCategory is not null) { _category = attempt.ErrorCategory; _message = attempt.SafeMessage; }
            if (attempt.GitHubRequestId is not null) _requestId = attempt.GitHubRequestId;
            _limit = attempt.RateLimitLimit ?? _limit; _remaining = attempt.RateLimitRemaining ?? _remaining; _reset = attempt.RateLimitResetAtUtc ?? _reset;
            _used = attempt.RateLimitUsed ?? _used; _resource = attempt.RateLimitResource ?? _resource; _retryAfter = attempt.RetryAfterSeconds ?? _retryAfter;
        }
        public void Fail(GitHubSyncErrorCategory category, string? message, int? status)
        { Result = "Failed"; _category = category; _message = SanitizeDiagnostic(message); _status = status ?? _status; }
        public GitHubSyncOperationResult ToEntity(Guid runId) => new()
        {
            RunId = runId, GitHubRepositoryId = repositoryId, Operation = operation, HttpMethod = method, RequestCount = RequestCount, RetryCount = RetryCount,
            DurationMilliseconds = DurationMilliseconds, Result = Result == "Retrying" ? "Succeeded" : Result, HttpStatusCode = _status, ErrorCategory = _category,
            SafeMessage = _message is null ? null : SanitizeDiagnostic(_message), GitHubRequestId = _requestId, RateLimitLimit = _limit, RateLimitRemaining = _remaining,
            RateLimitResetAtUtc = _reset, RateLimitUsed = _used, RateLimitResource = _resource, RetryAfterSeconds = _retryAfter
        };
        public static OperationAccumulator Failure(string operation, long? repositoryId, string method, GitHubSyncErrorCategory category, string message, int? status)
        { var result = new OperationAccumulator(operation, repositoryId, method); result.Fail(category, message, status); return result; }
    }
    private static string? Limit(string? value, int max) => string.IsNullOrEmpty(value) ? value : value.Length <= max ? value : value[..max];
    private static string? SafeText(string? value, int max) => value is null ? null : Limit(SecretPattern.Replace(value, "[redacted]"), max);
    private static bool MatchesGitHub(string url, string owner, string name)
    {
        var normalized = url.Trim().TrimEnd('/');
        if (normalized.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) normalized = normalized[..^4];
        var slash = normalized.LastIndexOf('/');
        if (slash < 0) return false;
        var repo = normalized[(slash + 1)..]; var prefix = normalized[..slash];
        if (prefix.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase)) prefix = prefix[15..];
        else if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) prefix = uri.AbsolutePath.Trim('/').Split('/').FirstOrDefault() ?? "";
        else return false;
        return prefix.Equals(owner, StringComparison.OrdinalIgnoreCase) && repo.Equals(name, StringComparison.OrdinalIgnoreCase);
    }
}
