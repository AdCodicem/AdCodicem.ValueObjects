using AdCodicem.ValueObjects.CodeFixes;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace AdCodicem.ValueObjects.GeneratorTests;

/// <summary>
/// The code fix that declares a value object so that the generator can reopen it: <c>partial</c> on the type
/// (<c>VO0001</c>) and on every type around it (<c>VO0009</c>), <c>readonly</c> on a struct (<c>VO0002</c>). Each fixed
/// declaration is compiled through the generator, which must accept it as written.
/// </summary>
public sealed class DeclarationCodeFixTests
{
    [Theory]
    [InlineData("public readonly struct Code;", "public readonly partial struct Code;")]
    [InlineData("public partial struct Code;", "public readonly partial struct Code;")]
    [InlineData("public struct Code;", "public readonly partial struct Code;")]
    [InlineData("struct Code;", "readonly partial struct Code;")]
    [InlineData("public ref struct Code;", "public readonly partial struct Code;")]
    [InlineData("public readonly ref partial struct Code;", "public readonly partial struct Code;")]
    [InlineData("internal ref partial struct Code;", "internal readonly partial struct Code;")]
    public async Task The_fix_declares_a_readonly_partial_struct(string declaration, string fixedDeclaration)
    {
        var fixedSource = await FixAsync($"""
            [ValueObject<string>]
            {declaration}
            """);

        Lines(fixedSource).Should().Contain(fixedDeclaration);
        ShouldCompile(fixedSource);
    }

    /// <summary>
    /// A developer may fix <c>VO0002</c> before <c>VO0001</c>: <c>readonly</c> then goes last, or takes the place of
    /// <c>ref</c>, on a struct not yet partial.
    /// </summary>
    [Theory]
    [InlineData("public struct Code;", "public readonly struct Code;")]
    [InlineData("struct Code;", "readonly struct Code;")]
    [InlineData("public ref struct Code;", "public readonly struct Code;")]
    [InlineData("public readonly ref struct Code;", "public readonly struct Code;")]
    public async Task The_readonly_fix_alone_declares_a_readonly_struct(string declaration, string fixedDeclaration)
    {
        var fixedSource = await GeneratorHarness.FixGeneratorDiagnosticsAsync<DeclarationCodeFixProvider>($"""
            [ValueObject<string>]
            {declaration}
            """, "VO0002");

        Lines(fixedSource).Should().Contain(fixedDeclaration);
    }

    /// <summary>
    /// A diagnostic whose declaration already reads as the fix would write it, or that is located outside any type, gets
    /// nothing: the fix never writes a modifier twice.
    /// </summary>
    [Theory]
    [InlineData("VO0001", "public readonly partial struct Code;", "Code;")]
    [InlineData("VO0002", "public readonly partial struct Code;", "Code;")]
    [InlineData("VO0009", "public readonly partial struct Code;", "Code;")]
    [InlineData("VO0001", "public readonly partial struct Code;", "Test;")]
    public async Task Nothing_is_offered_where_there_is_nothing_to_declare(string id, string declaration, string located)
    {
        // The generator's own descriptor, read off a declaration it reports.
        var descriptor = GeneratorHarness.Run("""
            public class Outer
            {
                [ValueObject<string>]
                public struct Code;
            }

            public class Other
            {
                [ValueObject<string>]
                public readonly struct Kept;
            }
            """).Diagnostics.First(diagnostic => diagnostic.Id == id).Descriptor;

        var titles = await GeneratorHarness.OfferedFixTitlesAsync(
            new DeclarationCodeFixProvider(),
            $"""
            [ValueObject<string>]
            {declaration}
            """,
            descriptor,
            text => new TextSpan(text.IndexOf(located, StringComparison.Ordinal), located.Length - 1));

        titles.Should().BeEmpty();
    }

    [Fact]
    public async Task The_fix_keeps_the_trivia_around_the_modifiers()
    {
        var fixedSource = await FixAsync("""
            /// <summary>A code.</summary>
            [ValueObject<string>]
            struct Code
            {
            }
            """);

        fixedSource.Should().Contain("""
            /// <summary>A code.</summary>
            [ValueObject<string>]
            readonly partial struct Code
            {
            }
            """);
        ShouldCompile(fixedSource);
    }

    [Fact]
    public async Task The_fix_declares_every_type_around_the_value_object_partial()
    {
        var fixedSource = await FixAsync("""
            public class Outer
            {
                internal sealed class Middle
                {
                    [ValueObject<string>]
                    public readonly partial struct Code;
                }
            }
            """);

        var lines = Lines(fixedSource);
        lines.Should().Contain("public partial class Outer");
        lines.Should().Contain("internal sealed partial class Middle");
        ShouldCompile(fixedSource);
    }

    [Fact]
    public async Task The_fix_declares_a_value_object_and_the_types_around_it_together()
    {
        var fixedSource = await FixAsync("""
            public class Outer
            {
                [EntityId("acc")]
                public struct AccountId;
            }
            """);

        var lines = Lines(fixedSource);
        lines.Should().Contain("public partial class Outer");
        lines.Should().Contain("public readonly partial struct AccountId;");
        ShouldCompile(fixedSource);
    }

    [Theory]
    [InlineData("public partial class Code;")]
    [InlineData("public readonly partial record struct Code;")]
    public async Task Nothing_but_partial_is_offered_for_a_class_or_a_record_struct(string declaration)
    {
        var titles = await GeneratorHarness.OfferedGeneratorFixTitlesAsync(new DeclarationCodeFixProvider(), $"""
            [ValueObject<string>]
            {declaration}
            """);

        titles.Should().ContainSingle().Which.Should().BeEmpty();
    }

    /// <summary>
    /// The generator reports the types around a value object only once its own declaration is a readonly struct, so the
    /// fix for them is offered beside the fix for <c>partial</c> alone.
    /// </summary>
    [Fact]
    public async Task The_fixes_name_what_they_declare()
    {
        var aroundTitles = await GeneratorHarness.OfferedGeneratorFixTitlesAsync(new DeclarationCodeFixProvider(), """
            public class Outer
            {
                [ValueObject<string>]
                public readonly struct Code;
            }
            """);
        var structTitles = await GeneratorHarness.OfferedGeneratorFixTitlesAsync(new DeclarationCodeFixProvider(), """
            [ValueObject<string>]
            public partial struct Code;
            """);

        aroundTitles.SelectMany(offered => offered).Should().BeEquivalentTo(
            "Declare 'Code' partial",
            "Declare every type around the value object partial");
        structTitles.SelectMany(offered => offered).Should().Equal("Declare 'Code' a readonly struct");
    }

    [Fact]
    public void The_fix_answers_the_three_diagnostics_and_fixes_all_in_one_batch()
    {
        var fix = new DeclarationCodeFixProvider();

        fix.FixableDiagnosticIds.Should().Equal("VO0001", "VO0002", "VO0009");
        fix.GetFixAllProvider().Should().BeSameAs(WellKnownFixAllProviders.BatchFixer);
    }

    private static Task<string> FixAsync(string source)
        => GeneratorHarness.FixGeneratorDiagnosticsAsync<DeclarationCodeFixProvider>(source);

    private static string[] Lines(string source)
        => [.. source.Split('\n').Select(line => line.Trim())];

    private static void ShouldCompile(string source)
    {
        var run = GeneratorHarness.Run(source);

        run.Diagnostics.Should().BeEmpty();
        run.CompilationDiagnostics.Should().BeEmpty();
    }
}
