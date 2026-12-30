namespace Frakeeper.Application;

/// <summary>A stable public error code. Paths and failures of external tools stay out of responses.</summary>
public sealed class LibraryError(string code, int status = 400) : Exception(code)
{
    public string Code { get; } = code;
    public int Status => status;
}
