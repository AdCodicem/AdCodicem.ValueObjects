using System.IO;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace AdCodicem.ValueObjects.GeneratorTests;

/// <summary>
/// Runs the generator and the analyzers over every C# snippet the repository publishes: the README, the packages'
/// READMEs and the documentation site.
/// </summary>
/// <remarks>
/// <para>
/// The authoring surface is written down in several places, and a reader cannot tell that one of them has gone
/// stale. The README taught <c>private static NormalizeCore</c> for a while after hooks became interfaces: code
/// that compiles, that <c>VO0011</c> flags, and that the generator never calls. These tests are how that stops
/// happening silently.
/// </para>
/// <para>
/// A snippet in the README or the site is prose, and elides bodies on purpose. What is checked there is the
/// declaration the generator and the analyzers see — the attribute, the hook interfaces, the shape of the type
/// — with only the noise an elision makes tolerated. The agent skill moved to the AdCodicem/skills marketplace
/// (<c>plugins/dotnet/skills/value-objects/</c>), out of these tests' reach.
/// </para>
/// <para>
/// A fenced block tagged <c>csharp</c> is checked. One tagged <c>csharp skip</c> is not: wiring examples name
/// packages this test project does not reference (ASP.NET Core, EF Core, Dapper, FluentValidation, the contract
/// kit), and usage fragments are statements rather than declarations.
/// </para>
/// <para>
/// Every snippet compiles against Microsoft.Extensions.Logging.Abstractions and Microsoft.Extensions.Telemetry.Abstractions,
/// with Microsoft.Gen.Logging running, so that a <c>[LoggerMessage]</c> method the documentation shows compiles as it
/// does in a project logging through Microsoft.Extensions.Telemetry, and is held to <c>VO0045</c> and <c>VO0046</c>.
/// </para>
/// </remarks>
public sealed partial class DocumentationSnippetTests
{
    /// <summary>
    /// The compiler errors an elided snippet makes: a name the prose left out, and a body written as a comment.
    /// Everything else — a member that does not exist on a generated type, a mismatched argument — still fails.
    /// </summary>
    private static readonly string[] ElisionNoise = ["CS0103", "CS1525"];

    /// <summary>Snippets of the repository's README, the packages' READMEs and the documentation site.</summary>
    public static TheoryData<string, int> DocumentationSnippets()
        => Enumerate(
            ["README.md", "src/AdCodicem.ValueObjects/README.md", "src/PackageReadme.md", .. DocumentationSite()]);

    [Theory]
    [MemberData(nameof(DocumentationSnippets))]
    public async Task Every_snippet_in_the_documentation_declares_what_the_generator_accepts(string file, int index)
    {
        var snippet = Snippets(file)[index];

        var run = GeneratorHarness.Run(snippet, references: GeneratorHarness.LoggingReferences, withLoggingGenerator: true);

        run.Diagnostics.Should().BeEmpty(
            "the documentation must not show a declaration the generator rejects ({0}, snippet {1})", file, index);

        run.CompilationDiagnostics
            .Where(diagnostic => !ElisionNoise.Contains(diagnostic.Id, StringComparer.Ordinal))
            .Select(diagnostic => $"{diagnostic.Id}: {diagnostic.GetMessage()}")
            .Should().BeEmpty("{0}, snippet {1}", file, index);

        await AnalyzersShouldBeSilent(snippet, file, index);
    }

    /// <summary>
    /// Guards the extraction itself: a regular expression that silently stopped matching would turn every other
    /// test in this file green while checking nothing.
    /// </summary>
    [Fact]
    public void The_documentation_carries_snippets_to_check()
        => DocumentationSnippets().Should().HaveCountGreaterThan(3);

    private static async Task AnalyzersShouldBeSilent(string snippet, string file, int index)
    {
        var hooks = await RunAnalyzerAsync<ValueObjectHookAnalyzer>(snippet);
        var uninitialized = await RunAnalyzerAsync<UninitializedValueObjectAnalyzer>(snippet);
        var attributes = await RunAnalyzerAsync<ValidationAttributeAnalyzer>(snippet);
        var serializers = await RunAnalyzerAsync<SerializerContractAnalyzer>(snippet);
        var classifications = await RunAnalyzerAsync<DataClassificationAnalyzer>(snippet);
        var nonUnicode = await RunAnalyzerAsync<NonUnicodeTextAnalyzer>(snippet);

        // VO0011 is the one that matters here: a rule written without its interface compiles, never runs, and is
        // only a warning in a consumer's project. Published prose is exactly where that gets copied from, and so is a
        // [ParsesAs] or a [NotDefault] on a member it would throw for, and a serializer's contract attribute on a value
        // object. The snippets reference no third-party serializer, so a block showing one is tagged skip already;
        // [DataContract], [XmlType] and [Serializable] come with the framework. A [LoggerMessage] method that writes a
        // value object classified as personal data in clear is as easily copied, and so is Unicode = false on text its
        // rules do not hold to ASCII.
        hooks.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
        uninitialized.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
        attributes.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
        serializers.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
        classifications.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
        nonUnicode.Select(diagnostic => diagnostic.Id).Should().BeEmpty("{0}, snippet {1}", file, index);
    }

    /// <summary>
    /// Runs an analyzer over a snippet compiled as <see cref="GeneratorHarness.Run"/> compiles it here: against the
    /// logging references, with Microsoft.Gen.Logging writing the other half of a <c>[LoggerMessage]</c> method.
    /// </summary>
    private static Task<System.Collections.Immutable.ImmutableArray<Diagnostic>> RunAnalyzerAsync<TAnalyzer>(string snippet)
        where TAnalyzer : Microsoft.CodeAnalysis.Diagnostics.DiagnosticAnalyzer, new()
        => GeneratorHarness.RunAnalyzerAsync<TAnalyzer>(
            snippet,
            GeneratorHarness.LoggingReferences,
            withLoggingGenerator: true);

    private static TheoryData<string, int> Enumerate(IEnumerable<string> files)
    {
        var data = new TheoryData<string, int>();

        foreach (var file in files)
        {
            for (var index = 0; index < Snippets(file).Count; index++)
            {
                data.Add(file, index);
            }
        }

        return data;
    }

    private static IReadOnlyList<string> Snippets(string file)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), file));

        return [.. FencedBlock()
            .Matches(text)
            .Where(match => match.Groups["meta"].Value.Trim().Length == 0)
            .Select(match => match.Groups["code"].Value)];
    }

    /// <summary>
    /// The hand-written pages of the documentation site, excluding <c>docs/api/</c>: that directory is
    /// generated from XML doc comments by DocFX, its fenced blocks are member signatures rather than
    /// declarations anyone wrote, and holding generated output to the authoring rules checked here would
    /// fail the build over a signature the generator was never meant to see.
    /// </summary>
    private static IReadOnlyList<string> DocumentationSite()
    {
        var generated = Path.Combine(RepositoryRoot(), "website", "docs", "api") + Path.DirectorySeparatorChar;

        return [.. Relative(Path.Combine(RepositoryRoot(), "website", "docs"), "*.md")
            .Where(path => !Path.Combine(RepositoryRoot(), path.Replace('/', Path.DirectorySeparatorChar))
                .StartsWith(generated, StringComparison.Ordinal))];
    }

    private static IReadOnlyList<string> Relative(string directory, string pattern)
        => [.. Directory
            .EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(RepositoryRoot(), path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)];

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AdCodicem.ValueObjects.slnx")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the tests run from inside the repository");

        return directory!.FullName;
    }

    [GeneratedRegex(@"^```csharp(?<meta>[^\r\n]*)\r?\n(?<code>.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FencedBlock();
}
