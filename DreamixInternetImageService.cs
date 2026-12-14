using System;
using System.Text;
using System.Text.Json;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Diagnostics;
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

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public async Task<DreamixInternetImageResult> SearchAndPrepareAsync(string prompt, string outputFolder, Action<string>? report = null)
    {
        Directory.CreateDirectory(outputFolder);
        string query = CleanQuery(prompt);
        if (query.Length < 2)
            throw new InvalidOperationException("Bitte gib ein konkretes Motiv für die Bildersuche ein.");

        string searchUrl = "https://www.google.com/search?tbm=isch&hl=de&safe=off&q=" + Uri.EscapeDataString(query);
        report?.Invoke("Microsoft Edge wird geöffnet. Google Bilder startet mit SafeSearch = Aus …");

        string? edgePath = FindEdge();
        if (edgePath == null)
            throw new InvalidOperationException("Microsoft Edge wurde nicht gefunden. Bitte installiere/aktualisiere Microsoft Edge und versuche es erneut.");

        int port = GetFreePort();
        string profile = Path.Combine(Path.GetTempPath(), "NOVA-Dreamix-Edge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);

        Process? browser = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = edgePath,
                Arguments = $"--remote-debugging-port={port} --user-data-dir=\"{profile}\" --no-first-run --no-default-browser-check \"{searchUrl}\"",
                UseShellExecute = false
            };
            browser = Process.Start(psi) ?? throw new InvalidOperationException("Microsoft Edge konnte nicht gestartet werden.");

            string? wsUrl = null;
            using var localHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            for (int i = 0; i < 40 && wsUrl == null; i++)
            {
                try
                {
                    string targets = await localHttp.GetStringAsync($"http://127.0.0.1:{port}/json");
                    using var targetsDoc = System.Text.Json.JsonDocument.Parse(targets);
                    foreach (var target in targetsDoc.RootElement.EnumerateArray())
                    {
                        string type = target.TryGetProperty("type", out var typeNode) ? typeNode.GetString() ?? "" : "";
                        string targetUrl = target.TryGetProperty("url", out var urlNode) ? urlNode.GetString() ?? "" : "";
                        if (type == "page" && targetUrl.Contains("google.com/search", StringComparison.OrdinalIgnoreCase))
                        {
                            wsUrl = target.GetProperty("webSocketDebuggerUrl").GetString();
                            break;
                        }
                    }
                }
                catch { await Task.Delay(500); }
            }
            if (string.IsNullOrWhiteSpace(wsUrl))
                throw new InvalidOperationException("Edge wurde geöffnet, aber die Browser-Steuerung ist nicht erreichbar. Bitte schließe andere Dreamix-Suchfenster und versuche es erneut.");

            report?.Invoke("Google Bilder wird im Edge-Browser durchsucht. Dreamix sammelt die geladenen Bildtreffer …");
            List<string> imageUrls = await CollectBrowserImagesAsync(wsUrl, report);
            if (imageUrls.Count == 0)
                throw new InvalidOperationException("Google Bilder wurde geöffnet, aber Edge hat keine ladbaren Bildvorschauen geliefert. Prüfe, ob die Ergebnisseite vollständig geladen wurde.");

            report?.Invoke($"{imageUrls.Count} Bildvorschauen aus dem Browser gesammelt. Dreamix prüft bis zu 80 Bilder …");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string sourcePath = Path.Combine(outputFolder, "Dreamix-Google-Quelle-" + stamp + ".img");
            string selectedUrl = "";
            int bestScore = int.MinValue, checkedImages = 0;
            foreach (string candidate in imageUrls.Take(80))
            {
                string tempPath = Path.Combine(outputFolder, "Dreamix-Pruefung-" + Guid.NewGuid().ToString("N") + ".img");
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
                    request.Headers.Referrer = new Uri("https://www.google.com/");
                    using HttpResponseMessage response = await Http.SendAsync(request);
                    if (!response.IsSuccessStatusCode) continue;
                    byte[] bytes = await response.Content.ReadAsByteArrayAsync();
                    if (bytes.Length < 1500) continue;
                    await File.WriteAllBytesAsync(tempPath, bytes);
                    int score = GetImageScore(tempPath);
                    if (score == int.MinValue) continue;
                    checkedImages++;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        selectedUrl = candidate;
                        File.Copy(tempPath, sourcePath, true);
                    }
                }
                catch { }
                finally { try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { } }
            }

            if (selectedUrl.Length == 0 || !File.Exists(sourcePath))
                throw new InvalidOperationException($"Dreamix hat {imageUrls.Count} Bildvorschauen gefunden, konnte aber keine davon herunterladen. Google liefert im Browser teils nur geschützte Vorschauen.");

            report?.Invoke($"{imageUrls.Count} Vorschauen gesammelt, {checkedImages} Bilder geprüft. Das technisch beste verfügbare Bild wird vorbereitet …");
            string outputPath = Path.Combine(outputFolder, "Dreamix-Google-" + stamp + ".png");
            RemoveFlatBackgroundAndFit(sourcePath, outputPath);
            string attributionPath = Path.ChangeExtension(outputPath, ".source.txt");
            await File.WriteAllTextAsync(attributionPath,
                "Bildersuche: Google Bilder (im Microsoft Edge-Browser geöffnet)" + Environment.NewLine +
                "Suchbegriff: " + query + Environment.NewLine +
                "Suchseite: " + searchUrl + Environment.NewLine +
                "Bildvorschau-URL: " + selectedUrl + Environment.NewLine +
                "Nutzung: Lokale private Nutzung; Lizenz und Rechteinhaber wurden nicht geprüft." + Environment.NewLine +
                "Hinweis: Eine private Nutzung ist keine pauschale Nutzungserlaubnis. Nicht veröffentlichen oder weitergeben, wenn die Rechte ungeklärt sind." + Environment.NewLine +
                "Hintergrundentfernung: einfache lokale Randfarben-Methode, keine KI-Segmentierung." + Environment.NewLine);
            return new DreamixInternetImageResult(outputPath, "Google Bilder – " + query,
                "Privatmodus – Lizenz nicht geprüft", searchUrl, attributionPath);
        }
        finally
        {
            // Leave Edge open for the user to inspect the search results.
            // The temporary profile is intentionally not deleted while Edge is running.
        }
    }

    private static async Task<List<string>> CollectBrowserImagesAsync(string browserWebSocketUrl, Action<string>? report)
    {
        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri(browserWebSocketUrl), CancellationToken.None);
        int id = 0;

        async Task<JsonDocument> SendCommand(string method, object? parameters = null)
        {
            int commandId = ++id;
            var payload = System.Text.Json.JsonSerializer.Serialize(new { id = commandId, method, @params = parameters ?? new { } });
            byte[] data = Encoding.UTF8.GetBytes(payload);
            await ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, CancellationToken.None);
            var buffer = new byte[1024 * 1024];
            while (true)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close)
                        throw new InvalidOperationException("Die Edge-Browserverbindung wurde geschlossen.");
                    ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                var doc = JsonDocument.Parse(ms.ToArray());
                if (doc.RootElement.TryGetProperty("id", out var responseId) && responseId.GetInt32() == commandId)
                    return doc;
                doc.Dispose();
            }
        }

        await SendCommand("Page.enable");

        // Google may show a CAPTCHA in the visible browser. Do not try to bypass it:
        // pause collection and let the user complete the check manually.
        bool captchaNoticeShown = false;
        bool challengeCleared = false;
        for (int attempt = 0; attempt < 150; attempt++)
        {
            using JsonDocument check = await SendCommand("Runtime.evaluate", new
            {
                expression = @"(() => {
                    const text = (document.body?.innerText || '').toLowerCase();
                    const url = location.href.toLowerCase();
                    const visible = el => {
                        if (!el) return false;
                        const r = el.getBoundingClientRect();
                        const s = getComputedStyle(el);
                        return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
                    };
                    const recaptcha = Array.from(document.querySelectorAll('iframe[src*=""recaptcha""], iframe[title*=""reCAPTCHA""]')).some(visible);
                    return url.includes('/sorry/') ||
                           !!document.querySelector('form#captcha-form, form[action*=""/sorry/""]') ||
                           recaptcha ||
                           text.includes('unusual traffic') ||
                           text.includes('ungewöhnlichen datenverkehr') ||
                           text.includes(""i'm not a robot"") ||
                           text.includes('ich bin kein roboter');
                })()",
                returnByValue = true
            });

            bool challengeVisible = check.RootElement.TryGetProperty("result", out var checkResult)
                && checkResult.TryGetProperty("result", out var checkRemote)
                && checkRemote.TryGetProperty("value", out var checkValue)
                && checkValue.ValueKind == JsonValueKind.True;

            if (!challengeVisible)
            {
                if (captchaNoticeShown)
                {
                    report?.Invoke("Google-Prüfung abgeschlossen. Dreamix setzt die Bildersuche fort …");
                    challengeCleared = true;
                }
                else if (attempt >= 4)
                {
                    challengeCleared = true;
                }
                if (challengeCleared) break;
            }
            else
            {
                if (!captchaNoticeShown)
                {
                    report?.Invoke("Google verlangt eine Sicherheitsprüfung. Bitte bestätige im geöffneten Edge-Fenster „Ich bin kein Roboter“. Dreamix wartet anschließend automatisch …");
                    captchaNoticeShown = true;
                }
            }

            await Task.Delay(2000);
        }

        if (captchaNoticeShown && !challengeCleared)
            throw new InvalidOperationException("Die Google-Sicherheitsprüfung wurde nicht innerhalb von 5 Minuten abgeschlossen. Bitte bestätige sie im Edge-Fenster und starte Dreamix erneut.");

        string script = @"(async () => {
            const found = new Set();
            for (let i = 0; i < 35; i++) {
                document.querySelectorAll('img').forEach(img => {
                    const u = img.currentSrc || img.src || img.getAttribute('data-src') || '';
                    if (u.startsWith('http') && img.naturalWidth >= 80 && img.naturalHeight >= 80 &&
                        !u.startsWith('data:') && !u.includes('gstatic.com/images/branding')) found.add(u);
                });
                window.scrollBy(0, Math.max(700, window.innerHeight * 0.85));
                await new Promise(r => setTimeout(r, 650));
            }
            document.querySelectorAll('img').forEach(img => {
                const u = img.currentSrc || img.src || img.getAttribute('data-src') || '';
                if (u.startsWith('http') && img.naturalWidth >= 80 && img.naturalHeight >= 80) found.add(u);
            });
            return Array.from(found);
        })()";
        using JsonDocument eval = await SendCommand("Runtime.evaluate", new { expression = script, awaitPromise = true, returnByValue = true });
        if (!eval.RootElement.TryGetProperty("result", out var resultNode)
            || !resultNode.TryGetProperty("result", out var remote)
            || !remote.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.Array)
            return new List<string>();

        var urls = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            string? url = item.GetString();
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && !urls.Contains(url!, StringComparer.OrdinalIgnoreCase))
                urls.Add(url!);
        }
        report?.Invoke($"Browser-Suche abgeschlossen: {urls.Count} sichtbare Bildvorschauen gefunden.");
        return urls;
    }

    private static string? FindEdge()
    {
        string[] paths =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Edge", "Application", "msedge.exe")
        };
        return paths.FirstOrDefault(File.Exists);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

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
            int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
            if (width < 64 || height < 64) return int.MinValue;
            long pixels = (long)width * height;
            double square = (double)Math.Min(width, height) / Math.Max(width, height);
            return (int)Math.Min(1_000_000, pixels) + (int)(square * 100_000);
        }
        catch { return int.MinValue; }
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
