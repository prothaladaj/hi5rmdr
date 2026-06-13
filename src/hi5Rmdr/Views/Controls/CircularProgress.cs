using System.Windows;
using System.Windows.Media;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Size = System.Windows.Size;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace Hi5Rmdr.Views.Controls;

/// <summary>
/// Custom WPF control rendering a circular progress arc.
/// Uses a lightweight <see cref="DrawingVisual"/> approach for minimal overhead.
///
/// Properties:
///   - Progress: 0.0 to 1.0
///   - ArcBrush: stroke color
///   - TrackBrush: background track color
///   - StrokeThickness: arc width
/// </summary>
public sealed class CircularProgress : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty =
        DependencyProperty.Register(
            nameof(Progress), typeof(double), typeof(CircularProgress),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ArcBrushProperty =
        DependencyProperty.Register(
            nameof(ArcBrush), typeof(System.Windows.Media.Brush), typeof(CircularProgress),
            new FrameworkPropertyMetadata(Brushes.LimeGreen, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty =
        DependencyProperty.Register(
            nameof(TrackBrush), typeof(System.Windows.Media.Brush), typeof(CircularProgress),
            new FrameworkPropertyMetadata(
                new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty =
        DependencyProperty.Register(
            nameof(StrokeThickness), typeof(double), typeof(CircularProgress),
            new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public System.Windows.Media.Brush ArcBrush
    {
        get => (System.Windows.Media.Brush)GetValue(ArcBrushProperty);
        set => SetValue(ArcBrushProperty, value);
    }

    public System.Windows.Media.Brush TrackBrush
    {
        get => (System.Windows.Media.Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (size - StrokeThickness) / 2;

        if (radius <= 0)
        {
            return;
        }

        // Draw background track (full circle)
        var trackPen = new Pen(TrackBrush, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        drawingContext.DrawEllipse(null, trackPen, center, radius, radius);

        // Draw progress arc
        var progress = Math.Clamp(Progress, 0.0, 1.0);
        if (progress <= 0)
        {
            return;
        }

        var arcPen = new Pen(ArcBrush, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        if (progress >= 1.0)
        {
            drawingContext.DrawEllipse(null, arcPen, center, radius, radius);
            return;
        }

        // Arc geometry: start from top (–90°), sweep clockwise
        var angle = progress * 360.0;
        var startAngle = -90.0;
        var endAngle = startAngle + angle;

        var startRad = startAngle * Math.PI / 180.0;
        var endRad = endAngle * Math.PI / 180.0;

        var startPoint = new Point(
            center.X + radius * Math.Cos(startRad),
            center.Y + radius * Math.Sin(startRad));

        var endPoint = new Point(
            center.X + radius * Math.Cos(endRad),
            center.Y + radius * Math.Sin(endRad));

        var isLargeArc = angle > 180.0;

        var figure = new PathFigure
        {
            StartPoint = startPoint,
            IsClosed = false,
            IsFilled = false
        };

        figure.Segments.Add(new ArcSegment
        {
            Point = endPoint,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = isLargeArc
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        drawingContext.DrawGeometry(null, arcPen, geometry);
    }
}
