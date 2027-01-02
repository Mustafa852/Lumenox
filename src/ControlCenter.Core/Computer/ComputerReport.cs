namespace ControlCenter.Core.Computer;

public enum ComputerPart
{
    Graphics,
    Chipset,
    Bios,
    Processor,
    Memory,
    Disks,
    Drivers,
    Security,
    Devices,
    Programs
}

/// <summary>Ordered from what needs the user most to what needs nothing.</summary>
public enum PartState
{
    Problem,
    UpdateAvailable,
    Attention,

    /// <summary>A source did not answer, or none exists. Never shown as "up to date".</summary>
    Unchecked,

    /// <summary>The user has not allowed online checks.</summary>
    NotAsked,
    UpToDate,
    Good
}

/// <summary>A text key with its values. A value may be another phrase or a date.</summary>
public sealed record Phrase(string Key, params object[] Arguments);

/// <param name="Address">A web address, a Windows settings page, or a Lumenox page as "page:Cleaner".</param>
public sealed record PartLink(string TextKey, string Address);

public sealed record PartCard(
    ComputerPart Part,
    PartState State,
    Phrase Title,
    IReadOnlyList<Phrase> Lines,
    Phrase? Note = null,
    PartLink? Link = null)
{
    /// <summary>Lumenox can install what this card offers.</summary>
    public bool CanInstall { get; init; }
}

/// <summary>Turns facts and answers into one card per part. Only states what was actually read.</summary>
public static class ComputerReport
{
    /// <summary>Codes with their own explanation; others get a general one.</summary>
    public static readonly int[] ExplainedCodes = [1, 10, 12, 14, 18, 19, 22, 24, 28, 31, 32, 37, 39, 43, 45, 48, 52];

    private const int DisabledByUser = 22;
    public const double LowSpacePercent = 15;
    private static readonly PartLink WindowsUpdateLink = new("Computer.Link.WindowsUpdate", "ms-settings:windowsupdate-optionalupdates");

    /// <param name="answers">Null while the user has not allowed online checks.</param>
    public static IReadOnlyList<PartCard> Build(ComputerFacts facts, OnlineAnswers? answers)
    {
        // Nothing was asked yet: allowed, but the first answers are still on their way.
        if (answers is { CheckedAt: null })
        {
            answers = null;
        }

        var cards = new List<PartCard>();
        cards.AddRange(Graphics(facts, answers));
        cards.Add(Chipset(facts, answers));
        cards.Add(Bios(facts, answers));
        cards.Add(Processor(facts));
        cards.Add(Memory(facts));
        cards.Add(Disks(facts));
        cards.Add(Drivers(facts, answers));
        cards.Add(Security(facts));
        cards.Add(Devices(facts));
        cards.Add(Programs(answers));
        return cards.OrderBy(card => card.State).ToArray();
    }

    private static Phrase Plain(string text) => new("Computer.Plain", text);

    private static PartCard Unreadable(ComputerPart part) =>
        new(part, PartState.Unchecked, new Phrase("Computer.Part." + part), [], new Phrase("Computer.Unreadable"));

    private static Phrase Installed(string version, DateOnly? date) => date is { } day
        ? new Phrase("Computer.InstalledOn", version, day)
        : new Phrase("Computer.Installed", version);

    private static Phrase Newest(LatestDriver driver) => driver.Date is { } day
        ? new Phrase("Computer.NewestOn", driver.Version, day)
        : new Phrase("Computer.Newest", driver.Version);

    private static PartState Compare(string installed, string newest) =>
        Version.TryParse(installed, out var have) && Version.TryParse(newest, out var latest)
            ? have >= latest ? PartState.UpToDate : PartState.UpdateAvailable
            : PartState.Unchecked;

    private static IEnumerable<PartCard> Graphics(ComputerFacts facts, OnlineAnswers? answers)
    {
        if (facts.Graphics is not { Count: > 0 } cards)
        {
            return [Unreadable(ComputerPart.Graphics)];
        }

        return cards.OrderByDescending(card => HardwareNames.GraphicsRank(card.Name)).Select(card =>
        {
            var made = Card(facts, answers, card);
            Phrase[] about = HardwareNames.IsBuiltInGraphics(card.Name) ? [new Phrase("Computer.BuiltIn")]
                : card.MemoryBytes is > 0 and { } bytes ? [new Phrase("Computer.GraphicsMemory", Formatting.Bytes(bytes))] : [];
            return made with { Lines = [.. made.Lines, .. about] };
        });
    }

    private static PartCard Card(ComputerFacts facts, OnlineAnswers? answers, GraphicsCard card)
    {
        var title = Plain(card.Name);
        if (card.ErrorCode != 0)
        {
            return new PartCard(ComputerPart.Graphics, PartState.Problem, title, [Installed(card.DriverVersion, card.DriverDate)],
                Explain(card.ErrorCode), new PartLink("Computer.Link.DeviceManager", "devmgmt.msc"));
        }

        if (HardwareNames.IsNvidia(card.Name) && HardwareNames.NvidiaVersion(card.DriverVersion) is { } version)
        {
            var page = new PartLink("Computer.Link.Nvidia", "https://www.nvidia.com/Download/index.aspx");
            var installed = Installed(version, card.DriverDate);
            if (answers is null)
            {
                return new PartCard(ComputerPart.Graphics, PartState.NotAsked, title, [installed], null, page);
            }

            return answers.Nvidia.TryGetValue(card.Name, out var latest)
                ? new PartCard(ComputerPart.Graphics, Compare(version, latest.Version), title, [installed, Newest(latest)],
                    null, page with { Address = latest.Page })
                : new PartCard(ComputerPart.Graphics, PartState.Unchecked, title, [installed], new Phrase("Computer.NoAnswer", "NVIDIA"), page);
        }

        var radeon = HardwareNames.AmdDriverPage(card.Name, facts.Processor?.Name);
        var maker = HardwareNames.IsAmd(card.Name)
            ? new PartLink("Computer.Link.Amd", radeon ?? "https://www.amd.com/en/support/download/drivers.html")
            : HardwareNames.IsIntel(card.Name) ? IntelLink : null;
        var lines = new List<Phrase> { Installed(card.MakerVersion ?? card.DriverVersion, card.DriverDate) };
        var nothing = new Phrase("Computer.AskMaker");
        if (radeon is not null && answers is not null)
        {
            if (answers.AmdGraphics.TryGetValue(card.Name, out var newest))
            {
                lines.Add(Newest(newest));
                if (card.MakerVersion is { } own)
                {
                    var state = Compare(own, newest.Version);
                    // AMD itself asks owners of laptops to take the driver of the maker first.
                    return new PartCard(ComputerPart.Graphics, state, title, lines,
                        state == PartState.UpdateAvailable && facts.IsLaptop ? new Phrase("Computer.AmdLaptop") : null, maker);
                }

                nothing = new Phrase("Computer.AmdFromWindows");
            }
            else
            {
                nothing = new Phrase("Computer.NoAnswer", "AMD");
            }
        }

        // Intel offers no version that can be looked up, so only Windows Update can say there is a newer one.
        return FromWindowsUpdate(ComputerPart.Graphics, title, lines, answers,
            offer => offer.IsForCard(card) && !offer.IsOlderThan(card), PartState.Unchecked, nothing, maker);
    }

    private static PartLink IntelLink => new("Computer.Link.Intel", "https://www.intel.com/content/www/us/en/support/detect.html");

    /// <summary>"Nothing offered" is not proof of the newest version, so the caller chooses what it means.</summary>
    private static PartCard FromWindowsUpdate(ComputerPart part, Phrase title, IReadOnlyList<Phrase> lines, OnlineAnswers? answers,
        Func<OfferedDriver, bool> isMine, PartState whenNothingOffered, Phrase nothingOffered, PartLink? link)
    {
        if (answers is null)
        {
            return new PartCard(part, PartState.NotAsked, title, lines, null, link);
        }

        if (answers.WindowsUpdate is not { } offers)
        {
            return new PartCard(part, PartState.Unchecked, title, lines, new Phrase("Computer.NoAnswer", "Windows Update"), link ?? WindowsUpdateLink);
        }

        var mine = offers.Where(isMine).ToArray();
        return mine.Length == 0
            ? new PartCard(part, whenNothingOffered, title, lines, nothingOffered, link)
            : new PartCard(part, PartState.UpdateAvailable, title,
                mine.Select(offer => new Phrase("Computer.Offered", offer.Title)).Concat(lines).ToArray(), null, WindowsUpdateLink)
            {
                CanInstall = mine.Any(offer => offer.CanInstall)
            };
    }

    private static PartCard Chipset(ComputerFacts facts, OnlineAnswers? answers)
    {
        if (facts.Processor is not { } processor)
        {
            return Unreadable(ComputerPart.Chipset);
        }

        if (HardwareNames.AmdChipset(facts) is not var (socket, chipset))
        {
            return HardwareNames.IsIntel(processor.Name)
                ? new PartCard(ComputerPart.Chipset, PartState.Unchecked, new Phrase("Computer.Part.Chipset"), [],
                    new Phrase("Computer.IntelTool"), IntelLink)
                : new PartCard(ComputerPart.Chipset, PartState.Unchecked, new Phrase("Computer.Part.Chipset"),
                    facts.ChipsetPackage is { } package ? [new Phrase("Computer.Installed", package)] : [],
                    new Phrase("Computer.ChipsetUnknown"),
                    HardwareNames.IsAmd(processor.Name)
                        ? new PartLink("Computer.Link.Amd", "https://www.amd.com/en/support/download/drivers.html") : null);
        }

        var title = Plain("AMD " + chipset);
        var link = new PartLink("Computer.Link.Amd", AmdChipsetClient.PageFor(socket, chipset));
        var lines = new List<Phrase>
        {
            facts.ChipsetPackage is { } version ? new Phrase("Computer.Installed", version) : new Phrase("Computer.ChipsetMissing")
        };
        if (answers is null)
        {
            return new PartCard(ComputerPart.Chipset, PartState.NotAsked, title, lines, null, link);
        }

        if (!answers.AmdChipsets.TryGetValue(chipset, out var latest))
        {
            return new PartCard(ComputerPart.Chipset, PartState.Unchecked, title, lines, new Phrase("Computer.NoAnswer", "AMD"), link);
        }

        lines.Add(Newest(latest));
        return facts.ChipsetPackage is { } installed
            ? new PartCard(ComputerPart.Chipset, Compare(installed, latest.Version), title, lines, null, link)
            : new PartCard(ComputerPart.Chipset, PartState.Unchecked, title, lines, new Phrase("Computer.ChipsetFromWindows"), link);
    }

    private static PartCard Bios(ComputerFacts facts, OnlineAnswers? answers)
    {
        if (facts.Bios is not { } bios)
        {
            return Unreadable(ComputerPart.Bios);
        }

        var lines = new List<Phrase> { Installed(bios.Version, bios.Date) };
        if (bios.Date is { } date)
        {
            var months = (DateTime.Today.Year - date.Year) * 12 + DateTime.Today.Month - date.Month
                - (DateTime.Today.Day < date.Day ? 1 : 0);
            lines.Add(months switch
            {
                < 1 => new Phrase("Computer.BiosNew"),
                < 24 => new Phrase("Computer.BiosMonths", months),
                _ => new Phrase("Computer.BiosYears", months / 12)
            });
        }

        // Laptop makers publish firmware through Windows Update; board makers do not.
        if (answers?.WindowsUpdate?.Where(offer => offer.IsFor("Firmware")).ToArray() is { Length: > 0 } offers)
        {
            return new PartCard(ComputerPart.Bios, PartState.UpdateAvailable, Title(),
                offers.Select(offer => new Phrase("Computer.Offered", offer.Title)).Concat(lines).ToArray(), null, WindowsUpdateLink);
        }

        return new PartCard(ComputerPart.Bios, PartState.Unchecked, Title(), lines, new Phrase("Computer.BiosNote"),
            HardwareNames.SupportPage(facts) is { } page ? new PartLink("Computer.Link.Support", page) : null);

        Phrase Title() => facts.IsLaptop && facts.Model is { } model ? Plain($"{facts.Maker} {model}".Trim())
            : facts.Board is { } board ? Plain(board.Model)
            : new Phrase("Computer.Part.Bios");
    }

    private static PartCard Processor(ComputerFacts facts)
    {
        if (facts.Processor is not { } processor)
        {
            return Unreadable(ComputerPart.Processor);
        }

        var limited = processor.UsableThreads < processor.Threads;
        return new PartCard(ComputerPart.Processor, limited ? PartState.Attention : PartState.Good, Plain(processor.Name),
            [new Phrase("Computer.Cores", processor.Cores, processor.Threads)],
            limited ? new Phrase("Computer.CoreLimit", processor.UsableThreads, processor.Threads) : null);
    }

    private static PartCard Memory(ComputerFacts facts)
    {
        if (facts.Memory is not { Count: > 0 } modules)
        {
            return Unreadable(ComputerPart.Memory);
        }

        var title = Plain($"{Formatting.Bytes(modules.Sum(module => module.Bytes))} {modules[0].Generation}".Trim());
        var lines = modules.Select(module => module.RunningSpeed > 0
            ? new Phrase("Computer.Module", Formatting.Bytes(module.Bytes), module.RunningSpeed, module.PartNumber ?? string.Empty)
            : new Phrase("Computer.ModuleNoSpeed", Formatting.Bytes(module.Bytes), module.PartNumber ?? string.Empty)).ToArray();

        var (rated, running, slow) = MemorySpeed(facts)!.Value;
        return new PartCard(ComputerPart.Memory, slow ? PartState.Attention : PartState.Good, title, lines,
            slow ? new Phrase("Computer.MemorySlow", rated, running) : null);
    }

    /// <summary>All modules run at one speed, and the slowest kit decides which. A laptop often cannot run faster.</summary>
    public static (int Rated, int Running, bool IsSlow)? MemorySpeed(ComputerFacts facts)
    {
        if (facts.Memory is not { Count: > 0 } modules)
        {
            return null;
        }

        var rated = modules.Min(module => Math.Max(module.Speed, HardwareNames.KitSpeed(module.PartNumber) ?? 0));
        var running = modules.Min(module => module.RunningSpeed);
        return (rated, running, !facts.IsLaptop && running > 0 && running < rated * 0.95);
    }

    private static PartCard Disks(ComputerFacts facts)
    {
        if (facts.Disks is not { Count: > 0 } disks)
        {
            return Unreadable(ComputerPart.Disks);
        }

        var lines = disks.Select(disk => new Phrase("Computer.Disk", disk.Name, new Phrase("Computer.DiskKind." + disk.Kind),
            Formatting.Bytes(disk.Bytes), new Phrase("Computer.DiskHealth." + disk.Health))).ToList();
        var title = new Phrase("Computer.DiskCount", disks.Count);
        if (facts.SystemVolume is { } volume)
        {
            lines.Add(new Phrase("Computer.FreeSpace", volume.Name, Formatting.Bytes(volume.FreeBytes), Math.Round(volume.FreePercent)));
        }

        if (disks.Any(disk => disk.Health is DiskHealth.Warning or DiskHealth.Failing))
        {
            return new PartCard(ComputerPart.Disks, PartState.Problem, title, lines, new Phrase("Computer.DiskFailing"));
        }

        if (facts.SystemVolume is { FreePercent: < LowSpacePercent })
        {
            return new PartCard(ComputerPart.Disks, PartState.Attention, title, lines, new Phrase("Computer.DiskFull"),
                new PartLink("Computer.Link.Cleaner", "page:Cleaner"));
        }

        return new PartCard(ComputerPart.Disks, disks.All(disk => disk.Health == DiskHealth.Healthy) ? PartState.Good : PartState.Unchecked, title, lines);
    }

    private static PartCard Drivers(ComputerFacts facts, OnlineAnswers? answers)
    {
        if (facts.Drivers is not { } drivers)
        {
            return Unreadable(ComputerPart.Drivers);
        }

        return FromWindowsUpdate(ComputerPart.Drivers, new Phrase("Computer.Part.Drivers"),
            drivers.Select(driver => driver.Date is { } date
                ? new Phrase("Computer.DriverOn", driver.Name, driver.Version, date)
                : new Phrase("Computer.Driver", driver.Name, driver.Version)).ToArray(),
            answers, offer => !offer.IsFor("Display") && !offer.IsFor("Firmware"),
            PartState.Good, new Phrase("Computer.NothingOffered"), null);
    }

    private static PartCard Security(ComputerFacts facts)
    {
        if (facts.Security is not { } security)
        {
            return Unreadable(ComputerPart.Security);
        }

        bool?[] values = [security.SecureBoot, security.Tpm, security.MemoryIntegrity];
        return new PartCard(ComputerPart.Security,
            values.Contains(false) ? PartState.Attention : values.Contains(null) ? PartState.Unchecked : PartState.Good,
            new Phrase("Computer.Part.Security"),
            SecurityLines(security).Select(line => line.Text).ToArray(),
            values.Contains(false) ? new Phrase("Computer.SecurityNote") : null,
            new PartLink("Computer.Link.Security", "windowsdefender:"));
    }

    internal static IReadOnlyList<Phrase> SwitchedOff(SecurityFacts security) =>
        SecurityLines(security).Where(line => line.Value == false).Select(line => line.Text).ToArray();

    private static (bool? Value, Phrase Text)[] SecurityLines(SecurityFacts security)
    {
        static (bool?, Phrase) Line(string key, bool? value) => (value, new Phrase(key,
            new Phrase(value is null ? "Computer.StateUnknown" : value.Value ? "Computer.StateOn" : "Computer.StateOff")));
        return
        [
            Line("Computer.SecureBoot", security.SecureBoot),
            Line("Computer.Tpm", security.Tpm),
            Line("Computer.MemoryIntegrity", security.MemoryIntegrity)
        ];
    }

    private static PartCard Devices(ComputerFacts facts)
    {
        if (facts.Problems is not { } problems)
        {
            return Unreadable(ComputerPart.Devices);
        }

        var broken = Broken(problems).Count;
        return new PartCard(ComputerPart.Devices, broken > 0 ? PartState.Problem : PartState.Good,
            broken > 0 ? new Phrase("Computer.DeviceCount", broken) : new Phrase("Computer.DevicesFine"),
            problems.Select(Describe).ToArray(),
            null, problems.Count > 0 ? new PartLink("Computer.Link.DeviceManager", "devmgmt.msc") : null);
    }

    /// <summary>A device somebody switched off on purpose is listed, but it is not a fault.</summary>
    internal static IReadOnlyList<DeviceProblem> Broken(IEnumerable<DeviceProblem> problems) =>
        problems.Where(problem => problem.Code != DisabledByUser).ToArray();

    internal static Phrase Describe(DeviceProblem problem) => new("Computer.Device",
        problem.Name is { } name ? name : new Phrase("Computer.DeviceUnnamed"), Explain(problem.Code));

    private static Phrase Explain(int code) => ExplainedCodes.Contains(code)
        ? new Phrase("Computer.Code." + code)
        : new Phrase("Computer.Code.Other", code);

    private static PartCard Programs(OnlineAnswers? answers)
    {
        var title = new Phrase("Computer.Part.Programs");
        return answers switch
        {
            null => new PartCard(ComputerPart.Programs, PartState.NotAsked, title, []),
            { Programs: null } => new PartCard(ComputerPart.Programs, PartState.Unchecked, title, [], new Phrase("Computer.NoAnswer", "winget")),
            { Programs.Count: 0 } => new PartCard(ComputerPart.Programs, PartState.Good, title, [], new Phrase("Computer.ProgramsFine")),
            _ => new PartCard(ComputerPart.Programs, PartState.UpdateAvailable, new Phrase("Computer.ProgramCount", answers.Programs.Count),
                answers.Programs.Select(program => new Phrase("Computer.Program", program.Name, program.Installed, program.Available)).ToArray(),
                new Phrase("Computer.ProgramsNote"))
            {
                CanInstall = true
            }
        };
    }
}
