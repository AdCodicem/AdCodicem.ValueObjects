using System.Collections.Immutable;
using System.Composition;
using AdCodicem.ValueObjects.Generators.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;
using Microsoft.CodeAnalysis.Simplification;

namespace AdCodicem.ValueObjects.CodeFixes;

/// <summary>
/// Declares the hook interface of a rule written without it (<c>VO0011</c>), so that the generator runs the rule.
/// </summary>
/// <remarks>
/// <para>
/// The interface is read from the member the diagnostic is on, as the analyzer read it: <c>NormalizeValue</c> takes
/// <c>IValueObjectNormalizer&lt;T&gt;</c> over its parameter's type, or <c>IValueObjectSpanNormalizer</c> over a
/// <c>ReadOnlySpan&lt;char&gt;</c>; <c>ValidateValue</c>, <c>TryFormatValue</c> and <c>FormatValue</c> their hook over
/// their first parameter's type; <c>Pattern</c> <c>IValueObjectPatternValidator</c>; <c>Minimum</c> and
/// <c>Maximum</c> their hook over the property's type; <c>Example</c> <c>IValueObjectExample&lt;TSelf&gt;</c>.
/// </para>
/// <para>
/// The names the hooks carried before they became interfaces (<c>NormalizeCore</c>, <c>ValidateCore</c>, …) get no
/// fix: the interface would not be implemented by a member of another name. The member is renamed by its author.
/// </para>
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DeclareHookCodeFixProvider))]
[Shared]
public sealed class DeclareHookCodeFixProvider : CodeFixProvider
{
    private const string HookNamespace = "AdCodicem.ValueObjects.";

    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = [ValueObjectHookAnalyzer.UndeclaredHook.Id];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (semanticModel?.SyntaxTree.GetRoot(context.CancellationToken).FindToken(diagnostic.Location.SourceSpan.Start).Parent?
                    .FirstAncestorOrSelf<MemberDeclarationSyntax>() is not { Parent: TypeDeclarationSyntax declaration } member
                || semanticModel.GetDeclaredSymbol(member, context.CancellationToken) is not { } symbol
                || Hook(symbol, semanticModel.Compilation) is not { } hook)
            {
                continue;
            }

            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Declare {hook.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)}",
                    cancellationToken => DeclareAsync(context.Document, declaration, hook, cancellationToken),
                    equivalenceKey: nameof(DeclareHookCodeFixProvider)),
                diagnostic);
        }
    }

    /// <summary>The hook interface the member implements once declared, or <see langword="null"/> for none.</summary>
    private static INamedTypeSymbol? Hook(ISymbol member, Compilation compilation)
    {
        var value = member is IMethodSymbol { Parameters: [var first, ..] } ? first.Type : null;
        var type = (member as IPropertySymbol)?.Type;

        return (member.Name, value, type) switch
        {
            ("NormalizeValue", { } text, _) when text.ToDisplayString() == "System.ReadOnlySpan<char>"
                => Find(compilation, "IValueObjectSpanNormalizer"),
            ("NormalizeValue", { }, _) => Construct(compilation, "IValueObjectNormalizer`1", value),
            ("ValidateValue", { }, _) => Construct(compilation, "IValueObjectValidator`1", value),
            ("TryFormatValue", { }, _) => Construct(compilation, "IValueObjectFormatter`1", value),
            ("FormatValue", { }, _) => Construct(compilation, "IValueObjectStringFormatter`1", value),
            ("Pattern", _, { }) => Find(compilation, "IValueObjectPatternValidator"),
            ("Minimum", _, { }) => Construct(compilation, "IValueObjectMinimum`1", type),
            ("Maximum", _, { }) => Construct(compilation, "IValueObjectMaximum`1", type),
            ("Example", _, { }) => Construct(compilation, "IValueObjectExample`1", member.ContainingType),
            _ => null,
        };
    }

    private static INamedTypeSymbol? Find(Compilation compilation, string metadataName)
        => compilation.GetTypeByMetadataName(HookNamespace + metadataName);

    private static INamedTypeSymbol? Construct(Compilation compilation, string metadataName, ITypeSymbol? argument)
        => Find(compilation, metadataName)?.Construct(argument!);

    private static async Task<Document> DeclareAsync(
        Document document,
        TypeDeclarationSyntax declaration,
        INamedTypeSymbol hook,
        CancellationToken cancellationToken)
    {
        var editor = await DocumentEditor.CreateAsync(document, cancellationToken).ConfigureAwait(false);

        // Written fully qualified and annotated, as ListContractCodeFixProvider writes its contract, so that the
        // clean-up of the code action imports the namespace when the file lacks it, then shortens the name.
        var listed = editor.Generator.TypeExpression(hook).WithAdditionalAnnotations(Simplifier.AddImportsAnnotation);
        editor.AddInterfaceType(declaration, listed);

        return editor.GetChangedDocument();
    }
}
