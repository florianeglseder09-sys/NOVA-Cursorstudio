using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Resolve WPF/System.Drawing name collisions caused by UseWindowsForms.
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Brushes = System.Windows.Media.Brushes;

namespace NOVACursors;

internal sealed class DreamixDrawingEngine
{
    public string DetectFeatures(string prompt, string style, string researchContext = "")
    {
        string p = (prompt + " " + researchContext).ToLowerInvariant();
        var features = new List<string> { style.ToLowerInvariant() };
        foreach (string word in new[] { "evoli", "eevee", "pokemon", "drache", "flamme", "kristall", "stern", "herz", "blatt", "schwert", "blitz", "krone", "blume", "planet", "geister", "schädel", "katze", "wolf", "flügel", "neon", "pixel" })
            if (p.Contains(word)) features.Add(word);
        if (p.Contains("blau")) features.Add("blau");
        if (p.Contains("rot")) features.Add("rot");
        if (p.Contains("grün") || p.Contains("gruen")) features.Add("grün");
        if (p.Contains("gold")) features.Add("gold");
        if (p.Contains("violett") || p.Contains("lila") || p.Contains("purple")) features.Add("violett");
        return string.Join(",", features.Distinct());
    }

    public void CreatePng(string prompt, string style, string outputPath, DreamixKnowledgeStore knowledge, string researchContext = "")
    {
        const int size = 512;
        string p = NormalizePrompt(prompt + " " + researchContext);
        Color accent = PickAccent(p, style);
        // Imported learning images influence the palette after repeated examples.
        var learnedPalettes = new[]
        {
            (Feature: "blue", Color: Color.FromRgb(75, 145, 255)),
            (Feature: "green", Color: Color.FromRgb(75, 195, 125)),
            (Feature: "warm-red", Color: Color.FromRgb(235, 92, 82)),
            (Feature: "gold-yellow", Color: Color.FromRgb(245, 190, 65))
        };
        var learnedPalette = learnedPalettes.OrderByDescending(x => knowledge.GetPreference(x.Feature)).First();
        if (knowledge.GetPreference(learnedPalette.Feature) >= 2 &&
            learnedPalette.Feature != "neutral") accent = learnedPalette.Color;
        int preference = knowledge.GetPreference(style.ToLowerInvariant());
        if (preference >= 2) accent = Shift(accent, 1.12);
        else if (preference <= -2) accent = Shift(accent, .82);
        string[] featureNames = { "evoli", "eevee", "pokemon", "drache", "flamme", "kristall", "stern", "herz", "blatt", "schwert", "blitz", "krone", "blume", "planet", "geister", "schädel", "katze", "wolf", "flügel", "neon", "pixel" };
        int learnedFeatureBias = featureNames.Where(p.Contains).Sum(knowledge.GetPreference);
        bool addLearnedSparkles = learnedFeatureBias >= 2;
        Color dark = Color.FromRgb(20, 13, 34);
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            // Dreamix draws the requested subject, not a fixed mouse-pointer template.
            bool eevee = p.Contains("evoli") || p.Contains("eevee");
            if (eevee)
            {
                DrawEevee(dc, accent);
            }

            bool crystal = p.Contains("kristall") || p.Contains("diamant");
            bool flame = p.Contains("flamme") || p.Contains("feuer") || p.Contains("brenn");
            bool dragon = p.Contains("drache") || p.Contains("dragon");
            bool star = p.Contains("stern") || p.Contains("kosm") || p.Contains("magisch");
            bool heart = p.Contains("herz");
            bool leaf = p.Contains("blatt") || p.Contains("natur");
            bool sword = p.Contains("schwert");
            bool lightning = p.Contains("blitz") || p.Contains("elektr");
            bool flower = p.Contains("blume");

            if (!eevee && crystal) DrawCrystal(dc, accent);
            if (!eevee && flame) DrawFlames(dc, accent);
            if (!eevee && dragon) DrawDragon(dc, accent);
            if (!eevee && star) DrawStars(dc, accent);
            if (!eevee && heart) DrawHeart(dc, accent);
            if (!eevee && leaf) DrawLeaf(dc, accent);
            if (!eevee && sword) DrawSword(dc, accent);
            if (!eevee && lightning) DrawLightning(dc, accent);
            if (!eevee && flower) DrawFlower(dc, accent);

            if (!eevee && !(crystal || flame || dragon || star || heart || leaf || sword || lightning || flower))
                DrawOrnaments(dc, accent, p);
            if (addLearnedSparkles) DrawStars(dc, Shift(accent, 1.15));

            if (!eevee && style.Contains("Pixel", StringComparison.OrdinalIgnoreCase))
                DrawPixelCorners(dc, accent);
            else if (!eevee && style.Contains("Cute", StringComparison.OrdinalIgnoreCase))
                DrawCuteDetails(dc, accent);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }

    private static string NormalizePrompt(string value)
    {
        string p = value.ToLowerInvariant();
        return p.Replace("é", "e").Replace("è", "e").Replace("ë", "e");
    }

    // Stylized, original vector interpretation of Eevee: ears, fox-like body,
    // cream neck ruff and bushy tail are deliberately drawn as separate shapes.
    private static void DrawEevee(DrawingContext dc, Color accent)
    {
        Color fur = Color.FromRgb(151, 91, 48);
        Color furLight = Color.FromRgb(190, 126, 72);
        Color cream = Color.FromRgb(246, 226, 190);
        Color innerEar = Color.FromRgb(91, 48, 48);
        var outline = new Pen(new SolidColorBrush(Color.FromRgb(75, 43, 35)), 7);

        // Tail behind the body, with its characteristic pale tip.
        dc.DrawGeometry(new SolidColorBrush(fur), outline,
            Geometry.Parse("M 330,300 C 390,275 421,309 421,354 C 420,401 377,430 340,395 C 363,387 374,367 359,350 C 344,333 324,337 310,349 Z"));
        dc.DrawGeometry(new SolidColorBrush(cream), null,
            Geometry.Parse("M 393,374 C 414,349 405,322 382,319 C 405,320 423,340 416,365 C 411,383 394,397 374,399 Z"));

        // Ears: tall, pointed, and clearly separated.
        dc.DrawGeometry(new SolidColorBrush(fur), outline,
            Geometry.Parse("M 190,190 C 166,135 145,77 155,43 C 190,58 222,105 238,163 Z"));
        dc.DrawGeometry(new SolidColorBrush(fur), outline,
            Geometry.Parse("M 270,164 C 284,103 317,58 354,43 C 361,91 343,151 311,194 Z"));
        dc.DrawGeometry(new SolidColorBrush(innerEar), null,
            Geometry.Parse("M 185,145 C 174,111 166,82 166,66 C 189,85 207,115 218,151 Z"));
        dc.DrawGeometry(new SolidColorBrush(innerEar), null,
            Geometry.Parse("M 294,151 C 308,111 328,82 343,67 C 341,100 328,132 309,160 Z"));

        // Body and head.
        dc.DrawGeometry(new SolidColorBrush(fur), outline,
            Geometry.Parse("M 177,292 C 173,246 205,218 251,220 C 302,216 340,253 344,305 L 331,374 C 310,398 204,399 181,369 Z"));
        dc.DrawGeometry(new SolidColorBrush(furLight), outline,
            Geometry.Parse("M 178,205 C 174,160 211,130 255,137 C 302,139 326,175 314,221 C 307,254 281,275 245,270 C 205,269 180,245 178,205 Z"));

        // Fluffy cream neck ruff.
        dc.DrawGeometry(new SolidColorBrush(cream), new Pen(new SolidColorBrush(Color.FromRgb(115, 77, 52)), 5),
            Geometry.Parse("M 190,255 C 204,239 216,247 226,258 C 239,240 253,243 263,257 C 278,240 294,248 300,265 C 320,261 328,279 318,294 C 329,311 312,328 296,320 C 284,340 266,331 260,319 C 244,337 226,326 225,312 C 205,323 190,307 198,292 C 183,282 181,266 190,255 Z"));

        // Face, eyes, nose and small smile.
        dc.DrawEllipse(Brushes.White, null, new Point(220,207), 9, 13);
        dc.DrawEllipse(Brushes.White, null, new Point(278,207), 9, 13);
        dc.DrawEllipse(Brushes.Black, null, new Point(223,210), 4, 8);
        dc.DrawEllipse(Brushes.Black, null, new Point(281,210), 4, 8);
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(73, 43, 37)), null, new Point(251,228), 5, 4);
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(73, 43, 37)), 3), new Point(251,231), new Point(251,240));
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(73, 43, 37)), 2), new Point(251,240), new Point(241,245));
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(73, 43, 37)), 2), new Point(251,240), new Point(261,245));

        // Four visible paws.
        foreach (double x in new[] { 202d, 293d })
        {
            dc.DrawEllipse(new SolidColorBrush(fur), outline, new Point(x,370), 23, 18);
            dc.DrawLine(new Pen(new SolidColorBrush(cream), 2), new Point(x,378), new Point(x,386));
        }
    }

    private static Color PickAccent(string p, string style)
    {
        if (p.Contains("blau")) return Color.FromRgb(50, 165, 255);
        if (p.Contains("rot")) return Color.FromRgb(255, 75, 92);
        if (p.Contains("grün") || p.Contains("gruen")) return Color.FromRgb(75, 220, 135);
        if (p.Contains("gold") || p.Contains("golden")) return Color.FromRgb(255, 190, 55);
        if (p.Contains("rosa") || p.Contains("pink")) return Color.FromRgb(255, 105, 190);
        if (p.Contains("lila") || p.Contains("violett")) return Color.FromRgb(185, 105, 255);
        if (style.Contains("Neon", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(50, 225, 255);
        if (style.Contains("Cute", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(255, 140, 200);
        if (style.Contains("Fantasy", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(180, 125, 255);
        if (style.Contains("Minimal", StringComparison.OrdinalIgnoreCase)) return Color.FromRgb(220, 225, 240);
        return Color.FromRgb(160, 105, 255);
    }
    private static Color Shift(Color c, double f) => Color.FromRgb((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255));
    private static void DrawCrystal(DrawingContext dc, Color c)
    {
        var g = Geometry.Parse("M 285,78 L 354,116 L 376,190 L 321,244 L 255,207 L 247,132 Z");
        dc.DrawGeometry(new LinearGradientBrush(Colors.White, c, 60), new Pen(Brushes.White, 5), g);
        dc.DrawLine(new Pen(new SolidColorBrush(Shift(c, .55)), 5), new Point(285,78), new Point(321,244));
        dc.DrawLine(new Pen(Brushes.White, 3), new Point(247,132), new Point(354,116));
    }
    private static void DrawFlames(DrawingContext dc, Color c)
    {
        var flame = Geometry.Parse("M 290,255 C 240,190 310,165 300,105 C 375,165 370,213 340,255 C 360,220 405,220 408,175 C 465,255 390,318 330,305 C 270,300 240,350 205,330 C 250,310 260,280 290,255 Z");
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(225, 255, 85, 35)), new Pen(new SolidColorBrush(c), 7), flame);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(230, 255, 220, 100)), null, Geometry.Parse("M 318,270 C 285,230 330,205 329,175 C 365,220 356,250 340,274 Z"));
    }
    private static void DrawDragon(DrawingContext dc, Color c)
    {
        dc.DrawGeometry(new SolidColorBrush(Shift(c, .8)), new Pen(Brushes.White, 4), Geometry.Parse("M 275,120 C 310,65 385,80 402,130 L 375,160 L 405,190 L 350,200 L 320,175 L 285,185 L 300,150 Z"));
        dc.DrawGeometry(new SolidColorBrush(c), new Pen(Brushes.White, 3), Geometry.Parse("M 305,125 Q 250,75 270,45 Q 325,65 342,112 Z"));
        dc.DrawEllipse(Brushes.White, null, new Point(365,133), 7, 7);
        dc.DrawEllipse(Brushes.Black, null, new Point(367,133), 3, 5);
        dc.DrawLine(new Pen(Brushes.White, 3), new Point(378,174), new Point(395,169));
    }
    private static void DrawStars(DrawingContext dc, Color c)
    {
        foreach (var pt in new[] { new Point(390,65), new Point(430,235), new Point(255,35), new Point(180,205), new Point(370,330) })
            DrawStar(dc, pt, 16, c);
    }
    private static void DrawStar(DrawingContext dc, Point p, double r, Color c)
    {
        var g = new StreamGeometry(); using (var ctx = g.Open()) { for (int i=0;i<10;i++) { double a=-Math.PI/2+i*Math.PI/5; double rr=i%2==0?r:r*.42; var q=new Point(p.X+Math.Cos(a)*rr,p.Y+Math.Sin(a)*rr); if(i==0)ctx.BeginFigure(q,true,true);else ctx.LineTo(q,true,false); } }
        g.Freeze(); dc.DrawGeometry(new SolidColorBrush(c), new Pen(Brushes.White, 2), g);
    }
    private static void DrawHeart(DrawingContext dc, Color c) => dc.DrawGeometry(new SolidColorBrush(c), new Pen(Brushes.White, 4), Geometry.Parse("M 300,110 C 260,65 210,125 255,170 L 310,225 L 365,170 C 410,120 355,65 320,110 L 310,125 Z"));
    private static void DrawLeaf(DrawingContext dc, Color c) { dc.DrawGeometry(new SolidColorBrush(c), new Pen(Brushes.White, 4), Geometry.Parse("M 250,210 C 235,105 330,65 405,85 C 390,180 330,245 250,210 Z")); dc.DrawLine(new Pen(Brushes.White, 4), new Point(250,210), new Point(385,100)); }
    private static void DrawSword(DrawingContext dc, Color c) { dc.PushTransform(new RotateTransform(35, 330, 170)); dc.DrawGeometry(new LinearGradientBrush(Colors.White,c,0), new Pen(Brushes.White,3), Geometry.Parse("M 325,60 L 350,160 L 335,210 L 315,160 Z")); dc.DrawRectangle(new SolidColorBrush(c), new Pen(Brushes.White,3), new Rect(285,205,90,13)); dc.DrawRectangle(Brushes.White, null, new Rect(325,218,14,55)); dc.Pop(); }
    private static void DrawLightning(DrawingContext dc, Color c) => dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255,240,90)), new Pen(new SolidColorBrush(c),5), Geometry.Parse("M 345,55 L 270,175 L 320,170 L 275,300 L 400,145 L 345,155 Z"));
    private static void DrawFlower(DrawingContext dc, Color c) { for(int i=0;i<6;i++){dc.PushTransform(new RotateTransform(i*60,330,160));dc.DrawEllipse(new SolidColorBrush(c),new Pen(Brushes.White,2),new Point(330,112),20,34);dc.Pop();} dc.DrawEllipse(Brushes.Gold,null,new Point(330,160),17,17); }
    private static void DrawOrnaments(DrawingContext dc, Color c, string p) { DrawStar(dc,new Point(330,135),28,c); dc.DrawEllipse(null,new Pen(new SolidColorBrush(c),5),new Point(350,235),46,46); dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(110,c.R,c.G,c.B)),null,new Point(350,235),18,18); }
    private static void DrawPixelCorners(DrawingContext dc, Color c) { for(int i=0;i<5;i++){dc.DrawRectangle(new SolidColorBrush(c),null,new Rect(290+i*18,45,13,13));dc.DrawRectangle(new SolidColorBrush(c),null,new Rect(390,260+i*18,13,13));} }
    private static void DrawCuteDetails(DrawingContext dc, Color c) { dc.DrawEllipse(Brushes.White,null,new Point(300,170),7,10); dc.DrawEllipse(Brushes.White,null,new Point(345,170),7,10); dc.DrawEllipse(new SolidColorBrush(c),null,new Point(280,195),12,7); dc.DrawEllipse(new SolidColorBrush(c),null,new Point(365,195),12,7); }
}
