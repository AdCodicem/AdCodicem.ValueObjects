using System.Collections.Immutable;
using System.Composition;
using AdCodicem.ValueObjects.Generators.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AdCodicem.ValueObjects.CodeFixes;

/// <summary>
/// Declares a value object so that the generator can reopen it: <c>partial</c> on the type (<c>VO0001</c>) and on every
/// type around it (<c>VO0009</c>), <c>readonly</c> on a struct (<c>VO0002</c>).
/// </summary>
/// <remarks>
/// <para>
/// The generator reports these three on the value object's identifier. <c>partial</c> goes last among the modifiers,
/// where C# requires it; <c>readonly</c> goes before <c>ref</c> and <c>partial</c>.
/// </para>
/// <para>
/// <c>VO0002</c> is fixed on a struct alone: <c>ref</c> gives way to <c>readonly</c>. A class or a record struct is
/// another design, which the author rewrites: no fix is offered for it.
/// </para>
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DeclarationCodeFixProvider))]
[Shared]
public sealed class DeclarationCodeFixProvider : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } =
    [
        DiagnosticDescriptors.MustBePartial.Id,
        DiagnosticDescriptors.MustBeReadOnlyStruct.Id,
        DiagnosticDescriptors.ContainingTypeMustBePartial.Id,
    ];

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in context.Diagnostics)
        {
            if (root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent?.FirstAncestorOrSelf<TypeDeclarationSyntax>()
                is not { } declaration)
            {
                continue;
            }

            if (diagnostic.Id == DiagnosticDescriptors.MustBePartial.Id)
            {
                if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
                {
                    Register(
                        context,
                        diagnostic,
                        $"Declare '{declaration.Identifier.ValueText}' partial",
                        root.ReplaceNode(declaration, AddPartial(declaration)));
                }
            }
            else if (diagnostic.Id == DiagnosticDescriptors.ContainingTypeMustBePartial.Id)
            {
                var containing = declaration.Ancestors()
                    .OfType<TypeDeclarationSyntax>()
                    .Where(static candidate => !candidate.Modifiers.Any(SyntaxKind.PartialKeyword))
                    .ToList();
                if (containing.Count > 0)
                {
                    Register(
                        context,
                        diagnostic,
                        "Declare every type around the value object partial",
                        root.ReplaceNodes(containing, static (_, rewritten) => AddPartial(rewritten)));
                }
            }
            else if (declaration is StructDeclarationSyntax structure
                     && (!structure.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) || structure.Modifiers.Any(SyntaxKind.RefKeyword)))
            {
                Register(
                    context,
                    diagnostic,
                    $"Declare '{structure.Identifier.ValueText}' a readonly struct",
                    root.ReplaceNode(structure, MakeReadOnly(structure)));
            }
        }
    }

    private static void Register(CodeFixContext context, Diagnostic diagnostic, string title, SyntaxNode fixedRoot)
        => context.RegisterCodeFix(
            CodeAction.Create(
                title,
                _ => Task.FromResult(context.Document.WithSyntaxRoot(fixedRoot)),
                equivalenceKey: nameof(DeclarationCodeFixProvider) + diagnostic.Id),
            diagnostic);

    /// <summary>Adds <c>partial</c> last among the modifiers, where C# requires it.</summary>
    private static TypeDeclarationSyntax AddPartial(TypeDeclarationSyntax declaration)
        => Insert(declaration, SyntaxKind.PartialKeyword, declaration.Modifiers.Count);

    /// <summary>
    /// Makes a struct <c>readonly</c>: <c>ref</c>, which sits just before <c>partial</c> or <c>struct</c>, becomes
    /// <c>readonly</c>, or goes where <c>readonly</c> is already written; otherwise <c>readonly</c> goes before
    /// <c>partial</c>, or last.
    /// </summary>
    private static TypeDeclarationSyntax MakeReadOnly(StructDeclarationSyntax structure)
    {
        var modifiers = structure.Modifiers;
        var refIndex = modifiers.IndexOf(SyntaxKind.RefKeyword);
        if (refIndex < 0)
        {
            var partialIndex = modifiers.IndexOf(SyntaxKind.PartialKeyword);

            return Insert(structure, SyntaxKind.ReadOnlyKeyword, partialIndex < 0 ? modifiers.Count : partialIndex);
        }

        var written = modifiers[refIndex];

        return structure.WithModifiers(modifiers.Any(SyntaxKind.ReadOnlyKeyword)
            ? modifiers.RemoveAt(refIndex)
            : modifiers.Replace(written, SyntaxFactory.Token(written.LeadingTrivia, SyntaxKind.ReadOnlyKeyword, written.TrailingTrivia)));
    }

    /// <summary>Inserts a modifier at an index, the trivia before the token it displaces kept before it.</summary>
    private static TypeDeclarationSyntax Insert(TypeDeclarationSyntax declaration, SyntaxKind kind, int index)
    {
        var modifiers = declaration.Modifiers;
        if (index < modifiers.Count)
        {
            var next = modifiers[index];
            var inserted = SyntaxFactory.Token(next.LeadingTrivia, kind, SyntaxFactory.TriviaList(SyntaxFactory.Space));

            return declaration.WithModifiers(modifiers.Replace(next, next.WithLeadingTrivia()).Insert(index, inserted));
        }

        var keyword = declaration.Keyword;
        var appended = SyntaxFactory.Token(keyword.LeadingTrivia, kind, SyntaxFactory.TriviaList(SyntaxFactory.Space));

        return declaration.WithModifiers(modifiers.Add(appended)).WithKeyword(keyword.WithLeadingTrivia());
    }
}
