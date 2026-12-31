using System.Xml.Linq;

namespace BeamScribe.Core.Import;

internal static class SvgStyleResolver
{
    private static readonly string[] StylePresentationAttributes =
    [
        "display",
        "visibility",
        "stroke",
        "fill",
        "clip-path",
        "mask",
        "filter"
    ];

    public static SvgStyleState MergeStyle(SvgStyleState parent, XElement el, out bool usesClipMaskOrFilter)
    {
        string? stroke = parent.Stroke;
        string? fill = parent.Fill;
        bool visible = parent.IsVisible;
        bool clipMaskFilter = false;

        void ApplyStyleProperty(string prop, string val)
        {
            switch (prop)
            {
                case "display":
                    if (val.Equals("none", StringComparison.OrdinalIgnoreCase)) visible = false;
                    break;
                case "visibility":
                    if (val.Equals("hidden", StringComparison.OrdinalIgnoreCase) || val.Equals("collapse", StringComparison.OrdinalIgnoreCase))
                        visible = false;
                    break;
                case "stroke":
                    stroke = val;
                    break;
                case "fill":
                    fill = val;
                    break;
                case "clip-path" or "mask" or "filter":
                    if (!val.Equals("none", StringComparison.OrdinalIgnoreCase)) clipMaskFilter = true;
                    break;
            }
        }

        foreach (string prop in StylePresentationAttributes)
        {
            var val = (string?)el.Attribute(prop);
            if (!string.IsNullOrWhiteSpace(val))
            {
                ApplyStyleProperty(prop, val.Trim());
            }
        }

        string? styleAttr = (string?)el.Attribute("style");
        if (!string.IsNullOrWhiteSpace(styleAttr))
        {
            foreach (var decl in styleAttr.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int idx = decl.IndexOf(':');
                if (idx <= 0) continue;
                string prop = decl[..idx].Trim().ToLowerInvariant();
                string val = decl[(idx + 1)..].Trim();
                ApplyStyleProperty(prop, val);
            }
        }

        usesClipMaskOrFilter = clipMaskFilter;
        return new SvgStyleState { Stroke = stroke, Fill = fill, IsVisible = visible };
    }
}
