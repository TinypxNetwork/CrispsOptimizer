using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.Controls;

public sealed partial class KindIcon : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(KindIcon), new PropertyMetadata(string.Empty, (d, e) => ((KindIcon)d).Icon.Glyph = e.NewValue as string ?? string.Empty));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(KindIcon), new PropertyMetadata(16.0, (d, e) => ((KindIcon)d).Icon.FontSize = (double)e.NewValue));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(BadgeKind), typeof(KindIcon), new PropertyMetadata(BadgeKind.Neutral, (d, _) => ((KindIcon)d).ApplyKind()));

    public KindIcon()
    {
        InitializeComponent();
        Icon.FontSize = IconSize;
        Loaded += (_, _) => ApplyKind();
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public BadgeKind Kind
    {
        get => (BadgeKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private void ApplyKind() => VisualStateManager.GoToState(this, Kind.ToString(), useTransitions: false);
}
