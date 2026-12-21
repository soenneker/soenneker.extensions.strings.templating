using Scriban;
using Scriban.Runtime;
using Scriban.Syntax;
using Soenneker.Dictionaries.Concurrent.AutoClearing;
using Soenneker.Extensions.String;
using Soenneker.Utils.PooledStringBuilders;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Soenneker.Extensions.Strings.Templating;

/// <summary>
/// A .NET extension library for string replacement and template rendering
/// </summary>
public static class StringsTemplatingExtension
{
    private static readonly AutoClearingConcurrentDictionary<string, Template> _templateCache =
        new(TimeSpan.FromSeconds(30), comparer: StringComparer.Ordinal);

    /// <summary>
    /// Renders the specified template string using the provided replacement values and optional partial templates.
    /// </summary>
    /// <remarks>This method uses a cache to improve performance when rendering the same template multiple
    /// times. Dictionary entries are exposed as read-only global values. Entries in <paramref name="partials"/> are
    /// string-valued globals; they are not registered with a Scriban template loader.</remarks>
    /// <param name="templateText">The template string to render. Cannot be null, empty, or consist only of white-space characters.</param>
    /// <param name="replacements">A dictionary containing key-value pairs to replace placeholders in the template. Keys represent placeholder
    /// names; values are the corresponding replacement values. Can be null if no replacements are needed.</param>
    /// <param name="partials">An optional dictionary of string-valued globals. Keys must not duplicate keys in
    /// <paramref name="replacements"/>. This does not configure Scriban include resolution.</param>
    /// <returns>A task that represents the asynchronous rendering operation. The task result contains the rendered template as a
    /// string.</returns>
    /// <exception cref="ArgumentException">Thrown if templateText is null, empty, or consists only of white-space characters.</exception>
    /// <exception cref="InvalidOperationException">Thrown if the template string contains parse errors.</exception>
    public static ValueTask<string> Render(
        this string templateText,
        Dictionary<string, object?>? replacements,
        Dictionary<string, string>? partials = null)
    {
        if (templateText.IsNullOrWhiteSpace())
            throw new ArgumentException("Template string is required", nameof(templateText));

        if (!templateText.Contains('{') &&
            ((replacements is not { Count: > 0 } && partials is not { Count: > 0 }) ||
             (templateText.Length < _outputLimit && !templateText.Contains('\0'))))
            return new ValueTask<string>(templateText);

        // Parse or get from cache
        Template parsedTemplate = _templateCache.GetOrAdd(templateText, static text =>
        {
            Template t = Template.Parse(text);

            if (!t.HasErrors)
                return t;

            // Build error message without intermediate List<string>
            var messages = t.Messages;
            if (messages is null || messages.Count == 0)
                throw new InvalidOperationException("Template parse errors");

            // Capacity guess: prefix + ~64 chars/message
            using var sb = new PooledStringBuilder(24 + (messages.Count * 64));
            sb.Append("Template parse errors: ");

            for (int i = 0; i < messages.Count; i++)
            {
                if (i != 0)
                    sb.Append(", ");

                sb.Append(messages[i].ToString());
            }

            throw new InvalidOperationException(sb.ToString());
        });

        string? rendered = TryRenderSimple(parsedTemplate, replacements, partials);
        if (rendered is not null)
            return new ValueTask<string>(rendered);

        int replacementCount = replacements?.Count ?? 0;
        int partialsCount = partials?.Count ?? 0;

        var scriptObject = new ScriptObject(replacementCount + partialsCount);

        if (replacementCount > 0)
        {
            foreach (KeyValuePair<string, object?> kvp in replacements!)
            {
                // Dictionary keys are non-null; cheap check
                if (kvp.Key.Length != 0)
                    scriptObject.SetValue(kvp.Key, kvp.Value, true);
            }
        }

        if (partialsCount > 0)
        {
            foreach (KeyValuePair<string, string> kvp in partials!)
            {
                if (kvp.Key.Length != 0)
                    scriptObject.SetValue(kvp.Key, kvp.Value, true);
            }
        }

        var context = new TemplateContext();
        context.PushGlobal(scriptObject);

        return parsedTemplate.RenderAsync(context);
    }

    // Let Scriban handle values that reach its default string limit (Scriban 7.7).
    private const int _outputLimit = 1024 * 1024;

    private static string? TryRenderSimple(Template template, Dictionary<string, object?>? replacements, Dictionary<string, string>? partials)
    {
        if (template.Page?.Body is not { } body || !IsOrdinal(replacements) || !IsOrdinal(partials))
            return null;

        var statements = body.Statements;
        if (statements.Count == 1 && statements[0] is ScriptRawStatement literal && literal.Text.Length < _outputLimit)
            return literal.Text.ToString();

        var output = new PooledStringBuilder(stackalloc char[256]);
        try
        {
            for (int i = 0; i < statements.Count; i++)
            {
                // Only consume parsed literals and direct globals. All other syntax needs a Scriban context.
                switch (statements[i])
                {
                    case ScriptRawStatement raw:
                        if (raw.Text.Length >= _outputLimit - output.Length)
                            return null;
                        output.Append(raw.Text.FullText.AsSpan(raw.Text.Index, raw.Text.Length));
                        break;
                    case ScriptEscapeStatement escape when string.IsNullOrEmpty(escape.Indent):
                        break;
                    case ScriptExpressionStatement { Expression: ScriptVariableGlobal variable }:
                        // Partials are installed last by the full renderer.
                        object? value;
                        if (partials is not null && partials.TryGetValue(variable.Name, out string? partial))
                            value = partial;
                        else if (replacements is null || !replacements.TryGetValue(variable.Name, out value))
                            return null;

                        if (value is string text)
                        {
                            if (text.Length >= _outputLimit - output.Length)
                                return null;

                            if (i == 1 && statements.Count == 3 && statements[0] is ScriptEscapeStatement &&
                                statements[2] is ScriptEscapeStatement { IsClosing: true })
                                return text;

                            output.Append(text);
                        }
                        else if (value is int number)
                            output.Append(number);
                        else if (value is long integer)
                            output.Append(integer);
                        else if (value is bool flag)
                            output.Append(flag ? "true" : "false");
                        else if (value is not null)
                            return null;

                        if (output.Length >= _outputLimit)
                            return null;
                        break;
                    default:
                        return null;
                }
            }

            return output.ToString();
        }
        finally
        {
            output.Dispose(clear: true);
        }
    }

    private static bool IsOrdinal<T>(Dictionary<string, T>? values) =>
        values is null || ReferenceEquals(values.Comparer, EqualityComparer<string>.Default) || ReferenceEquals(values.Comparer, StringComparer.Ordinal);
}
