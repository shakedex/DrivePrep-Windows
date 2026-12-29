namespace DrivePrep.Tests;

/// <summary>Simulated drives.</summary>
static class Make
{
    public const long TB = 1_000_000_000_000;
    public const long GB = 1_000_000_000;

    public static Volume Volume(string name = "A", long? used = 0, char? letter = 'E', string filesystem = "exFAT", string? id = null, long size = TB) =>
        new(new(id ?? "volume-" + name), name, letter, filesystem, new(size), used is { } bytes ? new(bytes) : null, Writable: letter is not null);

    public static Drive Drive(string id = "disk9", string? serial = "A", long size = TB, params Volume[] volumes) =>
        new(id, "Test SSD", new(size), "USB", new Link(10_000_000_000, Serial: serial), [.. volumes]);

    public static DriveItem Item(params Volume[] volumes) => new(Drive(volumes: volumes));
}
