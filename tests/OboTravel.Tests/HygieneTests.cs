namespace OneBookingOnline.OboTravel.Tests;

/// <summary>Checks of the repository itself.</summary>
public sealed class HygieneTests
{
    private static readonly string Root = FindRoot();

    private static readonly HashSet<string> Skipped = [".git", "bin", "obj", "TestResults", ".vs"];

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OboTravel.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("the repository root was not found");
    }

    private static IEnumerable<string> RepoFiles(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            yield return file;
        }

        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            if (!Skipped.Contains(Path.GetFileName(sub)))
            {
                foreach (var file in RepoFiles(sub))
                {
                    yield return file;
                }
            }
        }
    }

    private static string Rel(string path) => Path.GetRelativePath(Root, path);

    [Fact]
    public void RequiredFilesExist()
    {
        foreach (var name in new[]
                 {
                     "README.md", "LICENSE", "SECURITY.md", "CHANGELOG.md", ".gitignore", ".github/workflows/tests.yml",
                     "Directory.Build.props", "src/OboTravel/OboTravel.csproj", "src/OboTravel/packages.lock.json",
                     "tests/OboTravel.Tests/packages.lock.json", "src/OboTravel/packages.net8.lock.json", "Directory.Build.targets",
                     "samples/Quickstart/Program.cs", "samples/LiveSearch/Program.cs",
                     "src/OboTravel.Extensions.DependencyInjection/OboTravel.Extensions.DependencyInjection.csproj",
                     "src/OboTravel.Extensions.DependencyInjection/packages.lock.json",
                     "src/OboTravel.Extensions.DependencyInjection/packages.net8.lock.json",
                     "samples/WeekendsApi/WeekendsApi.csproj", "samples/WeekendsApi/Program.cs", "samples/WeekendsApi/README.md",
                     "samples/WeekendsApi/packages.lock.json", "samples/WeekendsApi/packages.net8.lock.json",
                 })
        {
            Assert.True(File.Exists(Path.Combine(Root, name)), $"missing {name}");
        }

        var license = File.ReadAllText(Path.Combine(Root, "LICENSE"));
        Assert.StartsWith("MIT License", license);
        Assert.Contains("Copyright (c) 2026 One Booking Online", license);
    }

    [Fact]
    public void NoLongDashesOrEmoji()
    {
        var files = RepoFiles(Root).ToList();
        Assert.True(files.Count > 25, $"only {files.Count} files found");
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains('\u2013') || text.Contains('\u2014'), $"{Rel(file)} contains an en or em dash");
            for (var i = 0; i < text.Length; i++)
            {
                var cp = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                    ? char.ConvertToUtf32(text[i], text[i + 1])
                    : text[i];
                Assert.False(
                    cp is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF or 0xFE0F,
                    $"{Rel(file)} contains an emoji");
            }
        }
    }

    [Fact]
    public void LibraryAndSampleCodeNeverWaits()
    {
        var code = new[] { "src", "samples/WeekendsApi" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(Root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        Assert.True(code.Count >= 8, $"only {code.Count} code files checked");
        Assert.Contains(code, f => f.EndsWith("OboTravelServiceCollectionExtensions.cs", StringComparison.Ordinal));
        Assert.Contains(code, f => f.EndsWith("WeekendsEndpoint.cs", StringComparison.Ordinal));
        foreach (var file in code)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Task.Delay", text);
            Assert.DoesNotContain("Thread.Sleep", text);
        }
    }

    [Fact]
    public void ReadmeLinksAtMostThreeTimesToTheSite()
    {
        var readme = File.ReadAllText(Path.Combine(Root, "README.md"));
        var count = System.Text.RegularExpressions.Regex.Matches(readme, @"onebookingonline\.com").Count;
        Assert.True(count <= 3, $"README names the site {count} times, at most 3");
    }

    [Fact]
    public void TheWorkflowRunsOnPushAndPullRequestOnly()
    {
        var workflow = File.ReadAllText(Path.Combine(Root, ".github/workflows/tests.yml"));
        Assert.DoesNotContain("schedule", workflow);
        Assert.DoesNotContain("cron", workflow);
        foreach (var want in new[]
                 {
                     "push:", "pull_request:", "contents: read", "actions/checkout@v5",
                     "mcr.microsoft.com/dotnet/sdk:8.0", "mcr.microsoft.com/dotnet/sdk:9.0",
                     "dotnet restore --locked-mode", "dotnet build -c Release --no-restore", "dotnet test -c Release --no-build",
                 })
        {
            Assert.Contains(want, workflow);
        }
    }

    [Fact]
    public void TheLiveSampleSaysItIsRunByHandOnly()
    {
        var first = File.ReadLines(Path.Combine(Root, "samples/LiveSearch/Program.cs")).First();
        Assert.Equal("// Run this by hand only: it is a live price search and counts against the live limits.", first);
    }

    [Fact]
    public void TheWeekendsApiSampleSaysItIsRunByHandOnly()
    {
        var first = File.ReadLines(Path.Combine(Root, "samples/WeekendsApi/Program.cs")).First();
        Assert.Equal("// Run this by hand only (dotnet run). Every request to /weekends/{city} that is not", first);
        Assert.Contains("dotnet run", File.ReadAllText(Path.Combine(Root, "samples/WeekendsApi/README.md")));
    }

    [Fact]
    public void TheCoreLibraryHasNoPackageDependency()
    {
        var project = File.ReadAllText(Path.Combine(Root, "src/OboTravel/OboTravel.csproj"));
        Assert.DoesNotContain("PackageReference", project);
        var extension = File.ReadAllText(Path.Combine(
            Root, "src/OboTravel.Extensions.DependencyInjection/OboTravel.Extensions.DependencyInjection.csproj"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(extension, "PackageReference"));
        Assert.Contains("""Include="Microsoft.Extensions.DependencyInjection.Abstractions" Version="[8.0.2]" """, extension);
        Assert.DoesNotContain("PackageReference", File.ReadAllText(Path.Combine(Root, "samples/WeekendsApi/WeekendsApi.csproj")));
    }
}
