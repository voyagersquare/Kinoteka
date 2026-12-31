namespace Kinoteka.Models;

public sealed class TrackOption
{
    public int Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsExternal { get; init; }
    public string? ExternalPath { get; init; }

    public override string ToString() => Name;
}
