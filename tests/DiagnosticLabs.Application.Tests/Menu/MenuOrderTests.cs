using DiagnosticLabs.Application.Menu;

namespace DiagnosticLabs.Application.Tests.Menu;

public class MenuOrderTests
{
    private static IReadOnlyList<MenuItem> Items(params int[] ids) => [.. ids.Select(id => new MenuItem(id, $"M{id}"))];

    [Fact]
    public void Without_a_saved_order_the_database_order_stays() =>
        Assert.Equal([5, 6, 7], MenuOrder.Apply(Items(5, 6, 7), []).Select(i => i.ModuleId));

    [Fact]
    public void The_saved_order_is_applied() =>
        Assert.Equal([7, 5, 6], MenuOrder.Apply(Items(5, 6, 7), [7, 5, 6]).Select(i => i.ModuleId));

    [Fact]
    public void A_module_the_saved_order_does_not_know_goes_after_the_known_ones() =>
        Assert.Equal([7, 5, 6, 1001], MenuOrder.Apply(Items(5, 6, 1001, 7), [7, 5, 6]).Select(i => i.ModuleId));

    [Fact]
    public void A_saved_module_that_is_not_on_show_is_passed_over() =>
        Assert.Equal([7, 5], MenuOrder.Apply(Items(5, 7), [7, 6, 5]).Select(i => i.ModuleId));

    [Fact]
    public void Saving_keeps_a_hidden_module_after_the_one_it_followed() =>
        Assert.Equal([5, 7, 6], MenuOrder.Merge([7, 6, 5], [5, 7]));

    [Fact]
    public void Saving_keeps_a_hidden_first_module_first() =>
        Assert.Equal([6, 5, 7], MenuOrder.Merge([6, 7, 5], [5, 7]));

    [Fact]
    public void Saving_with_nothing_saved_takes_the_order_on_show() =>
        Assert.Equal([7, 5, 6], MenuOrder.Merge([], [7, 5, 6]));
}
