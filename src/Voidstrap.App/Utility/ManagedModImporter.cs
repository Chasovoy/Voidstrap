namespace Voidstrap.Utility;

internal static class ManagedModImporter
{
    private static readonly string[] RootFolders = ["content", "ExtraContent", "PlatformContent"];

    private const int MaxSearchDepth = 3;

    public static void Import(string name, string source, bool isZip)
    {
        const string LOG_IDENT = "ManagedModImporter::Import";
        string? staging = null;
        try
        {
            string folder = source;
            if (isZip)
            {
                staging = Path.Combine(Path.GetTempPath(), "Voidstrap", "ModImport", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                SafeZipExtractor.ExtractToDirectory(source, staging);
                folder = staging;
            }
            string root = FindModRoot(folder, 0) ?? folder;
            ManagedModRecord record = ManagedModStore.Create(string.IsNullOrWhiteSpace(name) ? "Imported Mod" : name);
            try
            {
                int copied = CopyTree(root, ManagedModStore.GetFolder(record.Id));
                if (copied == 0)
                    throw new InvalidDataException(Strings.Menu_Mods_Managed_ImportEmpty);
                App.Logger.WriteLine(LOG_IDENT, $"Imported {copied} files into mod {record.Id}");
            }
            catch
            {
                try
                {
                    ManagedModStore.Delete(record.Id);
                }
                catch (Exception ex)
                {
                    App.Logger.WriteLine(LOG_IDENT, "The incomplete mod entry could not be removed: " + ex.Message);
                }
                throw;
            }
        }
        finally
        {
            if (staging != null)
            {
                try
                {
                    Directory.Delete(staging, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    App.Logger.WriteLine(LOG_IDENT, "The import staging folder could not be removed: " + ex.Message);
                }
            }
        }
    }

    private static string? FindModRoot(string folder, int depth)
    {
        if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            return null;
        if (RootFolders.Any(root => Directory.Exists(Path.Combine(folder, root))))
            return folder;
        if (depth >= MaxSearchDepth)
            return null;
        foreach (string child in Directory.GetDirectories(folder))
        {
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
                continue;
            string? found = FindModRoot(child, depth + 1);
            if (found != null)
                return found;
        }
        return null;
    }

    private static int CopyTree(string source, string destination)
    {
        int count = 0;
        foreach (string file in ManagedModStore.EnumeratePackageFiles(source))
        {
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
            count++;
        }
        return count;
    }
}
