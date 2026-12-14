
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Eindeutige Zuordnung zu WPF:
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace NOVACursors;

internal sealed class DreamixDrawingEngine
{
    public string DetectFeatures(string prompt, string style, string researchContext = "")
    {
        string p = (prompt + " " + researchContext).ToLowerInvariant();
        var features = new List<string> { style.ToLowerInvariant() };

        foreach (string word in new[]
        {
            "drache", "flamme", "kristall", "stern", "herz",
            "blatt", "schwert", "blitz", "krone", "blume",
            "planet", "geister", "schädel", "katze", "wolf",
            "flügel", "neon", "pixel"
        })
        {
            if (p.Contains(word))
                features.Add(word);
        }

        if (p.Contains("blau")) features.Add("blau");
        if (p.Contains("rot")) features.Add("rot");
        if (p.Contains("grün") || p.Contains("gruen")) features.Add("grün");
        if (p.Contains("gold")) features.Add("gold");
        if (p.Contains("violett") || p.Contains("lila") || p.Contains("purple"))
            features.Add("violett");

        return string.Join(",", features.Distinct());
    }

    public void CreatePng(
        string prompt,
        string style,
        string outputPath,
        DreamixKnowledgeStore knowledge,
        string researchContext = "")
    {
        const int size = 512;

        string p = (prompt + " " + researchContext).ToLowerInvariant();

        Color accent = PickAccent(p, style);

        int preference = knowledge.GetPreference(style.ToLowerInvariant());

        if (preference >= 2)
            accent = Shift(accent, 1.12);
        else if (preference <= -2)
            accent = Shift(accent, .82);

        string[] featureNames =
        {
            "drache", "flamme", "kristall", "stern", "herz",
            "blatt", "schwert", "blitz", "krone", "blume",
            "planet", "geister", "schädel", "katze", "wolf",
            "flügel", "neon", "pixel"
        };

        int learnedFeatureBias =
            featureNames.Where(p.Contains).Sum(knowledge.GetPreference);

        bool addLearnedSparkles = learnedFeatureBias >= 2;

        Color dark = Color.FromRgb(20, 13, 34);

        var visual = new DrawingVisual();

        using (DrawingContext dc = visual.RenderOpen())
        {
            // Cursor body
            var pointer = Geometry.Parse(
                "M 78,48 L 78,390 L 165,306 L 222,430 L 278,404 L 221,280 L 344,278 Z");

            var gradient = new LinearGradientBrush(
                accent,
                Shift(accent, 0.48),
                35);

            dc.DrawGeometry(
                new SolidColorBrush(Color.FromArgb(235, dark.R, dark.G, dark.B)),
                new Pen(
                    new SolidColorBrush(Color.FromArgb(
                        245, accent.R, accent.G, accent.B)), 13),
                pointer);

            dc.DrawGeometry(
                gradient,
                new Pen(new SolidColorBrush(
                    Color.FromRgb(248, 239, 255)), 4),
                Geometry.Parse("M 103,91 L 103,330 L 164,270 L 204,357"));

            bool crystal = p.Contains("kristall") || p.Contains("diamant");
            bool flame = p.Contains("flamme") || p.Contains("feuer") || p.Contains("brenn");
            bool dragon = p.Contains("drache") || p.Contains("dragon");
            bool star = p.Contains("stern") || p.Contains("kosm") || p.Contains("magisch");
            bool heart = p.Contains("herz");
            bool leaf = p.Contains("blatt") || p.Contains("natur");
            bool sword = p.Contains("schwert");
            bool lightning = p.Contains("blitz") || p.Contains("elektr");
            bool flower = p.Contains("blume");

            if (crystal) DrawCrystal(dc, accent);
            if (flame) DrawFlames(dc, accent);
            if (dragon) DrawDragon(dc, accent);
            if (star) DrawStars(dc, accent);
            if (heart) DrawHeart(dc, accent);
            if (leaf) DrawLeaf(dc, accent);
            if (sword) DrawSword(dc, accent);
            if (lightning) DrawLightning(dc, accent);
            if (flower) DrawFlower(dc, accent);

            if (!(crystal || flame || dragon || star || heart ||
                  leaf || sword || lightning || flower))
            {
                DrawOrnaments(dc, accent, p);
            }

            if (addLearnedSparkles)
                DrawStars(dc, Shift(accent, 1.15));

            if (style.Contains("Pixel", StringComparison.OrdinalIgnoreCase))
                DrawPixelCorners(dc, accent);
            else if (style.Contains("Cute", StringComparison.OrdinalIgnoreCase))
                DrawCuteDetails(dc, accent);
            else if (style.Contains("Neon", StringComparison.OrdinalIgnoreCase))
            {
                dc.DrawGeometry(
                    null,
                    new Pen(new SolidColorBrush(Color.FromArgb(
                        100, accent.R, accent.G, accent.B)), 24),
                    pointer);
            }
        }

        var bitmap = new RenderTargetBitmap(
            size, size, 96, 96, PixelFormats.Pbgra32);

        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        string? directory = Path.GetDirectoryName(outputPath);

        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }

    private static Color PickAccent(string p, string style)
    {
        if (p.Contains("blau"))
            return Color.FromRgb(50, 165, 255);

        if (p.Contains("rot"))
            return Color.FromRgb(255, 75, 92);

        if (p.Contains("grün") || p.Contains("gruen"))
            return Color.FromRgb(75, 220, 135);

        if (p.Contains("gold") || p.Contains("golden"))
            return Color.FromRgb(255, 190, 55);

        if (p.Contains("rosa") || p.Contains("pink"))
            return Color.FromRgb(255, 105, 190);

        if (p.Contains("lila") || p.Contains("violett"))
            return Color.FromRgb(185, 105, 255);

        if (style.Contains("Neon", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(50, 225, 255);

        if (style.Contains("Cute", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(255, 140, 200);

        if (style.Contains("Fantasy", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(180, 125, 255);

        if (style.Contains("Minimal", StringComparison.OrdinalIgnoreCase))
            return Color.FromRgb(220, 225, 240);

        return Color.FromRgb(160, 105, 255);
    }

    private static Color Shift(Color c, double f)
    {
        return Color.FromRgb(
            (byte)Math.Clamp(c.R * f, 0, 255),
            (byte)Math.Clamp(c.G * f, 0, 255),
            (byte)Math.Clamp(c.B * f, 0, 255));
    }

    private static void DrawCrystal(DrawingContext dc, Color c)
    {
        var g = Geometry.Parse(
            "M 285,78 L 354,116 L 376,190 L 321,244 L 255,207 L 247,132 Z");

        dc.DrawGeometry(
            new LinearGradientBrush(Colors.White, c, 60),
            new Pen(Brushes.White, 5), g);

        dc.DrawLine(
            new Pen(new SolidColorBrush(Shift(c, .55)), 5),
            new Point(285, 78), new Point(321, 244));

        dc.DrawLine(
            new Pen(Brushes.White, 3),
            new Point(247, 132), new Point(354, 116));
    }

    private static void DrawFlames(DrawingContext dc, Color c)
    {
        var flame = Geometry.Parse(
            "M 290,255 C 240,190 310,165 300,105 C 375,165 370,213 340,255 C 360,220 405,220 408,175 C 465,255 390,318 330,305 C 270,300 240,350 205,330 C 250,310 260,280 290,255 Z");

        dc.DrawGeometry(
            new SolidColorBrush(Color.FromArgb(225, 255, 85, 35)),
            new Pen(new SolidColorBrush(c), 7), flame);

        dc.DrawGeometry(
            new SolidColorBrush(Color.FromArgb(230, 255, 220, 100)),
            null,
            Geometry.Parse(
                "M 318,270 C 285,230 330,205 329,175 C 365,220 356,250 340,274 Z"));
    }

    private static void DrawDragon(DrawingContext dc, Color c)
    {
        dc.DrawGeometry(
            new SolidColorBrush(Shift(c, .8)),
            new Pen(Brushes.White, 4),
            Geometry.Parse(
                "M 275,120 C 310,65 385,80 402,130 L 375,160 L 405,190 L 350,200 L 320,175 L 285,185 L 300,150 Z"));

        dc.DrawGeometry(
            new SolidColorBrush(c),
            new Pen(Brushes.White, 3),
            Geometry.Parse(
                "M 305,125 Q 250,75 270,45 Q 325,65 342,112 Z"));

        dc.DrawEllipse(Brushes.White, null, new Point(365, 133), 7, 7);
        dc.DrawEllipse(Brushes.Black, null, new Point(367, 133), 3, 5);

        dc.DrawLine(
            new Pen(Brushes.White, 3),
            new Point(378, 174), new Point(395, 169));
    }

    private static void DrawStars(DrawingContext dc, Color c)
    {
        foreach (var pt in new[]
        {
            new Point(390, 65),
            new Point(430, 235),
            new Point(255, 35),
            new Point(180, 205),
            new Point(370, 330)
        })
        {
            DrawStar(dc, pt, 16, c);
        }
    }

    private static void DrawStar(
        DrawingContext dc, Point p, double r, Color c)
    {
        var g = new StreamGeometry();

        using (var ctx = g.Open())
        {
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                double rr = i % 2 == 0 ? r : r * .42;

                var q = new Point(
                    p.X + Math.Cos(a) * rr,
                    p.Y + Math.Sin(a) * rr);

                if (i == 0)
                    ctx.BeginFigure(q, true, true);
                else
                    ctx.LineTo(q, true, false);
            }
        }

        g.Freeze();

        dc.DrawGeometry(
            new SolidColorBrush(c),
            new Pen(Brushes.White, 2), g);
    }

    private static void DrawHeart(DrawingContext dc, Color c)
    {
        dc.DrawGeometry(
            new SolidColorBrush(c),
            new Pen(Brushes.White, 4),
            Geometry.Parse(
                "M 300,110 C 260,65 210,125 255,170 L 310,225 L 365,170 C 410,120 355,65 320,110 L 310,125 Z"));
    }

    private static void DrawLeaf(DrawingContext dc, Color c)
    {
        dc.DrawGeometry(
            new SolidColorBrush(c),
            new Pen(Brushes.White, 4),
            Geometry.Parse(
                "M 250,210 C 235,105 330,65 405,85 C 390,180 330,245 250,210 Z"));

        dc.DrawLine(
            new Pen(Brushes.White, 4),
            new Point(250, 210), new Point(385, 100));
    }

    private static void DrawSword(DrawingContext dc, Color c)
    {
        dc.PushTransform(new RotateTransform(35, 330, 170));

        dc.DrawGeometry(
            new LinearGradientBrush(Colors.White, c, 0),
            new Pen(Brushes.White, 3),
            Geometry.Parse(
                "M 325,60 L 350,160 L 335,210 L 315,160 Z"));

        dc.DrawRectangle(
            new SolidColorBrush(c),
            new Pen(Brushes.White, 3),
            new Rect(285, 205, 90, 13));

        dc.DrawRectangle(
            Brushes.White, null,
            new Rect(325, 218, 14, 55));

        dc.Pop();
    }

    private static void DrawLightning(DrawingContext dc, Color c)
    {
        dc.DrawGeometry(
            new SolidColorBrush(Color.FromRgb(255, 240, 90)),
            new Pen(new SolidColorBrush(c), 5),
            Geometry.Parse(
                "M 345,55 L 270,175 L 320,170 L 275,300 L 400,145 L 345,155 Z"));
    }

    private static void DrawFlower(DrawingContext dc, Color c)
    {
        for (int i = 0; i < 6; i++)
        {
            dc.PushTransform(new RotateTransform(i * 60, 330, 160));

            dc.DrawEllipse(
                new SolidColorBrush(c),
                new Pen(Brushes.White, 2),
                new Point(330, 112), 20, 34);

            dc.Pop();
        }

        dc.DrawEllipse(
            Brushes.Gold, null,
            new Point(330, 160), 17, 17);
    }

    private static void DrawOrnaments(
        DrawingContext dc, Color c, string p)
    {
        DrawStar(dc, new Point(330, 135), 28, c);

        dc.DrawEllipse(
            null,
            new Pen(new SolidColorBrush(c), 5),
            new Point(350, 235), 46, 46);

        dc.DrawEllipse(
            new SolidColorBrush(Color.FromArgb(
                110, c.R, c.G, c.B)),
            null,
            new Point(350, 235), 18, 18);
    }

    private static void DrawPixelCorners(DrawingContext dc, Color c)
    {
        for (int i = 0; i < 5; i++)
        {
            dc.DrawRectangle(
                new SolidColorBrush(c), null,
                new Rect(290 + i * 18, 45, 13, 13));

            dc.DrawRectangle(
                new SolidColorBrush(c), null,
                new Rect(390, 260 + i * 18, 13, 13));
        }
    }

    private static void DrawCuteDetails(DrawingContext dc, Color c)
    {
        dc.DrawEllipse(
            Brushes.White, null,
            new Point(300, 170), 7, 10);

        dc.DrawEllipse(
            Brushes.White, null,
            new Point(345, 170), 7, 10);

        dc.DrawEllipse(
            new SolidColorBrush(c), null,
            new Point(280, 195), 12, 7);

        dc.DrawEllipse(
            new SolidColorBrush(c), null,
            new Point(365, 195), 12, 7);
    }
}
