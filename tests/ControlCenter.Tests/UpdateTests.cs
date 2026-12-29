using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using ControlCenter.Core.Settings;
using ControlCenter.Core.Updates;

namespace ControlCenter.Tests;

internal sealed class UpdateTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeGitHub _github = new();
    private readonly List<ProcessStartInfo> _launched = new();

    private UpdateManager Manager(
        out SettingsStore settings,
        string current = "2.0.0",
        UpdatePackageKind kind = UpdatePackageKind.Installer,
        string mode = UpdateModes.Automatic)
    {
        settings = new SettingsStore(Path.Combine(_folder.Path, "data"));
        settings.Current.UpdateMode = mode;
        var application = Path.Combine(_folder.Path, "app");
        Directory.CreateDirectory(application);
        return new UpdateManager(
            _github.Client(),
            settings,
            new InstallEnvironment(
                VersionNumbers.Normalize(Version.Parse(current)),
                kind,
                application,
                Path.Combine(application, "Lumenox.exe"),
                Path.Combine(_folder.Path, "downloads")),
            start =>
            {
                _launched.Add(start);
                return true;
            });
    }

    [Test]
    public void Version_tags_are_parsed_and_compared()
    {
        Assert.True(VersionNumbers.TryParse("v1.2.3", out var version));
        Assert.Equal(new Version(1, 2, 3, 0), version);
        Assert.False(VersionNumbers.TryParse("1.2", out _));
        Assert.False(VersionNumbers.TryParse("v2.0.0-beta", out _));
        Assert.Equal("2.0.0", VersionNumbers.Display(new Version(2, 0, 0, 0)));
    }

    [Test]
    public async Task Only_github_assets_are_accepted()
    {
        _github.ExtraAssetUrl = "https://example.com/evil.exe";
        var release = await _github.Client().GetLatestAsync();
        Assert.False(release!.Assets.ContainsKey("evil.exe"));
        Assert.Equal(3, release.Assets.Count);
    }

    [Test]
    public async Task A_repository_without_releases_is_up_to_date()
    {
        _github.ApiStatus = HttpStatusCode.NotFound;
        var manager = Manager(out _);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.UpToDate, manager.State);
    }

    [Test]
    public async Task Same_or_older_releases_are_ignored()
    {
        _github.Tag = "v2.0.0";
        var manager = Manager(out _);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.UpToDate, manager.State);
        Assert.Equal(0, _github.PackageDownloads);
    }

    [Test]
    public async Task A_release_without_its_files_yet_is_not_offered()
    {
        _github.HasNoAssets = true;
        var manager = Manager(out _);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.UpToDate, manager.State);

        _github.HasNoAssets = false;
        await manager.CheckAsync();
        Assert.Equal(UpdateState.Ready, manager.State);
    }

    [Test]
    public async Task Automatic_mode_downloads_verifies_and_launches_a_silent_installer()
    {
        var manager = Manager(out var settings);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.Ready, manager.State);
        Assert.True(manager.ShouldInstallAutomatically);

        Assert.True(manager.Install(RelaunchMode.Normal));
        var start = _launched.Single();
        Assert.True(start.FileName.EndsWith(ReleaseAssets.Installer, StringComparison.Ordinal));
        Assert.True(start.ArgumentList.Contains("/VERYSILENT"));
        Assert.True(start.ArgumentList.Contains("/RELAUNCH"));
        Assert.Equal("2.1.0.0", settings.Current.LastAttemptedUpdate);
    }

    [Test]
    public async Task A_version_that_failed_to_stick_is_not_reinstalled_automatically()
    {
        var first = Manager(out var settings);
        await first.CheckAsync();
        first.Install(RelaunchMode.Minimized);
        Assert.True(_launched.Single().ArgumentList.Contains("/RELAUNCHMIN"));

        var again = Manager(out var reloaded);
        Assert.Equal("2.1.0.0", reloaded.Current.LastAttemptedUpdate);
        await again.CheckAsync();
        Assert.Equal(UpdateState.Ready, again.State);
        Assert.False(again.ShouldInstallAutomatically);
        Assert.Equal(1, _github.PackageDownloads);
        _ = settings;
    }

    [Test]
    public async Task Notify_mode_waits_for_the_user()
    {
        var manager = Manager(out _, mode: UpdateModes.Notify);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.Available, manager.State);
        Assert.Equal(0, _github.PackageDownloads);
        await manager.DownloadAsync();
        Assert.Equal(UpdateState.Ready, manager.State);
        Assert.False(manager.ShouldInstallAutomatically);
    }

    [Test]
    public async Task Development_builds_never_replace_themselves()
    {
        var manager = Manager(out _, current: "0.3.0");
        await manager.CheckAsync();
        Assert.False(manager.ShouldInstallAutomatically);
    }

    [Test]
    public async Task A_wrong_checksum_is_rejected_and_leaves_nothing_behind()
    {
        _github.Checksum = new string('0', 64);
        var manager = Manager(out _);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.Failed, manager.State);
        Assert.False(manager.Install(RelaunchMode.Normal));
        Assert.Equal(0, _launched.Count);
        var downloads = Path.Combine(_folder.Path, "downloads");
        Assert.Equal(0, Directory.EnumerateFiles(downloads, "*", SearchOption.AllDirectories).Count());
    }

    [Test]
    public async Task Being_offline_is_reported_not_thrown()
    {
        _github.Offline = true;
        var manager = Manager(out _);
        await manager.CheckAsync();
        Assert.Equal(UpdateState.Failed, manager.State);
        Assert.Equal("offline", manager.Error);
    }

    [Test]
    public async Task Portable_update_replaces_files_and_restarts()
    {
        _github.Package = Zip(("Lumenox.exe", "new"), ("Lumenox.dll", "new library"));
        var manager = Manager(out _, kind: UpdatePackageKind.Portable);
        var application = Path.Combine(_folder.Path, "app");
        File.WriteAllText(Path.Combine(application, "Lumenox.exe"), "old");

        await manager.CheckAsync();
        Assert.True(manager.Install(RelaunchMode.Normal));

        Assert.Equal("new", File.ReadAllText(Path.Combine(application, "Lumenox.exe")));
        Assert.Equal("new library", File.ReadAllText(Path.Combine(application, "Lumenox.dll")));
        Assert.True(_launched.Single().ArgumentList.Contains("--wait-pid"));
        PortableInstaller.RemoveOldFiles(application);
        Assert.Equal(2, Directory.GetFiles(application).Length);
    }

    [Test]
    public async Task Portable_package_without_the_program_changes_nothing()
    {
        _github.Package = Zip(("readme.txt", "no program here"));
        var manager = Manager(out _, kind: UpdatePackageKind.Portable);
        var executable = Path.Combine(_folder.Path, "app", "Lumenox.exe");
        File.WriteAllText(executable, "old");

        await manager.CheckAsync();
        Assert.False(manager.Install(RelaunchMode.Normal));
        Assert.Equal(UpdateState.Failed, manager.State);
        Assert.Equal("old", File.ReadAllText(executable));
    }

    private static byte[] Zip(params (string Name, string Contents)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, contents) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(contents);
            }
        }

        return buffer.ToArray();
    }

    public void Dispose() => _folder.Dispose();
}
