namespace ControlCenter.Core.Updates;

public enum UpdatePackageKind
{
    Installer,
    Portable
}

public sealed record ReleaseInfo(
    Version Version,
    string Tag,
    string Notes,
    Uri PageUrl,
    IReadOnlyDictionary<string, Uri> Assets);

public static class ReleaseAssets
{
    public const string Installer = "Lumenox-Setup-win-x64.exe";
    public const string Portable = "Lumenox-Portable-win-x64.zip";
    public const string Checksums = "SHA256SUMS.txt";

    public static string For(UpdatePackageKind kind) => kind == UpdatePackageKind.Installer ? Installer : Portable;
}

public static class VersionNumbers
{
    public static bool TryParse(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        var text = tag?.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(text, out var parsed) || parsed.Build < 0)
        {
            return false;
        }

        version = Normalize(parsed);
        return true;
    }

    public static Version Normalize(Version value) =>
        new(value.Major, value.Minor, Math.Max(value.Build, 0), Math.Max(value.Revision, 0));

    public static string Display(Version value) => value.Revision > 0 ? value.ToString(4) : value.ToString(3);
}
