using NOVACursors.Services;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NOVACursors;

public partial class MainWindow
{
    public sealed class CursorAnimationStep
    {
        public CursorAnimationStep() { }
        public string CursorId { get; set; } = "windows-default";
        public double Seconds { get; set; } = 3;
        public string DisplayText { get; set; } = "Windows-Standard – 3 Sekunden";
    }

    private readonly ObservableCollection<CursorAnimationStep> animationSteps = new();
    private readonly string animationSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS", "cursor-animation.json");
    private readonly List<string> rainbowCursorFrames = new();
    private DispatcherTimer? cursorAnimationTimer;
    private string? cursorAnimationMode;
    private int animationStepIndex;
    private int rainbowFrameIndex;
    private int rainbowCursorSizeLevel = 3;
    private bool animationOperationBusy;

    private bool IsCursorAnimationRunning => !string.IsNullOrEmpty(cursorAnimationMode);

    private void InitializeCursorAnimationFeature()
    {
        AnimationStepList.ItemsSource = animationSteps;
        RefreshAnimationCursorChoices();

        try
        {
            if (File.Exists(animationSettingsPath))
            {
                var saved = JsonSerializer.Deserialize<List<CursorAnimationStep>>(
                    File.ReadAllText(animationSettingsPath));
                if (saved != null)
                {
                    foreach (var step in saved)
                    {
                        if (step == null || step.Seconds <= 0 ||
                            (step.CursorId != defaultPreset.Id && !items.Any(x => x.Id == step.CursorId)))
                            continue;
                        UpdateAnimationStepText(step);
                        animationSteps.Add(step);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("NOVA Cursor-Animation konnte nicht geladen werden: " + ex.Message);
        }
    }

    private void RefreshAnimationCursorChoices()
    {
        if (AnimationCursorBox == null) return;
        var choices = new[] { defaultPreset }.Concat(items).ToList();
        string? selectedId = (AnimationCursorBox.SelectedItem as CursorDesign)?.Id;
        AnimationCursorBox.ItemsSource = choices;
        AnimationCursorBox.SelectedItem = choices.FirstOrDefault(x => x.Id == selectedId)
            ?? choices.FirstOrDefault();
    }

    private void SaveCursorAnimationSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(animationSettingsPath)!);
            File.WriteAllText(animationSettingsPath, JsonSerializer.Serialize(
                animationSteps.Select(x => new CursorAnimationStep
                {
                    CursorId = x.CursorId,
                    Seconds = x.Seconds,
                    DisplayText = x.DisplayText
                }).ToList(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            CursorAnimationStatus.Text = "Animation konnte nicht gespeichert werden: " + ex.Message;
        }
    }

    private CursorDesign? FindAnimationCursor(string id) =>
        id == defaultPreset.Id ? defaultPreset : items.FirstOrDefault(x => x.Id == id);

    private void UpdateAnimationStepText(CursorAnimationStep step)
    {
        string name = FindAnimationCursor(step.CursorId)?.Name ?? "Unbekannter Cursor";
        step.DisplayText = $"{name}  ·  {step.Seconds:0.##} Sekunden";
    }

    private void AddAnimationStep_Click(object sender, RoutedEventArgs e)
    {
        if (AnimationCursorBox.SelectedItem is not CursorDesign design)
        {
            CursorAnimationStatus.Text = "Bitte wähle zuerst einen Cursor aus.";
            return;
        }
        if (!double.TryParse(AnimationDurationBox.Text, NumberStyles.Float,
                CultureInfo.CurrentCulture, out double seconds) &&
            !double.TryParse(AnimationDurationBox.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out seconds))
        {
            CursorAnimationStatus.Text = "Bitte gib eine gültige Zeit in Sekunden ein.";
            return;
        }
        if (seconds < 0.1 || seconds > 3600)
        {
            CursorAnimationStatus.Text = "Die Zeit muss zwischen 0,1 und 3600 Sekunden liegen.";
            return;
        }

        var step = new CursorAnimationStep { CursorId = design.Id, Seconds = seconds };
        UpdateAnimationStepText(step);
        animationSteps.Add(step);
        AnimationStepList.SelectedItem = step;
        SaveCursorAnimationSettings();
        CursorAnimationStatus.Text = $"„{design.Name}“ wurde zur Abfolge hinzugefügt.";
    }

    private void RemoveAnimationStep_Click(object sender, RoutedEventArgs e)
    {
        if (AnimationStepList.SelectedItem is not CursorAnimationStep step) return;
        animationSteps.Remove(step);
        SaveCursorAnimationSettings();
    }

    private void MoveAnimationStepUp_Click(object sender, RoutedEventArgs e) => MoveAnimationStep(-1);
    private void MoveAnimationStepDown_Click(object sender, RoutedEventArgs e) => MoveAnimationStep(1);

    private void MoveAnimationStep(int direction)
    {
        if (AnimationStepList.SelectedItem is not CursorAnimationStep step) return;
        int index = animationSteps.IndexOf(step);
        int target = index + direction;
        if (target < 0 || target >= animationSteps.Count) return;
        animationSteps.Move(index, target);
        AnimationStepList.SelectedItem = step;
        SaveCursorAnimationSettings();
    }

    private void StartCursorSequence_Click(object sender, RoutedEventArgs e)
    {
        if (animationSteps.Count == 0)
        {
            CursorAnimationStatus.Text = "Füge zuerst mindestens einen Cursor zur Abfolge hinzu.";
            return;
        }
        _ = StartCursorSequenceAsync();
    }

    private async Task StartCursorSequenceAsync()
    {
        StopCursorAnimationTimers();
        cursorAnimationMode = "sequence";
        animationStepIndex = 0;
        SaveCursorAnimationSettings();
        try
        {
            await ApplyCurrentSequenceStepAsync();
            if (cursorAnimationMode != "sequence") return;
            cursorAnimationTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(Math.Clamp(animationSteps[animationStepIndex].Seconds, 0.1, 3600))
            };
            cursorAnimationTimer.Tick += CursorAnimationTimer_Tick;
            cursorAnimationTimer.Start();
            CursorAnimationStatus.Text = "Cursor-Abfolge läuft und wird fortlaufend wiederholt.";
            RainbowStatusText.Text = "Die Cursor-Abfolge ist aktiv.";
        }
        catch (Exception ex)
        {
            StopCursorAnimationTimers();
            CursorAnimationStatus.Text = "Animation konnte nicht gestartet werden: " + ex.Message;
        }
    }

    private async Task ApplyCurrentSequenceStepAsync()
    {
        if (animationSteps.Count == 0) return;
        var step = animationSteps[animationStepIndex];
        var design = FindAnimationCursor(step.CursorId);
        if (design == null) return;
        await ApplyAnimationCursorAsync(design);
        if (cursorAnimationTimer != null)
            cursorAnimationTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(step.Seconds, 0.1, 3600));
    }

    private async void CursorAnimationTimer_Tick(object? sender, EventArgs e)
    {
        if (animationOperationBusy || cursorAnimationMode == null) return;
        animationOperationBusy = true;
        try
        {
            if (cursorAnimationMode == "sequence")
            {
                if (animationSteps.Count == 0)
                {
                    await StopCursorAnimationAsync(true);
                    return;
                }
                animationStepIndex = (animationStepIndex + 1) % animationSteps.Count;
                await ApplyCurrentSequenceStepAsync();
            }
            else if (cursorAnimationMode == "rainbow" && rainbowCursorFrames.Count > 0)
            {
                string frame = rainbowCursorFrames[rainbowFrameIndex % rainbowCursorFrames.Count];
                rainbowFrameIndex = (rainbowFrameIndex + 1) % rainbowCursorFrames.Count;
                int sizeLevel = rainbowCursorSizeLevel;
                await Task.Run(() => WindowsCursorService.ApplyArrowOnly(frame, root, sizeLevel));
            }
        }
        catch (Exception ex)
        {
            StopCursorAnimationTimers();
            CursorAnimationStatus.Text = "Die Cursor-Animation wurde wegen eines Fehlers gestoppt: " + ex.Message;
            RainbowStatusText.Text = CursorAnimationStatus.Text;
        }
        finally
        {
            animationOperationBusy = false;
        }
    }

    private async Task ApplyAnimationCursorAsync(CursorDesign design)
    {
        if (design.IsWindowsDefault)
        {
            await Task.Run(() =>
            {
                WindowsCursorService.Restore(root);
                WindowsCursorService.SetWindowsPointerSize(3);
            });
            return;
        }

        string folder = Path.Combine(root, "Cursors", "Animation");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, "step-" + SafeFilePart(design.Id) + ".cur");
        int size = Math.Clamp(design.SizeLevel, 1, 15);
        await RunStaAsync(() => CursorFileService.Create(
            design.ImagePath, target, size, design.HotspotX, design.HotspotY));
        await Task.Run(() => WindowsCursorService.Apply(target, root, size));
    }

    private static string SafeFilePart(string value)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            value = value.Replace(c, '_');
        return value;
    }

    private async void StartRainbowAnimation_Click(object sender, RoutedEventArgs e)
    {
        StopCursorAnimationTimers();
        try
        {
            RainbowStatusText.Text = "Regenbogen-Cursor wird vorbereitet …";
            rainbowCursorSizeLevel = CurrentSizeLevel;
            await EnsureRainbowFramesAsync(rainbowCursorSizeLevel);
            if (rainbowCursorFrames.Count == 0)
                throw new InvalidOperationException("Es konnten keine Regenbogen-Cursor erstellt werden.");

            cursorAnimationMode = "rainbow";
            rainbowFrameIndex = 0;
            int rainbowSize = rainbowCursorSizeLevel;
            await Task.Run(() => WindowsCursorService.ApplyArrowOnly(
                rainbowCursorFrames[0], root, rainbowSize));

            int interval = 500;
            if (RainbowSpeedBox.SelectedItem is ComboBoxItem item &&
                int.TryParse(item.Tag?.ToString(), out int parsed))
                interval = Math.Clamp(parsed, 100, 2000);

            cursorAnimationTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(interval)
            };
            cursorAnimationTimer.Tick += CursorAnimationTimer_Tick;
            cursorAnimationTimer.Start();
            RainbowStatusText.Text = "Regenbogen läuft: Die Farben wechseln langsam und gleichmäßig.";
            CursorAnimationStatus.Text = "Regenbogenanimation ist aktiv.";
        }
        catch (Exception ex)
        {
            StopCursorAnimationTimers();
            RainbowStatusText.Text = "Regenbogen konnte nicht gestartet werden: " + ex.Message;
        }
    }

    private async Task EnsureRainbowFramesAsync(int sizeLevel)
    {
        sizeLevel = Math.Clamp(sizeLevel, 1, 15);
        string folder = Path.Combine(root, "Cursors", "Rainbow", "Size-" + sizeLevel);
        Directory.CreateDirectory(folder);
        rainbowCursorFrames.Clear();
        for (int i = 0; i < 60; i++)
        {
            string framePath = Path.Combine(folder, $"rainbow-{i:000}.cur");
            rainbowCursorFrames.Add(framePath);
        }
        if (rainbowCursorFrames.All(File.Exists)) return;

        await RunStaAsync(() =>
        {
            for (int i = 0; i < 60; i++)
            {
                string pngPath = Path.Combine(folder, $"rainbow-{i:000}.png");
                string curPath = rainbowCursorFrames[i];
                CreateRainbowPng(pngPath, i * 6);
                CursorFileService.Create(pngPath, curPath, sizeLevel, 0.08, 0.08);
            }
        });
    }

    private static void CreateRainbowPng(string path, double hue)
    {
        var geometry = Geometry.Parse("M 2,1 L 2,29 L 9,22 L 14,31 L 19,28 L 14,19 L 25,19 Z");
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawGeometry(new SolidColorBrush(HueToColor(hue)),
                new System.Windows.Media.Pen(System.Windows.Media.Brushes.Black, 1.1), geometry);
        }
        var bitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static System.Windows.Media.Color HueToColor(double hue)
    {
        hue = (hue % 360 + 360) % 360;
        double chroma = 1;
        double x = 1 - Math.Abs((hue / 60d) % 2 - 1);
        (double r, double g, double b) rgb = hue switch
        {
            < 60 => (chroma, x, 0d),
            < 120 => (x, chroma, 0d),
            < 180 => (0d, chroma, x),
            < 240 => (0d, x, chroma),
            < 300 => (x, 0d, chroma),
            _ => (chroma, 0d, x)
        };
        double r = rgb.r;
        double g = rgb.g;
        double b = rgb.b;
        return System.Windows.Media.Color.FromRgb(
            (byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    private void StopCursorAnimation_Click(object sender, RoutedEventArgs e)
    {
        _ = StopCursorAnimationAsync(true);
    }

    private void StopCursorAnimationTimers()
    {
        cursorAnimationTimer?.Stop();
        cursorAnimationTimer = null;
        cursorAnimationMode = null;
    }

    private async Task StopCursorAnimationAsync(bool restoreSelected)
    {
        StopCursorAnimationTimers();
        if (restoreSelected)
        {
            if (selected != null)
                await ApplySelectedCursorAsync(false);
            else
                await Task.Run(() => WindowsCursorService.Restore(root));
        }
        CursorAnimationStatus.Text = "Cursor-Animation gestoppt.";
        RainbowStatusText.Text = "Regenbogen ist ausgeschaltet.";
    }

    private void ShowCursorAnimation_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Visible;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ClickLabTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        ApplyButton.Visibility = Visibility.Collapsed;
        RefreshAnimationCursorChoices();

        SelectionTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        EditorTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(113, 54, 168));
    }
}
