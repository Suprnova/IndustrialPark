using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace IndustrialParkTest.TestInfrastructure;

public class BenchmarkAndAllocationTraitConventionTests
{
    private static readonly HashSet<string> NonBenchmarkStopwatchFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowShowingTests.cs",
        "InternalEditorsAndWrappersTests.cs",
        "SharpDxCoreCollaboratorsTests.cs"
    };

    private static readonly HashSet<string> SingleCallOomGuardFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "LegacyAssetCountTests.cs",
        "AssetCSNOffsetValidationTests.cs"
    };

    private static readonly HashSet<string> InfrastructureFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "AllocationAssert.cs",
        "AllocationAssertTests.cs",
        "BenchmarkAndAllocationTraitConventionTests.cs"
    };

    private static readonly Regex AllocationAssertTokenRegex = new(@"\bAllocationAssert\b", RegexOptions.Compiled);
    private static readonly Regex GetAllocatedBytesTokenRegex = new(@"\bGetAllocatedBytesForCurrentThread\b", RegexOptions.Compiled);
    private static readonly Regex StopwatchTokenRegex = new(@"\bStopwatch\b", RegexOptions.Compiled);

    private static readonly HashSet<string> ControlFlowKeywords = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "fixed", "class", "struct", "record", "interface", "enum", "namespace"
    };

    [Fact]
    public void CiWorkflows_ExcludeBenchmarkAndAllocationTraits()
    {
        string repoRoot = FindRepositoryRoot();
        string[] workflowPaths =
        [
            Path.Combine(repoRoot, ".github", "workflows", "build.yml"),
            Path.Combine(repoRoot, ".github", "workflows", "build-release.yml")
        ];

        foreach (string workflowPath in workflowPaths)
        {
            Assert.True(File.Exists(workflowPath), $"Missing workflow file: {workflowPath}");
            string content = File.ReadAllText(workflowPath);
            Assert.Contains("-notrait \"Category=Benchmark\"", content, StringComparison.Ordinal);
            Assert.Contains("-notrait \"Category=Allocation\"", content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BenchmarkAndAllocationTests_UseUnifiedTraitsWithoutSkipOrExplicit()
    {
        Assembly assembly = typeof(BenchmarkAndAllocationTraitConventionTests).Assembly;
        int benchmarkCount = 0;
        int allocationCount = 0;
        var violations = new List<string>();

        foreach (Type type in assembly.GetTypes())
        {
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                FactAttribute factAttr = method.GetCustomAttribute<FactAttribute>();
                if (factAttr == null)
                    continue;

                var categories = GetCategoryTraits(method, type);
                bool isBenchmark = categories.Contains("Benchmark");
                bool isAllocation = categories.Contains("Allocation");

                if (isBenchmark)
                    benchmarkCount++;
                if (isAllocation)
                    allocationCount++;

                if (isBenchmark || isAllocation)
                {
                    if (!string.IsNullOrEmpty(factAttr.Skip))
                        violations.Add($"{type.Name}.{method.Name}: trait-tagged test must not set Skip (found '{factAttr.Skip}').");
                    if (factAttr.Explicit)
                        violations.Add($"{type.Name}.{method.Name}: trait-tagged test must not set Explicit = true.");
                }
            }
        }

        Assert.True(benchmarkCount >= 20, $"Expected at least 20 Benchmark-tagged tests, found {benchmarkCount}.");
        Assert.True(allocationCount >= 80, $"Expected at least 80 Allocation-tagged tests, found {allocationCount}.");
        Assert.True(violations.Count == 0, "Trait-tagged test violations:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void UntaggedTests_DoNotInvokeBenchmarkOrAllocationPassChecks()
    {
        string repoRoot = FindRepositoryRoot();
        string testProjectDir = Path.Combine(repoRoot, "IndustrialParkTest");
        var violations = new List<string>();

        foreach (string filePath in Directory.EnumerateFiles(testProjectDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(testProjectDir, filePath).Replace('\\', '/');
            if (relativePath.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string fileName = Path.GetFileName(filePath);
            if (InfrastructureFiles.Contains(fileName))
                continue;

            string raw = File.ReadAllText(filePath);
            if (!AllocationAssertTokenRegex.IsMatch(raw) &&
                !GetAllocatedBytesTokenRegex.IsMatch(raw) &&
                !StopwatchTokenRegex.IsMatch(raw))
            {
                continue;
            }

            string clean = StripCommentsAndStrings(raw);
            List<ParsedMethod> methods = ParseMethods(raw, clean);

            // Propagate helper usage transitively within the file.
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (ParsedMethod caller in methods)
                {
                    foreach (ParsedMethod helper in methods)
                    {
                        if (ReferenceEquals(caller, helper) || helper.IsTest)
                            continue;
                        if (!helper.UsesAllocationAssert && !helper.UsesGetAllocatedBytes && !helper.UsesStopwatch)
                            continue;

                        if (Regex.IsMatch(caller.CleanBody, $@"\b{Regex.Escape(helper.Name)}\s*(?:<[^>]+>)?\s*\("))
                        {
                            if (helper.UsesAllocationAssert && !caller.UsesAllocationAssert)
                            {
                                caller.UsesAllocationAssert = true;
                                changed = true;
                            }
                            if (helper.UsesGetAllocatedBytes && !caller.UsesGetAllocatedBytes)
                            {
                                caller.UsesGetAllocatedBytes = true;
                                changed = true;
                            }
                            if (helper.UsesStopwatch && !caller.UsesStopwatch)
                            {
                                caller.UsesStopwatch = true;
                                changed = true;
                            }
                        }
                    }
                }
            }

            bool allowStopwatch = NonBenchmarkStopwatchFiles.Contains(fileName);
            bool allowOomGuard = SingleCallOomGuardFiles.Contains(fileName);

            foreach (ParsedMethod method in methods)
            {
                if (!method.IsTest)
                    continue;

                if (method.UsesStopwatch && !allowStopwatch && !method.HasBenchmarkTrait)
                {
                    violations.Add($"{relativePath}:{method.StartLine} {method.Name} uses Stopwatch without [Trait(\"Category\", \"Benchmark\")].");
                }

                if (method.UsesAllocationAssert && !method.HasAllocationTrait && !method.HasBenchmarkTrait)
                {
                    violations.Add($"{relativePath}:{method.StartLine} {method.Name} uses AllocationAssert without [Trait(\"Category\", \"Allocation\")].");
                }

                if (method.UsesGetAllocatedBytes && !allowOomGuard && !method.HasAllocationTrait && !method.HasBenchmarkTrait)
                {
                    violations.Add($"{relativePath}:{method.StartLine} {method.Name} uses GC.GetAllocatedBytesForCurrentThread without [Trait(\"Category\", \"Allocation\")] or [Trait(\"Category\", \"Benchmark\")].");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Found {violations.Count} untagged benchmark/allocation test(s):\n" + string.Join("\n", violations));
    }

    private static HashSet<string> GetCategoryTraits(MethodInfo method, Type declaringType)
    {
        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Collect(MemberInfo member)
        {
            foreach (CustomAttributeData attr in member.GetCustomAttributesData())
            {
                if (attr.AttributeType != typeof(TraitAttribute))
                    continue;
                if (attr.ConstructorArguments.Count == 2 &&
                    attr.ConstructorArguments[0].Value is string key &&
                    string.Equals(key, "Category", StringComparison.OrdinalIgnoreCase) &&
                    attr.ConstructorArguments[1].Value is string value)
                {
                    categories.Add(value);
                }
            }
        }

        Collect(declaringType);
        Collect(method);
        return categories;
    }

    private static List<ParsedMethod> ParseMethods(string raw, string clean)
    {
        string[] rawLines = raw.Split('\n');
        int[] lineStarts = new int[rawLines.Length + 1];
        for (int i = 0; i < rawLines.Length; i++)
            lineStarts[i + 1] = lineStarts[i] + rawLines[i].Length + 1;

        int PosToLine(int pos)
        {
            int lo = 0, hi = rawLines.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (lineStarts[mid] <= pos) lo = mid;
                else hi = mid - 1;
            }
            return lo + 1;
        }

        var methods = new List<ParsedMethod>();
        int length = clean.Length;

        // Scan for modifier-prefixed method declarations with balanced parameter lists followed by '{'
        var modifierRegex = new Regex(
            @"(?m)^[ \t]*(?:(?:public|private|internal|protected|static|async|virtual|override|sealed|new|unsafe|extern)\s+)+",
            RegexOptions.Compiled);

        foreach (Match match in modifierRegex.Matches(clean))
        {
            int pos = match.Index + match.Length;
            // Skip return type (including tuple return types) up to method name + '('
            int parenStart = FindMethodParameterParen(clean, pos, out string methodName);
            if (parenStart < 0 || string.IsNullOrEmpty(methodName) || ControlFlowKeywords.Contains(methodName))
                continue;

            int parenEnd = FindMatchingDelimiter(clean, parenStart, '(', ')');
            if (parenEnd < 0)
                continue;

            int bodyStart = parenEnd + 1;
            while (bodyStart < length && clean[bodyStart] != '{' && clean[bodyStart] != ';' && !(clean[bodyStart] == '=' && bodyStart + 1 < length && clean[bodyStart + 1] == '>'))
                bodyStart++;

            if (bodyStart >= length || clean[bodyStart] != '{')
                continue;

            int bodyEnd = FindMatchingDelimiter(clean, bodyStart, '{', '}');
            if (bodyEnd < 0)
                continue;

            int startLine = PosToLine(match.Index);
            var attrs = new List<string>();
            int attrLine = startLine - 1;
            while (attrLine >= 1)
            {
                string trimmed = rawLines[attrLine - 1].Trim();
                if (trimmed.StartsWith('[') || trimmed.EndsWith(']') || (attrs.Count > 0 && trimmed.Length == 0) || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    if (trimmed.StartsWith('['))
                        attrs.Add(trimmed);
                    attrLine--;
                }
                else
                {
                    break;
                }
            }

            string cleanBody = clean.Substring(bodyStart, bodyEnd - bodyStart + 1);
            bool isTest = attrs.Any(a => Regex.IsMatch(a, @"^\[(Fact|Theory)\b"));
            bool hasBenchmark = attrs.Any(a => Regex.IsMatch(a, @"^\[Trait\s*\(\s*""Category""\s*,\s*""Benchmark""\s*\)\s*\]"));
            bool hasAllocation = attrs.Any(a => Regex.IsMatch(a, @"^\[Trait\s*\(\s*""Category""\s*,\s*""Allocation""\s*\)\s*\]"));

            methods.Add(new ParsedMethod
            {
                Name = methodName,
                StartLine = startLine,
                IsTest = isTest,
                HasBenchmarkTrait = hasBenchmark,
                HasAllocationTrait = hasAllocation,
                CleanBody = cleanBody,
                UsesAllocationAssert = AllocationAssertTokenRegex.IsMatch(cleanBody),
                UsesGetAllocatedBytes = GetAllocatedBytesTokenRegex.IsMatch(cleanBody),
                UsesStopwatch = StopwatchTokenRegex.IsMatch(cleanBody)
            });
        }

        return methods;
    }

    private static int FindMethodParameterParen(string clean, int start, out string methodName)
    {
        methodName = null;
        int i = start;
        int len = clean.Length;

        // Skip return type: either a tuple '(...)' or identifier/generic/array type
        while (i < len && char.IsWhiteSpace(clean[i])) i++;
        if (i >= len) return -1;

        if (clean[i] == '(')
        {
            int tupleEnd = FindMatchingDelimiter(clean, i, '(', ')');
            if (tupleEnd < 0) return -1;
            i = tupleEnd + 1;
        }
        else
        {
            // Advance past return type tokens (identifiers, '.', '<...>', '[]', '?') until the method name followed by '(' or '<...>('
            int angleDepth = 0;
            int bracketDepth = 0;
            int lastIdentStart = -1;
            int lastIdentEnd = -1;
            while (i < len)
            {
                char c = clean[i];
                if (c == '<') { angleDepth++; i++; continue; }
                if (c == '>') { if (angleDepth > 0) angleDepth--; i++; continue; }
                if (c == '[') { bracketDepth++; i++; continue; }
                if (c == ']') { if (bracketDepth > 0) bracketDepth--; i++; continue; }
                if (angleDepth > 0 || bracketDepth > 0) { i++; continue; }

                if (c == '(')
                {
                    if (lastIdentStart >= 0)
                    {
                        methodName = clean.Substring(lastIdentStart, lastIdentEnd - lastIdentStart);
                        return i;
                    }
                    return -1;
                }
                if (c == '{' || c == ';' || c == '=' || c == ')')
                    return -1;

                if (char.IsLetter(c) || c == '_')
                {
                    int idStart = i;
                    while (i < len && (char.IsLetterOrDigit(clean[i]) || clean[i] == '_')) i++;
                    lastIdentStart = idStart;
                    lastIdentEnd = i;
                    continue;
                }
                i++;
            }
            return -1;
        }

        // After tuple return type, expect method name then optional <...> then '('
        while (i < len && char.IsWhiteSpace(clean[i])) i++;
        if (i >= len || !(char.IsLetter(clean[i]) || clean[i] == '_')) return -1;
        int nameStart = i;
        while (i < len && (char.IsLetterOrDigit(clean[i]) || clean[i] == '_')) i++;
        methodName = clean.Substring(nameStart, i - nameStart);

        while (i < len && char.IsWhiteSpace(clean[i])) i++;
        if (i < len && clean[i] == '<')
        {
            int genEnd = FindMatchingDelimiter(clean, i, '<', '>');
            if (genEnd < 0) return -1;
            i = genEnd + 1;
            while (i < len && char.IsWhiteSpace(clean[i])) i++;
        }
        return i < len && clean[i] == '(' ? i : -1;
    }

    private static int FindMatchingDelimiter(string text, int openIndex, char openChar, char closeChar)
    {
        int depth = 0;
        for (int i = openIndex; i < text.Length; i++)
        {
            if (text[i] == openChar) depth++;
            else if (text[i] == closeChar)
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        int n = source.Length;
        while (i < n)
        {
            char c = source[i];
            if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                while (i < n && source[i] != '\n') { sb.Append(' '); i++; }
            }
            else if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                sb.Append("  ");
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/'))
                {
                    sb.Append(source[i] == '\n' ? '\n' : ' ');
                    i++;
                }
                if (i + 1 < n) { sb.Append("  "); i += 2; }
            }
            else if (c == '@' && i + 1 < n && source[i + 1] == '"')
            {
                sb.Append("  ");
                i += 2;
                while (i < n)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < n && source[i + 1] == '"') { sb.Append("  "); i += 2; }
                        else { sb.Append(' '); i++; break; }
                    }
                    else
                    {
                        sb.Append(source[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                }
            }
            else if (c == '"')
            {
                sb.Append(' ');
                i++;
                while (i < n)
                {
                    if (source[i] == '\\' && i + 1 < n) { sb.Append("  "); i += 2; }
                    else if (source[i] == '"') { sb.Append(' '); i++; break; }
                    else { sb.Append(source[i] == '\n' ? '\n' : ' '); i++; }
                }
            }
            else if (c == '\'')
            {
                sb.Append(' ');
                i++;
                while (i < n)
                {
                    if (source[i] == '\\' && i + 1 < n) { sb.Append("  "); i += 2; }
                    else if (source[i] == '\'') { sb.Append(' '); i++; break; }
                    else { sb.Append(' '); i++; }
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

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

    private sealed class ParsedMethod
    {
        public string Name { get; init; }
        public int StartLine { get; init; }
        public bool IsTest { get; init; }
        public bool HasBenchmarkTrait { get; init; }
        public bool HasAllocationTrait { get; init; }
        public string CleanBody { get; init; }
        public bool UsesAllocationAssert { get; set; }
        public bool UsesGetAllocatedBytes { get; set; }
        public bool UsesStopwatch { get; set; }
    }
}
