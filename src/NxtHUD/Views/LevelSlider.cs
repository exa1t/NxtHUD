using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace NxtHUD.Views;

/// <summary>
/// A volume bar: press anywhere to jump there, keep pressing to drag, or turn the mouse wheel.
/// Values are whole numbers.
/// </summary>
/// <remarks>
/// WPF's own Slider jumps on a click but then needs a second press on the handle to drag it. The
/// template (LevelSliderStyle) supplies PART_Fill and PART_Handle; this class sizes and moves them.
/// </remarks>
[TemplatePart(Name = FillPart, Type = typeof(FrameworkElement))]
[TemplatePart(Name = HandlePart, Type = typeof(FrameworkElement))]
public sealed class LevelSlider : RangeBase
{
    private const string FillPart = "PART_Fill";
    private const string HandlePart = "PART_Handle";

    private const double WheelStep = 2;

    private FrameworkElement? _fill;
    private FrameworkElement? _handle;
    private int _wheelRest;

    /// <summary>Whether the mouse wheel changes the value. Off where the wheel has to scroll a list.</summary>
    public bool UsesWheel { get; set; }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _fill = GetTemplateChild(FillPart) as FrameworkElement;
        _handle = GetTemplateChild(HandlePart) as FrameworkElement;
        UpdateParts();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        UpdateParts();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        UpdateParts();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (CaptureMouse())
        {
            MoveTo(e);
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured)
        {
            MoveTo(e);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!UsesWheel)
        {
            return;
        }

        // Touchpads report fractions of a notch.
        _wheelRest += e.Delta;
        var notches = _wheelRest / Mouse.MouseWheelDeltaForOneLine;
        _wheelRest -= notches * Mouse.MouseWheelDeltaForOneLine;
        if (notches != 0)
        {
            SetCurrentValue(ValueProperty, Math.Clamp(Value + (notches * WheelStep), Minimum, Maximum));
        }

        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LevelSliderAutomationPeer(this);

    private void MoveTo(MouseEventArgs e)
    {
        if (ActualWidth > 0)
        {
            var fraction = Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1);
            SetCurrentValue(ValueProperty, Math.Round(Minimum + (fraction * (Maximum - Minimum))));
        }
    }

    private void UpdateParts()
    {
        var range = Maximum - Minimum;
        var width = range > 0 ? Math.Clamp((Value - Minimum) / range, 0, 1) * ActualWidth : 0;
        if (_fill is not null)
        {
            _fill.Width = width;
        }

        if (_handle is not null)
        {
            Canvas.SetLeft(_handle, width - (_handle.Width / 2));
        }
    }

    private sealed class LevelSliderAutomationPeer(LevelSlider owner) : RangeBaseAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(LevelSlider);
    }
}
