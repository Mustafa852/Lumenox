using System.IO.Compression;

namespace ControlCenter.Core.Updates;

/// <summary>
/// Replaces a portable folder in place. Windows allows renaming a loaded executable or DLL,
/// so current files are moved aside and removed on the next start.
/// </summary>
public static class PortableInstaller
{
    private const string OldSuffix = ".lumenox-old";

    public static void Apply(string packagePath, string applicationDirectory, string executableName)
    {
        var staging = Path.Combine(Path.GetDirectoryName(packagePath)!, "staging");
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        // ExtractToDirectory rejects entries that would escape the target folder.
        ZipFile.ExtractToDirectory(packagePath, staging);
        if (!File.Exists(Path.Combine(staging, executableName)))
        {
            throw new InvalidDataException($"The update package does not contain {executableName}.");
        }

        var replaced = new List<(string Target, bool HadOriginal)>();
        try
        {
            foreach (var source in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(applicationDirectory, Path.GetRelativePath(staging, source));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var hadOriginal = File.Exists(target);
                if (hadOriginal)
                {
                    File.Move(target, target + OldSuffix, overwrite: true);
                }

                replaced.Add((target, hadOriginal));
                File.Move(source, target);
            }
        }
        catch
        {
            Rollback(replaced);
            throw;
        }

        Directory.Delete(staging, recursive: true);
    }

    public static void RemoveOldFiles(string applicationDirectory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(applicationDirectory, "*" + OldSuffix, SearchOption.AllDirectories))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Still locked by the exiting process; it is removed on a later start.
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Rollback(IEnumerable<(string Target, bool HadOriginal)> replaced)
    {
        foreach (var (target, hadOriginal) in replaced.Reverse())
        {
            try
            {
                if (File.Exists(target))
                {
                    // A new file that is already in place can be removed; the original goes back.
                    File.Delete(target);
                }

                if (hadOriginal)
                {
                    File.Move(target + OldSuffix, target);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
