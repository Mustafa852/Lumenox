using ControlCenter.Core.Computer;
using ControlCenter.Core.Models;

namespace ControlCenter.Tests;

internal sealed class ComputerTests : IDisposable
{
    private readonly TempFolder _folder = new();

    private static ComputerFacts Desktop => FakeComputer.Desktop;

    private static PartCard Card(ComputerFacts facts, ComputerPart part, OnlineAnswers? answers = null) =>
        ComputerReport.Build(facts, answers).First(card => card.Part == part);

    private static OnlineAnswers Answers(params OfferedDriver[] offers) => new()
    {
        CheckedAt = DateTimeOffset.Now,
        WindowsUpdate = offers.ToList(),
        Programs = [],
        Nvidia = { ["NVIDIA GeForce RTX 3050"] = new LatestDriver("610.10", null, "https://www.nvidia.com/x") },
        AmdChipsets = { ["B550"] = new LatestDriver("8.11.26.148", null, "https://www.amd.com/x") }
    };

    private OnlineChecker Checker(FakeComputer sources, INvidiaDrivers? nvidia = null, TimeSpan? timeout = null) =>
        new(nvidia ?? sources, sources, sources, sources, sources, Path.Combine(_folder.Path, "online.json"), timeout);

    [Test]
    public void Nvidia_versions_are_read_from_the_windows_number()
    {
        Assert.Equal("621.47", HardwareNames.NvidiaVersion("32.0.16.2147"));
        Assert.Equal("536.23", HardwareNames.NvidiaVersion("31.0.15.3623"));
        Assert.Equal("500.07", HardwareNames.NvidiaVersion("31.0.15.7"));
        Assert.Equal(null, HardwareNames.NvidiaVersion("unknown"));
        Assert.Equal(null, HardwareNames.NvidiaVersion("32.0.x.2147"));
    }

    [Test]
    public void Chipsets_are_found_in_board_names_only_for_amd()
    {
        foreach (var (board, expected) in new[]
        {
            ("B550M PRO-VDH (MS-7C95)", "am4 B550"), ("ROG STRIX X670E-E GAMING WIFI", "am5 X670E"), ("B650 AORUS ELITE AX", "am5 B650"),
            ("X570S TORPEDO MAX", "am4 X570"), ("PRIME A520M-K", "am4 A520"), ("Z790 TOMAHAWK", ""), ("AB5500", "")
        })
        {
            var found = HardwareNames.AmdChipset(Desktop with { Board = new BoardFacts("x", board) });
            Assert.Equal(expected, found is var (socket, chipset) ? $"{socket} {chipset}" : "");
        }

        Assert.Equal(null, HardwareNames.AmdChipset(Desktop with { Processor = new ProcessorFacts("Intel Core i5", 6, 12, 12) }));
    }

    [Test]
    public void Kit_speeds_come_only_from_known_part_numbers()
    {
        foreach (var (part, speed) in new (string?, int?)[]
        {
            ("F4-3600C18-8GTZR", 3600), ("F5-6000J3038F16GX2-TZ5NR", 6000), ("CMK16GX4M2B3200C16", 3200), ("CMK32GX5M2B6000C30", 6000),
            ("KF432C16BB/8", 3200), ("KF560C36BBE2-16", 6000), ("M378A1K43CB2-CTD", null), ("8ATF1G64AZ-3G2E1", null), ("", null), (null, null)
        })
        {
            Assert.Equal(speed, HardwareNames.KitSpeed(part));
        }
    }

    [Test]
    public void Support_pages_are_always_official_addresses()
    {
        Assert.Equal("https://www.msi.com/Motherboard/B550M-PRO-VDH/support", HardwareNames.SupportPage(Desktop));
        var odd = Desktop with { Board = new BoardFacts("ASUSTeK COMPUTER INC.", "X/../../evil?a=b#c") };
        Assert.True(new Uri(HardwareNames.SupportPage(odd)!).Host == "www.asus.com");
        Assert.True(!HardwareNames.SupportPage(odd)!.Contains("evil?", StringComparison.Ordinal));
        Assert.Equal(null, HardwareNames.SupportPage(Desktop with { Board = new BoardFacts("Nobody", "X1") }));
    }

    [Test]
    public void Nvidia_products_must_match_exactly()
    {
        const string series = """
            <LookupValueSearch><LookupValues>
              <LookupValue ParentID="1"><Name>GeForce 16 Series</Name><Value>112</Value></LookupValue>
              <LookupValue ParentID="1"><Name>GeForce GTX 16 Series (Notebooks)</Name><Value>115</Value></LookupValue>
            </LookupValues></LookupValueSearch>
            """;
        const string products = """
            <?xml version="1.0" encoding="UTF-8"?><LookupValueSearch><LookupValues>
              <LookupValue ParentID="112"><Name>GeForce GTX 1650</Name><Value>897</Value></LookupValue>
              <LookupValue ParentID="115"><Name>GeForce GTX 1650</Name><Value>898</Value></LookupValue>
              <LookupValue ParentID="120"><Name>GeForce RTX 3050</Name><Value>975</Value></LookupValue>
              <LookupValue ParentID="127"><Name>NVIDIA GeForce RTX 4070 Ti</Name><Value>1001</Value></LookupValue>
            </LookupValues></LookupValueSearch>
            """;
        Assert.Equal<int?>(975, NvidiaDriverClient.FindProduct("NVIDIA GeForce RTX 3050", false, series, products));
        Assert.Equal<int?>(1001, NvidiaDriverClient.FindProduct("NVIDIA GeForce RTX 4070 Ti", false, series, products));
        Assert.Equal<int?>(897, NvidiaDriverClient.FindProduct("NVIDIA GeForce GTX 1650", false, series, products));
        Assert.Equal<int?>(898, NvidiaDriverClient.FindProduct("NVIDIA GeForce GTX 1650", true, series, products));
        Assert.Equal<int?>(null, NvidiaDriverClient.FindProduct("NVIDIA GeForce RTX 3050 6GB", false, series, products));
    }

    [Test]
    public void Nvidia_answers_are_checked_before_use()
    {
        static string Json(string success, string version, string page) =>
            $$"""{ "Success":"1", "IDS":[{ "downloadInfo":{ "Success":"{{success}}", "Version":"{{version}}", "ReleaseDateTime":"Tue Dec 01, 2026", "DetailsURL":"{{page}}" } }] }""";
        var driver = NvidiaDriverClient.ParseAnswer(Json("1", "621.47", "https://www.nvidia.com/en-us/drivers/details/288950/"));
        Assert.Equal(new LatestDriver("621.47", new DateOnly(2026, 12, 1), "https://www.nvidia.com/en-us/drivers/details/288950/"), driver);
        foreach (var page in new[] { "https://evil.example/x", "http://www.nvidia.com/x", "file:///c:/x.exe" })
        {
            Assert.Equal("https://www.nvidia.com/Download/index.aspx", NvidiaDriverClient.ParseAnswer(Json("1", "621.47", page)).Page);
        }

        foreach (var bad in new[] { Json("0", "", ""), Json("1", "soon", ""), "{}", "<html>" })
        {
            try
            {
                NvidiaDriverClient.ParseAnswer(bad);
            }
            catch (Exception)
            {
                continue;
            }

            throw new InvalidOperationException("accepted: " + bad);
        }
    }

    [Test]
    public async Task Amd_versions_are_read_for_the_right_windows()
    {
        const string page = """
            <script>var x = "Windows 11 - 64-Bit Edition AMD Chipset Drivers Revision Number 9.9.9.9";</script>
            <h3>Windows 11 - 64-Bit Edition</h3><div>AMD Chipset Drivers</div><b>Revision Number</b> <i>8.11.26.148</i>
            <p>File Size</p>79 MB <p>Release Date</p><time>2026-12-03</time>
            <h3>Windows 10 - 64-Bit Edition</h3><div>AMD Chipset&nbsp;Drivers</div><b>Revision Number</b><i>7.01.02.003</i>
            """;
        Assert.Equal(("8.11.26.148", (DateOnly?)new DateOnly(2026, 12, 3)), AmdChipsetClient.Parse(page, 26100));
        Assert.Equal("7.01.02.003", AmdChipsetClient.Parse(page, 19045).Version);
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => AmdChipsetClient.Parse("<html>maintenance</html>", 26100)));
    }

    [Test]
    public void Winget_rows_are_read_whatever_the_language()
    {
        const string output = "   - \r\nAd                                            Kimlik                          Sürüm             Kullanılabilir\r\n"
            + "------------------------------------------------------------------------------------------------\r\n"
            + "7-Zip 26.06 (x64)                             7zip.7zip                       26.06             26.07\r\n"
            + "Microsoft .NET Framework 4.8.1 Targeting Pack Microsoft.WindowsSDK.10.0.28000 < 10.0.28000.1721 10.0.28000.3231\r\n"
            + "Visual Studio Derleme Araçları 2022           Microsoft.VisualStudio.2022.BuildTools 17.14.45   17.14.47\r\n"
            + "27 yükseltme kullanılabilir durumda.\r\n"
            + "1 package(s) have version numbers that cannot be determined. Use --include-unknown to see all results.\r\n";
        Assert.Sequence(
            [
                new ProgramUpdate("7-Zip 26.06 (x64)", "7zip.7zip", "26.06", "26.07"),
                new ProgramUpdate("Microsoft .NET Framework 4.8.1 Targeting Pack", "Microsoft.WindowsSDK.10.0.28000", "< 10.0.28000.1721", "10.0.28000.3231"),
                new ProgramUpdate("Visual Studio Derleme Araçları 2022", "Microsoft.VisualStudio.2022.BuildTools", "17.14.45", "17.14.47")
            ],
            WingetTable.Parse(output));
        Assert.Equal(0, WingetTable.Parse("An unexpected error occurred.").Count);
    }

    [Test]
    public void Nothing_unchecked_is_ever_called_up_to_date()
    {
        // No answers at all, sources that failed, and a computer that could not be read.
        foreach (var (facts, answers) in new (ComputerFacts, OnlineAnswers?)[]
        {
            (Desktop, null), (Desktop, new OnlineAnswers()), (Desktop, new OnlineAnswers { CheckedAt = DateTimeOffset.Now }),
            (new ComputerFacts(), null), (new ComputerFacts(), new OnlineAnswers { CheckedAt = DateTimeOffset.Now })
        })
        {
            var cards = ComputerReport.Build(facts, answers);
            Assert.False(cards.Any(card => card.State is PartState.UpToDate or PartState.UpdateAvailable));
            Assert.Equal(Enum.GetValues<ComputerPart>().Length, cards.Select(card => card.Part).Distinct().Count());
        }

        Assert.True(ComputerReport.Build(new ComputerFacts(), Answers()).All(card => card.Part == ComputerPart.Programs || card.State == PartState.Unchecked));
        Assert.Equal(PartState.Unchecked, Card(Desktop, ComputerPart.Bios, Answers()).State);
    }

    [Test]
    public void Versions_are_compared_as_numbers()
    {
        Assert.Equal(PartState.UpToDate, Card(Desktop, ComputerPart.Graphics, Answers()).State);
        Assert.Equal(PartState.UpdateAvailable, Card(Desktop, ComputerPart.Chipset, Answers()).State);
        Assert.Equal(PartState.UpToDate, Card(Desktop with { ChipsetPackage = "8.11.26.148" }, ComputerPart.Chipset, Answers()).State);
        // 8.2 is older than 8.11, and a newer one than the maker lists is fine.
        Assert.Equal(PartState.UpdateAvailable, Card(Desktop with { ChipsetPackage = "8.2.1.1" }, ComputerPart.Chipset, Answers()).State);
        Assert.Equal(PartState.UpToDate, Card(Desktop with { ChipsetPackage = "9.0.0.0" }, ComputerPart.Chipset, Answers()).State);
        Assert.Equal(PartState.Unchecked, Card(Desktop with { ChipsetPackage = null }, ComputerPart.Chipset, Answers()).State);
    }

    [Test]
    public void Windows_update_offers_reach_the_right_card()
    {
        var answers = Answers(new OfferedDriver("Realtek - Net", "Net"), new OfferedDriver("Contoso - Firmware", "Firmware"), new OfferedDriver("Radeon", "Display"));
        var radeon = Desktop with { Graphics = [new GraphicsCard("AMD Radeon RX 6600", "32.0.1.1", null, 0)] };
        Assert.Equal(PartState.UpdateAvailable, Card(radeon, ComputerPart.Graphics, answers).State);
        Assert.Equal(PartState.Unchecked, Card(radeon, ComputerPart.Graphics, Answers()).State);
        Assert.Equal(PartState.UpdateAvailable, Card(Desktop, ComputerPart.Bios, answers).State);
        var drivers = Card(Desktop, ComputerPart.Drivers, answers);
        Assert.Equal(PartState.UpdateAvailable, drivers.State);
        Assert.Equal(1, drivers.Lines.Count(line => line.Key == "Computer.Offered"));
    }

    /// <summary>A Ryzen with graphics inside and a card of its own, in the order Windows listed them.</summary>
    private static readonly ComputerFacts TwoCards = Desktop with
    {
        Processor = new ProcessorFacts("AMD Ryzen 7 8845HS w/ Radeon 780M Graphics", 8, 16, 16),
        Graphics =
        [
            new GraphicsCard("AMD Radeon 780M Graphics", "32.0.11037.4004", new DateOnly(2026, 2, 1), 0)
                { DeviceId = @"PCI\VEN_1002&DEV_1900&SUBSYS_1", MemoryBytes = 2L << 30, MakerVersion = "26.2.1" },
            new GraphicsCard("NVIDIA GeForce RTX 5060 Laptop GPU", "32.0.16.2147", new DateOnly(2026, 11, 28), 0)
                { DeviceId = @"PCI\VEN_10DE&DEV_2D59&SUBSYS_2", MemoryBytes = 8L << 30 }
        ]
    };

    [Test]
    public void The_card_games_run_on_is_told_from_the_one_in_the_processor()
    {
        foreach (var card in new[] { "NVIDIA GeForce RTX 5060", "AMD Radeon RX 7600M XT", "AMD Radeon(TM) RX 6600", "Radeon RX Vega 64", "AMD Radeon VII",
            "AMD Radeon R9 380 Series", "AMD Radeon HD 7870", "Intel(R) Arc(TM) A770 Graphics", "Intel(R) Arc(TM) B580 Graphics" })
        {
            Assert.True(HardwareNames.GraphicsRank(card) == 2, card);
        }

        foreach (var inside in new[] { "AMD Radeon 780M Graphics", "AMD Radeon(TM) 890M Graphics", "AMD Radeon(TM) Graphics", "AMD Radeon(TM) RX Vega 11 Graphics",
            "AMD Radeon Vega 8 Graphics", "AMD Radeon R7 Graphics", "AMD Radeon HD 7660D", "Intel(R) UHD Graphics 770", "Intel(R) Iris(R) Xe Graphics", "Intel(R) Arc(TM) 140V GPU (16GB)" })
        {
            Assert.True(HardwareNames.GraphicsRank(inside) == 1, inside);
        }

        Assert.Equal(0, HardwareNames.GraphicsRank("Microsoft Basic Display Adapter"));
        Assert.Equal("NVIDIA GeForce RTX 5060 Laptop GPU", HardwareNames.MainCard(TwoCards.Graphics)!.Name);
        Assert.Equal(null, HardwareNames.MainCard([]));
    }

    [Test]
    public async Task A_new_card_does_not_wait_for_the_next_day()
    {
        await Checker(new FakeComputer()).CheckAsync(Desktop);
        var next = Checker(new FakeComputer());
        Assert.False(next.IsDue(DateTimeOffset.Now, Desktop));
        Assert.True(next.IsDue(DateTimeOffset.Now, TwoCards));
        await next.CheckAsync(TwoCards);
        Assert.False(next.IsDue(DateTimeOffset.Now, TwoCards));
        Assert.Equal("26.12.1", next.Answers.AmdGraphics["AMD Radeon 780M Graphics"].Version);
    }

    [Test]
    public void Load_and_heat_are_those_of_the_named_card()
    {
        static SensorReading Gpu(string card, string sensor, string type, double value) => new(card, sensor, type, value, "") { HardwareType = card[0] == 'A' ? "GpuAmd" : "GpuNvidia" };
        var snapshot = new HardwareSnapshot(DateTimeOffset.UtcNow,
        [
            Gpu("AMD Radeon 780M", "GPU Core", "Load", 3), Gpu("AMD Radeon 780M", "GPU Core", "Temperature", 91),
            Gpu("NVIDIA GeForce RTX 5060", "GPU Hot Spot", "Temperature", 83), Gpu("NVIDIA GeForce RTX 5060", "GPU Core", "Temperature", 71), Gpu("NVIDIA GeForce RTX 5060", "GPU Core", "Load", 97)
        ]) { GpuName = "NVIDIA GeForce RTX 5060" };
        Assert.Equal(97d, snapshot.GpuLoad);
        Assert.Equal(71d, snapshot.GpuTemperature);
        Assert.Equal(91d, snapshot.HottestGpuTemperature);
        Assert.Equal(null, (snapshot with { GpuName = "NVIDIA GeForce RTX 5090" }).GpuLoad);
    }

    [Test]
    public void A_driver_for_one_card_is_not_offered_to_the_other()
    {
        static OfferedDriver Offer(string title, string? hardware, DateOnly? date) => new(title, "Display", Guid.NewGuid().ToString()) { HardwareId = hardware, Date = date };
        PartCard Of(OnlineAnswers answers, string name) => ComputerReport.Build(TwoCards, answers).Single(card => card.Title.Arguments.Contains(name));
        const string radeon = "AMD Radeon 780M Graphics";

        Assert.Equal(PartState.Unchecked, Of(Answers(Offer("NVIDIA - Display - 32.0.15.1", @"pci\ven_10de&dev_2d59", new DateOnly(2026, 12, 1))), radeon).State);
        Assert.Equal(PartState.Unchecked, Of(Answers(new OfferedDriver("NVIDIA - Display", "Display")), radeon).State);
        Assert.Equal(PartState.UpdateAvailable, Of(Answers(Offer("AMD - Display", @"pci\ven_1002&dev_1900", new DateOnly(2026, 12, 1))), radeon).State);
        // Older than what is installed: neither on the card nor in the list of updates.
        var old = Answers(Offer("AMD - Display", @"pci\ven_1002&dev_1900", new DateOnly(2025, 1, 1)));
        Assert.Equal(PartState.Unchecked, Of(old, radeon).State);
        Assert.Equal(1, UpdatePlan.Build(old).Count);
        Assert.Equal(0, UpdatePlan.Build(old, TwoCards.Graphics).Count);

        var answers = Answers();
        answers.AmdGraphics[radeon] = new LatestDriver("26.12.1", new DateOnly(2026, 12, 16), "https://www.amd.com/x");
        Assert.Equal(PartState.UpdateAvailable, Of(answers, radeon).State);
        Assert.True(Of(answers, radeon).Lines.Any(line => line.Key == "Computer.BuiltIn"));
        answers.AmdGraphics[radeon] = answers.AmdGraphics[radeon] with { Version = "26.2.1" };
        Assert.Equal(PartState.UpToDate, Of(answers, radeon).State);
    }

    [Test]
    public async Task Amd_lists_a_card_by_name_and_inside_graphics_by_processor()
    {
        const string root = "https://www.amd.com/en/support/downloads/drivers.html/";
        foreach (var (card, processor, page) in new[]
        {
            ("AMD Radeon RX 7800 XT", "x", "graphics/radeon-rx/radeon-rx-7000-series/amd-radeon-rx-7800-xt.html"),
            ("AMD Radeon RX 6600", "x", "graphics/radeon-rx/radeon-rx-6000-series/amd-radeon-rx-6600.html"),
            ("AMD Radeon 780M Graphics", "AMD Ryzen 7 8845HS w/ Radeon 780M Graphics", "processors/ryzen/ryzen-8000-series/amd-ryzen-7-8845hs.html"),
            ("AMD Radeon(TM) Graphics", "AMD Ryzen 5 5600G with Radeon Graphics", "processors/ryzen/ryzen-5000-series/amd-ryzen-5-5600g.html"),
            ("AMD Radeon(TM) 890M Graphics", "AMD Ryzen AI 9 HX 370 w/ Radeon 890M", "processors/ryzen/ryzen-ai-300-series/amd-ryzen-ai-9-hx-370.html"),
            ("AMD Radeon RX 7600M XT", "AMD Ryzen 7 7840HS", null), ("AMD Radeon(TM) Graphics", "AMD Ryzen 5 PRO 5650G", null), ("NVIDIA GeForce RTX 5060", "AMD Ryzen 7 8845HS", null)
        })
        {
            Assert.Equal(page is null ? null : root + page, HardwareNames.AmdDriverPage(card, processor));
        }

        const string html = "<h2>Windows 11 - 64-Bit Edition</h2><p>Driver Auto-Detect and Install Revision Number File Size 46 MB</p>"
            + "<p>Revision Number</p><b>Adrenalin 26.12.2 Optional</b> File Size 9 MB Release Date 2026-12-28 <p>Revision Number</p> <b>Adrenalin 26.12.1 (WHQL Recommended)</b> File Size 983 MB Release Date 2026-12-16"
            + "<h2>Windows 10 - 64-Bit Edition</h2><p>Revision Number Adrenalin 25.1.1 WHQL (Recommended) Release Date 2025-01-02</p>";
        Assert.Equal(("26.12.1", (DateOnly?)new DateOnly(2026, 12, 16)), AmdGraphicsClient.Parse(html, 26100));
        Assert.Equal("25.1.1", AmdGraphicsClient.Parse(html, 19045).Version);
        await Assert.ThrowsAsync<InvalidDataException>(() => Task.Run(() => AmdGraphicsClient.Parse("<html>maintenance</html>", 26100)));
    }

    [Test]
    public void Names_nobody_filled_in_are_left_out()
    {
        Assert.Equal("Legion 5 16IRX9", HardwareNames.ModelName("LENOVO", "82XV", "Legion 5 16IRX9"));
        Assert.Equal("82XV", HardwareNames.ModelName("LENOVO", "82XV", "INVALID"));
        Assert.Equal("MS-7C95", HardwareNames.ModelName("Micro-Star", "MS-7C95", "1.0"));
        Assert.Equal(null, HardwareNames.ModelName("ASUS", "System Product Name", "System Version"));
    }

    [Test]
    public void Problems_are_found_and_come_first()
    {
        var slow = new MemoryModule(8L << 30, "DDR4", "F4-3600C18-8GTZR", 2133, 2133);
        var facts = Desktop with
        {
            Memory = [slow, slow],
            Processor = new ProcessorFacts("AMD Ryzen 5 5500", 6, 12, 8),
            SystemVolume = new VolumeFacts("C:", 50, 1000),
            Security = new SecurityFacts(false, true, null),
            Problems = [new DeviceProblem(null, 43), new DeviceProblem("Camera", 22), new DeviceProblem("Odd", 99)]
        };
        foreach (var part in new[] { ComputerPart.Memory, ComputerPart.Processor, ComputerPart.Disks, ComputerPart.Security })
        {
            Assert.Equal(PartState.Attention, Card(facts, part).State);
        }

        var first = ComputerReport.Build(facts, null)[0];
        Assert.Equal(ComputerPart.Devices, first.Part);
        Assert.Equal(2, (int)first.Title.Arguments[0]);

        Assert.Equal(PartState.Good, Card(facts with { IsLaptop = true }, ComputerPart.Memory).State);
        Assert.Equal(PartState.Good, Card(facts with { Problems = [new DeviceProblem("Camera", 22)] }, ComputerPart.Devices).State);
        Assert.Equal(PartState.Problem, Card(Desktop with { Disks = [new DiskFacts("d", DiskKind.HardDisk, DiskHealth.Warning, 1)] }, ComputerPart.Disks).State);
        Assert.Equal(PartState.Unchecked, Card(Desktop with { Disks = [new DiskFacts("d", DiskKind.HardDisk, DiskHealth.Unknown, 1)] }, ComputerPart.Disks).State);
        Assert.Equal(PartState.Problem, Card(Desktop with { Graphics = [new GraphicsCard("NVIDIA X", "1", null, 43)] }, ComputerPart.Graphics, Answers()).State);
    }

    [Test]
    public async Task Answers_last_a_day_and_survive_a_restart()
    {
        var sources = new FakeComputer();
        var checker = Checker(sources);
        var now = DateTimeOffset.Now;
        Assert.True(checker.IsDue(now));
        await checker.CheckAsync(Desktop);
        Assert.False(checker.IsDue(DateTimeOffset.Now));

        var restarted = Checker(sources);
        Assert.Equal("621.47", restarted.Answers.Nvidia["NVIDIA GeForce RTX 3050"].Version);
        Assert.Equal("26.07", restarted.Answers.Programs!.Single().Available);
        Assert.False(restarted.IsDue(DateTimeOffset.Now.AddHours(23)));
        Assert.True(restarted.IsDue(DateTimeOffset.Now.AddHours(25)));
        Assert.True(restarted.IsDue(DateTimeOffset.Now.AddDays(-3)));
    }

    [Test]
    public async Task One_source_that_fails_or_hangs_does_not_stop_the_others()
    {
        var sources = new FakeComputer();
        var checker = Checker(sources, new HangingNvidia(), TimeSpan.FromMilliseconds(300));
        await checker.CheckAsync(Desktop);
        Assert.Equal(0, checker.Answers.Nvidia.Count);
        Assert.Equal(1, checker.Answers.AmdChipsets.Count);
        Assert.Equal(PartState.Unchecked, Card(Desktop, ComputerPart.Graphics, checker.Answers).State);
        Assert.False(checker.IsDue(DateTimeOffset.Now));
        // The next start tries again.
        Assert.True(Checker(sources).IsDue(DateTimeOffset.Now));
    }

    [Test]
    public async Task A_damaged_answer_file_is_ignored()
    {
        _folder.File("online.json", "{ broken");
        var checker = Checker(new FakeComputer());
        Assert.True(checker.IsDue(DateTimeOffset.Now));
        await checker.CheckAsync(Desktop);
        Assert.True(checker.Answers.IsComplete);
    }

    private sealed class HangingNvidia : INvidiaDrivers
    {
        /// <summary>Ignores cancellation, like a stuck Windows call.</summary>
        public async Task<LatestDriver> FindAsync(string card, bool isLaptop, int windowsBuild, CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None);
            return new LatestDriver("1.1", null, "");
        }
    }

    public void Dispose() => _folder.Dispose();
}
