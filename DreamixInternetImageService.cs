using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOVACursors;

/// <summary>
/// Retrieves openly licensed raster images from Wikimedia Commons and prepares
/// a transparent 512x512 PNG. Background removal is an edge-colour heuristic,
/// not a neural segmentation model; it works best with plain backgrounds.
/// </summary>
internal sealed class DreamixInternetImageService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(35) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NOVA-Cursorstudio-Dreamix/1.0 (Wikimedia Commons image search)");
        return client;
    }

    public async Task<DreamixInternetImageResult> SearchAndPrepareAsync(string prompt, string outputFolder, Action<string>? report = null)
    {
        Directory.CreateDirectory(outputFolder);
        string query = CleanQuery(prompt);
        if (query.Length < 2) throw new InvalidOperationException("Bitte gib ein konkretes Motiv für die Bildersuche ein.");

        report?.Invoke($"Suche nach frei lizenzierten Bildern zu „{query}“ auf Wikimedia Commons …");
        string api = "https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrnamespace=6&gsrlimit=20&gsrsearch="
            + Uri.EscapeDataString("filetype:bitmap " + query)
            + "&prop=imageinfo&iiprop=url%7Cextmetadata&iiurlwidth=1200&format=json&formatversion=2";

        using JsonDocument doc = JsonDocument.Parse(await Http.GetStringAsync(api));
        if (!doc.RootElement.TryGetProperty("query", out JsonElement queryNode)
            || !queryNode.TryGetProperty("pages", out JsonElement pages)
            || pages.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Wikimedia Commons hat keine passenden Bilddateien gefunden.");

        var candidates = new List<(string Title, string Url, string License, string Artist, string Credit, string PageUrl)>();
        foreach (JsonElement page in pages.EnumerateArray())
        {
            if (!page.TryGetProperty("imageinfo", out JsonElement infoArray) || infoArray.GetArrayLength() == 0) continue;
            JsonElement info = infoArray[0];
            string url = GetString(info, "thumburl") ?? GetString(info, "url") ?? "";
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            JsonElement metadata = info.TryGetProperty("extmetadata", out var meta) ? meta : default;
            string license = MetadataValue(metadata, "LicenseShortName");
            if (!IsReusableLicense(license)) continue;
            string title = GetString(page, "title") ?? "Wikimedia Commons image";
            string artist = MetadataValue(metadata, "Artist");
            string credit = MetadataValue(metadata, "Credit");
            string pageUrl = MetadataValue(metadata, "URL");
            if (string.IsNullOrWhiteSpace(pageUrl)) pageUrl = "https://commons.wikimedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_'));
            candidates.Add((title, url, license, StripHtml(artist), StripHtml(credit), pageUrl));
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException("Es wurde kein passendes Bild mit einer unterstützten freien Lizenz (CC0, Public Domain, CC BY oder CC BY-SA) gefunden.");

        // Prefer filenames that contain more of the user's subject words.
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = candidates.OrderByDescending(c => words.Count(w => c.Title.Contains(w, StringComparison.OrdinalIgnoreCase))).First();
        report?.Invoke($"Bild gefunden: {selected.Title}");
        report?.Invoke($"Lizenz geprüft: {selected.License}. Bild wird heruntergeladen …");

        byte[] bytes = await Http.GetByteArrayAsync(selected.Url);
        string sourcePath = Path.Combine(outputFolder, "Dreamix-Quelle-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + GetSafeExtension(selected.Url));
        await File.WriteAllBytesAsync(sourcePath, bytes);
        report?.Invoke("Hintergrund wird anhand der Randfarben entfernt und das Motiv auf 512 × 512 angepasst …");

        string outputPath = Path.Combine(outputFolder, "Dreamix-Internet-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
        RemoveFlatBackgroundAndFit(sourcePath, outputPath);
        string attributionPath = Path.ChangeExtension(outputPath, ".source.txt");
        await File.WriteAllTextAsync(attributionPath,
            "Quelle: " + selected.Title + Environment.NewLine +
            "Urheber: " + (string.IsNullOrWhiteSpace(selected.Artist) ? "Angabe fehlt in den Metadaten" : selected.Artist) + Environment.NewLine +
            "Lizenz: " + selected.License + Environment.NewLine +
            "Quellseite: " + selected.PageUrl + Environment.NewLine +
            "Hinweis: Der Hintergrund wurde lokal algorithmisch entfernt; Kanten können Nacharbeit benötigen." + Environment.NewLine);

        return new DreamixInternetImageResult(outputPath, selected.Title, selected.License, selected.PageUrl, attributionPath);
    }

    private static string CleanQuery(string prompt)
    {
        string value = prompt.Trim();
        string[] remove = { "cursor", "mauszeiger", "hintergrund transparent", "freigestellt", "png", "bild", "bilder" };
        foreach (string word in remove) value = System.Text.RegularExpressions.Regex.Replace(value, @"\b" + System.Text.RegularExpressions.Regex.Escape(word) + @"\b", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        value = System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " ").Trim(' ', ',', '.', ';');
        return value.Length > 100 ? value[..100] : value;
    }

    private static bool IsReusableLicense(string license)
    {
        string value = license.ToLowerInvariant();
        return value.Contains("cc0") || value.Contains("public domain") || value.Contains("gemeinfrei")
            || value.Contains("cc by") || value.Contains("cc-by") || value.Contains("cc by-sa") || value.Contains("cc-by-sa");
    }

    private static string MetadataValue(JsonElement metadata, string key)
    {
        if (metadata.ValueKind != JsonValueKind.Object || !metadata.TryGetProperty(key, out var item)) return "";
        string value = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("value", out var v) ? v.GetString() ?? "" : item.ToString();
        return value.Trim();
    }

    private static string? GetString(JsonElement element, string key)
        => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string StripHtml(string value)
    {
        string clean = System.Text.RegularExpressions.Regex.Replace(value, "<.*?>", " ");
        return System.Net.WebUtility.HtmlDecode(clean).Trim();
    }

    private static string GetSafeExtension(string url)
    {
        string extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
        return extension is ".png" or ".jpg" or ".jpeg" or ".webp" ? extension : ".img";
    }

    private static void RemoveFlatBackgroundAndFit(string sourcePath, string outputPath)
    {
        BitmapImage bitmap = new();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(sourcePath));
        bitmap.DecodePixelWidth = 1200;
        bitmap.EndInit();
        bitmap.Freeze();

        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth, height = converted.PixelHeight, stride = width * 4;
        byte[] pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        int sampleStep = Math.Max(1, Math.Min(width, height) / 80);
        long rr = 0, gg = 0, bb = 0; int samples = 0;
        (int X, int Y)[] corners = { (0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1) };
        foreach (var corner in corners)
        {
            int i = corner.Y * stride + corner.X * 4;
            bb += pixels[i]; gg += pixels[i + 1]; rr += pixels[i + 2]; samples++;
        }
        int bgB = (int)(bb / samples), bgG = (int)(gg / samples), bgR = (int)(rr / samples);

        // Flood-fill only edge-connected pixels close to the estimated background colour.
        bool[] visited = new bool[width * height];
        int[] queue = new int[width * height]; int head = 0, tail = 0;
        void Enqueue(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int p = y * width + x;
            if (visited[p]) return;
            int i = p * 4;
            int distance = Math.Abs(pixels[i] - bgB) + Math.Abs(pixels[i + 1] - bgG) + Math.Abs(pixels[i + 2] - bgR);
            if (pixels[i + 3] == 0 || distance <= 72)
            {
                visited[p] = true;
                queue[tail++] = p;
            }
        }
        for (int x = 0; x < width; x += sampleStep) { Enqueue(x, 0); Enqueue(x, height - 1); }
        for (int y = 0; y < height; y += sampleStep) { Enqueue(0, y); Enqueue(width - 1, y); }
        while (head < tail)
        {
            int p = queue[head++]; pixels[p * 4 + 3] = 0;
            int x = p % width, y = p / width;
            Enqueue(x - 1, y); Enqueue(x + 1, y); Enqueue(x, y - 1); Enqueue(x, y + 1);
        }

        var transparent = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        transparent.Freeze();
        double scale = Math.Min(420.0 / width, 420.0 / height);
        double drawWidth = width * scale, drawHeight = height * scale;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(transparent, new Rect((512 - drawWidth) / 2, (512 - drawHeight) / 2, drawWidth, drawHeight));
        }
        var render = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(render));
        using FileStream stream = File.Create(outputPath);
        encoder.Save(stream);
    }
}

internal sealed record DreamixInternetImageResult(string ImagePath, string SourceTitle, string License, string SourceUrl, string AttributionPath);
