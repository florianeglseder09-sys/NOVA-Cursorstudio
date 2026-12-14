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

namespace NOVACursors;

public partial class MainWindow
{
    private string? dreamixGeneratedPng;
    private DreamixKnowledgeStore? dreamixKnowledge;
    private readonly DreamixResearchService dreamixResearch = new();
    private readonly DreamixDrawingEngine dreamixDrawing = new();
    private string dreamixLastPrompt = "";
    private string dreamixLastStyle = "";
    private string dreamixLastFeatures = "";

    private DreamixKnowledgeStore Knowledge => dreamixKnowledge ??= new DreamixKnowledgeStore(root);

    private void ShowDreamixAI_Click(object sender, RoutedEventArgs e)
    {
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
            // Research is optional and never blocks local creation when the network is unavailable.
            var facts = await dreamixResearch.ResearchAsync(description);
            Knowledge.AddResearch(description, facts);
            DreamixStatusText.Text = facts.Count > 0
                ? $"{facts.Count} Recherchehinweise gefunden. Dreamix entwickelt jetzt den Entwurf lokal …"
                : "Keine Online-Quellen erreichbar. Dreamix erstellt den Entwurf mit lokalem Wissen …";

            string researchContext = string.Join(" ", facts);
            dreamixLastFeatures = dreamixDrawing.DetectFeatures(description, style, researchContext);
            dreamixLastPrompt = description;
            dreamixLastStyle = style;
            string outputFolder = Path.Combine(root, "DreamixAI");
            Directory.CreateDirectory(outputFolder);
            dreamixGeneratedPng = Path.Combine(outputFolder, "Dreamix-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");

            await Task.Run(() => dreamixDrawing.CreatePng(description, style, dreamixGeneratedPng, Knowledge, researchContext));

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
            // Every creation is remembered; explicit feedback later adjusts the learned weights.
            Knowledge.AddExperience(description, style, dreamixLastFeatures, 3);
            DreamixGoodButton.IsEnabled = true;
            DreamixBadButton.IsEnabled = true;
            DreamixStatusText.Text = "Fertig! Dreamix hat den Cursor lokal gezeichnet. Bewerte das Ergebnis, damit sie ihre Designregeln verbessert.";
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
