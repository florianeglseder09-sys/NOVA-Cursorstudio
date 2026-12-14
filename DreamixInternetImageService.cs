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
/// Searches Google Images and downloads an accessible image result for local
/// cursor preparation for private local use. No license filter is applied.
/// Google does not provide a free public image-download API; parsing its results
/// page is best-effort and may stop working if Google changes it. This does not
/// grant redistribution or publication rights for downloaded images.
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

        report?.Invoke($"Google Bilder: Suche bis zu 1.000 Bildtreffer zu „{query}“ …");

        // Google has no supported free image-search API. We therefore read the
        // publicly accessible image-results HTML in pages of 20 results.
        // This is best-effort: Google may throttle, block, or change the markup.
        var candidates = new List<string>();
        const int maxSearchPages = 50; // nominally up to 1,000 results (20 per page)
        for (int page = 0; page < maxSearchPages && candidates.Count < 1000; page++)
        {
            string searchUrl = "https://www.google.com/search?tbm=isch&hl=de&ijn=" + page
                + "&start=" + (page * 20) + "&q=" + Uri.EscapeDataString(query);
            string html;
            try
            {
                html = await Http.GetStringAsync(searchUrl);
            }
            catch (HttpRequestException) when (page > 0)
            {
                report?.Invoke($"Google hat die weitere Suche nach {candidates.Count} Treffern begrenzt. Die bisherigen Treffer werden ausgewertet …");
                break;
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException("Google Bilder konnte nicht erreicht werden. Bitte prüfe deine Internetverbindung oder öffne die Bildersuche später erneut.", ex);
            }

            int before = candidates.Count;
            AddGoogleImageUrls(html, candidates);
            report?.Invoke($"Google Bilder: Seite {page + 1}/{maxSearchPages} – {candidates.Count} unterschiedliche Bildtreffer gesammelt …");

            // Avoid hammering Google. Stop if pagination yields no new candidates.
            if (page > 0 && candidates.Count == before) break;
            await Task.Delay(250);
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException("Google Bilder hat keine direkt ladbaren Bildtreffer geliefert. Öffne die Google-Bildersuche im Browser und versuche es erneut.");

        report?.Invoke($"Insgesamt {candidates.Count} Bildadressen gesammelt. Prüfe bis zu 60 ladbare Bilder und wähle das technisch passendste …");

        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string sourcePath = Path.Combine(outputFolder, "Dreamix-Google-Quelle-" + stamp + ".img");
        string selectedImageUrl = "";
        int bestScore = int.MinValue;
        int checkedImages = 0;
        const int maxDownloadsToCheck = 60;

        foreach (string candidate in candidates.Take(maxDownloadsToCheck))
        {
            string tempPath = Path.Combine(outputFolder, "Dreamix-Google-Pruefung-" + Guid.NewGuid().ToString("N") + ".img");
            try
            {
                byte[] bytes = await Http.GetByteArrayAsync(candidate);
                if (bytes.Length < 1024) continue;
                await File.WriteAllBytesAsync(tempPath, bytes);
                int score = GetImageScore(tempPath);
                if (score == int.MinValue) continue;
                checkedImages++;
                if (score > bestScore)
                {
                    bestScore = score;
                    selectedImageUrl = candidate;
                    File.Copy(tempPath, sourcePath, true);
                }
            }
            catch
            {
                // A preview may be expired or blocked; continue with the next result.
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        if (string.IsNullOrEmpty(selectedImageUrl) || !File.Exists(sourcePath))
            throw new InvalidOperationException($"Es wurden {candidates.Count} Treffer gefunden, aber kein verwendbares Bild ließ sich laden.");

        report?.Invoke($"{candidates.Count} Treffer gesammelt, {checkedImages} Bilder erfolgreich geprüft. Das technisch beste Bild wird lokal verarbeitet …");
        string googleSearchPageUrl = "https://www.google.com/search?tbm=isch&hl=de&q=" + Uri.EscapeDataString(query);
        report?.Invoke("Bild geladen. Hintergrund wird lokal bearbeitet und das Motiv auf 512 × 512 angepasst …");
        string outputPath = Path.Combine(outputFolder, "Dreamix-Google-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
        RemoveFlatBackgroundAndFit(sourcePath, outputPath);
        string attributionPath = Path.ChangeExtension(outputPath, ".source.txt");
        await File.WriteAllTextAsync(attributionPath,
            "Bildersuche: Google Bilder" + Environment.NewLine +
            "Suchbegriff: " + query + Environment.NewLine +
            "Suchseite: " + googleSearchPageUrl + Environment.NewLine +
            "Direkte Bildquelle: " + selectedImageUrl + Environment.NewLine +
             "Nutzungsmodus: Ausschließlich private lokale Nutzung durch den Projektinhaber." + Environment.NewLine +
            "Lizenzprüfung: Für diesen privaten Workflow wird kein Lizenzfilter angewendet. Das ist keine allgemeine Nutzungserlaubnis; keine Veröffentlichung oder Weitergabe." + Environment.NewLine +
            "Hinweis: Der Hintergrund wurde lokal anhand der Randfarben algorithmisch entfernt; Kanten können Nacharbeit benötigen." + Environment.NewLine);

        return new DreamixInternetImageResult(outputPath, "Google Bilder – " + query, "Privatmodus – Lizenz nicht geprüft", googleSearchPageUrl, attributionPath);
    }

    private static void AddGoogleImageUrls(string html, List<string> candidates)
    {
        // Google preview images commonly appear in img src/data-src attributes.
        foreach (Match match in Regex.Matches(html, "<(?:img)\\b[^>]*(?:src|data-src)=[\\\"'](https?://[^\\\"']+)[\\\"']", RegexOptions.IgnoreCase))
        {
            string url = NormalizeGoogleUrl(match.Groups[1].Value);
            if (IsGooglePreviewUrl(url) && !candidates.Contains(url, StringComparer.OrdinalIgnoreCase))
                candidates.Add(url);
        }

        // Some result-page variants encode preview URLs inside JSON payloads.
        foreach (Match match in Regex.Matches(html, "https?:\\\\?/\\\\?/[^\\\"\\\\\\s<>]+", RegexOptions.IgnoreCase))
        {
            string url = NormalizeGoogleUrl(match.Value);
            if (IsGooglePreviewUrl(url) && !candidates.Contains(url, StringComparer.OrdinalIgnoreCase))
                candidates.Add(url);
        }
    }

    private static string NormalizeGoogleUrl(string value)
        => WebUtility.HtmlDecode(value).Replace("\\/", "/").Replace("\\\\/", "/").Replace("\\u003d", "=").Replace("\\u0026", "&").TrimEnd(',', ')', ']');

    private static bool IsGooglePreviewUrl(string url)
        => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && (url.Contains("gstatic.com", StringComparison.OrdinalIgnoreCase)
                || url.Contains("googleusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static int GetImageScore(string path)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path));
            bitmap.EndInit();
            bitmap.Freeze();

            int width = bitmap.PixelWidth;
            int height = bitmap.PixelHeight;
            if (width < 64 || height < 64) return int.MinValue;

            // Prefer detail/resolution and modestly prefer near-square images.
            long pixels = (long)width * height;
            double ratio = (double)Math.Min(width, height) / Math.Max(width, height);
            int resolutionScore = (int)Math.Min(1_000_000, pixels);
            int shapeScore = (int)(ratio * 100_000);
            return resolutionScore + shapeScore;
        }
        catch { return int.MinValue; }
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
