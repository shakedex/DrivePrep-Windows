using System.Collections.Immutable;
using System.IO.Pipes;

namespace PrepKit.Tests;

/// <summary>The window and the helper talking over a real pipe, about simulated drives.</summary>
public sealed class HelperTests : IDisposable
{
    readonly TemporaryFolder folder = new();
    readonly ProtectedDrives list;
    readonly List<HelperNews> news = [];
    static CancellationToken Stop => TestContext.Current.CancellationToken;

    public HelperTests() => list = new ProtectedDrives(folder.File("protected.json"));
    public void Dispose() => folder.Dispose();

    static Drive Make(string id) => new(id, "T7", new(1000), "USB", new Link(5_000_000_000, false, null, "S" + id),
        [new(new("v" + id), "OLD", 'E', "NTFS", new(900), new(5), true) { IndexingOff = false }]) { Ids = ["gpt:" + id], DeviceGroup = "usb", Session = 3 };
    static HelperOrder.Prepare Erase(Drive drive) => new(drive, new(DiskFormat.Ntfs, "PROD_01", true, ["Footage", @"Footage\A"]), "FGH");

    sealed class Many(params FakeDisk[] all) : IDisks
    {
        FakeDisk? Of(string id) => all.FirstOrDefault(d => d.Now?.Id == id);
        public Drive? Read(string id) => Of(id)?.Read(id);
        public IDisk Open(string id) => (Of(id) ?? throw new PrepException(PrepError.DriveChanged)).Open(id);
    }

    static async Task<(NamedPipeServerStream Helper, NamedPipeClientStream Window)> Connected()
    {
        var name = $"DrivePrep-Test-{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(Stop), client.ConnectAsync(5000, Stop));
        return (server, client);
    }

    HelperServer Server(params FakeDisk[] disks) => new(new Many(disks), list, "1.0.0") { Pause = TimeSpan.Zero, Patience = TimeSpan.FromSeconds(5) };

    async Task Talk(HelperServer server, HelperOrders orders, Func<Drive, bool>? stayed = null)
    {
        var (helper, window) = await Connected();
        await using var a = helper;
        var serving = server.Serve(helper);
        await using (window) await HelperTalk.Run(window, orders, stayed ?? (_ => true), news.Add, Stop);
        await serving.WaitAsync(TimeSpan.FromSeconds(10), Stop);
    }

    HelperNews End(string id) => news.Single(n => n.DriveId == id && n.IsEnd);

    [Fact]
    public async Task AnOrderArrivesWholeAndItsStepsComeBackInOrder()
    {
        var disk = new FakeDisk(Make("a"));
        disk.Taken.Add('E');
        await Talk(Server(disk), new("1.0.0", [Erase(Make("a"))]));
        Assert.Equal(["lock", "clear", "unlock", "gpt", "partition", "format Ntfs PROD_01", "letter F", "allow-letter", "indexing", @"folders Footage,Footage\A"], disk.Did);
        Assert.Equal([PrepStage.Checking, PrepStage.Erasing, PrepStage.Indexing, PrepStage.Folders, PrepStage.Verifying], news.Select(n => n.Step?.Stage).OfType<PrepStage>());
        Assert.Equal("PROD_01", End("a").Done?.VolumeName);
        Assert.True(news[^1].IsEnd);
    }

    [Fact]
    public async Task OneRefusedDriveDoesNotStopTheOther()
    {
        var (bad, good) = (new FakeDisk(Make("a")), new FakeDisk(Make("b")));
        list.Protect(Make("a"));
        await Talk(Server(bad, good), new("1.0.0", [Erase(Make("a")), Erase(Make("b"))]));
        Assert.Equal(PrepError.Protected, End("a").Failed?.Error);
        Assert.Empty(bad.Did);
        Assert.NotNull(End("b").Done);
    }

    [Fact]
    public async Task ADriveUnpluggedWhileThePromptWasOpenIsNotErased()
    {
        var disk = new FakeDisk(Make("a"));   // the same drive, or an identical one, is back
        var asked = new List<string>();
        await Talk(Server(disk), new("1.0.0", [Erase(Make("a"))]), drive => { asked.Add(drive.Id); return false; });
        Assert.Equal(["a"], asked);
        Assert.Equal(PrepError.DriveChanged, End("a").Failed?.Error);
        Assert.DoesNotContain("clear", disk.Did);
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("mount")]
    [InlineData("card")]
    public async Task NothingElseIsDoneToAnUnpluggedDriveEither(string what)
    {
        var drive = Make("a") with { Volumes = [Make("a").Volumes[0], new(new("m"), "", null, "exFAT", new(50), null, true)] };
        var disk = new FakeDisk(drive);
        HelperOrder order = what switch
        {
            "rename" => new HelperOrder.Prepare(drive, new(null, "NEW", false, []), ""),
            "mount" => new HelperOrder.Mount(drive, null, "FGH"),
            _ => new HelperOrder.EjectCard(drive),
        };
        await Talk(Server(disk), new("1.0.0", [order]), _ => false);
        Assert.Equal(PrepError.DriveChanged, End("a").Failed?.Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public async Task MountAndEjectReachTheDrive()
    {
        var drive = Make("a") with { Volumes = [Make("a").Volumes[0], new(new("m"), "", null, "exFAT", new(50), null, true)] };
        var disk = new FakeDisk(drive);
        await Talk(Server(disk), new("1.0.0", [new HelperOrder.Mount(drive, new("m"), "FGH")]));
        Assert.Equal(["letter F"], disk.Did);
        disk = new FakeDisk(drive);
        news.Clear();
        await Talk(Server(disk), new("1.0.0", [new HelperOrder.EjectCard(drive)]));
        Assert.Equal(["eject-card"], disk.Did);
        Assert.NotNull(End("a").Done);
    }

    [Fact]
    public async Task AProtectedCardStays()
    {
        var disk = new FakeDisk(Make("a"));
        list.Protect(Make("a"));
        await Talk(Server(disk), new("1.0.0", [new HelperOrder.EjectCard(Make("a"))]));
        Assert.Equal(PrepError.Protected, End("a").Failed?.Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public async Task AWindowOfAnotherVersionIsRefused()
    {
        var disk = new FakeDisk(Make("a"));
        await Talk(Server(disk), new("1.0.1", [Erase(Make("a"))]));
        Assert.Equal(PrepError.Refused, End("a").Failed?.Error);
        Assert.Empty(disk.Did);
    }

    [Fact]
    public async Task TwoOrdersForOneDriveAreRefused()
    {
        var disk = new FakeDisk(Make("a"));
        var (helper, window) = await Connected();
        await using var a = helper;
        var serving = Server(disk).Serve(helper);
        var line = new MessagePipe(window);
        await line.Send(new HelperOrders("1.0.0", [Erase(Make("a")), Erase(Make("A") with { Id = "A" })]), Stop);
        Assert.Equal(PrepError.Refused, (await line.Receive<HelperNews>(Stop))?.Failed?.Error);
        window.Dispose();
        await serving;
        Assert.Empty(disk.Did);
    }

    [Fact]
    public async Task WithTheWindowGoneNoEraseBegins()
    {
        var disk = new FakeDisk(Make("a"));
        var (helper, window) = await Connected();
        await using var a = helper;
        var serving = Server(disk).Serve(helper);
        await new MessagePipe(window).Send(new HelperOrders("1.0.0", [Erase(Make("a"))]), Stop);
        window.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(10), Stop);
        Assert.DoesNotContain("clear", disk.Did);
    }

    [Fact]
    public async Task WithTheWindowGoneHalfwayTheDriveIsStillFinished()
    {
        var disk = new FakeDisk(Make("a"));
        var (helper, window) = await Connected();
        await using var a = helper;
        disk.At["gpt"] = () => { window.Dispose(); Thread.Sleep(100); };
        var serving = Server(disk).Serve(helper);
        await Assert.ThrowsAnyAsync<Exception>(() => HelperTalk.Run(window, new("1.0.0", [Erase(Make("a"))]), _ => true, news.Add, Stop));
        await serving.WaitAsync(TimeSpan.FromSeconds(10), Stop);
        Assert.Contains(@"folders Footage,Footage\A", disk.Did);
    }

    [Fact]
    public async Task AHelperThatDiesIsAnErrorAndNotAnEnd()
    {
        var (helper, window) = await Connected();
        await using var a = window;
        var talking = HelperTalk.Run(window, new("1.0.0", [Erase(Make("a"))]), _ => true, news.Add, Stop);
        Assert.NotNull(await new MessagePipe(helper).Receive<HelperOrders>(Stop));
        await new MessagePipe(helper).Send(new HelperNews("a", new(PrepStage.Erasing)), Stop);
        helper.Dispose();
        await Assert.ThrowsAsync<PrepException>(() => talking);
        Assert.DoesNotContain(news, n => n.IsEnd);
    }

    [Theory]
    [InlineData("{\"Version\":\"1.0.0\",\"Orders\":[{\"kind\":\"run\",\"Drive\":null}]}")]
    [InlineData("{\"Version\":\"1.0.0\",\"Orders\":[],\"SkipChecks\":true}")]
    [InlineData("{\"Version\":\"1.0.0\"}")]
    [InlineData("[]")]
    public async Task AnUnknownOrderIsNotUnderstood(string words)
    {
        var (helper, window) = await Connected();
        await using var a = helper;
        await using var b = window;
        var bytes = System.Text.Encoding.UTF8.GetBytes(words);
        var serving = Server().Serve(helper);   // first: a pipe takes nothing until someone reads
        await window.WriteAsync(BitConverter.GetBytes(bytes.Length), Stop);
        await window.WriteAsync(bytes, Stop);
        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => serving);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public async Task AMessageOfAnImpossibleLengthIsRefused(int length)
    {
        var (helper, window) = await Connected();
        await using var a = helper;
        await using var b = window;
        var serving = Server().Serve(helper);
        await window.WriteAsync(BitConverter.GetBytes(length), Stop);
        await Assert.ThrowsAsync<InvalidDataException>(() => serving);
    }

    [Fact]
    public async Task ADriveKeepsAllItsFactsOnTheWay()
    {
        var drive = Make("a") with
        {
            State = DriveState.ReadOnly, HasPartitionTable = false, IsFullyRead = false,
            Volumes = [new(new("x"), "שם", null, "BitLocker", new(1), null, false) { IsLocked = true, IsDenied = true, HoldsNoFiles = true, CanHaveLetter = false, LeftoverBytes = new(7) }],
        };
        using var stream = new MemoryStream();
        await new MessagePipe(stream).Send(new HelperOrders("1", [new HelperOrder.Mount(drive, new("x"), "F")]), Stop);
        stream.Position = 0;
        var back = Assert.IsType<HelperOrder.Mount>((await new MessagePipe(stream).Receive<HelperOrders>(Stop))?.Orders[0]);
        Assert.Equal(new VolumeId("x"), back.Volume);
        Assert.Equal(drive.Volumes, back.Drive.Volumes);
        Assert.True(drive.Ids.SetEquals(back.Drive.Ids));
        Assert.Equal(drive with { Volumes = [], Ids = [] }, back.Drive with { Volumes = [], Ids = [] });
    }

    [Theory]
    [InlineData]
    [InlineData("DrivePrep-0123456789abcdef0123456789abcdef")]
    [InlineData(@"..\DrivePrep-0123456789abcdef0123456789abcdef", "4")]
    [InlineData("DrivePrep-0123456789ABCDEF0123456789abcdef", "4")]
    [InlineData("DrivePrep-0123456789abcdef0123456789abcdef", "x")]
    public async Task AHelperStartedInAnyOtherWayDoesNothing(params string[] words) => Assert.Equal(2, await HelperHost.Run(words, _ => true, "1"));

    [Fact]
    public async Task AHelperStartedByAnotherProgramDoesNothing()
    {
        string? seen = null;
        var words = new[] { $"DrivePrep-{Guid.NewGuid():N}", Environment.ProcessId.ToString() };
        Assert.Equal(3, await HelperHost.Run(words, file => { seen = file; return false; }, "1"));
        Assert.Equal(Environment.ProcessPath, seen, ignoreCase: true);
    }
}
