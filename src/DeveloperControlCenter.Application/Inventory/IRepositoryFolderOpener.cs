namespace DeveloperControlCenter.Application.Inventory;

public enum RepositoryOpenTarget
{
    Explorer = 0,
    VsCode = 1,
    Terminal = 2,
}

public interface IRepositoryFolderOpener
{
    Task OpenAsync(string path, CancellationToken cancellationToken);

    Task OpenAsync(string path, RepositoryOpenTarget target, CancellationToken cancellationToken) =>
        OpenAsync(path, cancellationToken);
}
