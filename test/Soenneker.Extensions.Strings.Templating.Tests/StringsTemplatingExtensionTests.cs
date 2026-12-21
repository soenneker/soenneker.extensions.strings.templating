using Soenneker.Tests.Unit;

namespace Soenneker.Extensions.Strings.Templating.Tests;

public sealed class StringsTemplatingExtensionTests : UnitTest
{
    [Test]
    public void Default()
    {

    }

    [Test]
    public async System.Threading.Tasks.Task Empty_maps_preserve_literal_and_expression_rendering()
    {
        if (await "Hello world".Render(new(), new()) != "Hello world" ||
            await "{{ 2 + 3 }}".Render(new(), new()) != "5")
            throw new System.InvalidOperationException();
    }
}
