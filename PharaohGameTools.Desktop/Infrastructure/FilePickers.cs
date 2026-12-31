using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace PharaohGameTools.Desktop.Infrastructure;

public sealed record FileFilter(string Name, params string[] Extensions)
{
    internal FilePickerFileType ToFileType()
    {
        return new FilePickerFileType(Name)
        {
            Patterns = Extensions.Select(static extension => "*" + extension).ToArray()
        };
    }
}

/// <summary>
/// File and folder pickers that return local paths and remember the last used folder.
/// </summary>
public static class FilePickers
{
    private static string? s_lastFolder;

    public static async Task<string?> OpenFileAsync(Visual owner, string title, params FileFilter[] filters)
    {
        IReadOnlyList<string> paths = await OpenAsync(owner, title, allowMultiple: false, filters);
        return paths.Count > 0 ? paths[0] : null;
    }

    public static Task<IReadOnlyList<string>> OpenFilesAsync(Visual owner, string title, params FileFilter[] filters)
    {
        return OpenAsync(owner, title, allowMultiple: true, filters);
    }

    public static async Task<string?> SaveFileAsync(
        Visual owner,
        string title,
        string suggestedFileName,
        params FileFilter[] filters)
    {
        IStorageProvider? provider = GetProvider(owner);
        if (provider == null)
        {
            return null;
        }

        string? defaultExtension = filters.Length > 0 && filters[0].Extensions.Length > 0
            ? filters[0].Extensions[0].TrimStart('.')
            : null;

        IStorageFile? file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension,
            ShowOverwritePrompt = true,
            FileTypeChoices = filters.Select(static filter => filter.ToFileType()).ToArray(),
            SuggestedStartLocation = await GetStartFolderAsync(provider)
        });

        string? path = file?.TryGetLocalPath();
        Remember(path, isFolder: false);
        return path;
    }

    public static async Task<string?> PickFolderAsync(Visual owner, string title)
    {
        IStorageProvider? provider = GetProvider(owner);
        if (provider == null)
        {
            return null;
        }

        IReadOnlyList<IStorageFolder> folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await GetStartFolderAsync(provider)
        });

        string? path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        Remember(path, isFolder: true);
        return path;
    }

    private static async Task<IReadOnlyList<string>> OpenAsync(Visual owner, string title, bool allowMultiple, FileFilter[] filters)
    {
        IStorageProvider? provider = GetProvider(owner);
        if (provider == null)
        {
            return Array.Empty<string>();
        }

        var fileTypes = filters.Select(static filter => filter.ToFileType()).ToList();
        fileTypes.Add(FilePickerFileTypes.All);

        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = allowMultiple,
            FileTypeFilter = fileTypes,
            SuggestedStartLocation = await GetStartFolderAsync(provider)
        });

        List<string> paths = files
            .Select(static file => file.TryGetLocalPath())
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(static path => path!)
            .ToList();

        if (paths.Count > 0)
        {
            Remember(paths[0], isFolder: false);
        }

        return paths;
    }

    private static IStorageProvider? GetProvider(Visual owner)
    {
        return TopLevel.GetTopLevel(owner)?.StorageProvider;
    }

    private static async Task<IStorageFolder?> GetStartFolderAsync(IStorageProvider provider)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(s_lastFolder) && Directory.Exists(s_lastFolder))
            {
                return await provider.TryGetFolderFromPathAsync(s_lastFolder);
            }

            return await provider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);
        }
        catch
        {
            return null;
        }
    }

    private static void Remember(string? path, bool isFolder)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string? folder = isFolder ? path : Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            s_lastFolder = folder;
        }
    }
}
