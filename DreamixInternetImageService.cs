using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOVACursors;

/// <summary>
/// Searches multiple Google Images result pages, scores accessible candidates, and prepares the best technical match for local cursor use. Google does not provide a free public image-download API;
/// parsing its results page is best-effort and may stop working if Google changes it.
/// Image rights are not verified by Google Images.
/// </summary>
internal sealed class DreamixInternetImageService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(35) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de-DE,de;q=0.9,en;q=0.8");
        return client;
    }

    public async Task<DreamixInternetImageResult> SearchAndPrepareAsync(string prompt, string outputFolder, Action<string>? report = null)
    {
        Directory.CreateDirectory(outputFolder);
        string query = CleanQuery(prompt);
        if (query.Length < 2) throw new InvalidOperationException("Bitte gib ein konkretes Motiv für die Bildersuche ein.");

        const int targetResults = 10000;
        const int pageSize = 10000;
        const int maxPages = 10000;
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string baseUrl = "https://www.google.com/search?tbm=isch&hl=de&num=100&q=" + Uri.EscapeDataString(query);

        report?.Invoke($"Google Bilder: Suche bis zu {targetResults:N0} Treffer in mehreren Suchseiten …");
        for (int page = 0; page < maxPages && candidates.Count < targetResults; page++)
        {
            string pageUrl = baseUrl + "&ijn=" + page + "&start=" + (page * pageSize);
            string html;
            try { html = await Http.GetStringAsync(pageUrl); }
            catch (HttpRequestException ex)
            {
                report?.Invoke($"Google hat die Suche nach {candidates.Count:N0} Bildadressen begrenzt oder abgebrochen.");
                if (candidates.Count == 0)
                    throw new InvalidOperationException("Google Bilder konnte nicht erreicht werden oder hat die Suche blockiert.", ex);
                break;
            }

            string decodedHtml = WebUtility.HtmlDecode(html)
                .Replace("\\u003d", "=").Replace("\\u0026", "&").Replace("\\/", "/");

            foreach (Match match in Regex.Matches(decodedHtml, @"https?://[^""'\\\s<>]+", RegexOptions.IgnoreCase))
            {
                string url = match.Value.TrimEnd(',', ';', ')', ']', '}').Replace("&amp;", "&");
                bool looksLikeImage = Regex.IsMatch(url, @"\.(jpg|jpeg|png|webp|gif)(?:[?#&]|$)", RegexOptions.IgnoreCase);
                bool googlePreview = url.Contains("gstatic.com", StringComparison.OrdinalIgnoreCase)
                    || url.Contains("googleusercontent.com", StringComparison.OrdinalIgnoreCase);
                if ((looksLikeImage || googlePreview) && seen.Add(url)) candidates.Add(url);
            }

            foreach (Match match in Regex.Matches(decodedHtml, @"(?:src|data-src|data-iurl)=""(https?://[^""]+)""", RegexOptions.IgnoreCase))
            {
                string url = match.Groups[1].Value.Replace("&amp;", "&");
                if (seen.Add(url)) candidates.Add(url);
            }

            report?.Invoke($"Google Bilder: Suchseite {page + 1}/{maxPages} geprüft – {candidates.Count:N0} eindeutige Bildadressen gesammelt.");
            if (candidates.Count >= targetResults) break;
            await Task.Delay(180);
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException("Google Bilder hat keine ladbaren Bildtreffer geliefert. Google kann automatisierte Suchanfragen blockieren.");

        report?.Invoke($"Bewerte {candidates.Count:N0} Bildadressen und prüfe bis zu 60 Kandidaten auf Bildqualität …");
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string sourcePath = Path.Combine(outputFolder, "Dreamix-Google-Quelle-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".img");
        string bestUrl = "";
        int bestScore = int.MinValue;
        int checkedImages = 0;

        foreach (string candidate in candidates.Take(60))
        {
            string tempPath = sourcePath + ".tmp";
            try
            {
                byte[] bytes = await Http.GetByteArrayAsync(candidate);
                if (bytes.Length < 1024) continue;
                await File.WriteAllBytesAsync(tempPath, bytes);
                if (!TryGetImageQualityScore(tempPath, candidate, words, out int score)) continue;
                checkedImages++;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestUrl = candidate;
                    File.Copy(tempPath, sourcePath, true);
                }
            }
            catch { /* Skip blocked previews and non-image URLs. */ }
            finally { if (File.Exists(tempPath)) File.Delete(tempPath); }
        }

        if (string.IsNullOrEmpty(bestUrl))
        {
            if (File.Exists(sourcePath)) File.Delete(sourcePath);
            throw new InvalidOperationException($"Von {candidates.Count:N0} gefundenen Bildadressen ließ sich kein geeignetes Bild laden. Google kann Vorschaubilder blockieren.");
        }

        report?.Invoke($"{checkedImages} Bilder technisch geprüft. Der am höchsten bewertete Treffer wird lokal vorbereitet …");
        string outputPath = Path.Combine(outputFolder, "Dreamix-Google-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
        RemoveFlatBackgroundAndFit(sourcePath, outputPath);
        string attributionPath = Path.ChangeExtension(outputPath, ".source.txt");
        await File.WriteAllTextAsync(attributionPath,
            "Bildersuche: Google Bilder" + Environment.NewLine +
            "Suchbegriff: " + query + Environment.NewLine +
            "Gesammelte Bildadressen: " + candidates.Count + Environment.NewLine +
            "Technisch geprüfte Bilder: " + checkedImages + Environment.NewLine +
            "Ausgewählte Bildquelle: " + bestUrl + Environment.NewLine +
            "Suchseite: " + baseUrl + Environment.NewLine +
            "WICHTIG: Google Bilder prüft keine Nutzungsrechte. Vor Veröffentlichung oder Weitergabe müssen Urheber und Lizenz beim ursprünglichen Anbieter geprüft werden." + Environment.NewLine +
            "Hinweis: Der Hintergrund wurde lokal anhand der Randfarben algorithmisch entfernt; Kanten können Nacharbeit benötigen." + Environment.NewLine);

        return new DreamixInternetImageResult(outputPath, "Google Bilder – " + query,
            "Nicht geprüft – Nutzungsrechte beim Originalanbieter prüfen", bestUrl, attributionPath);
    }

    private static bool TryGetImageQualityScore(string path, string url, string[] words, out int score)
    {
        score = 0;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.DecodePixelWidth = 1600;
            bitmap.EndInit();
            bitmap.Freeze();

            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            if (width < 96 || height < 96) return false;
            score = Math.Min(width * height / 10000, 300);
            double ratio = width / (double)height;
            score += (int)(Math.Max(0, 1.0 - Math.Abs(1.0 - ratio)) * 100);
            string searchable = Uri.UnescapeDataString(url).ToLowerInvariant();
            foreach (string word in words)
                if (word.Length > 2 && searchable.Contains(word.ToLowerInvariant())) score += 15;
            return true;
        }
        catch { return false; }
    }

    private static bool CanDecode(string path)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0;
        }
        catch { return false; }
    }

    private static string CleanQuery(string prompt)
    {
        string value = prompt.Trim();
        string[] remove = { "cursor", "mauszeiger", "hintergrund transparent", "freigestellt", "png", "bild", "bilder" };
        foreach (string word in remove) value = Regex.Replace(value, @"\b" + Regex.Escape(word) + @"\b", " ", RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"\s+", " ").Trim(' ', ',', '.', ';');
        return value.Length > 100 ? value[..100] : value;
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

        bool[] visited = new bool[width * height];
        int[] queue = new int[width * height]; int head = 0, tail = 0;
        void Enqueue(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int p = y * width + x;
            if (visited[p]) return;
            int i = p * 4;
            int distance = Math.Abs(pixels[i] - bgB) + Math.Abs(pixels[i + 1] - bgG) + Math.Abs(pixels[i + 2] - bgR);
            if (pixels[i + 3] == 0 || distance <= 72) { visited[p] = true; queue[tail++] = p; }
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
            dc.DrawImage(transparent, new Rect((512 - drawWidth) / 2, (512 - drawHeight) / 2, drawWidth, drawHeight));
        var render = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(render));
        using FileStream stream = File.Create(outputPath);
        encoder.Save(stream);
    }
}

internal sealed record DreamixInternetImageResult(string ImagePath, string SourceTitle, string License, string SourceUrl, string AttributionPath);
