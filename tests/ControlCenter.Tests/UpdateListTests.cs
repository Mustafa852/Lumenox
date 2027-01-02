using ControlCenter.Core.Computer;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Tests;

internal sealed class UpdateListTests
{
    private readonly FakeInstaller _installer = new();
    private readonly Dictionary<string, UpdateResult> _results = new();

    private static ProgramUpdate Program(string id, string installed = "1.0", string available = "1.1", bool? machineWide = false) =>
        new(id, id, installed, available) { MachineWide = machineWide };

    private static UpdateCaution Caution(string id, string installed, string available) =>
        UpdatePlan.Build(new OnlineAnswers { Programs = [Program(id, installed, available)] }).Single().Caution;

    private static UpdateChoice Choice(string id, bool administrator) => new(id, id, "1", "2", administrator, UpdateCaution.None);

    private Task<MachineResult> Run(CancellationToken stop, params UpdateChoice[] choices) =>
        new UpdateRunner(_installer, TimeSpan.FromMilliseconds(5)).RunAsync(choices, true, (id, result) => _results[id] = result, stop);

    private UpdateOutcome Of(string id) => _results[id].Outcome;

    [Test]
    public void Only_updates_without_a_catch_are_recommended()
    {
        Assert.Equal(UpdateCaution.None, Caution("Git.Git", "2.56.1", "2.56.1.2"));
        Assert.Equal(UpdateCaution.None, Caution("yt-dlp.yt-dlp", "2026.10.26", "2027.01.02"));
        Assert.Equal(UpdateCaution.None, Caution("Microsoft.Teams", "26288.2004.5269.3420", "26334.1708.5530.6563"));
        Assert.Equal(UpdateCaution.None, Caution("yt-dlp.FFmpeg", "N-128251-g6d1bfd7609-20261031", "N-129398-gbfce5ca571-20261129"));
        Assert.Equal(UpdateCaution.MajorVersion, Caution("GitHub.GitHubDesktop", "3.7.0", "4.0.1"));
        Assert.Equal(UpdateCaution.MajorVersion, Caution("EpicGames.EpicGamesLauncher", "0.139.0", "1.3.210.0"));
        Assert.Equal(UpdateCaution.VersionUnknown, Caution("Microsoft.WindowsSDK.10.0.28000", "< 10.0.28000.1721", "10.0.28000.3231"));
        Assert.Equal(UpdateCaution.VersionUnknown, Caution("Some.App", "Unknown", "1.2"));
        Assert.Equal(UpdateCaution.VersionBound, Caution("Unity.Unity.6000", "6000.4.7f1", "6000.7.1f1"));
        Assert.Equal(UpdateCaution.NotHere, Caution("Microsoft.AppInstaller", "1.30.319.0", "1.30.320"));
        Assert.Equal(UpdateCaution.NotHere, Caution("Cut.Off\u2026", "1", "2"));
    }

    [Test]
    public void Firmware_is_never_offered_and_drivers_need_a_decision()
    {
        const string driver = "12345678-1234-1234-1234-123456789abc";
        var choices = UpdatePlan.Build(new OnlineAnswers
        {
            WindowsUpdate = [new("Maker - Firmware - 1.2", "Firmware", driver), new("Realtek - Net", "Net", driver), new("Saved by 2.4", "Net")],
            Programs = [Program("Git.Git", machineWide: true), Program("Old.Answer", machineWide: null)]
        });
        Assert.Sequence(["Git.Git", "Old.Answer", "Realtek - Net"], choices.Select(choice => choice.Name));
        Assert.Sequence([true, false, true], choices.Select(choice => choice.NeedsAdministrator));
        Assert.Equal(UpdateCaution.Driver, choices[2].Caution);
        Assert.Equal(0, UpdatePlan.Build(new OnlineAnswers()).Count);
    }

    [Test]
    public async Task Programs_of_the_user_are_never_installed_as_administrator()
    {
        _installer.Outcomes["b.b"] = UpdateOutcome.InUse;
        _installer.Outcomes["d.d"] = UpdateOutcome.Failed;
        Assert.Equal(MachineResult.Done, await Run(default, Choice("a.a", true), Choice("b.b", true), Choice("c.c", false), Choice("d.d", false), Choice("e.e", false)));
        Assert.Sequence(["a.a", "b.b"], _installer.AsAdministrator);
        Assert.Sequence(["c.c", "d.d", "e.e"], _installer.AsUser);
        Assert.Sequence([UpdateOutcome.Done, UpdateOutcome.InUse, UpdateOutcome.Done, UpdateOutcome.Failed, UpdateOutcome.Done],
            new[] { "a.a", "b.b", "c.c", "d.d", "e.e" }.Select(Of));
    }

    [Test]
    public async Task Without_a_restore_point_nothing_is_installed()
    {
        foreach (var answer in new[] { MachineResult.RestorePointFailed, MachineResult.Busy })
        {
            _installer.Answer = answer;
            Assert.Equal(answer, await Run(default, Choice("a.a", true), Choice("c.c", false)));
            Assert.Equal(0, _installer.AsUser.Count);
        }

        Assert.Equal<bool?>(true, _installer.RestorePoint);
    }

    [Test]
    public async Task Saying_no_to_windows_still_updates_the_users_own_programs()
    {
        // What an earlier run left behind is not the answer of this one.
        _installer.Progress = new UpdateProgress { StartedAt = DateTimeOffset.Now.AddHours(-1), Results = { ["a.a"] = new(UpdateOutcome.Done) } };
        _installer.Answer = MachineResult.Declined;
        Assert.Equal(MachineResult.Done, await Run(default, Choice("a.a", true), Choice("c.c", false)));
        Assert.Equal(UpdateOutcome.NotAllowed, Of("a.a"));
        Assert.Equal(UpdateOutcome.Done, Of("c.c"));

        _installer.Answer = MachineResult.StorageNotTrusted;
        await Run(default, Choice("a.a", true));
        Assert.Equal(UpdateOutcome.Failed, Of("a.a"));
    }

    [Test]
    public async Task An_installer_that_refuses_administrators_is_tried_as_the_user()
    {
        _installer.Before = () => _installer.Outcomes["a.a"] = _installer.AsAdministrator.Count == 0 ? UpdateOutcome.NeedsNormalUser : UpdateOutcome.Done;
        await Run(default, Choice("a.a", true));
        Assert.Sequence(["a.a"], _installer.AsUser);
        Assert.Equal(UpdateOutcome.Done, Of("a.a"));
    }

    [Test]
    public async Task Stopping_finishes_the_current_one_and_skips_the_rest()
    {
        using var stop = new CancellationTokenSource();
        _installer.Before = stop.Cancel;
        _installer.HelperLimit = 1;
        Assert.Equal(MachineResult.Done, await Run(stop.Token, Choice("a.a", true), Choice("b.b", true), Choice("c.c", false)));
        Assert.True(_installer.Stopped);
        Assert.Sequence([UpdateOutcome.Done, UpdateOutcome.Skipped, UpdateOutcome.Skipped], new[] { "a.a", "b.b", "c.c" }.Select(Of));
    }

    [Test]
    public async Task Several_updates_download_at_once_and_a_blocked_one_is_tried_again_alone()
    {
        var (running, most, tries, order) = (0, 0, 0, new List<(string, UpdateOutcome)>());
        await UpdateQueue.RunAsync(["a", "b", "c", "d", "e", "f"], 3, () => false, async (id, _) =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await Task.Delay(20);
            var alone = Interlocked.Decrement(ref running) == 0;
            return id switch
            {
                "b" when ++tries == 1 => new UpdateResult(UpdateOutcome.Busy),
                "b" => new UpdateResult(alone ? UpdateOutcome.Done : UpdateOutcome.Failed),
                "c" => throw new InvalidOperationException(),
                _ => new UpdateResult(UpdateOutcome.Done)
            };
        }, (id, result) =>
        {
            lock (order)
            {
                order.Add((id, result.Outcome));
            }
        });
        Assert.Equal(3, most);
        Assert.Equal(("b", UpdateOutcome.Done), order[^1]);
        Assert.Equal(1, order.Count(entry => entry.Item2 == UpdateOutcome.Failed));

        // winget's own database was in use, which says nothing about the program. What really failed is not tried again.
        var calls = new List<string>();
        var last = new Dictionary<string, UpdateResult>();
        await UpdateQueue.RunAsync(["locked", "broken"], 1, () => false, (id, _) =>
        {
            calls.Add(id);
            return Task.FromResult(UpdateResult.FromWinget(id == "broken" ? 1 : calls.Count(call => call == id) == 1 ? unchecked((int)0x87AF0005) : 0));
        }, (id, result) => last[id] = result);
        Assert.Equal("locked,broken,locked", string.Join(',', calls));
        Assert.True(last["locked"].IsSuccess && last["broken"].Outcome == UpdateOutcome.Failed);

        // After a stop nothing new begins.
        var begun = 0;
        await UpdateQueue.RunAsync(["a", "b", "c"], 2, () => begun > 0, (_, _) =>
        {
            begun++;
            return Task.FromResult(new UpdateResult(UpdateOutcome.Done));
        }, (_, _) => { });
        Assert.Equal(1, begun);
    }

    [Test]
    public void Exit_codes_of_winget_are_told_apart()
    {
        foreach (var (code, outcome) in new[]
        {
            (0u, UpdateOutcome.Done), (0x8A150109, UpdateOutcome.RestartNeeded), (0x8A150103, UpdateOutcome.InUse),
            (0x8A150011, UpdateOutcome.NotVerified), (0x8A15002B, UpdateOutcome.NotApplicable), (0x8A150056, UpdateOutcome.NeedsNormalUser),
            (0x8A150006, UpdateOutcome.Failed), (1u, UpdateOutcome.Failed)
        })
        {
            Assert.Equal(outcome, UpdateResult.FromWinget(unchecked((int)code)).Outcome);
        }
    }

    [Test]
    public void A_program_folder_is_never_wider_than_the_program()
    {
        Assert.Equal(@"C:\Program Files\Git\", InstallFolder.Find(@"C:\Program Files\Git\", null));
        Assert.Equal(@"C:\Apps\Epic\Launcher\", InstallFolder.Find("", @"""C:\Apps\Epic\Launcher\Epic.exe"",0"));
        foreach (var (location, icon) in new (string?, string?)[]
        {
            (null, null), (@"C:\", null), (@"C:\Program Files\", null), (@"C:\Windows\Installer\{1}", null),
            (null, @"C:\Windows\Installer\{1}\icon.exe"), (null, @"C:\Apps\x\app.ico"), ("relative", "app.exe")
        })
        {
            Assert.True(InstallFolder.Find(location, icon) is null, $"accepted: {location} {icon}");
        }
    }
}
