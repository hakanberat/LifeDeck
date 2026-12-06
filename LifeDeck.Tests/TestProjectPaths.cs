namespace LifeDeck.Tests;

internal static class TestProjectPaths
{
    public static string ProjectRoot { get; } = FindProjectRoot();

    public static string PublishRoot =>
        Environment.GetEnvironmentVariable("LIFEDECK_PUBLISH_DIR") ??
        Path.Combine(ProjectRoot, "artifacts", "publish", "wwwroot");

    private static string FindProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LifeDeck.csproj")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate LifeDeck.csproj.");
    }
}
