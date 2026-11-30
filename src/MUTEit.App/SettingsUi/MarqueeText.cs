using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;
using MUTEit.Platform.Windows;

namespace MUTEit.App.SettingsUi;

/// <summary>
/// One line of text that scrolls from right to left when it does not fit (ticker: text, gap, text again), otherwise
/// it stands still and is centred. Pauses 1.5 s at the start of every pass.
/// <para>Costs nothing when it is not needed: the timer only runs while the text is too long, the control is visible,
/// its window is not minimised and Windows animation effects are on.</para>
/// </summary>
public sealed class MarqueeText : Control
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<MarqueeText, string?>(nameof(Text));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<MarqueeText>();

    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<MarqueeText>();

    public static readonly StyledProperty<double> FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner<MarqueeText>();

    public static readonly StyledProperty<FontWeight> FontWeightProperty =
        TextElement.FontWeightProperty.AddOwner<MarqueeText>();

    private const double Gap = 36;
    private const double PixelsPerSecond = 32;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private FormattedText? _text;
    private double _offset;
    private DateTime _pauseUntil;
    private DateTime _lastTick;
    private Window? _window;

    static MarqueeText()
    {
        AffectsMeasure<MarqueeText>(TextProperty, FontFamilyProperty, FontSizeProperty, FontWeightProperty);
        AffectsRender<MarqueeText>(ForegroundProperty);
        ClipToBoundsProperty.OverrideDefaultValue<MarqueeText>(true);
    }

    public MarqueeText() => _timer.Tick += (_, _) => Step();

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    private bool Overflows => _text is not null && _text.Width > Bounds.Width + 0.5;

    protected override Size MeasureOverride(Size availableSize)
    {
        _text = string.IsNullOrEmpty(Text)
            ? null
            : new FormattedText(Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyle.Normal, FontWeight), FontSize, Foreground);
        var width = _text?.Width ?? 0;
        var height = _text?.Height ?? 0;
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Restart();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == IsVisibleProperty)
        {
            Restart();
        }
        else if (change.Property == ForegroundProperty && _text is not null && Foreground is { } brush)
        {
            _text.SetForegroundBrush(brush);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.PropertyChanged += OnWindowPropertyChanged;
        }

        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }

        _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        if (_text is null)
        {
            return;
        }

        var y = (Bounds.Height - _text.Height) / 2;
        if (!Overflows)
        {
            context.DrawText(_text, new Point((Bounds.Width - _text.Width) / 2, y));
            return;
        }

        context.DrawText(_text, new Point(-_offset, y));
        context.DrawText(_text, new Point(-_offset + _text.Width + Gap, y));
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
        {
            Restart();
        }
    }

    private void Restart()
    {
        _offset = 0;
        _pauseUntil = DateTime.UtcNow + Pause;
        _lastTick = DateTime.UtcNow;
        var run = Overflows && IsVisible && _window is { WindowState: not WindowState.Minimized } && SystemState.AnimationsEnabled();
        if (run)
        {
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        InvalidateVisual();
    }

    private void Step()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _lastTick).TotalSeconds;
        _lastTick = now;

        // Hidden page (another navigation item): tick slowly and skip the work until it is shown again.
        var visible = IsEffectivelyVisible;
        _timer.Interval = TimeSpan.FromMilliseconds(visible ? 33 : 500);
        if (!visible || _text is null || now < _pauseUntil)
        {
            return;
        }

        _offset += PixelsPerSecond * elapsed;
        var pass = _text.Width + Gap;
        if (_offset >= pass)
        {
            _offset = 0;
            _pauseUntil = now + Pause;
        }

        InvalidateVisual();
    }
}
