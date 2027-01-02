using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using IndustrialPark;
using IndustrialPark.AssetEditors;
using IndustrialPark.Scripting;
using Microsoft.CodeAnalysis;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public class NamespaceHygieneTests
{
    private static readonly Regex NamespaceDeclarationRegex = new(
        @"^[ \t]*namespace[ \t]+([A-Za-z_][A-Za-z0-9_.]*)[ \t]*(?:;|\{)?",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex TypeDeclarationRegex = new(
        @"^[ \t]*(?:(?:public|internal|private|protected|static|abstract|sealed|partial|unsafe|readonly|ref|new)\s+)*class[ \t]+([A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly HashSet<string> ExactAllowlistedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "GlobalUsings.cs",
        "Properties/InternalsVisibleTo.cs"
    };

    [Fact]
    public void IndustrialParkSourceFiles_MatchExpectedFolderNamespaces()
    {
        string repoRoot = FindRepositoryRoot();
        string projectDir = Path.Combine(repoRoot, "IndustrialPark");
        Assert.True(Directory.Exists(projectDir), $"Expected directory to exist: {projectDir}");

        var violations = new List<string>();
        int checkedCount = 0;

        foreach (string filePath in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(projectDir, filePath).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            if (ExactAllowlistedFiles.Contains(relativePath) ||
                relativePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith("Archives/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string directoryPart = Path.GetDirectoryName(relativePath)?.Replace('\\', '/') ?? string.Empty;
            string expectedNamespace = string.IsNullOrEmpty(directoryPart)
                ? "IndustrialPark"
                : "IndustrialPark." + directoryPart.Replace('/', '.');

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

        Assert.True(checkedCount >= 550, $"Expected at least 550 aligned C# files in IndustrialPark/, checked {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Found {violations.Count} namespace mismatch(es) in IndustrialPark/:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void IndustrialParkAssembly_HasNoTypesInGlobalNamespace()
    {
        Assembly assembly = typeof(Program).Assembly;
        var globalTypes = new List<string>();

        foreach (Type type in assembly.GetTypes())
        {
            if (type.IsNested ||
                type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ||
                type.Name.StartsWith("<", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.IsNullOrEmpty(type.Namespace))
            {
                globalTypes.Add(type.FullName ?? type.Name);
            }
        }

        Assert.Equal("IndustrialPark.AssetEditors", typeof(DynamicTypeDescriptor).Namespace);
        Assert.Equal("IndustrialPark.AssetEditors", typeof(FlagBitmask).Namespace);
        Assert.True(
            globalTypes.Count == 0,
            "Types declared in the global namespace:\n" + string.Join("\n", globalTypes));
    }

    [Fact]
    public void WinFormsWithResx_HaveMatchingEmbeddedResourceManifestStreams()
    {
        string repoRoot = FindRepositoryRoot();
        string projectDir = Path.Combine(repoRoot, "IndustrialPark");
        Assembly assembly = typeof(Program).Assembly;

        var manifestResources = new HashSet<string>(assembly.GetManifestResourceNames(), StringComparer.Ordinal);
        Assert.Contains("IndustrialPark.Properties.Resources.resources", manifestResources);

        var formTypesByUnmangledName = assembly
            .GetTypes()
            .Where(t => !t.IsNested && typeof(Form).IsAssignableFrom(t) && !string.IsNullOrEmpty(t.FullName))
            .ToDictionary(t => StripGenericArity(t.FullName), StringComparer.Ordinal);

        var violations = new List<string>();
        int verifiedForms = 0;

        foreach (string resxPath in Directory.EnumerateFiles(projectDir, "*.resx", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(projectDir, resxPath).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            if (string.Equals(relativePath, "Properties/Resources.resx", StringComparison.OrdinalIgnoreCase))
                continue;

            string stem = Path.GetFileNameWithoutExtension(resxPath);
            // Skip culture-specific satellite .resx files (e.g. MainForm.en-GB.resx).
            if (stem.Contains('.', StringComparison.Ordinal))
                continue;

            string pairedCsPath = Path.ChangeExtension(resxPath, ".cs");
            if (!File.Exists(pairedCsPath))
            {
                violations.Add($"{relativePath}: missing paired code-behind file '{Path.GetFileName(pairedCsPath)}'.");
                continue;
            }

            string csSource = File.ReadAllText(pairedCsPath);
            Match nsMatch = NamespaceDeclarationRegex.Match(csSource);
            Match classMatch = TypeDeclarationRegex.Match(csSource);
            if (!nsMatch.Success || !classMatch.Success)
            {
                violations.Add($"{relativePath}: could not resolve namespace/class from paired '{Path.GetFileName(pairedCsPath)}'.");
                continue;
            }

            string fullName = $"{nsMatch.Groups[1].Value}.{classMatch.Groups[1].Value}";
            if (!formTypesByUnmangledName.ContainsKey(fullName))
            {
                violations.Add($"{relativePath}: paired type '{fullName}' is not a Form subclass in IndustrialPark.dll.");
                continue;
            }

            string expectedResourceName = $"{fullName}.resources";
            if (!manifestResources.Contains(expectedResourceName))
            {
                violations.Add($"{relativePath}: missing embedded manifest stream '{expectedResourceName}'.");
                continue;
            }

            verifiedForms++;
        }

        Assert.True(verifiedForms >= 35, $"Expected at least 35 Form subclasses with .resx files, verified {verifiedForms}.");
        Assert.True(
            violations.Count == 0,
            "WinForms .resx manifest mismatches:\n" + string.Join("\n", violations));
    }

    private static string StripGenericArity(string fullName)
    {
        int tickIndex = fullName.IndexOf('`');
        return tickIndex >= 0 ? fullName[..tickIndex] : fullName;
    }

    [Fact]
    public void ScriptEditorForm_CreateScriptOptions_CompilesBaselineSnippetWithDefaultImports()
    {
        var options = ScriptEditorForm.CreateScriptOptions();
        Assert.Contains("IndustrialPark.Assets", options.Imports);
        Assert.Contains("IndustrialPark.Archives", options.Imports);
        Assert.Contains("IndustrialPark.Scripting", options.Imports);

        const string snippet = """
            Asset asset = null;
            AssetRecord record = null;
            string globalsType = nameof(ScriptGlobals);
            Log($"{asset == null}:{record == null}:{globalsType}");
            """;

        var diagnostics = ScriptEditorForm.CreateScript(snippet).Compile(TestContext.Current.CancellationToken);
        var errors = diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();

        Assert.True(
            errors.Count == 0,
            "Roslyn script compilation errors:\n" + string.Join("\n", errors));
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
