using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kinoteka.Controls;

public partial class RotaryKnobControl : UserControl
{
    public static readonly DependencyProperty KnobImageProperty =
        DependencyProperty.Register(nameof(KnobImage), typeof(ImageSource), typeof(RotaryKnobControl));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value), typeof(double), typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(0.0, OnRangeChanged));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(100.0, OnRangeChanged));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(5.0));

    public static readonly DependencyProperty MinAngleProperty =
        DependencyProperty.Register(nameof(MinAngle), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(-135.0, OnRangeChanged));

    public static readonly DependencyProperty MaxAngleProperty =
        DependencyProperty.Register(nameof(MaxAngle), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(135.0, OnRangeChanged));

    public static readonly DependencyProperty VisualAngleProperty =
        DependencyProperty.Register(nameof(VisualAngle), typeof(double), typeof(RotaryKnobControl),
            new PropertyMetadata(0.0));

    public static readonly DependencyProperty ClickCommandProperty =
        DependencyProperty.Register(nameof(ClickCommand), typeof(ICommand), typeof(RotaryKnobControl));

    public static readonly DependencyProperty StepUpCommandProperty =
        DependencyProperty.Register(nameof(StepUpCommand), typeof(ICommand), typeof(RotaryKnobControl));

    public static readonly DependencyProperty StepDownCommandProperty =
        DependencyProperty.Register(nameof(StepDownCommand), typeof(ICommand), typeof(RotaryKnobControl));

    private bool _isDragging;
    private bool _didDragMove;
    private Point _dragStartPoint;
    private double _dragStartValue;

    public ImageSource? KnobImage
    {
        get => (ImageSource?)GetValue(KnobImageProperty);
        set => SetValue(KnobImageProperty, value);
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public double MinAngle
    {
        get => (double)GetValue(MinAngleProperty);
        set => SetValue(MinAngleProperty, value);
    }

    public double MaxAngle
    {
        get => (double)GetValue(MaxAngleProperty);
        set => SetValue(MaxAngleProperty, value);
    }

    public double VisualAngle
    {
        get => (double)GetValue(VisualAngleProperty);
        private set => SetValue(VisualAngleProperty, value);
    }

    public ICommand? ClickCommand
    {
        get => (ICommand?)GetValue(ClickCommandProperty);
        set => SetValue(ClickCommandProperty, value);
    }

    public ICommand? StepUpCommand
    {
        get => (ICommand?)GetValue(StepUpCommandProperty);
        set => SetValue(StepUpCommandProperty, value);
    }

    public ICommand? StepDownCommand
    {
        get => (ICommand?)GetValue(StepDownCommandProperty);
        set => SetValue(StepDownCommandProperty, value);
    }

    public RotaryKnobControl()
    {
        InitializeComponent();
        UpdateVisualAngle();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RotaryKnobControl knob)
            knob.UpdateVisualAngle();
    }

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RotaryKnobControl knob)
            knob.UpdateVisualAngle();
    }

    private void UpdateVisualAngle()
    {
        var span = Maximum - Minimum;
        if (span <= 1e-6)
        {
            VisualAngle = MinAngle;
            return;
        }

        var normalized = Math.Clamp((Value - Minimum) / span, 0.0, 1.0);
        VisualAngle = MinAngle + normalized * (MaxAngle - MinAngle);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        HoverHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, TimeSpan.FromMilliseconds(150)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        HoverHalo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180)));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta > 0)
        {
            if (StepUpCommand is not null && StepUpCommand.CanExecute(null))
                StepUpCommand.Execute(null);
            else
                Value = Math.Clamp(Value + Step, Minimum, Maximum);
        }
        else if (e.Delta < 0)
        {
            if (StepDownCommand is not null && StepDownCommand.CanExecute(null))
                StepDownCommand.Execute(null);
            else
                Value = Math.Clamp(Value - Step, Minimum, Maximum);
        }

        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _isDragging = true;
        _didDragMove = false;
        _dragStartPoint = e.GetPosition(this);
        _dragStartValue = Value;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging || StepUpCommand is not null || StepDownCommand is not null)
            return;

        var current = e.GetPosition(this);
        var dy = _dragStartPoint.Y - current.Y;
        var dx = current.X - _dragStartPoint.X;
        var deltaPixels = dy + dx * 0.4;

        if (Math.Abs(deltaPixels) > 4.0)
            _didDragMove = true;

        if (_didDragMove)
        {
            var span = Maximum - Minimum;
            var newValue = _dragStartValue + (deltaPixels / 140.0) * span;
            Value = Math.Clamp(Math.Round(newValue / Math.Max(0.01, Step * 0.5)) * Math.Max(0.01, Step * 0.5), Minimum, Maximum);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();

            if (!_didDragMove && ClickCommand is not null && ClickCommand.CanExecute(null))
                ClickCommand.Execute(null);
        }

        e.Handled = true;
    }
}
