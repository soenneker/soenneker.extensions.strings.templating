using Soenneker.Tests.Unit;
using System.Collections.Generic;

namespace Soenneker.Extensions.Strings.Templating.Tests;

public sealed class StringsTemplatingExtensionTests : UnitTest
{
    [Test]
    public async System.Threading.Tasks.Task Direct_globals_preserve_types_and_partial_precedence()
    {
        var values = new Dictionary<string, object?>
        {
            ["name"] = "Sam", ["count"] = int.MinValue, ["large"] = long.MaxValue,
            ["enabled"] = true, ["note"] = null, ["footer"] = "old"
        };

        const string template = "{{name}}: {{count}} {{large}} {{enabled}} {{note}}[{{footer}}]";
        string result = await template.Render(values, new() { ["footer"] = "new" });
        await Assert.That(result).IsEqualTo("Sam: -2147483648 9223372036854775807 true [new]");
    }

    [Test]
    public async System.Threading.Tasks.Task Complex_expressions_and_indented_values_keep_scriban_semantics()
    {
        var values = new Dictionary<string, object?> { ["name"] = "Sam", ["body"] = "first\nsecond" };
        await Assert.That(await "Hi {{ name | string.upcase }}".Render(values)).IsEqualTo("Hi SAM");
        await Assert.That(await "  {{body}}".Render(values)).IsEqualTo("  first\n  second");
        await Assert.That(await "{{name}} {{missing}}".Render(values)).IsEqualTo("Sam ");
        await Assert.That(await "x {{- name -}} y".Render(values)).IsEqualTo("xSamy");
    }

    [Test]
    public async System.Threading.Tasks.Task Nonordinal_maps_still_use_case_sensitive_global_names()
    {
        var values = new Dictionary<string, object?>(System.StringComparer.OrdinalIgnoreCase) { ["name"] = "Sam" };
        await Assert.That(await "{{NAME}}".Render(values)).IsEqualTo("");
    }

    [Test]
    public async System.Threading.Tasks.Task Empty_maps_preserve_literal_and_expression_rendering()
    {
        if (await "Hello world".Render(new(), new()) != "Hello world" ||
            await "{{ 2 + 3 }}".Render(new(), new()) != "5")
            throw new System.InvalidOperationException();
    }

    [Test]
    public async System.Threading.Tasks.Task Embedded_nulls_preserve_literal_and_parsed_behavior()
    {
        const string input = "a\0b";
        await Assert.That(await input.Render(null)).IsEqualTo(input);
        await Assert.That(await input.Render(new() { ["name"] = "Sam" })).IsEqualTo("ab");
    }
}
