using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace IndustrialParkTest.TestInfrastructure;

public class TestSuiteLayoutGuardTests
{
    private static readonly Regex NamespaceDeclarationRegex = new(
        @"^[ \t]*namespace[ \t]+([A-Za-z_][A-Za-z0-9_.]*)[ \t]*(?:;|\{)?",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex HistoricalFileNameRegex = new(
        @"(?:Wave\d|Wave[A-Z](?:Test|Relocated)|Phase\d|Migration|Optimization|HotPath|RelocatedHelper)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> AllowedNonDomainFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "GlobalUsings.cs",
        "Properties/AssemblyInfo.cs"
    };

    [Fact]
    public void IndustrialParkTestRoot_HasNoFlatTestFiles()
    {
        string testProjectDir = Path.Combine(FindRepositoryRoot(), "IndustrialParkTest");
        Assert.True(Directory.Exists(testProjectDir), $"Expected directory to exist: {testProjectDir}");

        var rootViolations = Directory
            .EnumerateFiles(testProjectDir, "*.cs", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(name => !string.Equals(name, "GlobalUsings.cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.True(
            rootViolations.Count == 0,
            "Found flat .cs file(s) in IndustrialParkTest/ root (place tests and helpers in a domain subfolder):\n" +
            string.Join("\n", rootViolations));
    }

    [Fact]
    public void IndustrialParkTestFiles_DeclareMatchingChildNamespaces()
    {
        string testProjectDir = Path.Combine(FindRepositoryRoot(), "IndustrialParkTest");
        var violations = new List<string>();
        int checkedCount = 0;

        foreach (string filePath in Directory.EnumerateFiles(testProjectDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(testProjectDir, filePath).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath) || AllowedNonDomainFiles.Contains(relativePath))
                continue;

            string directoryPart = Path.GetDirectoryName(relativePath)?.Replace('\\', '/') ?? string.Empty;
            if (string.IsNullOrEmpty(directoryPart))
            {
                violations.Add($"{relativePath}: must be placed inside a domain subfolder.");
                continue;
            }

            string expectedNamespace = "IndustrialParkTest." + directoryPart.Replace('/', '.');
            string source = File.ReadAllText(filePath);
            List<string> declaredNamespaces = NamespaceDeclarationRegex
                .Matches(source)
                .Select(m => m.Groups[1].Value)
                .ToList();

            checkedCount++;
            if (declaredNamespaces.Count != 1 || !string.Equals(declaredNamespaces[0], expectedNamespace, StringComparison.Ordinal))
            {
                string found = declaredNamespaces.Count == 0 ? "<none>" : string.Join(", ", declaredNamespaces);
                violations.Add($"{relativePath}: expected '{expectedNamespace}', found '{found}'.");
            }
        }

        Assert.True(checkedCount >= 350, $"Expected at least 350 domain-organized C# files in IndustrialParkTest/, checked {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Found {violations.Count} namespace mismatch(es) in IndustrialParkTest/:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void IndustrialParkTestFiles_UseDomainBasedNamesInsteadOfHistoricalPassNames()
    {
        string testProjectDir = Path.Combine(FindRepositoryRoot(), "IndustrialParkTest");
        var violations = new List<string>();

        foreach (string filePath in Directory.EnumerateFiles(testProjectDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(testProjectDir, filePath).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath) || AllowedNonDomainFiles.Contains(relativePath))
                continue;

            string fileName = Path.GetFileNameWithoutExtension(filePath);
            if (HistoricalFileNameRegex.IsMatch(fileName))
            {
                violations.Add($"{relativePath}: rename to a domain-based name instead of a historical wave/phase/migration/optimization name.");
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Found {violations.Count} historical-named file(s) in IndustrialParkTest/:\n" + string.Join("\n", violations));
    }

    private static bool IsBuildArtifactPath(string relativePath) =>
        relativePath.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
        relativePath.Contains("/obj/", StringComparison.OrdinalIgnoreCase);

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IndustrialPark.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate IndustrialPark.sln above '{AppContext.BaseDirectory}'.");
    }
}
