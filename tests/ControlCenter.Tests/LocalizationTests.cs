using System.Text.RegularExpressions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.Tests;

internal sealed class LocalizationTests
{
    private static readonly Regex Literal = new(
        "\"((?:App|Welcome|Nav|Subtitle|Computer|Game|Repair|Common|Confirm|Time|Dashboard|Gauge|System|Health|Monitors|Sensor|Hardware|Fans|Processes|Startup|Cleaner|Memory|Network|Category|Tweak|Tweaks|Power|History|Settings|Update|Tray|Error|Updates|Advice|SideEffect|Crash|Search|Spoken|View)\\.[A-Za-z0-9.]*[A-Za-z0-9])\"",
        RegexOptions.Compiled);

    private static readonly Regex Markup = new(@"\{app:T ([A-Za-z0-9.]+)\}", RegexOptions.Compiled);

    /// <summary>These are WPF resource names, not text keys.</summary>
    private static readonly string[] NotText = ["App.IsPalette", "App.Accent", "App.AccentSoft", "App.OnAccent", "App.Window", "App.Leader", "App.WindowColor", "App.WindowFade", "App.Card", "App.CardRaised",
        "App.Border", "App.ButtonEdge", "App.CardEdge", "App.Foreground", "App.Muted", "App.Success", "App.Warning", "App.Danger", "App.OnDanger", "App.Track", "App.Hover", "App.Overlay", "App.Backdrop"];

    [Test]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        var turkish = Localizer.Table("tr");
        var english = Localizer.Table("en");
        Assert.Sequence(turkish.Keys.Order(), english.Keys.Order());
        foreach (var (key, text) in turkish)
        {
            Assert.False(string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(english[key]), $"empty text: {key}");
            Assert.True(Placeholders(text).SequenceEqual(Placeholders(english[key])), $"placeholders differ: {key}");
        }
    }

    [Test]
    public void Every_key_used_by_the_source_exists()
    {
        var table = Localizer.Table("tr");
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles())
        {
            var source = File.ReadAllText(file);
            var pattern = file.EndsWith(".xaml", StringComparison.Ordinal) ? Markup : Literal;
            used.UnionWith(pattern.Matches(source).Select(match => match.Groups[1].Value));
        }

        used.ExceptWith(NotText);
        Assert.True(used.Count > 100, "the source scan found almost nothing");
        var missing = used.Where(key => !table.ContainsKey(key)).ToArray();
        Assert.True(missing.Length == 0, "missing: " + string.Join(", ", missing));
    }

    [Test]
    public void Keys_built_at_run_time_exist()
    {
        var table = Localizer.Table("tr");
        var keys = new List<string>();
        foreach (var tweak in TweakCatalog.All)
        {
            keys.Add($"Tweak.{tweak.Id}.Title");
            keys.Add($"Tweak.{tweak.Id}.Body");
            if (tweak.Risk != TweakRisk.Low)
            {
                // Whoever marks a setting as risky has to say what the risk is.
                keys.Add($"Tweak.{tweak.Id}.SideEffect");
            }
        }

        keys.AddRange(Enum.GetNames<TweakFit>().Select(name => "Advice." + name));
        foreach (var kind in Enum.GetNames<CleanupCategoryKind>())
        {
            keys.Add($"Cleaner.{kind}.Title");
            keys.Add($"Cleaner.{kind}.Body");
        }

        keys.AddRange(RepairTools.All.SelectMany(tool => new[] { "Title", "When", "What", "Time", "Effect", "Start" }.Select(part => $"Repair.Tool.{tool.Id}.{part}")));
        keys.AddRange(RepairTools.All.Where(tool => tool.Id is not (RepairTools.SystemFiles or RepairTools.Network)).Select(tool => $"Repair.Tool.{tool.Id}.Done"));
        keys.AddRange(Enum.GetNames<RepairGroup>().Select(name => "Repair.Group." + name));
        keys.AddRange(Enum.GetNames<StagePart>().Select(name => "Repair.Looking." + name));
        keys.AddRange(Enum.GetNames<SystemCheck>().SelectMany(name => new[] { "Title", "Fine", "Problem" }.Select(part => $"Repair.Check.{name}.{part}")));
        keys.AddRange(Enum.GetNames<NetworkVerdict>().SelectMany(name => new[] { $"Network.Verdict.{name}.Title", $"Network.Verdict.{name}.Body" }));
        keys.AddRange(DnsServers.All.Select(provider => provider.Id).Append(DnsServers.Automatic).Select(id => "Network.Dns.About." + id));
        keys.AddRange(new[] { "Modem", "Provider", "Internet" }.SelectMany(name => new[] { "Network.Station." + name, $"Network.Station.{name}Body" }));
        keys.AddRange(Enum.GetNames<CleanupSkip>().SelectMany(name => new[] { "Cleaner.Outcome." + name, "Cleaner.Reason." + name }));
        keys.AddRange(KnownPrograms.AllKinds.Select(name => "Processes.About." + name));
        keys.AddRange(Enum.GetNames<Core.Abstractions.ProcessKind>().Select(name => "Processes.Kind." + name));
        keys.AddRange(new[] { "Great", "Good", "Attention" }.Select(name => "Dashboard.Heading." + name));
        keys.AddRange(Enum.GetNames<ComputerPart>().Select(name => "Computer.Part." + name));
        keys.AddRange(Enum.GetNames<PartState>().Select(name => "Computer.State." + name));
        keys.AddRange(Enum.GetNames<DiskKind>().Select(name => "Computer.DiskKind." + name));
        keys.AddRange(Enum.GetNames<DiskHealth>().Select(name => "Computer.DiskHealth." + name));
        keys.AddRange(ComputerReport.ExplainedCodes.Select(code => "Computer.Code." + code));
        keys.AddRange(Enum.GetNames<TweakCategory>().Select(name => "Category." + name));
        keys.AddRange(Enum.GetNames<StartupSource>().Select(name => "Startup.Source." + name));
        keys.AddRange(new[] { "Temperature", "Load", "Fan", "Clock", "Power" }.Select(name => "Sensor." + name));
        keys.AddRange(new[] { "Game", "Night", "Standard", "Custom" }.Select(name => "Monitors.Profile." + name));
        keys.AddRange(SettingsViewModel.Accents.Select(accent => "Settings.Accent." + accent.Id));
        foreach (var page in new[] { "Dashboard", "Computer", "Game", "Monitors", "Hardware", "Processes", "Startup", "Cleaner", "Network", "Repair", "Tweaks", "History", "Settings" })
        {
            keys.Add("Nav." + page);
            keys.Add("Subtitle." + page);
        }

        keys.AddRange(new[] { "Status", "Performance", "Care", "Personal" }.Select(name => "NavGroup." + name));
        foreach (var section in new[] { "Bottlenecks", "Packages", "Crashes", "Prepare", "Measure" })
        {
            keys.Add("Nav.Game." + section);
            keys.Add($"Game.{section}.Hint");
        }

        keys.AddRange(Enum.GetNames<CrashCause>().SelectMany(name => new[] { $"Crash.Cause.{name}.Title", $"Crash.Cause.{name}.Body", "Crash.Advice." + name }));
        keys.AddRange(Enum.GetNames<CrashFixKind>().SelectMany(name => new[] { $"Crash.Fix.{name}.Title", $"Crash.Fix.{name}.Body" }));
        keys.AddRange(Enum.GetNames<BottleneckKind>().Select(name => $"Game.{name}.Title"));
        keys.AddRange(Enum.GetNames<BottleneckState>().Select(name => "Game.State." + name));
        keys.AddRange(Enum.GetNames<PackageKind>().SelectMany(name => new[] { $"Game.Package.{name}.Title", $"Game.Package.{name}.Body" }));
        keys.AddRange(Enum.GetNames<MeasureKind>().SelectMany(name => new[] { $"Game.Measure.{name}.Title", $"Game.Measure.{name}.Body" }));
        keys.AddRange(Enum.GetNames<MeasureVerdict>().Where(name => name != nameof(MeasureVerdict.Incomplete)).Select(name => "Game.Measure.Verdict." + name));
        keys.AddRange(Enum.GetNames<SystemFileResult>().Select(name => "Repair.Files." + name));

        keys.AddRange(Enum.GetValues<UpdateCaution>().Where(caution => caution != UpdateCaution.None).Select(caution => "Updates.Caution." + caution));
        keys.AddRange(Enum.GetNames<UpdateOutcome>().Select(name => "Updates.State." + name));
        keys.AddRange(Enum.GetNames<WelcomeStep>().SelectMany(name => new[] { $"Welcome.{name}.Title", $"Welcome.{name}.Body", $"Welcome.{name}.Next" }));
        keys.AddRange(Enum.GetNames<CheckState>().Select(name => "Welcome.Check." + name));
        keys.AddRange(new[] { "Computer", "Displays", "Startup" }.SelectMany(name => new[] { $"Welcome.Check.{name}.Title", $"Welcome.Check.{name}.Body" }));

        var missing = keys.Where(key => !table.ContainsKey(key)).ToArray();
        Assert.True(missing.Length == 0, "missing: " + string.Join(", ", missing));
    }

    private static IEnumerable<int> Placeholders(string text) =>
        Regex.Matches(text, @"\{(\d+)").Select(match => int.Parse(match.Groups[1].Value)).Distinct().Order();

    private static IEnumerable<string> SourceFiles()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "ControlCenter.sln")))
        {
            folder = folder.Parent;
        }

        Assert.True(folder is not null, "repository root not found");
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(folder!.FullName, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{separator}obj{separator}") && !path.Contains($"{separator}bin{separator}"));
    }
}
