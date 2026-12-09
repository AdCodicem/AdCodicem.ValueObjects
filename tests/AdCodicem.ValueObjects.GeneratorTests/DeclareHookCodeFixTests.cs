using System.Collections.Immutable;
using AdCodicem.ValueObjects.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Text;

namespace AdCodicem.ValueObjects.GeneratorTests;

/// <summary>
/// The code fix that declares the hook interface of a rule written without it (<c>VO0011</c>), read from the member
/// the diagnostic is on. Each fixed declaration is analyzed again, silent, and compiled through the generator.
/// </summary>
public sealed class DeclareHookCodeFixTests
{
    [Theory]
    [InlineData(
        "public static string NormalizeValue(string value) => value.Trim();",
        "public readonly partial struct Code : IValueObjectNormalizer<string>")]
    [InlineData(
        "public static string NormalizeValue(ReadOnlySpan<char> value) => value.Trim().ToString();",
        "public readonly partial struct Code : IValueObjectSpanNormalizer")]
    [InlineData(
        "public static ValidationResult ValidateValue(in string value) => ValidationResult.Success;",
        "public readonly partial struct Code : IValueObjectValidator<string>")]
    [InlineData(
        "public static string FormatValue(in string value, ReadOnlySpan<char> format, IFormatProvider? provider) => value;",
        "public readonly partial struct Code : IValueObjectStringFormatter<string>")]
    [InlineData(
        "public static Code Example => Create(\"AB\");",
        "public readonly partial struct Code : IValueObjectExample<Code>")]
    public async Task The_fix_declares_the_hook_of_a_string_value_object(string member, string fixedDeclaration)
    {
        var fixedSource = await FixAsync($$"""
            [ValueObject<string>]
            public readonly partial struct Code
            {
                {{member}}
            }
            """);

        Lines(fixedSource).Should().Contain(fixedDeclaration);
        await ShouldBeSilentAndCompileAsync(fixedSource);
    }

    [Fact]
    public async Task The_fix_declares_a_formatter_over_the_type_of_its_value()
    {
        var fixedSource = await FixAsync("""
            [ValueObject<int>]
            public readonly partial struct Quantity
            {
                public static bool TryFormatValue(
                    in int value,
                    Span<char> destination,
                    out int charsWritten,
                    ReadOnlySpan<char> format,
                    IFormatProvider? provider)
                    => value.TryFormat(destination, out charsWritten, format, provider);
            }
            """);

        Lines(fixedSource).Should().Contain("public readonly partial struct Quantity : IValueObjectFormatter<int>");
        await ShouldBeSilentAndCompileAsync(fixedSource);
    }

    [Fact]
    public async Task The_fix_declares_each_bound_over_the_underlying_type()
    {
        var fixedSource = await FixAsync("""
            [ValueObject<int>]
            public readonly partial struct Quantity
            {
                public static int Minimum => 1;

                public static int Maximum => 99;
            }
            """);

        Lines(fixedSource).Should().Contain("public readonly partial struct Quantity : IValueObjectMinimum<int>, IValueObjectMaximum<int>");
        await ShouldBeSilentAndCompileAsync(fixedSource);
    }

    [Fact]
    public async Task The_fix_declares_the_pattern_hook_beside_an_interface_already_listed()
    {
        var fixedSource = await FixAsync("""
            [ValueObject<string>]
            public readonly partial struct Shape : IEquatable<Shape>
            {
                public static Regex Pattern { get; } = new("^[A-Z]$", RegexOptions.None, TimeSpan.FromSeconds(1));
            }
            """);

        Lines(fixedSource).Should().Contain("public readonly partial struct Shape : IEquatable<Shape>, IValueObjectPatternValidator");
        (await AnalyzeAsync(fixedSource)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_fix_imports_the_namespace_of_the_hook_when_the_file_lacks_it()
    {
        var fixedSource = await FixAsync("""
            using AdCodicem.ValueObjects.Annotations;

            namespace Shop;

            [ValueObject<string>]
            public readonly partial struct Code
            {
                public static string NormalizeValue(string value) => value.Trim();
            }
            """);

        var lines = Lines(fixedSource);
        lines.Should().Contain("using AdCodicem.ValueObjects;");
        lines.Should().Contain("public readonly partial struct Code : IValueObjectNormalizer<string>");
        await ShouldBeSilentAndCompileAsync(fixedSource);
    }

    [Fact]
    public async Task Nothing_is_offered_for_a_name_a_hook_used_to_carry()
    {
        var titles = await GeneratorHarness.OfferedFixTitlesAsync<ValueObjectHookAnalyzer>(new DeclareHookCodeFixProvider(), """
            [ValueObject<string>]
            public readonly partial struct Code
            {
                private static string NormalizeCore(string value) => value.Trim();
            }
            """);

        titles.Should().ContainSingle().Which.Should().BeEmpty();
    }

    /// <summary>
    /// A diagnostic located where no member of a type declares a hook gets nothing: outside any type, on the type
    /// itself, on a field, which implements no interface member, or on a member whose shape no hook has.
    /// </summary>
    [Theory]
    [InlineData("using System;")]
    [InlineData("Code")]
    [InlineData("Field")]
    [InlineData("ValidateValue")]
    [InlineData("NormalizeValue")]
    [InlineData("Pattern")]
    public async Task Nothing_is_offered_where_no_member_declares_a_hook(string located)
    {
        var titles = await GeneratorHarness.OfferedFixTitlesAsync(
            new DeclareHookCodeFixProvider(),
            """
            using System;
            using AdCodicem.ValueObjects;
            using AdCodicem.ValueObjects.Annotations;

            namespace Test;

            [ValueObject<string>]
            public readonly partial struct Code
            {
                public static int Field = 1;

                public static ValidationResult ValidateValue() => ValidationResult.Success;

                public static string NormalizeValue => "";

                public static string Pattern() => "";
            }
            """,
            ValueObjectHookAnalyzer.UndeclaredHook,
            text => new TextSpan(text.LastIndexOf(located, StringComparison.Ordinal), located.Length));

        titles.Should().BeEmpty();
    }

    [Fact]
    public async Task The_fix_names_the_interface_it_declares()
    {
        var titles = await GeneratorHarness.OfferedFixTitlesAsync<ValueObjectHookAnalyzer>(new DeclareHookCodeFixProvider(), """
            [ValueObject<string>]
            public readonly partial struct Code
            {
                public static ValidationResult ValidateValue(in string value) => ValidationResult.Success;
            }
            """);

        titles.Should().ContainSingle().Which.Should().Equal("Declare IValueObjectValidator<string>");
    }

    [Fact]
    public async Task Fixing_all_in_a_document_declares_each_hook()
    {
        var fixedSource = await GeneratorHarness.FixAllAsync<ValueObjectHookAnalyzer, DeclareHookCodeFixProvider>("""
            [ValueObject<string>]
            public readonly partial struct Code
            {
                public static string NormalizeValue(string value) => value.Trim();
            }

            [ValueObject<int>]
            public readonly partial struct Quantity
            {
                public static int Minimum => 1;
            }
            """);

        var lines = Lines(fixedSource);
        lines.Should().Contain("public readonly partial struct Code : IValueObjectNormalizer<string>");
        lines.Should().Contain("public readonly partial struct Quantity : IValueObjectMinimum<int>");
        await ShouldBeSilentAndCompileAsync(fixedSource);
    }

    [Fact]
    public void The_fix_answers_the_diagnostic_and_fixes_all_in_one_batch()
    {
        var fix = new DeclareHookCodeFixProvider();

        fix.FixableDiagnosticIds.Should().Equal("VO0011");
        fix.GetFixAllProvider().Should().BeSameAs(WellKnownFixAllProviders.BatchFixer);
    }

    private static Task<string> FixAsync(string source)
        => GeneratorHarness.FixAsync<ValueObjectHookAnalyzer, DeclareHookCodeFixProvider>(source);

    private static Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
        => GeneratorHarness.RunAnalyzerAsync<ValueObjectHookAnalyzer>(source);

    private static string[] Lines(string source)
        => [.. source.Split('\n').Select(line => line.Trim())];

    private static async Task ShouldBeSilentAndCompileAsync(string source)
    {
        (await AnalyzeAsync(source)).Should().BeEmpty();

        var run = GeneratorHarness.Run(source);
        run.Diagnostics.Should().BeEmpty();
        run.CompilationDiagnostics.Should().BeEmpty();
    }
}
