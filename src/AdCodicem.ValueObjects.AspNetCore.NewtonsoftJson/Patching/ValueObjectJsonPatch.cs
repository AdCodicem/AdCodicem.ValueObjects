using Microsoft.AspNetCore.JsonPatch;
using Microsoft.AspNetCore.JsonPatch.Exceptions;

namespace AdCodicem.ValueObjects.AspNetCore.NewtonsoftJson.Patching;

/// <summary>
/// Applies a JSON Patch document whose values each value object reads through its rules.
/// </summary>
internal static class ValueObjectJsonPatch
{
    /// <summary>
    /// Applies the operations until one fails, handing its error the location it concerns and the code of the rule a
    /// value broke.
    /// </summary>
    /// <remarks>
    /// The location is the operation's <c>path</c>, as the client sent it, or its <c>from</c> for a <c>copy</c> or a
    /// <c>move</c> refused at its source, a <c>from</c> JSON Patch cannot read included, and the empty string for an
    /// operation that names no <c>path</c>. The first operation that fails stops the document, as RFC 6902 asks and as
    /// JSON Patch's own <c>ApplyTo</c> does from ASP.NET Core 10.0.16: the operations after it are not applied, and the
    /// one error is reported, whether a value broke a rule or JSON Patch could not read the operation.
    /// </remarks>
    /// <typeparam name="TModel">The type the document patches.</typeparam>
    /// <param name="document">The document.</param>
    /// <param name="target">The object it patches.</param>
    /// <param name="report">Called with each error, its location, and the code of the rule a value broke or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when every operation applied.</returns>
    public static bool Apply<TModel>(JsonPatchDocument<TModel> document, TModel target, Action<JsonPatchError, string, string?> report)
        where TModel : class
    {
        var conversion = new ValueObjectPatchConversion(document.ContractResolver);
        var factory = new ValueObjectAdapterFactory(conversion);
        var applied = true;

        void Report(JsonPatchError error, string? location)
        {
            applied = false;
            report(error, location ?? string.Empty, conversion.TakeCode());
        }

        var adapter = new ValueObjectObjectAdapter(document.ContractResolver, factory, conversion, Report);

        // JsonPatchDocument<T>.ApplyTo(target, adapter, log) goes on after an operation its adapter reported: the loop
        // is its own, stopping at the first error as ApplyTo(target, log) does.
        foreach (var operation in document.Operations)
        {
            try
            {
                operation.Apply(target, adapter);
            }
            catch (JsonPatchException exception)
            {
                adapter.Log(new JsonPatchError(target, operation, exception.Message));
                break;
            }

            if (!applied)
            {
                break;
            }
        }

        return applied;
    }
}
