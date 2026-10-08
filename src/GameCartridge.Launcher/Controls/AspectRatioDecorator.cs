using Avalonia;
using Avalonia.Controls;

namespace GameCartridge.Launcher.Controls;

/// <summary>Sizes its child to the available width and <c>width / Ratio</c> height.</summary>
public sealed class AspectRatioDecorator : Decorator
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectRatioDecorator, double>(nameof(Ratio), 3.7);

    static AspectRatioDecorator()
    {
        AffectsMeasure<AspectRatioDecorator>(RatioProperty);
    }

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
        var height = Math.Min(width / Ratio, availableSize.Height);
        var size = new Size(width, height);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
