namespace AppRack.Tests.Infrastructure;

/// <summary>Paths in the repository, found from the test output folder.</summary>
public static class Repository
{
    public static readonly string Root = FindRoot();

    public static string Source => Path.Combine(Root, "src", "AppRack");

    public static string WwwRoot => Path.Combine(Source, "wwwroot");

    public static string Schemas => Path.Combine(Source, "Apps", "Schemas");

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AppRack.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("AppRack.slnx not found above the test output folder.");
    }
}
