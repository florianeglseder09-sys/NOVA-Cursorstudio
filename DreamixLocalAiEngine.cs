using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOVACursors;

internal sealed record DreamixAiThoughtResult(
    string ThoughtProcess,
    string PositivePrompt,
    string NegativePrompt,
    string ImagePath,
    bool UsedNeuralRenderer
);

internal sealed class DreamixLocalAiEngine
{
    private static readonly HttpClient LocalHttp = new() { Timeout = TimeSpan.FromMinutes(3) };

    // Standard-Ports für lokales Ollama (LLM) und Forge / Automatic1111 (Bild-KI)
    private const string OllamaUrl = "http://127.0.0.1:11434/api/generate";
    private const string SdWebUiUrl = "http://127.0.0.1:7860/sdapi/v1/txt2img";

    public async Task<DreamixAiThoughtResult> ThinkAndGenerateAsync(
        string rawPrompt,
        string style,
        string outputPath,
        DreamixKnowledgeStore knowledge,
        string researchContext = "",
        Action<string>? report = null,
        CancellationToken ct = default)
    {
        report?.Invoke("Dreamix analysiert deine Idee und denkt über Details, Silhouette und Licht nach …");

        // 1. Schritt: Selbst über den Prompt nachdenken (LLM + Wissen + Stilregeln)
        var (thoughtProcess, positivePrompt, negativePrompt) =
            await ThinkAboutPromptAsync(rawPrompt, style, knowledge, researchContext, report, ct);

        report?.Invoke("Gedankengang abgeschlossen. Starte detailreiche Bildgenerierung …");

        // 2. Schritt: Lokale Bild-KI ansprechen (0 € Kosten)
        try
        {
            byte[] pngBytes = await GenerateViaLocalStableDiffusionAsync(positivePrompt, negativePrompt, ct);

            string rawTempPath = outputPath + ".raw.png";
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await File.WriteAllBytesAsync(rawTempPath, pngBytes, ct);

            report?.Invoke("Bild generiert! Stelle Motiv für den Cursor frei und schärfe Details …");
            RemoveBackgroundAndCenter(rawTempPath, outputPath);
            try { File.Delete(rawTempPath); } catch { }

            return new DreamixAiThoughtResult(
                thoughtProcess,
                positivePrompt,
                negativePrompt,
                outputPath,
                UsedNeuralRenderer: true);
        }
        catch (Exception ex)
        {
            // Fallback auf deine bestehende Vektor-Engine, falls SD WebUI noch nicht läuft
            report?.Invoke($"Lokale Bild-KI nicht erreichbar ({ex.Message}). Nutze integrierte Vektor-Engine als Fallback …");
            var fallbackEngine = new DreamixDrawingEngine();
            fallbackEngine.CreatePng(positivePrompt, style, outputPath, knowledge, researchContext);

            return new DreamixAiThoughtResult(
                thoughtProcess,
                positivePrompt,
                negativePrompt,
                outputPath,
                UsedNeuralRenderer: false);
        }
    }

    private static async Task<(string Thought, string Positive, string Negative)> ThinkAboutPromptAsync(
        string rawPrompt,
        string style,
        DreamixKnowledgeStore knowledge,
        string researchContext,
        Action<string>? report,
        CancellationToken ct)
    {
        string learnedSummary = knowledge.BuildLearningSummary();
        string systemInstruction =
            "Du bist Dreamix, ein spezialisierter Art-Director für hochdetaillierte 2D/3D-Cursor-Icons und Game-Assets. " +
            "Analysiere die Nutzeridee und denke laut (auf Deutsch) in 3 kurzen Sätzen darüber nach: " +
            "1. Welche klare Silhouette braucht das Motiv, damit es als Mauszeiger sofort erkennbar ist? " +
            "2. Welche Materialien, Texturen, Lichtreflexe und Farben machen es extrem detailreich? " +
            "3. Wie bleibt der Hintergrund sauber isolierbar? " +
            "Antworte STRIKT als JSON mit den Feldern: " +
            "{\"thought\":\"deine Überlegung auf Deutsch\",\"positive_en\":\"detaillierter englischer Stable-Diffusion-Prompt\",\"negative_en\":\"englischer Negativ-Prompt\"}. " +
            "WICHTIG für positive_en: Immer ein einzelnes zentriertes Objekt auf einfarbigem schlichtem hellgrauem Studio-Hintergrund (isolated single object, centered, solid plain light gray background #E6E6E6, no drop shadow on background), extrem detaillierte Texturen, scharfe Konturen.";

        string userMessage =
            $"Nutzerwunsch: {rawPrompt}\n" +
            $"Gewählter Stil: {style}\n" +
            $"Gelernte Vorlieben: {learnedSummary}\n" +
            (string.IsNullOrWhiteSpace(researchContext) ? "" : $"Recherche-Fakten: {researchContext}\n");

        try
        {
            var payload = new
            {
                model = "qwen2.5:3b", // Alternativ: "llama3.2:3b" oder "gemma2:2b"
                prompt = systemInstruction + "\n\n" + userMessage,
                format = "json",
                stream = false,
                options = new { temperature = 0.65 }
            };

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var response = await LocalHttp.PostAsync(OllamaUrl, content, ct);
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(ct);
                using var outer = JsonDocument.Parse(json);
                string llmReply = outer.RootElement.GetProperty("response").GetString() ?? "";
                using var inner = JsonDocument.Parse(llmReply);

                string thought = inner.RootElement.GetProperty("thought").GetString() ?? "";
                string pos = inner.RootElement.GetProperty("positive_en").GetString() ?? "";
                string neg = inner.RootElement.GetProperty("negative_en").GetString() ?? "";

                if (!string.IsNullOrWhiteSpace(pos))
                {
                    report?.Invoke("Dreamix-Gedanke: " + thought);
                    return (thought, pos, neg);
                }
            }
        }
        catch
        {
            // Falls Ollama nicht installiert/gestartet ist -> intelligenter Regel-Thinker
        }

        return BuildRuleBasedThought(rawPrompt, style, researchContext);
    }

    private static (string Thought, string Positive, string Negative) BuildRuleBasedThought(
        string rawPrompt, string style, string researchContext)
    {
        string styleDetails = style.ToLowerInvariant() switch
        {
            var s when s.Contains("neon") => "glowing cybernetic neon edges, emissive cyan and magenta highlights, dark anodized metal, crisp rim lighting",
            var s when s.Contains("cute") => "adorable chibi proportions, soft velvety shading, glossy expressive eyes, pastel specular highlights, smooth vinyl-toy finish",
            var s when s.Contains("pixel") => "masterpiece 32-bit pixel art icon, crisp pixel clusters, selective outlining, vibrant palette, clean dithering",
            var s when s.Contains("fantasy") => "ornate filigree engravings, enchanted glowing runes, brushed gold and translucent gemstone textures, dramatic studio rim light",
            var s when s.Contains("minimal") => "sleek geometric vector emblem, brushed aluminum and matte glass finish, ultra-clean edges, subtle ambient occlusion",
            _ => "intricate surface micro-details, realistic material shaders, crisp silhouette, volumetric studio lighting, 8k game asset icon"
        };

        string thought =
            $"Für '{rawPrompt}' im Stil '{style}' wähle ich eine kompakte, kontrastreiche Silhouette mit feinen Oberflächendetails " +
            $"und isoliere das Objekt auf neutralem Studio-Hintergrund, damit es beim Verkleinern als Cursor gestochen scharf bleibt.";

        string positive =
            $"single isolated {rawPrompt}, {styleDetails}, centered composition, full object visible with margin, " +
            $"solid uniform plain neutral background #E5E5E5, no floor, no background scenery, ultra-detailed textures, sharp focus";

        string negative =
            "blurry, lowres, pixelated noise, cropped, cut off, multiple objects, complex background, landscape, scenery, " +
            "text, watermark, signature, frame, border, cast shadow on background, deformed, ugly, messy edges";

        return (thought, positive, negative);
    }

    private static async Task<byte[]> GenerateViaLocalStableDiffusionAsync(
        string positivePrompt,
        string negativePrompt,
        CancellationToken ct)
    {
        // Optimiert für NVIDIA T500 (4 GB VRAM): 512x512 nativ, 28 Steps, DPM++ 2M Karras
        var payload = new
        {
            prompt = positivePrompt,
            negative_prompt = negativePrompt,
            steps = 28,
            cfg_scale = 7.0,
            width = 512,
            height = 512,
            sampler_name = "DPM++ 2M",
            scheduler = "Karras",
            seed = -1
        };

        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await LocalHttp.PostAsync(SdWebUiUrl, content, ct);
        response.EnsureSuccessStatusCode();

        string responseJson = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(responseJson);
        string base64Image = doc.RootElement.GetProperty("images")[0].GetString()
            ?? throw new InvalidOperationException("Keine Bilddaten von der lokalen Bild-KI erhalten.");

        return Convert.FromBase64String(base64Image);
    }

    private static void RemoveBackgroundAndCenter(string sourcePath, string outputPath)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(sourcePath));
        bitmap.EndInit();
        bitmap.Freeze();

        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int width = converted.PixelWidth, height = converted.PixelHeight, stride = width * 4;
        byte[] pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);

        // Durchschnittliche Randfarbe über alle 4 Ränder bestimmen
        long rr = 0, gg = 0, bb = 0, samples = 0;
        for (int x = 0; x < width; x += 4)
        {
            int top = x * 4;
            int bot = (height - 1) * stride + x * 4;
            bb += pixels[top] + pixels[bot];
            gg += pixels[top + 1] + pixels[bot + 1];
            rr += pixels[top + 2] + pixels[bot + 2];
            samples += 2;
        }
        int bgB = (int)(bb / samples), bgG = (int)(gg / samples), bgR = (int)(rr / samples);

        // Flood-Fill + weiche Kanten-Glättung (Anti-Aliasing) für saubere Cursor-Ränder
        bool[] visited = new bool[width * height];
        int[] queue = new int[width * height];
        int head = 0, tail = 0;

        void Enqueue(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int p = y * width + x;
            if (visited[p]) return;
            int i = p * 4;
            int dist = Math.Abs(pixels[i] - bgB) + Math.Abs(pixels[i + 1] - bgG) + Math.Abs(pixels[i + 2] - bgR);
            if (dist <= 58)
            {
                visited[p] = true;
                queue[tail++] = p;
            }
        }

        for (int x = 0; x < width; x++) { Enqueue(x, 0); Enqueue(x, height - 1); }
        for (int y = 0; y < height; y++) { Enqueue(0, y); Enqueue(width - 1, y); }

        while (head < tail)
        {
            int p = queue[head++];
            pixels[p * 4 + 3] = 0;
            int x = p % width, y = p / width;
            Enqueue(x - 1, y); Enqueue(x + 1, y); Enqueue(x, y - 1); Enqueue(x, y + 1);
        }

        // Bounding-Box des freigestellten Motivs finden, damit es den Cursor optimal ausfüllt
        int minX = width, minY = height, maxX = 0, maxY = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (pixels[(y * width + x) * 4 + 3] > 20)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        var transparent = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        transparent.Freeze();

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            if (maxX > minX && maxY > minY)
            {
                var cropped = new CroppedBitmap(transparent, new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1));
                double scale = Math.Min(440.0 / cropped.PixelWidth, 440.0 / cropped.PixelHeight);
                double drawW = cropped.PixelWidth * scale;
                double drawH = cropped.PixelHeight * scale;
                dc.DrawImage(cropped, new Rect((512 - drawW) / 2, (512 - drawH) / 2, drawW, drawH));
            }
            else
            {
                dc.DrawImage(transparent, new Rect(0, 0, 512, 512));
            }
        }

        var render = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        render.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(render));
        using var stream = File.Create(outputPath);
        encoder.Save(stream);
    }
}
