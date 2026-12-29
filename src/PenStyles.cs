using System;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;

public enum PenKind { Legacy, Ballpoint, Fountain, FineLiner, Pencil, Brush, Marker, Highlighter }

internal static class PenStyles
{
    private static readonly Guid KindProperty = new Guid("ab3fbb08-a584-45bb-a918-e7aefdc65cef");
    private static readonly Guid PigmentProperty = new Guid("755cc40d-c8ad-4c49-b426-7bb21c5b2d7e");
    internal static readonly PenKind[] Types = { PenKind.Ballpoint, PenKind.Fountain, PenKind.FineLiner, PenKind.Pencil,
        PenKind.Brush, PenKind.Marker, PenKind.Highlighter };

    internal static string Name(PenKind kind)
    {
        switch (kind)
        {
            case PenKind.Fountain: return "Fountain pen";
            case PenKind.FineLiner: return "Fine liner";
            case PenKind.Brush: return "Brush pen";
            default: return kind.ToString();
        }
    }

    internal static PenPreset Create(PenKind kind)
    {
        var pen = new PenPreset { Name = Name(kind), Kind = kind, Response = HandwritingSettings.Preset("Natural") };
        var dynamics = pen.Response;
        dynamics.Profile = "Custom";
        switch (kind)
        {
            case PenKind.Ballpoint:
                dynamics.OutputMinimum = .32; dynamics.OutputMaximum = .78; dynamics.Taper = .13;
                break;
            case PenKind.Fountain:
                pen.Color = "#274975"; pen.Width = 4; pen.NibAspect = .40; pen.NibAngle = -34;
                dynamics.PressureY = .63; dynamics.Taper = .34;
                break;
            case PenKind.FineLiner:
                pen.Color = "#1677CC"; pen.Width = 1.15; pen.Pressure = false;
                dynamics.Smoothing = .10; dynamics.Stabilization = .05;
                break;
            case PenKind.Pencil:
                pen.Color = "#565662"; pen.Width = 2.6; pen.Opacity = .60; pen.NibAspect = .68; pen.NibAngle = -22;
                dynamics.PressureY = .34; dynamics.Smoothing = .12; dynamics.Taper = .24;
                break;
            case PenKind.Brush:
                pen.Color = "#7656C5"; pen.Width = 8; pen.NibAspect = .73; pen.NibAngle = -23;
                dynamics.PressureY = .68; dynamics.Taper = .76; dynamics.Smoothing = .41;
                break;
            case PenKind.Marker:
                pen.Color = "#177F72"; pen.Width = 12; pen.Opacity = .88; pen.Chisel = true;
                pen.NibAspect = .44; pen.NibAngle = -27; pen.Pressure = false;
                dynamics.Smoothing = .19;
                break;
            case PenKind.Highlighter:
                pen.Color = "#F3C846"; pen.Width = 24; pen.Opacity = .36; pen.Chisel = true;
                pen.NibAspect = .61; pen.Pressure = false; dynamics.Smoothing = .16; dynamics.Stabilization = .05;
                break;
        }
        return pen;
    }

    internal static void ChangeKind(PenPreset target, PenKind kind)
    {
        var defaults = Create(kind);
        target.Kind = kind;
        target.Width = defaults.Width;
        target.Opacity = defaults.Opacity;
        target.NibAspect = defaults.NibAspect;
        target.NibAngle = defaults.NibAngle;
        target.Chisel = defaults.Chisel;
        target.Pressure = defaults.Pressure;
        target.Smooth = defaults.Smooth;
        target.Response = defaults.Response;
    }

    internal static void Migrate(PenPreset pen, HandwritingSettings global, bool legacyMarker)
    {
        if (pen.Kind == PenKind.Legacy)
        {
            pen.Kind = legacyMarker ? PenKind.Highlighter : pen.Chisel ? PenKind.Marker : pen.Width <= 1.25 ? PenKind.FineLiner : PenKind.Ballpoint;
            pen.NibAspect = pen.Chisel ? .45 : 1;
            pen.NibAngle = pen.Chisel && !legacyMarker ? -30 : 0;
            if (legacyMarker) { pen.Name = Name(PenKind.Highlighter); pen.Opacity = .5; }
            pen.Response = (global ?? HandwritingSettings.Preset("Natural")).Copy();
        }
        if (pen.Response == null) pen.Response = Create(pen.Kind).Response;
    }

    internal static Color ColorOf(PenPreset preset)
    {
        var color = (Color)ColorConverter.ConvertFromString(preset.Color);
        color.A = (byte)Math.Round(color.A * InkResponse.Clamp(preset.Opacity, .05, 1));
        return color;
    }

    internal static DrawingAttributes Attributes(PenPreset pen, string paperTone)
    {
        double width = InkResponse.Clamp(pen.Width, .75, 56);
        Color pigment = ColorOf(pen);
        var attributes = new DrawingAttributes
        {
            Color = PaperAppearance.DisplayInk(pigment, paperTone, pen.Kind == PenKind.Highlighter),
            Width = width, Height = width * InkResponse.Clamp(pen.NibAspect, .24, 1),
            StylusTip = pen.Chisel ? StylusTip.Rectangle : StylusTip.Ellipse, IgnorePressure = !pen.Pressure
        };
        var transform = Matrix.Identity;
        transform.Rotate(InkResponse.Clamp(pen.NibAngle, -90, 90));
        attributes.StylusTipTransform = transform;
        attributes.AddPropertyData(KindProperty, (int)pen.Kind);
        attributes.AddPropertyData(PigmentProperty, pigment.A << 24 | pigment.R << 16 | pigment.G << 8 | pigment.B);
        return attributes;
    }

    internal static Color OriginalColor(DrawingAttributes attributes)
    {
        if (!attributes.ContainsPropertyData(PigmentProperty)) return attributes.Color;
        int pigment = (int)attributes.GetPropertyData(PigmentProperty);
        return Color.FromArgb((byte)(pigment >> 24), (byte)(pigment >> 16), (byte)(pigment >> 8), (byte)pigment);
    }

    internal static bool IsHighlighter(DrawingAttributes attributes)
    {
        return attributes.IsHighlighter || (attributes.ContainsPropertyData(KindProperty) &&
            Equals(attributes.GetPropertyData(KindProperty), (int)PenKind.Highlighter));
    }
}
