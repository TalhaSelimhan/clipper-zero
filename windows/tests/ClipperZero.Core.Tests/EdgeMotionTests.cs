namespace ClipperZero.Core.Tests;

public class EdgeMotionTests
{
    [Fact]
    public void Opening_bounces_a_little_and_settles_within_400_ms()
    {
        var openness = new MotionValue();
        openness.SpringTo(1, 10, Motion.OpenPeriod, Motion.OpenDamping);
        var values = Enumerable.Range(0, 100).Select(step => openness.At(10 + step * 0.01)).ToList();
        Assert.Equal(0, values[0], 6);
        Assert.InRange(values.Max(), 1.02, 1.1);
        Assert.All(values.Skip(40), value => Assert.InRange(value, 0.99, 1.01));
        Assert.True(openness.IsSettled(11));
    }

    [Fact]
    public void Closing_never_passes_its_end()
    {
        var openness = new MotionValue(1);
        openness.EaseTo(0, 5, Motion.CloseDuration);
        var values = Enumerable.Range(0, 40).Select(step => openness.At(5 + step * 0.01)).ToList();
        Assert.Equal(values.OrderDescending(), values);
        Assert.Equal((1, 0), (values[0], values[^1]));
        Assert.True(openness.IsSettled(5.3));
    }

    [Fact]
    public void A_new_target_carries_on_from_the_current_value()
    {
        var value = new MotionValue();
        value.SpringTo(1, 0, Motion.OpenPeriod, Motion.OpenDamping);
        var before = value.At(0.1);
        value.EaseTo(0, 0.1, Motion.CloseDuration);
        Assert.Equal(before, value.At(0.1), 6);
        before = value.At(0.2);
        value.SpringTo(1, 0.2, Motion.OpenPeriod, Motion.OpenDamping);
        Assert.Equal(before, value.At(0.2), 6);
        Assert.Equal(1, value.At(2), 4);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 1, 0)]
    [InlineData(0.3, 0, 1)]
    [InlineData(1.05, 0, 1)]
    public void Outlines_are_symmetric_and_hang_from_the_edge(double openness, double swell, double count)
    {
        var shape = ShelfGeometry.Shape(openness, swell, count);
        var outline = shape.Outline();
        Assert.Equal(-outline.Min(point => point.X), outline.Max(point => point.X), 6);
        Assert.Equal(shape.Height, outline.Max(point => point.Y), 6);
        Assert.All(outline, point => Assert.True(double.IsFinite(point.X) && double.IsFinite(point.Y)));
        Assert.True(outline[0].Y < 0 && outline[^1].Y < 0);
    }

    [Fact]
    public void An_empty_closed_shelf_has_no_height() => Assert.Equal(0, ShelfGeometry.Shape(ShelfPhase.Closed, holdsItems: false).Height);

    [Fact]
    public void The_tab_reaches_for_a_drag_and_more_when_it_is_close()
    {
        Assert.Null(ShelfGeometry.PullTowards(new Vec(0, 600)));
        var far = ShelfGeometry.PullTowards(new Vec(0, 300))!.Value;
        var near = ShelfGeometry.PullTowards(new Vec(0, 80))!.Value;
        Assert.InRange(far.Strength, 0.01, near.Strength);
        Assert.Equal(new Vec(0, 1), near.Direction);

        double Lowest(ShelfPull pull) => ShelfGeometry.Shape(0, 1, 0, pull).Outline().Max(point => point.Y);
        Assert.True(Lowest(near) > Lowest(far) && Lowest(far) > Lowest(default));
    }

    [Fact]
    public void The_area_that_opens_the_shelf_lies_within_the_open_shelf()
    {
        // Otherwise a drag at its rim would make the shelf open and close over and over.
        Assert.True(ShelfGeometry.CatchSize.X < ShelfGeometry.OpenSize.X && ShelfGeometry.CatchSize.Y < ShelfGeometry.OpenSize.Y);
    }

    [Fact]
    public void Jelly_leans_against_the_movement_and_comes_to_rest()
    {
        var jelly = new ShelfJelly();
        var speed = new DragSpeed();
        var time = 0.0;
        for (; time < 0.2; time += 1 / 60.0)
        {
            var (sway, ripple) = speed.Update(time * 1000, time);
            jelly.Follow(sway, ripple, time);
        }
        Assert.True(jelly.At(time).Sway < -3);
        for (; time < 3; time += 1 / 60.0)
        {
            var (sway, ripple) = speed.Update(200, time);
            jelly.Follow(sway, ripple, time);
        }
        Assert.True(jelly.IsStill(time));
        Assert.Equal(new ShelfWobble(0, 0), jelly.At(time));
    }
}
