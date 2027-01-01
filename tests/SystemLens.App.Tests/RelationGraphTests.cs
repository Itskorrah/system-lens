using SystemLens.App.Controls;

namespace SystemLens.App.Tests;

public class RelationGraphTests
{
    private static readonly GraphData Data = new(["Project", "Environment", "Runtime"],
        [new("shop", "shop", null, 0), new("blog", "blog", null, 0), new("venv", ".venv", null, 1), new("python", "Python", "3.12", 2), new("node", "Node.js", "22", 2)],
        [new("shop", "venv"), new("venv", "python"), new("blog", "node"), new("shop", "node")]);

    [Fact]
    public void A_node_is_related_to_what_it_leads_to_and_what_leads_to_it() => Assert.Equal(["python", "shop", "venv"], Data.Related("venv").Order());

    [Fact]
    public void Projects_that_only_share_a_runtime_are_not_related_to_each_other() => Assert.Equal(["blog", "node"], Data.Related("blog").Order());

    [Fact]
    public void Links_in_a_circle_end()
    {
        var circle = new GraphData(["A"], [new("a", "a", null, 0), new("b", "b", null, 0)], [new("a", "b"), new("b", "a")]);
        Assert.Equal(["a", "b"], circle.Related("a").Order());
    }
}
