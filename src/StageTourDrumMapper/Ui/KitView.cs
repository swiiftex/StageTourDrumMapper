using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using StageTourDrumMapper.Core;

namespace StageTourDrumMapper.Ui;

/// <summary>Top-down drawing of the game's drum kit. Pads are clickable, flash on hits and pulse while learning.</summary>
public sealed class KitView : Canvas
{
    public const double DesignWidth = 900, DesignHeight = 520;

    sealed class PadVisual
    {
        public required Grid Root;
        public required Shape Flash;
        public required Shape Selection;
        public required Shape Learn;
    }

    readonly Dictionary<PadId, PadVisual> _pads = new();

    public event Action<PadId>? PadClicked;
    public event Action? BackgroundClicked;

    public static Color LaneColor(PadId id) => id switch
    {
        PadId.Kick => Color.FromRgb(0xF0, 0x8C, 0x2E),
        PadId.Snare => Color.FromRgb(0xE5, 0x48, 0x4D),
        PadId.HiHat or PadId.Tom1 => Color.FromRgb(0xF5, 0xC5, 0x42),
        PadId.Tom2 or PadId.Ride => Color.FromRgb(0x3E, 0x8B, 0xFF),
        PadId.FloorTom or PadId.Crash => Color.FromRgb(0x3D, 0xBE, 0x6B),
        _ => Colors.Gray,
    };

    // centre x, centre y, radius (kick: centre and half-size of a rounded rectangle)
    static readonly Dictionary<PadId, (double X, double Y, double R)> Layout = new()
    {
        [PadId.HiHat] = (120, 200, 72),
        [PadId.Crash] = (270, 82, 70),
        [PadId.Ride] = (725, 115, 82),
        [PadId.Tom1] = (385, 190, 60),
        [PadId.Tom2] = (545, 190, 60),
        [PadId.Snare] = (250, 330, 70),
        [PadId.FloorTom] = (690, 345, 80),
        [PadId.Kick] = (465, 400, 0),
    };

    public KitView()
    {
        Width = DesignWidth;
        Height = DesignHeight;
        Background = Brushes.Transparent; // so background clicks register
        MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == this) BackgroundClicked?.Invoke(); };
    }

    /// <summary>Builds the pad visuals, binding each pad's caption to its view model.</summary>
    public void Build(IEnumerable<PadViewModel> pads)
    {
        Children.Clear();
        _pads.Clear();
        // Draw cymbals last so they sit "above" drums.
        foreach (var vm in pads.OrderBy(p => PadInfo.IsCymbal(p.Id) ? 1 : 0))
        {
            var visual = CreatePad(vm);
            _pads[vm.Id] = visual;
            Children.Add(visual.Root);
        }
    }

    PadVisual CreatePad(PadViewModel vm)
    {
        var (x, y, r) = Layout[vm.Id];
        bool kick = vm.Id == PadId.Kick;
        bool cymbal = PadInfo.IsCymbal(vm.Id);
        double w = kick ? 230 : r * 2, h = kick ? 110 : r * 2;
        var lane = LaneColor(vm.Id);

        Shape MakeShape() => kick ? new Rectangle { RadiusX = 22, RadiusY = 22 } : new Ellipse();

        var root = new Grid { Width = w, Height = h, Cursor = Cursors.Hand, ToolTip = $"{vm.Name} ({vm.Lane}) — click, then hit a drum to map it" };
        SetLeft(root, x - w / 2);
        SetTop(root, y - h / 2);

        var body = MakeShape();
        body.Fill = cymbal
            ? new RadialGradientBrush(Color.FromRgb(0xD9, 0xB5, 0x5E), Color.FromRgb(0x7A, 0x5A, 0x1E)) { GradientOrigin = new Point(0.4, 0.35) }
            : new RadialGradientBrush(Color.FromRgb(0x3A, 0x3F, 0x48), Color.FromRgb(0x20, 0x23, 0x29));
        body.Stroke = new SolidColorBrush(lane);
        body.StrokeThickness = cymbal ? 5 : 8;
        root.Children.Add(body);

        if (cymbal)
        {
            // grooves and bell
            root.Children.Add(new Ellipse { Width = w * 0.78, Height = h * 0.78, Stroke = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)), StrokeThickness = 1.5, IsHitTestVisible = false });
        }

        var flash = MakeShape();
        flash.Fill = new SolidColorBrush(lane);
        flash.Opacity = 0;
        flash.IsHitTestVisible = false;
        root.Children.Add(flash);

        var selection = MakeShape();
        selection.Stroke = Brushes.White;
        selection.StrokeThickness = 4;
        selection.Margin = new Thickness(-9);
        selection.Visibility = Visibility.Hidden;
        selection.IsHitTestVisible = false;
        root.Children.Add(selection);

        var learn = MakeShape();
        learn.Stroke = new SolidColorBrush(Color.FromRgb(0x7C, 0xF0, 0xFF));
        learn.StrokeThickness = 5;
        learn.StrokeDashArray = new DoubleCollection { 2, 1.5 };
        learn.Margin = new Thickness(-16);
        learn.Visibility = Visibility.Hidden;
        learn.IsHitTestVisible = false;
        root.Children.Add(learn);

        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        var textColor = cymbal ? Brushes.Black : Brushes.White;
        labels.Children.Add(new TextBlock { Text = vm.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = textColor, HorizontalAlignment = HorizontalAlignment.Center });
        var count = new TextBlock { FontSize = 12, Foreground = textColor, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Center };
        count.SetBinding(TextBlock.TextProperty, new Binding(nameof(PadViewModel.MappingCountText)) { Source = vm });
        labels.Children.Add(count);
        root.Children.Add(labels);

        root.MouseLeftButtonDown += (_, e) => { e.Handled = true; PadClicked?.Invoke(vm.Id); };
        return new PadVisual { Root = root, Flash = flash, Selection = selection, Learn = learn };
    }

    public void SetSelected(PadId? id)
    {
        foreach (var (pid, v) in _pads) v.Selection.Visibility = pid == id ? Visibility.Visible : Visibility.Hidden;
    }

    public void SetLearning(PadId? id)
    {
        foreach (var (pid, v) in _pads)
        {
            if (pid == id)
            {
                v.Learn.Visibility = Visibility.Visible;
                v.Learn.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
            else
            {
                v.Learn.BeginAnimation(OpacityProperty, null);
                v.Learn.Visibility = Visibility.Hidden;
            }
        }
    }

    public void Flash(PadId id, int velocity)
    {
        if (!_pads.TryGetValue(id, out var v)) return;
        double from = 0.3 + 0.65 * Math.Clamp(velocity, 0, 127) / 127.0;
        v.Flash.BeginAnimation(OpacityProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }
}
