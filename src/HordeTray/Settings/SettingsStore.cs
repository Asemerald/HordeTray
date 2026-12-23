namespace HordeTray.Settings;

/// <summary>Reads settings.json and notices when it changes on disk.</summary>
public sealed class SettingsStore(string path)
{
    private DateTime _loadedStamp;

    public string FilePath { get; } = System.IO.Path.GetFullPath(path);

    public string Folder => System.IO.Path.GetDirectoryName(FilePath)!;

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HordeTray", "settings.json");

    /// <summary>Writes the commented template if there is no file yet.</summary>
    /// <returns>True when the file was just created.</returns>
    public bool EnsureExists()
    {
        if (File.Exists(FilePath))
        {
            return false;
        }
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, AppSettings.Template);
        return true;
    }

    /// <summary>True when the file was modified since the last <see cref="Load"/>.</summary>
    public bool HasChanged() => File.GetLastWriteTimeUtc(FilePath) != _loadedStamp;

    /// <exception cref="SettingsException">The file is missing, unreadable or invalid.</exception>
    public AppSettings Load()
    {
        DateTime stamp = File.GetLastWriteTimeUtc(FilePath);
        string text;
        try
        {
            // Editors may still hold the file open right after saving.
            using FileStream stream = new(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using StreamReader reader = new(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException("settings.json cannot be read.", ex);
        }
        _loadedStamp = stamp;
        return AppSettings.Parse(text);
    }
}
