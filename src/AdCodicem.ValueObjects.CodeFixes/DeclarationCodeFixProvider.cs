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
/// <c>VO0002</c> is fixed on a struct alone: it loses <c>ref</c> and gains <c>readonly</c>. A class or a record struct is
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
        if (root is null)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            var declaration = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent?
                .FirstAncestorOrSelf<TypeDeclarationSyntax>();
            if (declaration is null)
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

    private static TypeDeclarationSyntax AddPartial(TypeDeclarationSyntax declaration)
        => declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
            ? declaration
            : Insert(declaration, SyntaxKind.PartialKeyword, declaration.Modifiers.Count);

    private static TypeDeclarationSyntax MakeReadOnly(StructDeclarationSyntax structure)
    {
        TypeDeclarationSyntax declaration = structure;

        var refIndex = declaration.Modifiers.IndexOf(SyntaxKind.RefKeyword);
        if (refIndex >= 0)
        {
            declaration = Remove(declaration, refIndex);
        }

        if (!declaration.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
        {
            var partialIndex = declaration.Modifiers.IndexOf(SyntaxKind.PartialKeyword);
            declaration = Insert(declaration, SyntaxKind.ReadOnlyKeyword, partialIndex >= 0 ? partialIndex : declaration.Modifiers.Count);
        }

        return declaration;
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

    /// <summary>Removes a modifier, the trivia before it handed to the token that follows it.</summary>
    private static TypeDeclarationSyntax Remove(TypeDeclarationSyntax declaration, int index)
    {
        var modifiers = declaration.Modifiers;
        var removed = modifiers[index];
        if (index + 1 < modifiers.Count)
        {
            var next = modifiers[index + 1];

            return declaration.WithModifiers(modifiers
                .Replace(next, next.WithLeadingTrivia(removed.LeadingTrivia))
                .RemoveAt(index));
        }

        return declaration
            .WithModifiers(modifiers.RemoveAt(index))
            .WithKeyword(declaration.Keyword.WithLeadingTrivia(removed.LeadingTrivia));
    }
}
