using CrispsOptimizer.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CrispsOptimizer.Controls;

public sealed partial class StatusBadge : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusBadge), new PropertyMetadata(string.Empty, OnTextChanged));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(BadgeKind), typeof(StatusBadge), new PropertyMetadata(BadgeKind.Neutral, OnKindChanged));

    public StatusBadge()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyKind();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeKind Kind
    {
        get => (BadgeKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private static void OnTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var badge = (StatusBadge)sender;
        var text = args.NewValue as string ?? string.Empty;
        badge.Label.Text = text;

        // 让读屏软件把徽标读成一句完整的话，而不是一个孤立的词。
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(badge, "状态：" + text);
    }

    private static void OnKindChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((StatusBadge)sender).ApplyKind();

    private void ApplyKind() => VisualStateManager.GoToState(this, Kind.ToString(), useTransitions: false);
}
