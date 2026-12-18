
using Microsoft.Win32;
using NOVACursors.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfMessageBox = System.Windows.MessageBox;
using WpfButton = System.Windows.Controls.Button;
using Win32OpenFileDialog = Microsoft.Win32.OpenFileDialog;

using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace NOVACursors;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<CursorDesign> items = new();
    private readonly List<string> cats = new() { "Standard" };
    private CursorDesign? selected;
    private string sortMode = "A–Z";
    private string sortCategory = "";
    private readonly string backgroundSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS", "background-design.json");
    private Color softwareBackgroundColor = Color.FromRgb(8, 5, 17);
    private readonly List<LightPointData> lightPoints = new();
    private LightPointData? selectedLightPoint;
    private bool isPlacingLightPoint;
    // Verhindert rekursive SelectionChanged-/Slider-Events beim Aktualisieren der Lichtpunkt-Steuerung.
    private bool isRefreshingLightPointControls;

    private sealed class LightPointData
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; } = 128;
        public double Height { get; set; } = 128;
        public double Brightness { get; set; } = 35;
        public string DisplayName { get; set; } = "Lichtpunkt";
    }

    private readonly CursorDesign defaultPreset = new()
    {
        Id = "windows-default",
        Name = "Windows-Standard",
        Category = "Windows",
        IsWindowsDefault = true
    };

    private readonly string root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS");

    private string DbPath => Path.Combine(root, "designs.json");
    private string ProtectionPath => Path.Combine(root, "cursor-protection.json");

    private const double PreviewScale = 1.15;

    private bool protectionEnabled = true;
    private bool loadingProtectionSetting = true;
    private DispatcherTimer? protectionTimer;
    private DispatcherTimer? applyDebounceTimer;

    private bool isInitialized;
    private bool loadingCursorSettings;
    private bool isApplyingCursor;
    private bool isMoveMode;
    private bool isDeleteMode;

    private int applyRequestVersion;
    private readonly SemaphoreSlim applySemaphore = new(1, 1);

    private readonly HashSet<string> moveSelection =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> deleteSelection =
        new(StringComparer.OrdinalIgnoreCase);

    private string? lastAppliedDesignId;
    private int lastAppliedSizeLevel = -1;

    public MainWindow()
    {
        InitializeComponent();
        DashboardViewHost.Children.Add(new NOVADashboardControl());
        InitializeMusicFeature();
        Directory.CreateDirectory(root);
        LoadBackgroundDesign();
        ApplySoftwareBackground();

        protectionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(900)
        };
        protectionTimer.Tick += ProtectionTimer_Tick;

        applyDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        applyDebounceTimer.Tick += async (_, _) =>
        {
            applyDebounceTimer.Stop();
            await ApplySelectedCursorAsync(false);
        };

        try
        {
            if (File.Exists(ProtectionPath))
            {
                protectionEnabled = File.ReadAllText(ProtectionPath).Trim()
                    .Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            protectionEnabled = true;
        }

        ProtectionCheckBox.IsChecked = protectionEnabled;
        loadingProtectionSetting = false;
        CursorList.ItemsSource = items;

        try
        {
            if (File.Exists(DbPath))
            {
                var saved = JsonSerializer.Deserialize<List<CursorDesign>>(
                    File.ReadAllText(DbPath)) ?? new List<CursorDesign>();

                foreach (var design in saved)
                {
                    if (design != null &&
                        !string.IsNullOrWhiteSpace(design.ImagePath) &&
                        File.Exists(design.ImagePath))
                    {
                        items.Add(design);

                        if (!cats.Contains(
                            design.Category,
                            StringComparer.OrdinalIgnoreCase))
                        {
                            cats.Add(design.Category);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                $"Die gespeicherten Cursor konnten nicht vollständig geladen werden.\n{ex.Message}",
                "NOVA CURSORS");
        }

        RefreshCats();
        InitializeCursorAnimationFeature();
        selected = null;
        CurrentName.Text = "Kein Cursor ausgewählt";
        Preview.Source = null;
        Preview.Width = 0;
        Preview.Height = 0;
        DefaultPreviewText.Visibility = Visibility.Collapsed;
        Hotspot.Visibility = Visibility.Collapsed;
        PreviewHelp.Text = "Wähle rechts einen Cursor aus, um die Vorschau und Einstellungen zu öffnen.";
        UpdateSizeText();
        isInitialized = true;
        UpdateApplyButton();

        Microsoft.Win32.SystemEvents.UserPreferenceChanged +=
            SystemEvents_UserPreferenceChanged;

        if (protectionEnabled)
            protectionTimer.Start();
    }

    // --------------------------------------------------
    // CURSOR-ANWENDUNG
    // --------------------------------------------------

    private static Task RunStaAsync(Action action)
    {
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                action();
                completion.TrySetResult(true);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "NOVA Cursor-Dateierstellung"
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }

    private async Task ApplySelectedCursorAsync(bool showErrors = true)
    {
        if (!isInitialized || selected == null)
            return;

        int requestVersion = Interlocked.Increment(ref applyRequestVersion);
        CursorDesign design = selected;
        int sizeLevel = design.IsWindowsDefault ? CurrentSizeLevel : Math.Clamp(design.SizeLevel, 1, 15);

        await applySemaphore.WaitAsync();

        try
        {
            if (requestVersion != Volatile.Read(ref applyRequestVersion))
                return;

            isApplyingCursor = true;

            if (design.IsWindowsDefault)
            {
                await Task.Run(() =>
                {
                    WindowsCursorService.Restore(root);
                    WindowsCursorService.SetWindowsPointerSize(sizeLevel);
                });
            }
            else
            {
                string cursorFolder = Path.Combine(root, "Cursors");
                Directory.CreateDirectory(cursorFolder);

                string cursorPath = GetCursorPath(design, sizeLevel);

                await RunStaAsync(() => CursorFileService.Create(
                    design.ImagePath,
                    cursorPath,
                    sizeLevel,
                    design.HotspotX,
                    design.HotspotY));

                if (requestVersion != Volatile.Read(ref applyRequestVersion))
                    return;

                await Task.Run(() => WindowsCursorService.Apply(
                    cursorPath,
                    root,
                    sizeLevel));
            }

            if (requestVersion == Volatile.Read(ref applyRequestVersion))
            {
                lastAppliedDesignId = design.Id;
                lastAppliedSizeLevel = sizeLevel;
                UpdateApplyButton();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                "NOVA Cursor-Anwendung: " + ex);

            if (showErrors &&
                !Dispatcher.HasShutdownStarted &&
                requestVersion == Volatile.Read(ref applyRequestVersion))
            {
                WpfMessageBox.Show(
                    $"Der Cursor konnte nicht angewendet werden:\n{ex.Message}",
                    "NOVA CURSORS",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
        finally
        {
            isApplyingCursor = false;
            applySemaphore.Release();
        }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (selected == null || isApplyingCursor)
            return;

        applyDebounceTimer?.Stop();
        _ = ApplyFromButtonAsync();
    }

    private async Task ApplyFromButtonAsync()
    {
        ApplyButton.IsEnabled = false;

        string originalText = selected?.IsWindowsDefault == true
            ? "WINDOWS-STANDARD WIRD WIEDERHERGESTELLT …"
            : "CURSOR WIRD AKTIVIERT …";

        ApplyButton.Content = originalText;

        try
        {
            await ApplySelectedCursorAsync(true);
        }
        finally
        {
            ApplyButton.IsEnabled = true;
            UpdateApplyButton();
        }
    }

    private void UpdateApplyButton()
    {
        if (ApplyButton == null || selected == null)
            return;

        bool isCurrent =
            lastAppliedDesignId == selected.Id &&
            lastAppliedSizeLevel == (selected.IsWindowsDefault ? CurrentSizeLevel : selected.SizeLevel);

        if (selected.IsWindowsDefault)
        {
            ApplyButton.Content = isCurrent
                ? "✓  WINDOWS-STANDARD IST AKTIV"
                : "WINDOWS-STANDARD AKTIVIEREN";
        }
        else
        {
            ApplyButton.Content = isCurrent
                ? "✓  DIESER CURSOR IST AKTIV"
                : "AUSGEWÄHLTEN CURSOR AKTIVIEREN";
        }
    }

    // --------------------------------------------------
    // NOVA-CURSOR-SCHUTZ
    // --------------------------------------------------

    private void ProtectionChanged(object sender, RoutedEventArgs e)
    {
        if (loadingProtectionSetting)
            return;

        protectionEnabled = ProtectionCheckBox.IsChecked == true;

        try
        {
            File.WriteAllText(
                ProtectionPath,
                protectionEnabled ? "true" : "false");
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                "Die Schutzeinstellung konnte nicht gespeichert werden:\n" + ex.Message,
                "NOVA CURSORS",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        protectionTimer?.Stop();

        if (protectionEnabled)
            protectionTimer?.Start();
    }

    private void SystemEvents_UserPreferenceChanged(
        object? sender,
        Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (!protectionEnabled || Dispatcher.HasShutdownStarted)
            return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!protectionEnabled || protectionTimer == null)
                return;

            protectionTimer.Stop();
            protectionTimer.Start();

        }), DispatcherPriority.Background);
    }

    private void ProtectionTimer_Tick(object? sender, EventArgs e)
    {
        protectionTimer?.Stop();

        if (IsCursorAnimationRunning)
        {
            protectionTimer?.Start();
            return;
        }

        if (!protectionEnabled ||
            selected == null ||
            selected.IsWindowsDefault ||
            isApplyingCursor)
            return;

        try
        {
            string cursorPath = GetCursorPath(selected);

            if (!File.Exists(cursorPath) ||
                WindowsCursorService.IsCursorApplied(cursorPath))
                return;

            _ = ApplySelectedCursorAsync(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                "NOVA-Cursor-Schutz: " + ex.Message);
        }
        finally
        {
            if (protectionEnabled && protectionTimer != null)
                protectionTimer.Start();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Interlocked.Increment(ref applyRequestVersion);

        Microsoft.Win32.SystemEvents.UserPreferenceChanged -=
            SystemEvents_UserPreferenceChanged;

        StopCursorAnimationTimers();
        protectionTimer?.Stop();
        applyDebounceTimer?.Stop();

        protectionTimer = null;
        applyDebounceTimer = null;

        base.OnClosed(e);
    }

    // --------------------------------------------------
    // GRÖSSE UND DATEIPFADE
    // --------------------------------------------------

    private int CurrentSizeLevel =>
        Math.Clamp((int)Math.Round(SizeSlider.Value), 1, 15);

    private int CurrentPixelSize =>
        CursorFileService.GetPixelSize(CurrentSizeLevel);

    private string GetCursorPath(CursorDesign design) =>
        GetCursorPath(design, design.IsWindowsDefault ? CurrentSizeLevel : design.SizeLevel);

    private string GetCursorPath(CursorDesign design, int level)
    {
        return Path.Combine(
            root,
            "Cursors",
            $"{design.Id}_{level}.cur");
    }

    private void UpdateSizeText()
    {
        if (SizeText != null)
            SizeText.Text = $"Stufe {CurrentSizeLevel} ({CurrentPixelSize} px)";
    }

    private void SizeSlider_Changed(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (SizeText == null)
            return;

        if (selected != null && !selected.IsWindowsDefault && !loadingCursorSettings)
            selected.SizeLevel = CurrentSizeLevel;

        UpdateSizeText();
        UpdatePreviewSize();
        UpdateApplyButton();

        if (!isInitialized || loadingCursorSettings)
            return;

        applyDebounceTimer?.Stop();
        applyDebounceTimer?.Start();
    }

    // --------------------------------------------------
    // SPEICHERN UND KATEGORIE-FILTER
    // --------------------------------------------------

    private void Save()
    {
        File.WriteAllText(
            DbPath,
            JsonSerializer.Serialize(
                items.ToList(),
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
    }

    private void RefreshCats()
    {
        string old = CategoryBox.SelectedItem?.ToString() ?? "Alle";

        CategoryBox.ItemsSource =
            new[] { "Alle", "Favoriten", "Merken" }.Concat(
                cats.Where(x => !x.Equals("Favoriten", StringComparison.OrdinalIgnoreCase) &&
                                !x.Equals("Merken", StringComparison.OrdinalIgnoreCase)))
                .ToList();

        CategoryBox.SelectedItem =
            CategoryBox.Items.Contains(old) ? old : "Alle";

        Filter();
    }

    private void Filter()
    {
        if (CursorList == null || CategoryBox == null)
            return;

        string category = CategoryBox.SelectedItem?.ToString() ?? "Alle";

        IEnumerable<CursorDesign> filtered = items.Where(x =>
            category == "Alle" ||
            (category == "Favoriten" && x.IsFavorite) ||
            (category == "Merken" && x.IsRemembered) ||
            (category != "Favoriten" && category != "Merken" && x.Category == category));

        filtered = sortMode switch
        {
            "Z–A" => filtered.OrderByDescending(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            "Kategorien" => filtered.OrderBy(x => x.Category, StringComparer.CurrentCultureIgnoreCase)
                                     .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            "Kategorie zuerst" when !string.IsNullOrWhiteSpace(sortCategory) =>
                filtered.OrderByDescending(x => string.Equals(x.Category, sortCategory, StringComparison.OrdinalIgnoreCase))
                        .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => filtered.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
        };

        CursorList.ItemsSource = filtered.ToList();

        if (isMoveMode || isDeleteMode)
        {
            Dispatcher.BeginInvoke(
                new Action(UpdateMoveCardVisuals),
                DispatcherPriority.Loaded);
        }
    }

    private void CategoryChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (CursorList != null)
            Filter();
    }

    // --------------------------------------------------
    // FAVORITEN UND MERKEN
    // --------------------------------------------------

    private void CursorCard_RightClick(
        object sender,
        MouseButtonEventArgs e)
    {
        if (sender is not WpfButton card ||
            card.Tag is not CursorDesign design)
            return;

        if (isMoveMode || isDeleteMode)
            return;

        design.IsFavorite = !design.IsFavorite;

        Save();
        Filter();

        PreviewHelp.Text = design.IsFavorite
            ? $"♥ „{design.Name}“ wurde zu deinen Favoriten hinzugefügt."
            : $"„{design.Name}“ wurde aus deinen Favoriten entfernt.";

        e.Handled = true;
    }

    private void CursorCard_LeftClick(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;

        if (sender is not WpfButton card ||
            card.Tag is not CursorDesign design)
            return;

        if (isMoveMode || isDeleteMode)
            return;

        design.IsRemembered = !design.IsRemembered;

        Save();
        Filter();

        PreviewHelp.Text = design.IsRemembered
            ? $"★ „{design.Name}“ wurde gemerkt."
            : $"„{design.Name}“ wurde aus deinen gemerkten Cursorn entfernt.";
    }

    // --------------------------------------------------
    // CURSOR AUSWÄHLEN UND VORSCHAU
    // --------------------------------------------------

    private void Choose(CursorDesign design)
    {
        bool wasAnimating = IsCursorAnimationRunning;
        if (wasAnimating) StopCursorAnimationTimers();
        Interlocked.Increment(ref applyRequestVersion);
        applyDebounceTimer?.Stop();

        selected = design;
        CurrentName.Text = design.Name;

        loadingCursorSettings = true;
        SizeSlider.Value = Math.Clamp(design.IsWindowsDefault ? 3 : design.SizeLevel, 1, 15);
        loadingCursorSettings = false;
        UpdateSizeText();

        bool isDefault = design.IsWindowsDefault;

        Preview.Source = null;
        Preview.Width = 0;
        Preview.Height = 0;

        DefaultPreviewText.Visibility =
            isDefault ? Visibility.Visible : Visibility.Collapsed;

        Hotspot.Visibility =
            isDefault ? Visibility.Collapsed : Visibility.Visible;

        PreviewHelp.Text = isDefault
            ? "Der normale Windows-Mauszeiger ist ausgewählt. Drücke unten auf Aktivieren, um ihn wiederherzustellen."
            : "Die Vorschau zeigt die eingestellte Größe. Klicke auf das Bild, um den Klickpunkt (pink markiert) festzulegen.";

        if (!isDefault && File.Exists(design.ImagePath))
        {
            var bitmap = new BitmapImage();

            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(design.ImagePath));
            bitmap.EndInit();
            bitmap.Freeze();

            Preview.Source = bitmap;
            UpdatePreviewSize();
        }

        UpdateApplyButton();

        if (wasAnimating) _ = ApplySelectedCursorAsync(false);

        if (protectionEnabled && protectionTimer != null)
        {
            protectionTimer.Stop();

            if (!design.IsWindowsDefault)
                protectionTimer.Start();
        }
    }

    private void DefaultPreset_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (isMoveMode)
            CancelMoveMode();

        if (isDeleteMode)
            CancelDeleteMode();

        Choose(defaultPreset);
    }

    private void Select_Click(
        object sender,
        RoutedEventArgs e)
    {
        if ((sender as WpfButton)?.Tag is not CursorDesign design)
            return;

        if (isDeleteMode)
        {
            if (!deleteSelection.Add(design.Id))
                deleteSelection.Remove(design.Id);

            UpdateMoveCardVisuals();

            PreviewHelp.Text =
                $"{deleteSelection.Count} Cursor zum Löschen ausgewählt. Weitere Cursor anklicken und Enter drücken.";

            return;
        }

        if (isMoveMode)
        {
            if (!moveSelection.Add(design.Id))
                moveSelection.Remove(design.Id);

            UpdateMoveCardVisuals();

            PreviewHelp.Text =
                $"{moveSelection.Count} Cursor ausgewählt. Weitere Cursor anklicken und mit Enter bestätigen.";

            return;
        }

        Choose(design);
    }

    private void UpdatePreviewSize()
    {
        if (selected == null ||
            selected.IsWindowsDefault ||
            Preview.Source == null ||
            PreviewCanvas == null)
            return;

        double requested = CurrentPixelSize * PreviewScale;
        double ratio = Math.Min(1d, 158d / requested);

        double width = requested * ratio;
        double height = requested * ratio;

        Preview.Width = width;
        Preview.Height = height;

        Canvas.SetLeft(
            Preview,
            (PreviewCanvas.ActualWidth - width) / 2d);

        Canvas.SetTop(
            Preview,
            (PreviewCanvas.ActualHeight - height) / 2d);

        Canvas.SetLeft(
            Hotspot,
            Canvas.GetLeft(Preview) +
            selected.HotspotX * width -
            Hotspot.Width / 2d);

        Canvas.SetTop(
            Hotspot,
            Canvas.GetTop(Preview) +
            selected.HotspotY * height -
            Hotspot.Height / 2d);
    }

    private void Preview_Click(
        object sender,
        MouseButtonEventArgs e)
    {
        if (selected == null ||
            selected.IsWindowsDefault ||
            Preview.Source == null)
            return;

        Point point = e.GetPosition(PreviewCanvas);

        double left = Canvas.GetLeft(Preview);
        double top = Canvas.GetTop(Preview);
        double width = Preview.ActualWidth;
        double height = Preview.ActualHeight;

        double localX = point.X - left;
        double localY = point.Y - top;

        if (localX < 0 ||
            localY < 0 ||
            localX > width ||
            localY > height)
            return;

        selected.HotspotX =
            Math.Clamp(localX / Math.Max(1, width), 0, 1);

        selected.HotspotY =
            Math.Clamp(localY / Math.Max(1, height), 0, 1);

        UpdatePreviewSize();
        lastAppliedDesignId = null;
        UpdateApplyButton();
    }

    private void SaveCursorSettings_Click(object sender, RoutedEventArgs e)
    {
        if (selected == null || selected.IsWindowsDefault)
        {
            WpfMessageBox.Show("Wähle zuerst einen eigenen Cursor aus.", "NOVA CURSORS");
            return;
        }

        selected.SizeLevel = CurrentSizeLevel;
        Save();
        UpdateApplyButton();
        PreviewHelp.Text = $"Größe ({CurrentPixelSize} px) und Hotspot für „{selected.Name}“ wurden gespeichert.";
    }

    private void EditSelectedCursor_Click(object sender, RoutedEventArgs e)
    {
        if (selected == null || selected.IsWindowsDefault)
        {
            WpfMessageBox.Show("Wähle zuerst einen eigenen Cursor aus.", "NOVA CURSORS");
            return;
        }

        EditCursorInEditor(selected);
    }

    private void PreviewCanvas_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        UpdatePreviewSize();
    }

    // --------------------------------------------------
    // IMPORTIEREN
    // --------------------------------------------------

    private void Import_Click(
        object sender,
        RoutedEventArgs e)
    {
        var dialog = new Win32OpenFileDialog
        {
            Filter = "Bilddateien|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif",
            Multiselect = true
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            string folder = Path.Combine(root, "Images");
            Directory.CreateDirectory(folder);

            foreach (string source in dialog.FileNames)
            {
                string destination = Path.Combine(
                    folder,
                    Guid.NewGuid() + Path.GetExtension(source));

                File.Copy(source, destination);

                items.Add(new CursorDesign
                {
                    Name = Path.GetFileNameWithoutExtension(source),
                    ImagePath = destination,
                    Category = cats[0]
                });
            }

            Save();
            RefreshCats();

            if (items.Count > 0)
                CategoryBox.SelectedItem = "Alle";
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                "Die Bilder konnten nicht vollständig importiert werden:\n" + ex.Message,
                "NOVA CURSORS",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // --------------------------------------------------
    // CURSOR LÖSCHEN
    // --------------------------------------------------

    private void Delete_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (isMoveMode)
            CancelMoveMode();

        if (!isDeleteMode)
        {
            isDeleteMode = true;
            deleteSelection.Clear();

            DeleteButton.Content = "✓  Löschen bestätigen (Enter)";
            PreviewHelp.Text =
                "Löschmodus: Klicke die Cursor an, die du entfernen möchtest. Drücke Enter zum Löschen oder Esc zum Abbrechen.";

            UpdateMoveCardVisuals();
            return;
        }

        ConfirmDeleteSelection();
    }

    private void ConfirmDeleteSelection()
    {
        if (deleteSelection.Count == 0)
        {
            WpfMessageBox.Show(
                "Wähle zuerst mindestens einen Cursor aus.",
                "NOVA CURSORS");

            return;
        }

        MessageBoxResult answer = WpfMessageBox.Show(
            $"Möchtest du wirklich {deleteSelection.Count} ausgewählte Cursor löschen?",
            "Cursor löschen",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
            return;

        List<CursorDesign> toDelete = items
            .Where(x => deleteSelection.Contains(x.Id))
            .ToList();

        bool selectedWasDeleted =
            selected != null &&
            deleteSelection.Contains(selected.Id);

        foreach (CursorDesign design in toDelete)
        {
            items.Remove(design);

            try
            {
                if (!string.IsNullOrWhiteSpace(design.ImagePath) &&
                    File.Exists(design.ImagePath))
                {
                    File.Delete(design.ImagePath);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "NOVA Cursor-Datei konnte nicht gelöscht werden: " + ex.Message);
            }

            string cursorFolder = Path.Combine(root, "Cursors");

            try
            {
                if (Directory.Exists(cursorFolder))
                {
                    foreach (string file in Directory.GetFiles(
                        cursorFolder,
                        design.Id + "_*.cur"))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    "NOVA Cursor-Datei konnte nicht gelöscht werden: " + ex.Message);
            }
        }

        Save();

        CancelDeleteMode();
        RefreshCats();

        if (selectedWasDeleted)
        {
            selected = null;
            CurrentName.Text = "Kein Cursor ausgewählt";
            Preview.Source = null;
            Preview.Width = 0;
            Preview.Height = 0;
            DefaultPreviewText.Visibility = Visibility.Collapsed;
            Hotspot.Visibility = Visibility.Collapsed;
            PreviewHelp.Text = "Wähle rechts einen Cursor aus, um die Vorschau und Einstellungen zu öffnen.";
            UpdateApplyButton();
        }

        PreviewHelp.Text =
            $"{toDelete.Count} Cursor wurden gelöscht.";
    }

    private void CancelDeleteMode()
    {
        isDeleteMode = false;
        deleteSelection.Clear();

        if (DeleteButton != null)
            DeleteButton.Content = "✕  Cursor löschen";

        UpdateMoveCardVisuals();

        if (selected != null)
        {
            PreviewHelp.Text = selected.IsWindowsDefault
                ? "Der normale Windows-Mauszeiger ist ausgewählt. Drücke unten auf Aktivieren, um ihn wiederherzustellen."
                : "Die Vorschau zeigt die eingestellte Größe. Klicke auf das Bild, um den Klickpunkt festzulegen.";
        }
    }

    // --------------------------------------------------
    // EIGENE LILA DIALOGFENSTER
    // --------------------------------------------------

    private Window CreateStyledDialog(
        string title,
        double width,
        double height,
        out StackPanel content)
    {
        var dialog = new Window
        {
            Title = title,
            Width = width,
            Height = height,
            MinWidth = width,
            MaxWidth = width,
            MinHeight = height,
            MaxHeight = height,
            ResizeMode = ResizeMode.NoResize,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(13, 8, 24)),
            Foreground = new SolidColorBrush(Color.FromRgb(247, 240, 255)),
            ShowInTaskbar = false
        };

        content = new StackPanel
        {
            Margin = new Thickness(22)
        };

        var frame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(23, 16, 39)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(91, 55, 126)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(2),
            Child = content
        };

        dialog.Content = frame;
        return dialog;
    }

    private TextBlock CreateDialogLabel(string text)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(Color.FromRgb(216, 180, 254)),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
    }

    private TextBox CreateDialogTextBox(string initial)
    {
        return new TextBox
        {
            Text = initial,
            Foreground = new SolidColorBrush(Color.FromRgb(249, 244, 255)),
            Background = new SolidColorBrush(Color.FromRgb(16, 11, 25)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(117, 69, 165)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 7, 9, 7),
            FontSize = 13,
            CaretBrush = Brushes.White,
            SelectionBrush = new SolidColorBrush(Color.FromRgb(119, 65, 165))
        };
    }

    private WpfButton CreateDialogButton(
        string text,
        bool primary = false)
    {
        return new WpfButton
        {
            Content = text,
            MinWidth = 105,
            Margin = new Thickness(8, 16, 0, 0),
            Padding = new Thickness(13, 8, 13, 8),
            Foreground = Brushes.White,
            Background = new SolidColorBrush(primary
                ? Color.FromRgb(113, 54, 168)
                : Color.FromRgb(40, 24, 63)),
            BorderBrush = new SolidColorBrush(primary
                ? Color.FromRgb(216, 180, 254)
                : Color.FromRgb(117, 69, 165)),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            FontWeight = FontWeights.SemiBold
        };
    }

    private string? ShowInputDialog(
        string title,
        string prompt,
        string initial = "")
    {
        Window dialog = CreateStyledDialog(
            title,
            390,
            205,
            out StackPanel content);

        content.Children.Add(CreateDialogLabel(prompt));

        TextBox input = CreateDialogTextBox(initial);
        content.Children.Add(input);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        WpfButton cancel = CreateDialogButton("Abbrechen");
        WpfButton accept = CreateDialogButton("Speichern", true);

        cancel.Click += (_, _) => dialog.DialogResult = false;
        accept.Click += (_, _) => dialog.DialogResult = true;

        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        content.Children.Add(buttons);

        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };

        return dialog.ShowDialog() == true
            ? input.Text.Trim()
            : null;
    }

    private string? ShowCategoryDialog(
        string title,
        string prompt,
        string? preferredCategory = null)
    {
        Window dialog = CreateStyledDialog(
            title,
            410,
            220,
            out StackPanel content);

        content.Children.Add(CreateDialogLabel(prompt));

        var combo = new ComboBox
        {
            ItemsSource = cats.ToList(),
            Height = 36,
            Foreground = new SolidColorBrush(Color.FromRgb(247, 240, 255)),
            Background = new SolidColorBrush(Color.FromRgb(33, 22, 50)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(117, 69, 165)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5)
        };

        combo.Resources[typeof(ComboBoxItem)] =
            new Style(typeof(ComboBoxItem))
            {
                Setters =
                {
                    new Setter(Control.ForegroundProperty, Brushes.White),
                    new Setter(
                        Control.BackgroundProperty,
                        new SolidColorBrush(Color.FromRgb(33, 22, 50))),
                    new Setter(
                        Control.PaddingProperty,
                        new Thickness(8, 6, 8, 6))
                }
            };

        combo.SelectedItem =
            preferredCategory != null && cats.Contains(preferredCategory)
                ? preferredCategory
                : cats.FirstOrDefault();

        content.Children.Add(combo);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        WpfButton cancel = CreateDialogButton("Abbrechen");
        WpfButton accept = CreateDialogButton("Verschieben", true);

        cancel.Click += (_, _) => dialog.DialogResult = false;
        accept.Click += (_, _) => dialog.DialogResult = combo.SelectedItem != null;

        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        content.Children.Add(buttons);

        return dialog.ShowDialog() == true
            ? combo.SelectedItem?.ToString()
            : null;
    }

    // --------------------------------------------------
    // CURSOR UMBENENNEN / KATEGORIE ERSTELLEN
    // --------------------------------------------------

    private void Rename_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (selected == null || selected.IsWindowsDefault)
            return;

        string? name = ShowInputDialog(
            "Cursor umbenennen",
            "Gib den neuen Namen des Cursors ein:",
            selected.Name);

        if (string.IsNullOrWhiteSpace(name))
            return;

        selected.Name = name[..Math.Min(32, name.Length)];
        CurrentName.Text = selected.Name;

        Save();
        Filter();
    }

    private void AddCategory_Click(
        object sender,
        RoutedEventArgs e)
    {
        string? name = ShowInputDialog(
            "Kategorie erstellen",
            "Wie soll die neue Kategorie heißen?");

        if (string.IsNullOrWhiteSpace(name))
            return;

        name = name.Trim();

        if (cats.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            WpfMessageBox.Show(
                "Diese Kategorie gibt es bereits.",
                "NOVA CURSORS");

            return;
        }

        cats.Add(name);
        RefreshCats();
        CategoryBox.SelectedItem = name;
    }

    // --------------------------------------------------
    // MEHRERE CURSOR AUSWÄHLEN UND VERSCHIEBEN
    // --------------------------------------------------

    private void Move_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (isDeleteMode)
            CancelDeleteMode();

        if (!isMoveMode)
        {
            isMoveMode = true;
            moveSelection.Clear();

            MoveButton.Content = "✓  Auswahl bestätigen (Enter)";

            PreviewHelp.Text =
                "Verschieben-Modus: Klicke mehrere Cursor an. Mit Enter bestätigst du die Auswahl, mit Esc brichst du ab.";

            UpdateMoveCardVisuals();
            return;
        }

        ConfirmMoveSelection();
    }

    private void Window_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (isPlacingLightPoint && (e.Key == Key.Enter || e.Key == Key.Escape))
        {
            FinishLightPointPlacement();
            BackgroundDesignStatus.Text = "Platzierung abgebrochen.";
            e.Handled = true;
            return;
        }

        if (HandleEditorKey(e.Key))
        {
            e.Handled = true;
            return;
        }

        if (isDeleteMode)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ConfirmDeleteSelection();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelDeleteMode();
            }

            return;
        }

        if (!isMoveMode)
            return;

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmMoveSelection();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelMoveMode();
        }
    }

    private void ConfirmMoveSelection()
    {
        if (moveSelection.Count == 0)
        {
            WpfMessageBox.Show(
                "Wähle zuerst mindestens einen Cursor aus.",
                "NOVA CURSORS");

            return;
        }

        string? targetCategory = ShowCategoryDialog(
            "Cursor verschieben",
            $"{moveSelection.Count} ausgewählte Cursor verschieben nach:",
            selected?.Category);

        if (targetCategory == null)
            return;

        foreach (CursorDesign design in items.Where(
            x => moveSelection.Contains(x.Id)))
        {
            design.Category = targetCategory;
        }

        Save();
        CancelMoveMode();
        RefreshCats();

        CategoryBox.SelectedItem = targetCategory;

        PreviewHelp.Text =
            $"Die ausgewählten Cursor wurden nach „{targetCategory}“ verschoben.";
    }

    private void CancelMoveMode()
    {
        isMoveMode = false;
        moveSelection.Clear();

        MoveButton.Content = "⇄  Cursor verschieben";

        UpdateMoveCardVisuals();

        if (selected != null)
        {
            PreviewHelp.Text = selected.IsWindowsDefault
                ? "Der normale Windows-Mauszeiger ist ausgewählt. Drücke unten auf Aktivieren, um ihn wiederherzustellen."
                : "Die Vorschau zeigt die eingestellte Größe. Klicke auf das Bild, um den Klickpunkt festzulegen.";
        }
    }

    private void UpdateMoveCardVisuals()
    {
        if (CursorList == null)
            return;

        for (int i = 0; i < CursorList.Items.Count; i++)
        {
            if (CursorList.ItemContainerGenerator.ContainerFromIndex(i)
                is not DependencyObject container)
                continue;

            WpfButton? card = FindVisualChild<WpfButton>(container);

            if (card?.Tag is not CursorDesign design)
                continue;

            bool marked =
                (isMoveMode && moveSelection.Contains(design.Id)) ||
                (isDeleteMode && deleteSelection.Contains(design.Id));

            card.Background = new SolidColorBrush(marked
                ? Color.FromRgb(83, 43, 125)
                : Color.FromRgb(27, 18, 42));

            card.BorderBrush = new SolidColorBrush(marked
                ? Color.FromRgb(216, 180, 254)
                : Color.FromRgb(117, 69, 165));

            card.BorderThickness = marked
                ? new Thickness(2)
                : new Thickness(1);
        }
    }

    private static T? FindVisualChild<T>(
        DependencyObject parent)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);

        for (int i = 0; i < count; i++)
        {
            DependencyObject child =
                VisualTreeHelper.GetChild(parent, i);

            if (child is T result)
                return result;

            T? descendant = FindVisualChild<T>(child);

            if (descendant != null)
                return descendant;
        }

        return null;
    }

    // --------------------------------------------------
    // SORTIERUNG
    // --------------------------------------------------

    private void SortButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        AddSortMenuItem(menu, "A–Z", () => { sortMode = "A–Z"; Filter(); });
        AddSortMenuItem(menu, "Z–A", () => { sortMode = "Z–A"; Filter(); });
        AddSortMenuItem(menu, "Nach Kategorien", () => { sortMode = "Kategorien"; Filter(); });

        var categoryMenu = new MenuItem { Header = "Nach Kategorie sortieren" };
        foreach (string category in cats.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
        {
            string captured = category;
            var item = new MenuItem { Header = captured };
            item.Click += (_, _) =>
            {
                sortCategory = captured;
                sortMode = "Kategorie zuerst";
                Filter();
            };
            categoryMenu.Items.Add(item);
        }
        menu.Items.Add(categoryMenu);
        menu.PlacementTarget = SortButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static void AddSortMenuItem(ContextMenu menu, string title, Action action)
    {
        var item = new MenuItem { Header = title };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    // --------------------------------------------------
    // NOVA-CURSOR HINTERGRUNDDESIGN
    // --------------------------------------------------

    private void LoadBackgroundDesign()
    {
        try
        {
            if (!File.Exists(backgroundSettingsPath)) return;
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(backgroundSettingsPath));
            JsonElement rootElement = document.RootElement;
            if (rootElement.TryGetProperty("Color", out JsonElement colorElement) &&
                System.Windows.Media.ColorConverter.ConvertFromString(colorElement.GetString() ?? "") is Color parsed)
                softwareBackgroundColor = parsed;

            if (rootElement.TryGetProperty("LightPoints", out JsonElement points) && points.ValueKind == JsonValueKind.Array)
            {
                int index = 1;
                foreach (JsonElement item in points.EnumerateArray())
                    lightPoints.Add(new LightPointData {
                        X = ReadPointValue(item, "X", .5), Y = ReadPointValue(item, "Y", .5),
                        Width = Math.Clamp(ReadPointValue(item, "Width", 128), 1, 256),
                        Height = Math.Clamp(ReadPointValue(item, "Height", 128), 1, 256),
                        Brightness = Math.Clamp(ReadPointValue(item, "Brightness", 35), 0, 100),
                        DisplayName = $"Lichtpunkt {index++}" });
            }
            else if (rootElement.TryGetProperty("LightPoints", out points) && points.ValueKind == JsonValueKind.Number)
            {
                int count = Math.Clamp(points.GetInt32(), 0, 10);
                double brightness = rootElement.TryGetProperty("Brightness", out JsonElement oldB) ? Math.Clamp(oldB.GetDouble() * 100, 0, 100) : 35;
                double[] xs = { .18,.50,.82,.30,.70,.12,.47,.85,.56,.93 };
                double[] ys = { .19,.13,.21,.49,.47,.81,.80,.80,.36,.56 };
                for (int i=0;i<count;i++) lightPoints.Add(new LightPointData { X=xs[i], Y=ys[i], Width=256, Height=256, Brightness=brightness, DisplayName=$"Lichtpunkt {i+1}" });
            }
        }
        catch { /* Beschädigte Einstellungen werden ignoriert. */ }
    }

    private static double ReadPointValue(JsonElement item, string name, double fallback)
        => item.TryGetProperty(name, out JsonElement value) && value.TryGetDouble(out double result) ? result : fallback;

    private void ApplySoftwareBackground()
    {
        if (RootGrid == null) return;
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(softwareBackgroundColor), null,
            new RectangleGeometry(new Rect(0, 0, 1000, 700))));
        foreach (LightPointData point in lightPoints)
        {
            double brightness = point.Brightness / 100d;
            var lighter = Color.FromRgb(
                (byte)Math.Min(255, softwareBackgroundColor.R + (255-softwareBackgroundColor.R)*brightness),
                (byte)Math.Min(255, softwareBackgroundColor.G + (255-softwareBackgroundColor.G)*brightness),
                (byte)Math.Min(255, softwareBackgroundColor.B + (255-softwareBackgroundColor.B)*brightness));
            var gradient = new RadialGradientBrush();
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb(150,lighter.R,lighter.G,lighter.B),0));
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb(55,lighter.R,lighter.G,lighter.B),.45));
            gradient.GradientStops.Add(new GradientStop(Color.FromArgb(0,lighter.R,lighter.G,lighter.B),1));
            drawing.Children.Add(new GeometryDrawing(gradient,null,
                new EllipseGeometry(new Point(point.X*1000,point.Y*700),point.Width/2,point.Height/2)));
        }
        RootGrid.Background = new DrawingBrush(drawing) { Stretch=Stretch.Fill, TileMode=TileMode.None,
            Viewbox=new Rect(0,0,1000,700), ViewboxUnits=BrushMappingMode.Absolute,
            Viewport=new Rect(0,0,1,1), ViewportUnits=BrushMappingMode.RelativeToBoundingBox };
    }

    private void BackgroundRgbSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded ||
            BackgroundRedSlider == null ||
            BackgroundGreenSlider == null ||
            BackgroundBlueSlider == null)
            return;

        // Während die Seite geöffnet ist, aktualisieren die Regler die Farbe sofort.
        BackgroundRedBox.Text = ((int)Math.Round(BackgroundRedSlider.Value)).ToString();
        BackgroundGreenBox.Text = ((int)Math.Round(BackgroundGreenSlider.Value)).ToString();
        BackgroundBlueBox.Text = ((int)Math.Round(BackgroundBlueSlider.Value)).ToString();
        ApplyRgbBackgroundColor();
    }

    private void BackgroundRgbValue_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitBackgroundRgbValue(sender);
    }

    private void BackgroundRgbValue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitBackgroundRgbValue(sender);
            e.Handled = true;
        }
    }

    private void CommitBackgroundRgbValue(object sender)
    {
        if (sender is not TextBox box)
            return;

        if (!int.TryParse(box.Text.Trim(), out int value))
        {
            BackgroundDesignStatus.Text = "Bitte eine Zahl zwischen 0 und 255 eingeben.";
            UpdateBackgroundRgbTextBoxes();
            return;
        }

        value = Math.Clamp(value, 0, 255);
        box.Text = value.ToString();

        if (box == BackgroundRedBox)
            BackgroundRedSlider.Value = value;
        else if (box == BackgroundGreenBox)
            BackgroundGreenSlider.Value = value;
        else if (box == BackgroundBlueBox)
            BackgroundBlueSlider.Value = value;

        // Falls der Wert bereits identisch war und daher kein Slider-Event ausgelöst wurde.
        ApplyRgbBackgroundColor();
    }

    private void UpdateBackgroundRgbTextBoxes()
    {
        if (BackgroundRedBox == null)
            return;

        BackgroundRedBox.Text = ((int)Math.Round(BackgroundRedSlider.Value)).ToString();
        BackgroundGreenBox.Text = ((int)Math.Round(BackgroundGreenSlider.Value)).ToString();
        BackgroundBlueBox.Text = ((int)Math.Round(BackgroundBlueSlider.Value)).ToString();
    }

    private void ApplyRgbBackgroundColor()
    {
        if (!IsLoaded) return;
        byte r=(byte)Math.Clamp((int)Math.Round(BackgroundRedSlider.Value),0,255);
        byte g=(byte)Math.Clamp((int)Math.Round(BackgroundGreenSlider.Value),0,255);
        byte b=(byte)Math.Clamp((int)Math.Round(BackgroundBlueSlider.Value),0,255);
        softwareBackgroundColor=Color.FromRgb(r,g,b);
        if (BackgroundColorPreview != null) BackgroundColorPreview.Background=new SolidColorBrush(softwareBackgroundColor);
        ApplySoftwareBackground(); SaveBackgroundDesign();
        BackgroundDesignStatus.Text=$"RGB({r}, {g}, {b}) – Hintergrund gespeichert.";
    }

    private void StartLightPointPlacement_Click(object sender, RoutedEventArgs e)
    {
        isPlacingLightPoint=true;
        LightPointPlacementOverlay.Background=new SolidColorBrush(softwareBackgroundColor);
        LightPointPlacementOverlay.Visibility=Visibility.Visible;
        LightPointPlacementOverlay.Focus();
        BackgroundDesignStatus.Text="Klicke an eine Stelle innerhalb des NOVA-Fensters. Enter bricht ab.";
    }

    private void LightPointPlacementOverlay_Click(object sender, MouseButtonEventArgs e)
    {
        if (!isPlacingLightPoint) return;
        Point pos=e.GetPosition(LightPointPlacementOverlay);
        var point=new LightPointData {
            X=Math.Clamp(pos.X/Math.Max(1,LightPointPlacementOverlay.ActualWidth),0,1),
            Y=Math.Clamp(pos.Y/Math.Max(1,LightPointPlacementOverlay.ActualHeight),0,1),
            DisplayName=$"Lichtpunkt {lightPoints.Count+1}" };
        lightPoints.Add(point); selectedLightPoint=point; FinishLightPointPlacement();
        RefreshLightPointControls(); ApplySoftwareBackground(); SaveBackgroundDesign();
        BackgroundDesignStatus.Text="Lichtpunkt gesetzt und gespeichert.";
    }

    private void FinishLightPointPlacement()
    { isPlacingLightPoint=false; LightPointPlacementOverlay.Visibility=Visibility.Collapsed; }

    private void SelectLightPoint_Click(object sender, RoutedEventArgs e)
    {
        if (lightPoints.Count==0) { BackgroundDesignStatus.Text="Es gibt noch keine Lichtpunkte. Setze zuerst einen."; return; }
        if (LightPointSelectBox.SelectedItem==null) LightPointSelectBox.SelectedIndex=0;
        LightPointSelectBox.IsDropDownOpen=true;
        BackgroundDesignStatus.Text="Wähle den Lichtpunkt aus, den du bearbeiten möchtest.";
    }

    private void LightPointSelectBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectedItem wird auch beim programmgesteuerten Aktualisieren geändert.
        // In diesem Fall darf kein weiterer Refresh gestartet werden.
        if (isRefreshingLightPointControls) return;

        if (LightPointSelectBox.SelectedItem is LightPointData point)
        {
            selectedLightPoint = point;
            RefreshLightPointControls();
        }
    }

    private void RefreshLightPointControls()
    {
        if (isRefreshingLightPointControls) return;

        isRefreshingLightPointControls = true;
        try
        {
            LightPointSelectBox.ItemsSource = null;
            LightPointSelectBox.ItemsSource = lightPoints;
            LightPointSelectBox.SelectedItem = selectedLightPoint;

            if (selectedLightPoint == null) return;

            LightPointWidthSlider.Value = selectedLightPoint.Width;
            LightPointHeightSlider.Value = selectedLightPoint.Height;
            LightPointBrightnessSlider.Value = selectedLightPoint.Brightness;
            LightPointWidthText.Text = $"{selectedLightPoint.Width:0} px";
            LightPointHeightText.Text = $"{selectedLightPoint.Height:0} px";
            LightPointBrightnessText.Text = $"{selectedLightPoint.Brightness:0} %";
        }
        finally
        {
            isRefreshingLightPointControls = false;
        }
    }

    private void LightPointSettings_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (isRefreshingLightPointControls || !IsLoaded || selectedLightPoint == null || LightPointWidthText == null) return;
        selectedLightPoint.Width=Math.Clamp(LightPointWidthSlider.Value,1,256);
        selectedLightPoint.Height=Math.Clamp(LightPointHeightSlider.Value,1,256);
        selectedLightPoint.Brightness=Math.Clamp(LightPointBrightnessSlider.Value,0,100);
        LightPointWidthText.Text=$"{selectedLightPoint.Width:0} px";
        LightPointHeightText.Text=$"{selectedLightPoint.Height:0} px";
        LightPointBrightnessText.Text=$"{selectedLightPoint.Brightness:0} %";
        ApplySoftwareBackground(); SaveBackgroundDesign();
    }

    private void SaveBackgroundDesign()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(backgroundSettingsPath)!);
        var settings=new { Color=softwareBackgroundColor.ToString(), LightPoints=lightPoints.Select(p=>new { p.X,p.Y,p.Width,p.Height,p.Brightness }).ToList() };
        File.WriteAllText(backgroundSettingsPath,JsonSerializer.Serialize(settings,new JsonSerializerOptions { WriteIndented=true }));
    }

    private void ShowBackgroundDesign_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Visible;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ClickLabTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        ApplyButton.Visibility = Visibility.Visible;
        SelectionTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        EditorTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(Color.FromRgb(113, 54, 168));
        MusicTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        BackgroundRedSlider.Value = softwareBackgroundColor.R;
        BackgroundGreenSlider.Value = softwareBackgroundColor.G;
        BackgroundBlueSlider.Value = softwareBackgroundColor.B;
        UpdateBackgroundRgbTextBoxes();
        BackgroundColorPreview.Background = new SolidColorBrush(softwareBackgroundColor);
        RefreshLightPointControls();
    }

    private void OpenNOVADashboard_Click(object sender, RoutedEventArgs e)
    {
        SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        DashboardViewHost.Visibility = Visibility.Visible;
        ApplyButton.Visibility = Visibility.Collapsed;

        SelectionTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        EditorTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        ClickLabTabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
        DreamixAITabButton.Background = new SolidColorBrush(Color.FromRgb(40, 24, 63));
    }
}
