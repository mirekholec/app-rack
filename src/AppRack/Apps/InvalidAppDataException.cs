namespace AppRack.Apps;

/// <summary>
/// A document that does not match the schema of its type (or whose type is not registered) was about to be stored.
/// <see cref="Data.AppDbContext"/> throws it, so no write path can store data the MCP tools could not read.
/// </summary>
public sealed class InvalidAppDataException(string address, IReadOnlyList<string> errors)
    : Exception($"Document {address} does not match its schema: {string.Join("; ", errors)}")
{
    public string Address { get; } = address;

    public IReadOnlyList<string> Errors { get; } = errors;
}
