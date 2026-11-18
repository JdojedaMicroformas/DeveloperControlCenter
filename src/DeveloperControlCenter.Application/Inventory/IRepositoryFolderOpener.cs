namespace DeveloperControlCenter.Application.Inventory;

public interface IRepositoryFolderOpener
{
    Task OpenAsync(string path, CancellationToken cancellationToken);
}
