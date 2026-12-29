using System;
using System.Windows.Ink;
using System.Windows.Media;

internal static class PaperAppearance
{
    internal static readonly string[] Options = { "White", "Cream", "Gray", "Dark" };

    internal static Color Background(string name)
    {
        Color custom;
        if (AppearanceMath.TryColor(name, out custom)) return custom;
        switch (name)
        {
            case "White": return Colors.White;
            case "Gray": return Color.FromRgb(225, 227, 230);
            case "Dark": return Color.FromRgb(42, 45, 50);
            default: return Color.FromRgb(252, 247, 232);
        }
    }

    internal static bool IsDark(Color paper) { return AppearanceMath.Contrast(Colors.White, paper) > 4.5; }

    internal static Color Ruling(string name, bool dots)
    {
        if (name == "Dark") return dots ? Color.FromRgb(86, 92, 103) : Color.FromRgb(64, 70, 80);
        if (name == "Gray") return dots ? Color.FromRgb(169, 176, 186) : Color.FromRgb(196, 202, 212);
        return dots ? Color.FromRgb(213, 213, 230) : Color.FromRgb(221, 229, 240);
    }

    internal static Color DisplayInk(Color color, string tone, bool highlighter)
    {
        Color paper = Background(tone);
        if (!IsDark(paper)) return color;
        byte opacity = color.A;
        color = AppearanceMath.Legible(color, paper, highlighter ? 5 : 4.5);
        color.A = opacity;
        return color;
    }

    internal static Stroke Adapt(Stroke source, string tone)
    {
        var themed = source as PaperStroke;
        bool dark = IsDark(Background(tone));
        if (dark && themed != null && themed.Tone == tone) return themed;
        if (!dark && themed == null) return source;
        Stroke copy = dark
            ? new PaperStroke(source, tone)
            : new Stroke(source.StylusPoints.Clone(), source.DrawingAttributes.Clone());
        if (!dark)
            foreach (Guid key in source.GetPropertyDataIds()) copy.AddPropertyData(key, source.GetPropertyData(key));
        return copy;
    }

    internal static StrokeCollection Adapt(StrokeCollection source, string tone)
    {
        if (!IsDark(Background(tone)) && !System.Linq.Enumerable.Any(source, stroke => stroke is PaperStroke)) return source;
        var collection = new StrokeCollection();
        foreach (Stroke stroke in source) collection.Add(Adapt(stroke, tone));
        foreach (Guid key in source.GetPropertyDataIds()) collection.AddPropertyData(key, source.GetPropertyData(key));
        return collection;
    }

    private sealed class PaperStroke : Stroke
    {
        internal readonly string Tone;

        public PaperStroke(Stroke source, string tone) : base(source.StylusPoints.Clone(), source.DrawingAttributes.Clone())
        {
            Tone = tone;
            foreach (Guid key in source.GetPropertyDataIds()) AddPropertyData(key, source.GetPropertyData(key));
        }

        protected override void DrawCore(DrawingContext context, DrawingAttributes attributes)
        {
            var color = DisplayInk(attributes.Color, Tone, PenStyles.IsHighlighter(attributes));
            if (color != attributes.Color)
            {
                attributes = attributes.Clone();
                attributes.Color = color;
            }
            base.DrawCore(context, attributes);
        }
    }
}
