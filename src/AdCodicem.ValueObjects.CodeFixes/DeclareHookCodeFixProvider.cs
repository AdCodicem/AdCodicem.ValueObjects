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
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || semanticModel is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var member = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent?
                .FirstAncestorOrSelf<MemberDeclarationSyntax>();
            var declaration = member?.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            if (member is null
                || declaration is null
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
        var self = member.ContainingType;
        switch (member)
        {
            case IMethodSymbol { Name: "NormalizeValue", Parameters.Length: > 0 } method:
                var normalized = method.Parameters[0].Type;
                return IsSpanOfChar(normalized)
                    ? compilation.GetTypeByMetadataName(HookNamespace + "IValueObjectSpanNormalizer")
                    : Construct(compilation, "IValueObjectNormalizer`1", normalized);
            case IMethodSymbol { Name: "ValidateValue", Parameters.Length: > 0 } method:
                return Construct(compilation, "IValueObjectValidator`1", method.Parameters[0].Type);
            case IMethodSymbol { Name: "TryFormatValue", Parameters.Length: > 0 } method:
                return Construct(compilation, "IValueObjectFormatter`1", method.Parameters[0].Type);
            case IMethodSymbol { Name: "FormatValue", Parameters.Length: > 0 } method:
                return Construct(compilation, "IValueObjectStringFormatter`1", method.Parameters[0].Type);
            case IPropertySymbol { Name: "Pattern" }:
                return compilation.GetTypeByMetadataName(HookNamespace + "IValueObjectPatternValidator");
            case IPropertySymbol { Name: "Minimum" } property:
                return Construct(compilation, "IValueObjectMinimum`1", property.Type);
            case IPropertySymbol { Name: "Maximum" } property:
                return Construct(compilation, "IValueObjectMaximum`1", property.Type);
            case IPropertySymbol { Name: "Example" } when self is not null:
                return Construct(compilation, "IValueObjectExample`1", self);
            default:
                return null;
        }
    }

    private static INamedTypeSymbol? Construct(Compilation compilation, string metadataName, ITypeSymbol argument)
        => compilation.GetTypeByMetadataName(HookNamespace + metadataName)?.Construct(argument);

    private static bool IsSpanOfChar(ITypeSymbol type)
        => type is INamedTypeSymbol { Name: "ReadOnlySpan", TypeArguments: [{ SpecialType: SpecialType.System_Char }] } span
           && span.ContainingNamespace.ToDisplayString() == "System";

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
