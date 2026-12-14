using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace NOVACursors;

internal sealed class DreamixKnowledgeStore
{
    private readonly string filePath;
    private readonly object gate = new();
    private DreamixKnowledgeData data = new();

    public DreamixKnowledgeStore(string root)
    {
        string folder = Path.Combine(root, "DreamixAI");
        Directory.CreateDirectory(folder);
        filePath = Path.Combine(folder, "knowledge.json");
        Load();
    }

    public int ExperienceCount { get { lock (gate) return data.Experiences.Count; } }
    public int FactCount { get { lock (gate) return data.Facts.Count; } }

    public void AddResearch(string topic, IEnumerable<string> facts)
    {
        lock (gate)
        {
            foreach (string fact in facts.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                if (!data.Facts.Any(x => string.Equals(x.Text, fact, StringComparison.OrdinalIgnoreCase)))
                    data.Facts.Add(new DreamixFact { Topic = topic, Text = fact, AddedUtc = DateTime.UtcNow });
            }
            SaveLocked();
        }
    }

    public void AddImageSample(string fileName, string storedPath, string analyzedFeatures)
    {
        lock (gate)
        {
            data.ImageSamples ??= new List<DreamixImageSample>();
            data.ImageSamples.Add(new DreamixImageSample
            {
                FileName = fileName,
                StoredPath = storedPath,
                Features = analyzedFeatures,
                AddedUtc = DateTime.UtcNow
            });
            if (data.ImageSamples.Count > 1000) data.ImageSamples.RemoveAt(0);
            foreach (string token in analyzedFeatures.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!data.PreferenceWeights.TryGetValue(token, out int weight)) weight = 0;
                data.PreferenceWeights[token] = Math.Clamp(weight + 1, -20, 20);
            }
            SaveLocked();
        }
    }

    public void AddExperience(string prompt, string style, string features, int rating)
    {
        lock (gate)
        {
            data.Experiences.Add(new DreamixExperience
            {
                Prompt = prompt, Style = style, Features = features,
                Rating = rating, CreatedUtc = DateTime.UtcNow
            });
            if (data.Experiences.Count > 500) data.Experiences.RemoveAt(0);
            foreach (string token in features.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!data.PreferenceWeights.TryGetValue(token, out int weight)) weight = 0;
                data.PreferenceWeights[token] = Math.Clamp(weight + (rating >= 4 ? 1 : rating <= 2 ? -1 : 0), -20, 20);
            }
            SaveLocked();
        }
    }

    public int GetPreference(string feature)
    {
        lock (gate) return data.PreferenceWeights.TryGetValue(feature, out int value) ? value : 0;
    }

    public string BuildLearningSummary()
    {
        lock (gate)
        {
            var preferred = data.PreferenceWeights.Where(x => x.Value > 0).OrderByDescending(x => x.Value).Take(4)
                .Select(x => x.Key).ToArray();
            string preferenceText = preferred.Length == 0 ? "Noch keine Stilvorlieben gelernt" : "Gelernt: " + string.Join(", ", preferred);
            int imageCount = data.ImageSamples?.Count ?? 0;
            return $"Wissensdatenbank: {data.Facts.Count} Fakten · Lernbilder: {imageCount} · Erfahrungen: {data.Experiences.Count} · {preferenceText}";
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(filePath)) return;
            data = JsonSerializer.Deserialize<DreamixKnowledgeData>(File.ReadAllText(filePath)) ?? new();
            data.Facts ??= new List<DreamixFact>();
            data.Experiences ??= new List<DreamixExperience>();
            data.ImageSamples ??= new List<DreamixImageSample>();
            data.PreferenceWeights ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch { data = new(); }
    }

    private void SaveLocked()
    {
        string temp = filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        File.Copy(temp, filePath, true);
        File.Delete(temp);
    }
}

internal sealed class DreamixKnowledgeData
{
    public List<DreamixFact> Facts { get; set; } = new();
    public List<DreamixExperience> Experiences { get; set; } = new();
    public List<DreamixImageSample> ImageSamples { get; set; } = new();
    public Dictionary<string, int> PreferenceWeights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
internal sealed class DreamixFact { public string Topic { get; set; } = ""; public string Text { get; set; } = ""; public DateTime AddedUtc { get; set; } }
internal sealed class DreamixExperience { public string Prompt { get; set; } = ""; public string Style { get; set; } = ""; public string Features { get; set; } = ""; public int Rating { get; set; } public DateTime CreatedUtc { get; set; } }
internal sealed class DreamixImageSample { public string FileName { get; set; } = ""; public string StoredPath { get; set; } = ""; public string Features { get; set; } = ""; public DateTime AddedUtc { get; set; } }

internal sealed class DreamixResearchService
{
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<IReadOnlyList<string>> ResearchAsync(string prompt, Action<string>? report = null)
    {
        var facts = new List<string>();
        string cleanPrompt = Regex.Replace(prompt.Trim(), @"\s+", " ");
        string motif = RecognizeMotif(cleanPrompt);
        bool pokemon = cleanPrompt.Contains("pokemon", StringComparison.OrdinalIgnoreCase)
            || cleanPrompt.Contains("pokémon", StringComparison.OrdinalIgnoreCase)
            || IsKnownPokemonName(motif);

        report?.Invoke($"Motiv erkannt: {motif}" + (pokemon ? " (Pokémon-Figur)" : ""));
        report?.Invoke($"Suchbegriff für Bildersuche: {motif} Bilder");

        // First search for visual descriptions, then explicitly search for images.
        string[] queries = BuildFocusedQueries(cleanPrompt, motif, pokemon);
        foreach (string query in queries)
        {
            report?.Invoke($"Suche im Internet: {query}");
            try
            {
                string url = "https://de.wikipedia.org/w/api.php?action=query&list=search&srsearch="
                    + Uri.EscapeDataString(query) + "&format=json&utf8=1&srlimit=5";
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("NOVA-DreamixAI/1.2 (local cursor design research)");
                using var response = await http.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    report?.Invoke($"Textsuche antwortete mit HTTP {(int)response.StatusCode}.");
                    continue;
                }

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (!doc.RootElement.TryGetProperty("query", out var queryNode)
                    || !queryNode.TryGetProperty("search", out var results)) continue;

                foreach (var result in results.EnumerateArray())
                {
                    string title = result.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                    string snippet = result.TryGetProperty("snippet", out var sn)
                        ? Regex.Replace(sn.GetString() ?? "", "<.*?>", " ") : "";
                    snippet = System.Net.WebUtility.HtmlDecode(snippet).Trim();
                    if (title.Length == 0 || snippet.Length < 8) continue;
                    if (IsLikelyIrrelevantTitle(title, motif))
                    {
                        report?.Invoke($"Übersprungen (kein Motivtreffer): {title}");
                        continue;
                    }

                    string fact = $"{title}: {snippet}";
                    if (!facts.Contains(fact, StringComparer.OrdinalIgnoreCase))
                    {
                        facts.Add(fact);
                        report?.Invoke($"Merkmal-Information übernommen: {title}");
                    }
                }
            }
            catch (Exception ex)
            {
                report?.Invoke($"Textsuche nicht erreichbar: {ex.Message}");
            }
            if (facts.Count >= 6) break;
        }

        // Search the Wikimedia Commons image catalogue with the word "Bilder".
        string visualTerm = motif + (pokemon ? " Pokémon" : "") + " Bilder";
        report?.Invoke($"Suche nach Bildern: {visualTerm}");
        try
        {
            string commonsUrl = "https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrsearch="
                + Uri.EscapeDataString(visualTerm)
                + "&gsrnamespace=6&gsrlimit=8&prop=imageinfo&iiprop=url&iiurlwidth=640&format=json&utf8=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, commonsUrl);
            request.Headers.UserAgent.ParseAdd("NOVA-DreamixAI/1.2 (local cursor design research)");
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("query", out var q)
                    && q.TryGetProperty("pages", out var pages))
                {
                    int imageCount = 0;
                    foreach (var page in pages.EnumerateObject())
                    {
                        string title = page.Value.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(title)) continue;
                        imageCount++;
                        report?.Invoke($"Bildtreffer {imageCount}: {title}");
                        facts.Add("Bildreferenz: " + title);
                    }
                    if (imageCount == 0)
                        report?.Invoke("Keine passenden Bilder im Wikimedia-Commons-Katalog gefunden.");
                }
                else report?.Invoke("Keine passenden Bilder im Wikimedia-Commons-Katalog gefunden.");
            }
            else report?.Invoke($"Bildersuche antwortete mit HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex)
        {
            report?.Invoke("Bildersuche nicht erreichbar: " + ex.Message);
        }

        if (facts.Count == 0)
            report?.Invoke("Keine passenden Informationen gefunden; Dreamix verwendet lokale Motivregeln.");
        report?.Invoke($"Recherche abgeschlossen: {facts.Count} Hinweise und Bildtreffer gesammelt.");
        return facts.Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
    }

    private static string RecognizeMotif(string prompt)
    {
        string value = Regex.Replace(prompt.Trim(), @"\s+", " ");
        value = Regex.Replace(value,
            @"\b(erstelle|erstellen|mach|mache|bitte|einen|eine|ein|als|cursor|mauszeiger|zeiger|bild|png|mit|für|im|in|der|die|das|und|pokemon|pokémon)\b",
            " ", RegexOptions.IgnoreCase);
        value = Regex.Replace(value, @"\s+", " ").Trim(' ', ',', '.', '!', '?');
        return string.IsNullOrWhiteSpace(value) ? prompt.Trim() : value;
    }

    private static bool IsKnownPokemonName(string motif)
    {
        string[] names = { "evoli", "eevee", "pikachu", "glumanda", "glurak", "schiggy", "bisaknosp", "bisasam", "mew", "mewtu", "pummeluff", "lucario", "nachtara", " aquana" };
        return names.Any(n => motif.Contains(n.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string[] BuildFocusedQueries(string prompt, string motif, bool pokemon)
    {
        string suffix = pokemon ? " Pokémon" : "";
        return new[]
        {
            motif + suffix + " Aussehen Merkmale",
            motif + suffix + " Bilder",
            motif + suffix + " Körper Form Silhouette"
        };
    }

    private static bool IsLikelyIrrelevantTitle(string title, string motif)
    {
        // Avoid game/product pages when the request is a character or creature.
        if (IsKnownPokemonName(motif))
            return title.Contains("Let's Go", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Nintendo", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Spiel", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Videospiel", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    { "einen", "eine", "einem", "einer", "eines", "erstelle", "cursor", "mauszeiger", "modern", "soll", "sein", "mit", "und", "oder", "der", "die", "das", "den", "dem", "des", "ein", "auf", "für", "von", "aus", "the", "this", "that", "with", "into", "make", "create", "aussehen", "merkmale", "körper", "ohren", "schweif", "fell", "visual", "reference" };
}
