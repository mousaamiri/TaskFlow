using System.Text.RegularExpressions;
using System.Xml.Linq;
using TaskFlow.Domain.Projects;

namespace TaskFlow.Architecture.Tests;

/// <summary>
/// Enforces the Clean Architecture boundaries described in docs/Architecture.fa.md: the project reference
/// graph, the namespaces each layer may import, and the rule that controllers never touch persistence or
/// Identity managers directly.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void Domain_has_no_project_references()
    {
        var references = ReadProjectReferences("src/TaskFlow.Domain/TaskFlow.Domain.csproj");

        Assert.Empty(references);
    }

    [Fact]
    public void Domain_has_no_package_references()
    {
        var path = Path.Combine(RepositoryRoot, "src", "TaskFlow.Domain", "TaskFlow.Domain.csproj");
        var document = XDocument.Load(path);

        Assert.Empty(document.Descendants("PackageReference"));
    }

    [Fact]
    public void Domain_does_not_use_forbidden_namespaces()
    {
        var forbidden = new[]
        {
            "Microsoft.",
            "System.Data",
            "System.Net",
            "MediatR",
            "FluentValidation",
            "Mapster",
            "TaskFlow.Application",
            "TaskFlow.Infrastructure",
            "TaskFlow.API",
        };

        AssertNoForbiddenNamespaces("src/TaskFlow.Domain", forbidden);
    }

    [Fact]
    public void Domain_assembly_does_not_reference_forbidden_assemblies()
    {
        var referenced = typeof(Project).Assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(referenced, name =>
            name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal)
            || name.StartsWith("MediatR", StringComparison.Ordinal)
            || name.StartsWith("FluentValidation", StringComparison.Ordinal)
            || name.StartsWith("Mapster", StringComparison.Ordinal)
            || name.StartsWith("TaskFlow.Application", StringComparison.Ordinal)
            || name.StartsWith("TaskFlow.Infrastructure", StringComparison.Ordinal)
            || name.StartsWith("TaskFlow.API", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_references_only_domain()
    {
        var references = ReadProjectReferences("src/TaskFlow.Application/TaskFlow.Application.csproj");

        Assert.Equal(new[] { "TaskFlow.Domain.csproj" }, references);
    }

    [Fact]
    public void Application_does_not_use_forbidden_namespaces()
    {
        var forbidden = new[]
        {
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Microsoft.Data.SqlClient",
            "System.Data",
            "TaskFlow.Infrastructure",
            "TaskFlow.API",
        };

        AssertNoForbiddenNamespaces("src/TaskFlow.Application", forbidden);
    }

    [Fact]
    public void Application_assembly_does_not_reference_infrastructure_or_hosting()
    {
        var referenced = typeof(TaskFlow.Application.DependencyInjection).Assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(referenced, name =>
            name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Data.SqlClient", StringComparison.Ordinal)
            || name.StartsWith("TaskFlow.Infrastructure", StringComparison.Ordinal)
            || name.StartsWith("TaskFlow.API", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_references_application_and_domain_but_not_api()
    {
        var references = ReadProjectReferences("src/TaskFlow.Infrastructure/TaskFlow.Infrastructure.csproj");

        Assert.Contains("TaskFlow.Application.csproj", references);
        Assert.Contains("TaskFlow.Domain.csproj", references);
        Assert.DoesNotContain("TaskFlow.API.csproj", references);
    }

    [Fact]
    public void Api_references_only_application_and_infrastructure()
    {
        var references = ReadProjectReferences("src/TaskFlow.API/TaskFlow.API.csproj");

        Assert.Equal(
            new[] { "TaskFlow.Application.csproj", "TaskFlow.Infrastructure.csproj" },
            references);
    }

    [Fact]
    public void Controllers_do_not_use_dbcontext_or_usermanager()
    {
        var controllerDirectory = Path.Combine(RepositoryRoot, "src", "TaskFlow.API", "Controllers");
        var files = Directory.EnumerateFiles(controllerDirectory, "*.cs", SearchOption.AllDirectories)
            .ToArray();

        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            Assert.False(
                Regex.IsMatch(source, @"\bDbContext\b|\bUserManager\b", RegexOptions.CultureInvariant),
                $"{Path.GetRelativePath(RepositoryRoot, file)} must not reference DbContext or UserManager.");
        }
    }

    [Fact]
    public void Repository_layout_contains_the_expected_layers()
    {
        Assert.True(File.Exists(Path.Combine(RepositoryRoot, "TaskFlow.sln")));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot, "src", "TaskFlow.Domain")));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot, "src", "TaskFlow.Application")));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot, "src", "TaskFlow.Infrastructure")));
        Assert.True(Directory.Exists(Path.Combine(RepositoryRoot, "src", "TaskFlow.API")));
    }

    private static void AssertNoForbiddenNamespaces(string relativeProjectDirectory, string[] forbidden)
    {
        var directory = Path.Combine(RepositoryRoot, relativeProjectDirectory);
        var files = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file))
            .ToArray();

        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            foreach (var namespaceName in ReadDeclaredNamespaces(file))
            {
                Assert.False(
                    forbidden.Any(prefix => namespaceName.StartsWith(prefix, StringComparison.Ordinal)),
                    $"{Path.GetRelativePath(RepositoryRoot, file)} uses forbidden namespace '{namespaceName}'.");
            }
        }
    }

    private static IEnumerable<string> ReadDeclaredNamespaces(string file)
    {
        foreach (var line in File.ReadLines(file))
        {
            var usingMatch = Regex.Match(
                line,
                @"^\s*(?:global\s+)?using\s+(?:static\s+)?(?<name>[A-Za-z_][\w.]*)",
                RegexOptions.CultureInvariant);
            if (usingMatch.Success)
            {
                yield return usingMatch.Groups["name"].Value;
                continue;
            }

            var namespaceMatch = Regex.Match(
                line,
                @"^\s*namespace\s+(?<name>[A-Za-z_][\w.]*)",
                RegexOptions.CultureInvariant);
            if (namespaceMatch.Success)
            {
                yield return namespaceMatch.Groups["name"].Value;
            }
        }
    }

    private static string[] ReadProjectReferences(string relativeCsprojPath)
    {
        var path = Path.Combine(RepositoryRoot, relativeCsprojPath);
        var document = XDocument.Load(path);

        return document.Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFileName(value!.Replace('\\', '/')))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsBuildOutput(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase)
            || segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TaskFlow.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate the TaskFlow repository root from the test output directory.");
    }
}
