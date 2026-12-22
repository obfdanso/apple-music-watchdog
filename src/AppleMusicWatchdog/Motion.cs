using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AppleMusicWatchdog;

// The window's animations. Those called on every refresh only start something when the
// value actually changes.
sealed class Motion {
    static readonly IEasingFunction Ease = CreateEase();
    readonly Dictionary<(DependencyObject, DependencyProperty), object> current = new Dictionary<(DependencyObject, DependencyProperty), object>();

    static IEasingFunction CreateEase() {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    public static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    public static void Start(IAnimatable target, DependencyProperty property, double to, int milliseconds, double? from = null) =>
        target.BeginAnimation(property, new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds), EasingFunction = Ease });

    public static void Start(IAnimatable target, DependencyProperty property, Color to, int milliseconds) =>
        target.BeginAnimation(property, new ColorAnimation { To = to, Duration = TimeSpan.FromMilliseconds(milliseconds), EasingFunction = Ease });

    public static void Fade(UIElement element, double to, int milliseconds, double? from = null) => Start(element, UIElement.OpacityProperty, to, milliseconds, from);

    // Sets a text, fading it in when it changes if asked to.
    public static void SetText(TextBlock control, string text, bool fade = false) {
        if (control.Text == text) return;
        control.Text = text;
        if (fade) Fade(control, 1, 300, 0.2);
    }

    bool Changes(DependencyObject element, DependencyProperty property, object value, out bool first) {
        first = !current.TryGetValue((element, property), out var before);
        if (!first && before.Equals(value)) return false;
        current[(element, property)] = value;
        return true;
    }

    public void SetBrush(DependencyObject element, DependencyProperty property, string color) {
        if (!Changes(element, property, color, out bool first)) return;
        var target = Parse(color);
        var brush = element.GetValue(property) as SolidColorBrush;
        if (first || brush == null || brush.IsFrozen) {
            // Give the element its own brush that can be animated.
            brush = new SolidColorBrush(brush?.Color ?? target);
            element.SetValue(property, brush);
        }
        Start(brush, SolidColorBrush.ColorProperty, target, 250);
    }

    public void SetOpacity(UIElement element, double opacity) {
        if (Changes(element, UIElement.OpacityProperty, opacity, out _)) Fade(element, opacity, 250);
    }

    // Moves a progress bar. It glides there for a new song or a seek. Otherwise it moves less
    // than a pixel, so it's just set: animating that would keep Windows redrawing the window
    // the whole time, even while it's minimised.
    public void SetMeter(FrameworkElement bar, double level) {
        var scale = (ScaleTransform)bar.RenderTransform;
        bool jump = !current.TryGetValue((bar, ScaleTransform.ScaleXProperty), out var before) || Math.Abs((double)before - level) > 0.05;
        if (!jump && Math.Abs((double)before - level) < 0.001) return;
        current[(bar, ScaleTransform.ScaleXProperty)] = level;
        if (jump) Start(scale, ScaleTransform.ScaleXProperty, level, 300);
        else {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.ScaleX = level;
        }
    }
}
