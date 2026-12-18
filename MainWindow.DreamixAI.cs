using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Resolve WPF/Windows Forms name collisions.
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace NOVACursors;

public partial class MainWindow
{
    private string? dreamixGeneratedPng;
    private DreamixKnowledgeStore? dreamixKnowledge;
    private readonly DreamixResearchService dreamixResearch = new();
    private readonly DreamixDrawingEngine dreamixDrawing = new();
    private readonly DreamixLocalAiEngine dreamixLocalAi = new();
    private readonly DreamixInternetImageService dreamixInternetImages = new();
    private string dreamixLastPrompt = "";
    private string dreamixLastStyle = "";
    private string dreamixLastFeatures = "";

    private DreamixKnowledgeStore Knowledge => dreamixKnowledge ??= new DreamixKnowledgeStore(root);

    private void ShowDreamixAI_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Visible;
        ApplyButton.Visibility = Visibility.Collapsed;

        SelectionTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        EditorTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        ClickLabTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        DreamixAITabButton.Background = new SolidColorBrush(Color.FromRgb(113, 54, 168));
        DreamixLearningText.Text = Knowledge.BuildLearningSummary();
        RefreshDreamixTrainingImagesList();
    }

    private async void DreamixGenerate_Click(object sender, RoutedEventArgs e)
    {
        string description = DreamixPromptBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(description))
        {
            DreamixStatusText.Text = "Bitte beschreibe zuerst deinen Cursor.";
            return;
        }

        string style = (DreamixStyleBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Modern / Clean";
        DreamixGenerateButton.IsEnabled = false;
        DreamixSaveButton.IsEnabled = false;
        DreamixAddButton.IsEnabled = false;
        DreamixStatusText.Text = "Dreamix analysiert deine Beschreibung und recherchiert passende Designmerkmale …";

        try
        {
            DreamixResearchLogList.Items.Clear();
            var facts = await dreamixResearch.ResearchAsync(description, message =>
            {
                Dispatcher.Invoke(() =>
                {
                    DreamixResearchLogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
                    if (DreamixResearchLogList.Items.Count > 80) DreamixResearchLogList.Items.RemoveAt(0);
                    DreamixResearchLogList.ScrollIntoView(DreamixResearchLogList.Items[DreamixResearchLogList.Items.Count - 1]);
                });
            });
            Knowledge.AddResearch(description, facts);
            DreamixStatusText.Text = facts.Count > 0
                ? $"{facts.Count} passende Recherchehinweise gefunden. Dreamix denkt über den Prompt nach und generiert das Bild …"
                : "Keine passenden Online-Quellen erreichbar. Dreamix denkt lokal über den Prompt nach und erstellt das Bild …";

            string researchContext = string.Join(" ", facts);
            dreamixLastFeatures = dreamixDrawing.DetectFeatures(description, style, researchContext);
            dreamixLastPrompt = description;
            dreamixLastStyle = style;
            string outputFolder = Path.Combine(root, "DreamixAI");
            Directory.CreateDirectory(outputFolder);
            dreamixGeneratedPng = Path.Combine(outputFolder, "Dreamix-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");

            DreamixAiThoughtResult aiResult = await dreamixLocalAi.ThinkAndGenerateAsync(
                description,
                style,
                dreamixGeneratedPng,
                Knowledge,
                researchContext,
                message =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        DreamixResearchLogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
                        if (DreamixResearchLogList.Items.Count > 80) DreamixResearchLogList.Items.RemoveAt(0);
                        DreamixResearchLogList.ScrollIntoView(DreamixResearchLogList.Items[DreamixResearchLogList.Items.Count - 1]);
                    });
                });

            Dispatcher.Invoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(aiResult.ThoughtProcess))
                    DreamixResearchLogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  [Prompt-Überlegung] " + aiResult.ThoughtProcess);
                if (!string.IsNullOrWhiteSpace(aiResult.PositivePrompt))
                    DreamixResearchLogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  [Detail-Prompt] " + aiResult.PositivePrompt);
                if (DreamixResearchLogList.Items.Count > 0)
                    DreamixResearchLogList.ScrollIntoView(DreamixResearchLogList.Items[DreamixResearchLogList.Items.Count - 1]);
            });

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(dreamixGeneratedPng));
            bitmap.EndInit();
            bitmap.Freeze();

            DreamixPreviewImage.Source = bitmap;
            DreamixPreviewImage.Visibility = Visibility.Visible;
            DreamixEmptyPreviewText.Visibility = Visibility.Collapsed;
            DreamixSaveButton.IsEnabled = true;
            DreamixAddButton.IsEnabled = true;
            Knowledge.AddExperience(description, style, dreamixLastFeatures, 3);
            DreamixGoodButton.IsEnabled = true;
            DreamixBadButton.IsEnabled = true;
            DreamixStatusText.Text = aiResult.UsedNeuralRenderer
                ? "Fertig! Dreamix hat über den Prompt nachgedacht und ein detailreiches KI-Bild erstellt."
                : "Fertig! Dreamix hat den Cursor lokal gezeichnet (Fallback-Modus – lokale Bild-KI nicht aktiv).";
            DreamixLearningText.Text = Knowledge.BuildLearningSummary();
        }
        catch (Exception ex)
        {
            DreamixStatusText.Text = "Fehler beim Erstellen: " + ex.Message;
            MessageBox.Show("Dreamix AI konnte den Cursor nicht erstellen.\n\n" + ex.Message,
                "Dreamix AI", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            DreamixGenerateButton.IsEnabled = true;
        }
    }

    private async void DreamixUseInternetImage_Click(object sender, RoutedEventArgs e)
    {
        string description = DreamixPromptBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(description))
        {
            DreamixStatusText.Text = "Bitte beschreibe zuerst das Motiv, nach dem gesucht werden soll.";
            return;
        }

        DreamixGenerateButton.IsEnabled = false;
        DreamixInternetImageButton.IsEnabled = false;
        DreamixSaveButton.IsEnabled = false;
        DreamixAddButton.IsEnabled = false;
        DreamixResearchLogList.Items.Clear();
        DreamixStatusText.Text = "Suche ein frei lizenziertes Internetbild und bereite es lokal auf …";
        try
        {
            string outputFolder = Path.Combine(root, "DreamixAI", "InternetImages");
            var result = await dreamixInternetImages.SearchAndPrepareAsync(description, outputFolder, message =>
            {
                Dispatcher.Invoke(() =>
                {
                    DreamixResearchLogList.Items.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
                    if (DreamixResearchLogList.Items.Count > 80) DreamixResearchLogList.Items.RemoveAt(0);
                    DreamixResearchLogList.ScrollIntoView(DreamixResearchLogList.Items[DreamixResearchLogList.Items.Count - 1]);
                });
            });

            dreamixGeneratedPng = result.ImagePath;
            dreamixLastPrompt = description;
            dreamixLastStyle = (DreamixStyleBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Modern / Clean";
            dreamixLastFeatures = "internet-image,background-removal,transparent-background";
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(dreamixGeneratedPng));
            bitmap.EndInit();
            bitmap.Freeze();
            DreamixPreviewImage.Source = bitmap;
            DreamixPreviewImage.Visibility = Visibility.Visible;
            DreamixEmptyPreviewText.Visibility = Visibility.Collapsed;
            DreamixSaveButton.IsEnabled = true;
            DreamixAddButton.IsEnabled = true;
            DreamixGoodButton.IsEnabled = true;
            DreamixBadButton.IsEnabled = true;
            Knowledge.AddImageSample(result.SourceTitle, result.ImagePath, dreamixLastFeatures);
            DreamixLearningText.Text = Knowledge.BuildLearningSummary();
            DreamixStatusText.Text = "Internetbild vorbereitet. Lizenz: " + result.License + ". Quelle und Urheberhinweise: " + result.AttributionPath;
            DreamixResearchLogList.Items.Add("Quelle: " + result.SourceUrl);
        }
        catch (Exception ex)
        {
            DreamixStatusText.Text = "Internetbild konnte nicht verarbeitet werden: " + ex.Message;
            MessageBox.Show("Dreamix konnte kein geeignetes, frei lizenziertes Bild finden oder bearbeiten.\n\n" + ex.Message,
                "Dreamix AI – Internetbild", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally
        {
            DreamixGenerateButton.IsEnabled = true;
            DreamixInternetImageButton.IsEnabled = true;
        }
    }

    private void DreamixRateGood_Click(object sender, RoutedEventArgs e) => SaveDreamixFeedback(5);
    private void DreamixRateBad_Click(object sender, RoutedEventArgs e) => SaveDreamixFeedback(1);

    private void SaveDreamixFeedback(int rating)
    {
        if (string.IsNullOrWhiteSpace(dreamixLastPrompt) || string.IsNullOrWhiteSpace(dreamixLastFeatures)) return;
        Knowledge.AddExperience(dreamixLastPrompt, dreamixLastStyle, dreamixLastFeatures, rating);
        DreamixLearningText.Text = Knowledge.BuildLearningSummary();
        DreamixStatusText.Text = rating >= 4
            ? "Danke! Dreamix merkt sich, welche Designmerkmale gut angekommen sind."
            : "Danke für die Rückmeldung. Dreamix passt die Gewichtung dieser Designmerkmale künftig an.";
        DreamixGoodButton.IsEnabled = false;
        DreamixBadButton.IsEnabled = false;
    }

    private void DreamixImportTrainingImages_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Bilder zum Dreamix-Lernen auswählen",
            Filter = "Bilddateien|*.png;*.jpg;*.jpeg|PNG|*.png|JPEG|*.jpg;*.jpeg",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        int imported = 0;
        try
        {
            string folder = Path.Combine(root, "DreamixAI", "TrainingImages");
            Directory.CreateDirectory(folder);
            foreach (string source in dialog.FileNames)
            {
                try
                {
                    string extension = Path.GetExtension(source).ToLowerInvariant();
                    if (extension is not (".png" or ".jpg" or ".jpeg")) continue;
                    string destination = Path.Combine(folder, Guid.NewGuid().ToString("N") + extension);
                    File.Copy(source, destination, false);
                    string features = AnalyzeDreamixTrainingImage(destination);
                    Knowledge.AddImageSample(Path.GetFileName(source), destination, features);
                    imported++;
                }
                catch { }
            }
            RefreshDreamixTrainingImagesList();
            DreamixLearningText.Text = Knowledge.BuildLearningSummary();
            DreamixStatusText.Text = imported > 0
                ? $"{imported} Lernbild(er) hinzugefügt. Dreamix hat Bildmerkmale lokal gespeichert und bezieht sie in die Stilgewichtung ein."
                : "Es konnte kein ausgewähltes Bild importiert werden. Bitte prüfe Dateiformat und Zugriffsrechte.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Die Lernbilder konnten nicht importiert werden:\n" + ex.Message,
                "Dreamix AI", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string AnalyzeDreamixTrainingImage(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(path));
        bitmap.EndInit();
        bitmap.Freeze();

        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        var converted = new FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        long r = 0, g = 0, b = 0, brightness = 0, alphaTransparent = 0;
        int samples = 0;
        int step = Math.Max(1, Math.Max(width, height) / 128);
        for (int y = 0; y < height; y += step)
        for (int x = 0; x < width; x += step)
        {
            int i = y * stride + x * 4;
            byte blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2], alpha = pixels[i + 3];
            if (alpha == 0) { alphaTransparent++; continue; }
            b += blue; g += green; r += red;
            brightness += (red * 299 + green * 587 + blue * 114) / 1000;
            samples++;
        }
        string color = "neutral";
        if (samples > 0)
        {
            double ar = r / (double)samples, ag = g / (double)samples, ab = b / (double)samples;
            color = ar > ag * 1.18 && ar > ab * 1.18 ? "warm-red" :
                    ag > ar * 1.15 && ag > ab * 1.15 ? "green" :
                    ab > ar * 1.15 && ab > ag * 1.15 ? "blue" :
                    ar > 190 && ag > 170 && ab < 150 ? "gold-yellow" : "neutral";
        }
        string light = samples == 0 ? "unknown-brightness" : brightness / (double)samples > 170 ? "bright" : brightness / (double)samples < 85 ? "dark" : "mid-tone";
        string transparency = alphaTransparent > 0 ? "transparent-background" : "opaque-background";
        string format = width == height ? "square-format" : width > height ? "landscape-format" : "portrait-format";
        return string.Join(",", color, light, transparency, format);
    }

    private void RefreshDreamixTrainingImagesList()
    {
        if (DreamixTrainingImagesList == null) return;
        string folder = Path.Combine(root, "DreamixAI", "TrainingImages");
        if (!Directory.Exists(folder))
        {
            DreamixTrainingImagesList.ItemsSource = null;
            return;
        }
        DreamixTrainingImagesList.ItemsSource = Directory.GetFiles(folder)
            .Where(x => new[] { ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase))
            .Select(x => Path.GetFileName(x)).OrderBy(x => x).ToList();
    }

    private void DreamixSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(dreamixGeneratedPng) || !File.Exists(dreamixGeneratedPng))
        {
            DreamixStatusText.Text = "Erstelle zuerst einen Cursor.";
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "Dreamix-AI-Cursor als PNG speichern",
            Filter = "PNG-Bild (*.png)|*.png",
            FileName = Path.GetFileName(dreamixGeneratedPng),
            AddExtension = true,
            DefaultExt = ".png"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.Copy(dreamixGeneratedPng, dialog.FileName, true);
            DreamixStatusText.Text = "PNG gespeichert: " + dialog.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Die PNG-Datei konnte nicht gespeichert werden:\n" + ex.Message,
                "Dreamix AI", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DreamixAddToLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(dreamixGeneratedPng) || !File.Exists(dreamixGeneratedPng))
        {
            DreamixStatusText.Text = "Erstelle zuerst einen Cursor.";
            return;
        }
        try
        {
            string imageFolder = Path.Combine(root, "Images");
            Directory.CreateDirectory(imageFolder);
            string destination = Path.Combine(imageFolder, "Dreamix-" + Guid.NewGuid().ToString("N") + ".png");
            File.Copy(dreamixGeneratedPng, destination);
            const string category = "Dreamix AI";
            var design = new CursorDesign
            {
                Name = "Dreamix " + DateTime.Now.ToString("dd.MM. HH:mm"),
                ImagePath = destination,
                Category = category,
                SizeLevel = 3
            };
            items.Add(design);
            if (!cats.Contains(category, StringComparer.OrdinalIgnoreCase)) cats.Add(category);
            Save();
            RefreshCats();
            CategoryBox.SelectedItem = category;
            DreamixStatusText.Text = "Der Cursor wurde zur Kategorie „Dreamix AI“ in deiner Cursorauswahl hinzugefügt.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Der Cursor konnte nicht zur Bibliothek hinzugefügt werden:\n" + ex.Message,
                "Dreamix AI", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
