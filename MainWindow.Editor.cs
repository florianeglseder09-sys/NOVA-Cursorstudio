
using Microsoft.Win32;
using NOVACursors.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WpfMessageBox = System.Windows.MessageBox;
using WpfColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfImage = System.Windows.Controls.Image;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfRectangle = System.Windows.Shapes.Rectangle;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfPath = System.IO.Path;

namespace NOVACursors;

public partial class MainWindow
{
    private enum EditorTool
    {
        Pen,
        Eraser,
        Fill,
        Line,
        Select,
        Eyedropper
    }

    private sealed class EditorLayer
    {
        public string Name { get; set; } = "Ebene";
        public Canvas Surface { get; set; } = null!;
    }

    private sealed class EditorSnapshot
    {
        public List<BitmapSource> LayerImages { get; set; } = new();
        public List<string> LayerNames { get; set; } = new();
        public int ActiveLayerIndex { get; set; }
    }

    private EditorTool currentTool = EditorTool.Pen;
    private WpfColor currentColor = WpfColor.FromRgb(255, 255, 255);
    private Polyline? currentStroke;
    private System.Windows.Shapes.Line? linePreview;
    private System.Windows.Shapes.Ellipse? linePointMarker;
    private bool isDrawing;
    private WriteableBitmap? eraserBitmap;

    private readonly List<EditorLayer> editorLayers = new();
    private int activeLayerIndex;
    private bool layersInitialized;
    private string? editorTargetDesignId;
    private bool editorIsNewDesign = true;
    private bool loadingEditorCursorBox;
    private double editorZoom = 1.0;
    private bool pixelMode;
    private readonly List<System.Windows.Point> pixelLinePoints = new();
    private readonly HashSet<(int X, int Y)> pixelStrokeVisited = new();

    private enum SelectionDragMode { None, Create, Move, Resize }
    private enum SelectionHandle { None, NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }

    private bool selectAllVisibleLayers = false;
    private SelectionDragMode selectionDragMode;
    private SelectionHandle activeSelectionHandle;
    private System.Windows.Point selectionStartPoint;
    private System.Windows.Rect selectionStartBounds;
    private System.Windows.Rect selectionBounds;
    private WpfImage? selectedImage;
    private System.Windows.Shapes.Rectangle? selectionOutline;
    private readonly List<System.Windows.Shapes.Rectangle> selectionHandles = new();

    private readonly Stack<EditorSnapshot> undoStack = new();
    private readonly Stack<EditorSnapshot> redoStack = new();

    private Canvas ActiveLayer =>
        editorLayers.Count == 0 ? DrawingCanvas : editorLayers[activeLayerIndex].Surface;

    private const int MaximumCanvasSize = 256;
    private const int MinimumCanvasSize = 32;

    // --------------------------------------------------
    // ZEICHENMODUS UND PIXELWERKZEUGE
    // --------------------------------------------------

    private void DrawingMode_Checked(object sender, RoutedEventArgs e)
    {
        pixelMode = sender is System.Windows.Controls.RadioButton radio && radio.Tag?.ToString() == "Pixel";

        if (PenSizeSlider != null)
            PenSizeSlider.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (PenSizeText != null)
            PenSizeText.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (PenSizeLabel != null)
            PenSizeLabel.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (EraserSizeSlider != null)
            EraserSizeSlider.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (EraserSizeText != null)
            EraserSizeText.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (EraserSizeLabel != null)
            EraserSizeLabel.Visibility = pixelMode ? Visibility.Collapsed : Visibility.Visible;
        if (PixelBrushPanel != null)
            PixelBrushPanel.Visibility = pixelMode ? Visibility.Visible : Visibility.Collapsed;
        if (PenToolButton != null)
            PenToolButton.Content = pixelMode ? "▦  Pixel setzen" : "✎  Stift";
        if (PixelGridOverlay != null)
        {
            PixelGridOverlay.Visibility = pixelMode ? Visibility.Visible : Visibility.Collapsed;
            UpdatePixelGrid();
        }

        if (SelectToolButton != null)
            SelectToolButton.IsEnabled = !pixelMode;
        if (SelectionModeDropdownButton != null)
            SelectionModeDropdownButton.IsEnabled = !pixelMode;

        if (pixelMode && currentTool == EditorTool.Select)
        {
            ClearSelectionState();
            currentTool = EditorTool.Pen;
        }

        FinishDrawing();
        FinishLineIfNeeded();
    }

    private int GetPixelBrushSize()
    {
        if (PixelBrushSizeBox == null ||
            !int.TryParse(PixelBrushSizeBox.Text, out int size))
            return 1;

        size = Math.Clamp(size, 1, 16);
        if (PixelBrushSizeBox.Text != size.ToString())
            PixelBrushSizeBox.Text = size.ToString();
        return size;
    }

    private void UpdatePixelGrid()
    {
        if (PixelGridOverlay == null || DrawingCanvas == null)
            return;

        PixelGridOverlay.Width = DrawingCanvas.Width;
        PixelGridOverlay.Height = DrawingCanvas.Height;
        PixelGridOverlay.Children.Clear();

        int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
        int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
        var gridBrush = new SolidColorBrush(WpfColor.FromArgb(210, 88, 52, 119));
        gridBrush.Freeze();

        for (int x = 0; x <= width; x++)
        {
            PixelGridOverlay.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = x, Y1 = 0, X2 = x, Y2 = height,
                Stroke = gridBrush, StrokeThickness = 0.025,
                IsHitTestVisible = false
            });
        }

        for (int y = 0; y <= height; y++)
        {
            PixelGridOverlay.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = 0, Y1 = y, X2 = width, Y2 = y,
                Stroke = gridBrush, StrokeThickness = 0.025,
                IsHitTestVisible = false
            });
        }
    }

    private (int X, int Y) GetPixelCell(System.Windows.Point position)
    {
        int x = Math.Clamp((int)Math.Floor(position.X), 0,
            Math.Max(0, (int)Math.Round(DrawingCanvas.Width) - 1));
        int y = Math.Clamp((int)Math.Floor(position.Y), 0,
            Math.Max(0, (int)Math.Round(DrawingCanvas.Height) - 1));
        return (x, y);
    }

    private void PaintPixelBlock(int centerX, int centerY)
    {
        int size = GetPixelBrushSize();
        int offset = (size - 1) / 2;
        int startX = centerX - offset;
        int startY = centerY - offset;
        int maxX = (int)Math.Round(DrawingCanvas.Width) - 1;
        int maxY = (int)Math.Round(DrawingCanvas.Height) - 1;

        for (int y = startY; y < startY + size; y++)
        {
            for (int x = startX; x < startX + size; x++)
            {
                if (x < 0 || y < 0 || x > maxX || y > maxY ||
                    !pixelStrokeVisited.Add((x, y)))
                    continue;

                var pixel = new System.Windows.Shapes.Rectangle
                {
                    Width = 1,
                    Height = 1,
                    Fill = new SolidColorBrush(GetEditorStrokeColor()),
                    IsHitTestVisible = false,
                    SnapsToDevicePixels = true
                };
                System.Windows.Controls.Canvas.SetLeft(pixel, x);
                System.Windows.Controls.Canvas.SetTop(pixel, y);
                ActiveLayer.Children.Add(pixel);
            }
        }
    }

    private void ErasePixelBlock(int centerX, int centerY)
    {
        PrepareEraserBitmap();
        if (eraserBitmap == null)
            return;

        int size = GetPixelBrushSize();
        int offset = (size - 1) / 2;
        int startX = centerX - offset;
        int startY = centerY - offset;
        byte[] clearPixel = new byte[4];

        for (int y = startY; y < startY + size; y++)
        {
            for (int x = startX; x < startX + size; x++)
            {
                if (x < 0 || y < 0 || x >= eraserBitmap.PixelWidth || y >= eraserBitmap.PixelHeight)
                    continue;
                eraserBitmap.WritePixels(new Int32Rect(x, y, 1, 1), clearPixel, 4, 0);
            }
        }
    }

    private void ApplyPixelToolAt(System.Windows.Point position)
    {
        var cell = GetPixelCell(position);
        if (currentTool == EditorTool.Eraser)
            ErasePixelBlock(cell.X, cell.Y);
        else
            PaintPixelBlock(cell.X, cell.Y);
    }

    private void DrawPixelLine(System.Windows.Point from, System.Windows.Point to)
    {
        var start = GetPixelCell(from);
        var end = GetPixelCell(to);
        int x = start.X;
        int y = start.Y;
        int dx = Math.Abs(end.X - start.X);
        int sx = start.X < end.X ? 1 : -1;
        int dy = -Math.Abs(end.Y - start.Y);
        int sy = start.Y < end.Y ? 1 : -1;
        int error = dx + dy;

        while (true)
        {
            if (currentTool == EditorTool.Eraser)
                ErasePixelBlock(x, y);
            else
                PaintPixelBlock(x, y);

            if (x == end.X && y == end.Y)
                break;

            int twiceError = 2 * error;
            if (twiceError >= dy)
            {
                error += dy;
                x += sx;
            }
            if (twiceError <= dx)
            {
                error += dx;
                y += sy;
            }
        }
    }

    // --------------------------------------------------
    // NAVIGATION
    // --------------------------------------------------

    private void ShowSelection_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
FinishLineIfNeeded();
        SelectionView.Visibility = Visibility.Visible;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ClickLabTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        ApplyButton.Visibility = Visibility.Visible;

        SelectionTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(113, 54, 168));

        EditorTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
    }

    private void ShowEditor_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ClickLabTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        ApplyButton.Visibility = Visibility.Visible;
        RefreshEditorCursorBox();

        SelectionTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));

        EditorTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(113, 54, 168));
        BackgroundDesignTabButton.Background =
            new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(WpfColor.FromRgb(40, 24, 63));
    }

    // --------------------------------------------------
    // MEHRERE CURSORS IM EDITOR VERWALTEN
    // --------------------------------------------------

    private void RefreshEditorCursorBox(string? selectId = null)
    {
        if (EditorCursorBox == null) return;
        loadingEditorCursorBox = true;
        EditorCursorBox.ItemsSource = null;
        EditorCursorBox.ItemsSource = items.ToList();
        if (!string.IsNullOrWhiteSpace(selectId))
            EditorCursorBox.SelectedItem = items.FirstOrDefault(x => x.Id == selectId);
        else if (!string.IsNullOrWhiteSpace(editorTargetDesignId))
            EditorCursorBox.SelectedItem = items.FirstOrDefault(x => x.Id == editorTargetDesignId);
        loadingEditorCursorBox = false;
    }

    private void NewEditorCursor_Click(object sender, RoutedEventArgs e)
    {
        EnsureLayers();
        ClearSelectionState();
        FinishLineIfNeeded();
        editorTargetDesignId = null;
        editorIsNewDesign = true;
        NewDesignNameBox.Text = "Neuer Cursor";
        CursorReferenceSizeBox.Text = "32";
        foreach (EditorLayer layer in editorLayers) layer.Surface.Children.Clear();
        activeLayerIndex = 0;
        UpdateLayerDisplay();
        undoStack.Clear();
        redoStack.Clear();
        if (EditorCursorBox != null) EditorCursorBox.SelectedItem = null;
        PreviewHelpForEditor("Neuer Cursor: Zeichne dein Design und speichere es anschließend.");
    }

    private void EditEditorCursor_Click(object sender, RoutedEventArgs e)
    {
        if (EditorCursorBox?.SelectedItem is CursorDesign design)
            EditCursorInEditor(design);
        else
            WpfMessageBox.Show("Wähle zuerst einen Cursor in der Dropdownliste aus.", "NOVA CURSORS");
    }

    private void EditorCursorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingEditorCursorBox || EditorCursorBox?.SelectedItem is not CursorDesign design)
            return;
        EditCursorInEditor(design);
    }

    private void EditCursorInEditor(CursorDesign design)
    {
        if (design.IsWindowsDefault || !File.Exists(design.ImagePath))
        {
            WpfMessageBox.Show("Dieser Cursor kann nicht im Editor geöffnet werden.", "NOVA CURSORS");
            return;
        }

        SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        editorTargetDesignId = design.Id;
        editorIsNewDesign = false;
        NewDesignNameBox.Text = design.Name;
        CursorReferenceSizeBox.Text = CursorFileService.GetPixelSize(design.SizeLevel).ToString();
        EnsureLayers();
        ClearSelectionState();
        FinishLineIfNeeded();

        foreach (EditorLayer layer in editorLayers) layer.Surface.Children.Clear();
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(WpfPath.GetFullPath(design.ImagePath));
        bitmap.EndInit();
        bitmap.Freeze();
        var image = new WpfImage
        {
            Source = bitmap,
            Width = DrawingCanvas.Width,
            Height = DrawingCanvas.Height,
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false
        };
        editorLayers[0].Surface.Children.Add(image);
        activeLayerIndex = 0;
        UpdateLayerDisplay();
        undoStack.Clear();
        redoStack.Clear();
        RefreshEditorCursorBox(design.Id);
        PreviewHelpForEditor($"„{design.Name}“ wird bearbeitet. Deine Änderungen ersetzen beim Speichern nur diesen Cursor.");
    }

    // --------------------------------------------------
    // WERKZEUGE
    // --------------------------------------------------

    private void SelectTool_Click(object sender, RoutedEventArgs e)
    {
        if (pixelMode)
            return;

        FinishDrawing();
        FinishLineIfNeeded();
        currentTool = EditorTool.Select;
        currentStroke = null;
        mirrorStroke = null;
        eraserBitmap = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        PreviewHelpForEditor(selectAllVisibleLayers
            ? "Auswahl: Alle sichtbaren Ebenen werden gemeinsam ausgewählt."
            : "Auswahl: Nur die aktive Ebene wird ausgewählt.");
    }

    private void SelectionModeDropdown_Click(object sender, RoutedEventArgs e)
    {
        if (pixelMode)
            return;

        var menu = new System.Windows.Controls.ContextMenu();

        var allLayersItem = new System.Windows.Controls.MenuItem
        {
            Header = "Alle Ebenen",
            IsCheckable = true,
            IsChecked = selectAllVisibleLayers
        };
        allLayersItem.Click += (_, _) =>
        {
            selectAllVisibleLayers = true;
            PreviewHelpForEditor("Auswahlmodus: Alle sichtbaren Ebenen.");
        };

        var activeLayerItem = new System.Windows.Controls.MenuItem
        {
            Header = "Nur aktive Ebene",
            IsCheckable = true,
            IsChecked = !selectAllVisibleLayers
        };
        activeLayerItem.Click += (_, _) =>
        {
            selectAllVisibleLayers = false;
            PreviewHelpForEditor("Auswahlmodus: Nur aktive Ebene.");
        };

        menu.Items.Add(allLayersItem);
        menu.Items.Add(activeLayerItem);
        menu.PlacementTarget = SelectionModeDropdownButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void PenTool_Click(object sender, RoutedEventArgs e)
    {
        ClearSelectionState();
        FinishLineIfNeeded();
        currentTool = EditorTool.Pen;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        isDrawing = false;
        eraserBitmap = null;
        if (PenToolButton != null) PenToolButton.Content = pixelMode ? "▦  Pixel setzen" : "✎  Stift";
    }

    private void EraserTool_Click(object sender, RoutedEventArgs e)
    {
        ClearSelectionState();
        FinishLineIfNeeded();
        currentTool = EditorTool.Eraser;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        isDrawing = false;
        eraserBitmap = null;
    }

    private void FillTool_Click(object sender, RoutedEventArgs e)
    {
        ClearSelectionState();
        FinishLineIfNeeded();
        currentTool = EditorTool.Fill;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        isDrawing = false;
        eraserBitmap = null;
    }

    private void LineTool_Click(object sender, RoutedEventArgs e)
    {
        ClearSelectionState();
        FinishLineIfNeeded();
        currentTool = EditorTool.Line;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        isDrawing = false;
        eraserBitmap = null;
        PreviewHelpForEditor("Linienmodus: Setze mehrere Punkte. Enter oder Escape beendet die Linie.");
    }

    private void DrawingCanvas_Loaded(object sender, RoutedEventArgs e)
    {
        InitializeLayers();
        DrawingZoomHost.Width = DrawingCanvas.Width;
        DrawingZoomHost.Height = DrawingCanvas.Height;
        SelectionOverlay.Width = DrawingCanvas.Width;
        SelectionOverlay.Height = DrawingCanvas.Height;
        UpdatePixelGrid();
    }

    private void InitializeLayers()
    {
        if (layersInitialized || DrawingCanvas == null)
            return;

        layersInitialized = true;
        editorLayers.Clear();
        DrawingCanvas.Children.Clear();
        AddLayerSurface("Ebene 1");
        activeLayerIndex = 0;
        UpdateLayerDisplay();
    }

    private void AddLayerSurface(string name)
    {
        var surface = new Canvas
        {
            Width = DrawingCanvas.Width,
            Height = DrawingCanvas.Height,
            Background = WpfBrushes.Transparent,
            IsHitTestVisible = false,
            ClipToBounds = true
        };

        editorLayers.Add(new EditorLayer { Name = name, Surface = surface });
        DrawingCanvas.Children.Add(surface);
        UpdateLayerZOrder();
    }

    private void AddLayer_Click(object sender, RoutedEventArgs e)
    {
        EnsureLayers();
        FinishLineIfNeeded();
        SaveUndoSnapshot();
        string name = $"Ebene {editorLayers.Count + 1}";
        AddLayerSurface(name);
        activeLayerIndex = editorLayers.Count - 1;
        UpdateLayerDisplay();
    }

    private void EnsureLayers()
    {
        if (!layersInitialized)
            InitializeLayers();
    }

    private void SelectLayer(int index)
    {
        if (index < 0 || index >= editorLayers.Count)
            return;

        FinishLineIfNeeded();
        activeLayerIndex = index;
        eraserBitmap = null;
        UpdateLayerDisplay();
    }

    private void LayerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton button && button.Tag is int index)
            SelectLayer(index);
    }

    private void LayersDropdownButton_Click(object sender, RoutedEventArgs e)
    {
        EnsureLayers();

        var menu = new System.Windows.Controls.ContextMenu();
        for (int i = 0; i < editorLayers.Count; i++)
        {
            int index = i;
            var item = new System.Windows.Controls.MenuItem
            {
                Header = $"{i + 1}. {editorLayers[i].Name}",
                IsCheckable = true,
                IsChecked = i == activeLayerIndex
            };
            item.Click += (_, _) => SelectLayer(index);
            menu.Items.Add(item);
        }

        menu.PlacementTarget = LayersDropdownButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void UpdateLayerDisplay()
    {
        if (LayerStrip == null || editorLayers.Count == 0)
            return;

        LayerStrip.Children.Clear();
        // Keep the active layer centered where possible. At either edge,
        // show the first or last five layers instead of leaving empty slots.
        int first = Math.Clamp(activeLayerIndex - 2, 0, Math.Max(0, editorLayers.Count - 5));
        int last = Math.Min(editorLayers.Count - 1, first + 4);

        for (int i = first; i <= last; i++)
        {
            int index = i;
            bool active = i == activeLayerIndex;
            var button = new WpfButton
            {
                Content = $"{i + 1}. {editorLayers[i].Name}",
                Tag = index,
                MinWidth = active ? 112 : 76,
                Height = 34,
                Margin = new Thickness(3, 0, 3, 0),
                Padding = new Thickness(7, 4, 7, 4),
                FontSize = active ? 11 : 9,
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                Background = new SolidColorBrush(active
                    ? WpfColor.FromRgb(113, 54, 168)
                    : WpfColor.FromRgb(40, 24, 63)),
                BorderBrush = new SolidColorBrush(active
                    ? WpfColor.FromRgb(216, 180, 254)
                    : WpfColor.FromRgb(117, 69, 165)),
                BorderThickness = new Thickness(active ? 2 : 1)
            };
            button.Click += LayerButton_Click;
            LayerStrip.Children.Add(button);
        }

        ActiveLayerText.Text = $"Aktiv: {activeLayerIndex + 1}. {editorLayers[activeLayerIndex].Name}";
        UpdateLayerZOrder();
    }

    private void UpdateLayerZOrder()
    {
        for (int i = 0; i < editorLayers.Count; i++)
        {
            // Layer 1 is the topmost layer. When a lower layer is active,
            // hide all layers above it while keeping this layer and those
            // below it visible as a backdrop.
            editorLayers[i].Surface.Visibility = i >= activeLayerIndex
                ? Visibility.Visible
                : Visibility.Collapsed;

            System.Windows.Controls.Panel.SetZIndex(
                editorLayers[i].Surface,
                editorLayers.Count - i);
        }
    }

    private void PreviewHelpForEditor(string message)
    {
        if (PreviewHelp != null)
            PreviewHelp.Text = message;
    }

    private void RemoveLinePreview()
    {
        if (linePreview != null)
            DrawingCanvas.Children.Remove(linePreview);
        if (linePointMarker != null)
            DrawingCanvas.Children.Remove(linePointMarker);

        linePreview = null;
        linePointMarker = null;
    }

    private int GetLineAngleStep()
    {
        // FindName avoids a generated-field dependency when this partial class
        // is compiled from a separate code-behind file.
        if (FindName("LineAngleStepCombo") is System.Windows.Controls.ComboBox combo &&
            combo.SelectedItem is System.Windows.Controls.ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int configuredStep) &&
            (configuredStep == 45 || configuredStep == 90))
            return configuredStep;

        return 45;
    }

    private System.Windows.Point SnapLinePoint(System.Windows.Point anchor, System.Windows.Point point)
    {
        if (!Keyboard.IsKeyDown(Key.LeftShift) && !Keyboard.IsKeyDown(Key.RightShift))
            return point;

        double dx = point.X - anchor.X;
        double dy = point.Y - anchor.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.001)
            return point;

        int step = GetLineAngleStep();
        double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        double snappedAngle = Math.Round(angle / step, MidpointRounding.AwayFromZero) * step;
        double radians = snappedAngle * Math.PI / 180.0;

        return new System.Windows.Point(
            Math.Clamp(anchor.X + Math.Cos(radians) * length, 0, DrawingCanvas.Width),
            Math.Clamp(anchor.Y + Math.Sin(radians) * length, 0, DrawingCanvas.Height));
    }

    private void UpdateLinePreview(System.Windows.Point cursorPosition)
    {
        if (currentTool != EditorTool.Line)
            return;

        bool hasPixelAnchor = pixelMode && pixelLinePoints.Count > 0;
        if (!hasPixelAnchor &&
            (currentStroke == null || currentStroke.Points.Count == 0))
            return;

        cursorPosition.X = Math.Clamp(cursorPosition.X, 0, DrawingCanvas.Width);
        cursorPosition.Y = Math.Clamp(cursorPosition.Y, 0, DrawingCanvas.Height);
        System.Windows.Point anchor = hasPixelAnchor
            ? pixelLinePoints[pixelLinePoints.Count - 1]
            : currentStroke!.Points[currentStroke.Points.Count - 1];
        cursorPosition = SnapLinePoint(anchor, cursorPosition);

        if (linePreview == null)
        {
            linePreview = new System.Windows.Shapes.Line
            {
                Stroke = new SolidColorBrush(GetEditorStrokeColor()),
                StrokeThickness = pixelMode ? GetPixelBrushSize() : Math.Clamp(PenSizeSlider.Value, 1, 32),
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            ApplyBrushStyle(linePreview);
            DrawingCanvas.Children.Add(linePreview);
        }

        if (linePointMarker == null)
        {
            double markerSize = Math.Max(6, (pixelMode ? GetPixelBrushSize() : Math.Clamp(PenSizeSlider.Value, 1, 32)) + 4);
            linePointMarker = new System.Windows.Shapes.Ellipse
            {
                Width = markerSize,
                Height = markerSize,
                Fill = new SolidColorBrush(GetEditorStrokeColor()),
                Stroke = WpfBrushes.White,
                StrokeThickness = 1,
                IsHitTestVisible = false
            };
            DrawingCanvas.Children.Add(linePointMarker);
        }

        linePreview.X1 = anchor.X;
        linePreview.Y1 = anchor.Y;
        linePreview.X2 = cursorPosition.X;
        linePreview.Y2 = cursorPosition.Y;
        System.Windows.Controls.Canvas.SetLeft(linePointMarker, anchor.X - linePointMarker.Width / 2);
        System.Windows.Controls.Canvas.SetTop(linePointMarker, anchor.Y - linePointMarker.Height / 2);
    }

    private void FinishLineIfNeeded()
    {
        if (currentTool == EditorTool.Line &&
            (currentStroke != null || pixelLinePoints.Count > 0))
        {
            RemoveLinePreview();
            currentStroke = null;
            pixelLinePoints.Clear();
            pixelStrokeVisited.Clear();
            isDrawing = false;
            eraserBitmap = null;
            if (DrawingCanvas.IsMouseCaptured)
                DrawingCanvas.ReleaseMouseCapture();
        }
        else
        {
            RemoveLinePreview();
        }
    }

    private bool HandleEditorKey(Key key)
    {
        if (currentTool != EditorTool.Line || currentStroke == null)
            return false;

        if (key == Key.Enter || key == Key.Escape)
        {
            FinishLineIfNeeded();
            PreviewHelpForEditor("Linie abgeschlossen.");
            return true;
        }

        return false;
    }

    // --------------------------------------------------
    // UNDO / REDO
    // --------------------------------------------------

    private EditorSnapshot CreateCanvasSnapshot()
    {
        EnsureLayers();

        var snapshot = new EditorSnapshot
        {
            ActiveLayerIndex = activeLayerIndex
        };

        foreach (EditorLayer layer in editorLayers)
        {
            int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), MinimumCanvasSize, MaximumCanvasSize);
            int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), MinimumCanvasSize, MaximumCanvasSize);

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(layer.Surface);
            bitmap.Freeze();

            snapshot.LayerImages.Add(bitmap);
            snapshot.LayerNames.Add(layer.Name);
        }

        return snapshot;
    }

    private void SaveUndoSnapshot()
    {
        if (DrawingCanvas == null)
            return;

        undoStack.Push(CreateCanvasSnapshot());

        if (undoStack.Count > 40)
        {
            var keep = undoStack.Reverse().Take(40).Reverse().ToList();
            undoStack.Clear();
            foreach (var snapshot in keep)
                undoStack.Push(snapshot);
        }

        redoStack.Clear();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (undoStack.Count == 0)
            return;

        redoStack.Push(CreateCanvasSnapshot());
        RestoreCanvas(undoStack.Pop());
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (redoStack.Count == 0)
            return;

        undoStack.Push(CreateCanvasSnapshot());
        RestoreCanvas(redoStack.Pop());
    }

    private void RestoreCanvas(EditorSnapshot snapshot)
    {
        if (DrawingCanvas == null)
            return;

        ClearSelectionState();
        DrawingCanvas.Children.Clear();
        editorLayers.Clear();

        for (int i = 0; i < snapshot.LayerImages.Count; i++)
        {
            var surface = new Canvas
            {
                Width = DrawingCanvas.Width,
                Height = DrawingCanvas.Height,
                Background = WpfBrushes.Transparent,
                IsHitTestVisible = false
            };

            var image = new WpfImage
            {
                Source = snapshot.LayerImages[i],
                Width = DrawingCanvas.Width,
                Height = DrawingCanvas.Height,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };

            surface.Children.Add(image);
            editorLayers.Add(new EditorLayer
            {
                Name = i < snapshot.LayerNames.Count ? snapshot.LayerNames[i] : $"Ebene {i + 1}",
                Surface = surface
            });
            DrawingCanvas.Children.Add(surface);
        }

        if (editorLayers.Count == 0)
            AddLayerSurface("Ebene 1");

        activeLayerIndex = Math.Clamp(snapshot.ActiveLayerIndex, 0, editorLayers.Count - 1);
        layersInitialized = true;
        UpdateLayerDisplay();
        eraserBitmap = null;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        RemoveLinePreview();
        isDrawing = false;
    }

    // --------------------------------------------------
    // AUSWAHLWERKZEUG
    // --------------------------------------------------

    private void ClearSelectionState()
    {
        selectionDragMode = SelectionDragMode.None;
        activeSelectionHandle = SelectionHandle.None;
        selectedImage = null;
        selectionBounds = Rect.Empty;
        if (SelectionOverlay != null) SelectionOverlay.Children.Clear();
        selectionOutline = null;
        selectionHandles.Clear();
        if (DrawingCanvas != null && DrawingCanvas.IsMouseCaptured)
            DrawingCanvas.ReleaseMouseCapture();
    }

    private void BeginSelectionRectangle(System.Windows.Point point)
    {
        selectionStartPoint = point;
        selectionBounds = new Rect(point, point);
        selectionDragMode = SelectionDragMode.Create;
        selectedImage = null;
        DrawSelectionOverlay(false);
    }

    private void DrawSelectionOverlay(bool showHandles)
    {
        if (SelectionOverlay == null) return;
        SelectionOverlay.Width = DrawingCanvas.Width;
        SelectionOverlay.Height = DrawingCanvas.Height;
        SelectionOverlay.Children.Clear();
        selectionHandles.Clear();
        selectionOutline = null;
        if (selectionBounds.IsEmpty || selectionBounds.Width <= 0 || selectionBounds.Height <= 0) return;

        selectionOutline = new System.Windows.Shapes.Rectangle
        {
            Width = selectionBounds.Width,
            Height = selectionBounds.Height,
            Fill = WpfBrushes.Transparent,
            Stroke = new SolidColorBrush(WpfColor.FromRgb(216, 180, 254)),
            StrokeThickness = 1.2,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(selectionOutline, selectionBounds.Left);
        Canvas.SetTop(selectionOutline, selectionBounds.Top);
        SelectionOverlay.Children.Add(selectionOutline);
        if (!showHandles) return;

        double mx = selectionBounds.Left + selectionBounds.Width / 2;
        double my = selectionBounds.Top + selectionBounds.Height / 2;
        System.Windows.Point[] points =
        {
            new(selectionBounds.Left, selectionBounds.Top), new(mx, selectionBounds.Top),
            new(selectionBounds.Right, selectionBounds.Top), new(selectionBounds.Right, my),
            new(selectionBounds.Right, selectionBounds.Bottom), new(mx, selectionBounds.Bottom),
            new(selectionBounds.Left, selectionBounds.Bottom), new(selectionBounds.Left, my)
        };
        foreach (System.Windows.Point point in points)
        {
            var handle = new System.Windows.Shapes.Rectangle
            {
                Width = 7, Height = 7, Fill = WpfBrushes.White,
                Stroke = new SolidColorBrush(WpfColor.FromRgb(168, 85, 247)),
                StrokeThickness = 1, IsHitTestVisible = false
            };
            Canvas.SetLeft(handle, point.X - 3.5);
            Canvas.SetTop(handle, point.Y - 3.5);
            SelectionOverlay.Children.Add(handle);
            selectionHandles.Add(handle);
        }
    }

    private SelectionHandle GetSelectionHandle(System.Windows.Point point)
    {
        if (selectionBounds.IsEmpty) return SelectionHandle.None;
        double mx = selectionBounds.Left + selectionBounds.Width / 2;
        double my = selectionBounds.Top + selectionBounds.Height / 2;
        System.Windows.Point[] points =
        {
            new(selectionBounds.Left, selectionBounds.Top), new(mx, selectionBounds.Top),
            new(selectionBounds.Right, selectionBounds.Top), new(selectionBounds.Right, my),
            new(selectionBounds.Right, selectionBounds.Bottom), new(mx, selectionBounds.Bottom),
            new(selectionBounds.Left, selectionBounds.Bottom), new(selectionBounds.Left, my)
        };
        for (int i = 0; i < points.Length; i++)
            if (Math.Abs(point.X - points[i].X) <= 6 && Math.Abs(point.Y - points[i].Y) <= 6)
                return (SelectionHandle)(i + 1);
        return SelectionHandle.None;
    }

    private void ClearRectangleFromLayer(Canvas layer, int x, int y, int width, int height)
    {
        int cw = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
        int ch = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
        var rendered = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(layer);
        var bitmap = new WriteableBitmap(rendered);
        int left = Math.Clamp(x, 0, cw), top = Math.Clamp(y, 0, ch);
        int right = Math.Clamp(x + width, 0, cw), bottom = Math.Clamp(y + height, 0, ch);
        if (right <= left || bottom <= top) return;
        int rw = right - left, rh = bottom - top;
        bitmap.WritePixels(new Int32Rect(left, top, rw, rh),
            new byte[rw * rh * 4], rw * 4, 0);
        layer.Children.Clear();
        layer.Children.Add(new WpfImage
        {
            Source = bitmap, Width = cw, Height = ch,
            Stretch = Stretch.Fill, IsHitTestVisible = false
        });
    }

    private void ExtractSelection()
    {
        double left = Math.Clamp(selectionBounds.Left, 0, DrawingCanvas.Width);
        double top = Math.Clamp(selectionBounds.Top, 0, DrawingCanvas.Height);
        double right = Math.Clamp(selectionBounds.Right, 0, DrawingCanvas.Width);
        double bottom = Math.Clamp(selectionBounds.Bottom, 0, DrawingCanvas.Height);
        int x = (int)Math.Floor(left), y = (int)Math.Floor(top);
        int width = (int)Math.Ceiling(right) - x, height = (int)Math.Ceiling(bottom) - y;
        if (width < 1 || height < 1) { ClearSelectionState(); return; }

        SaveUndoSnapshot();
        int cw = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
        int ch = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
        var rendered = new RenderTargetBitmap(cw, ch, 96, 96, PixelFormats.Pbgra32);
        if (selectAllVisibleLayers)
        {
            RemoveLinePreview();
            rendered.Render(DrawingCanvas);
        }
        else rendered.Render(ActiveLayer);

        int cropX = Math.Clamp(x, 0, cw - 1), cropY = Math.Clamp(y, 0, ch - 1);
        int cropW = Math.Clamp(width, 1, cw - cropX), cropH = Math.Clamp(height, 1, ch - cropY);
        var crop = new CroppedBitmap(rendered, new Int32Rect(cropX, cropY, cropW, cropH));
        crop.Freeze();

        if (selectAllVisibleLayers)
        {
            foreach (EditorLayer layer in editorLayers.Where(l => l.Surface.Visibility == Visibility.Visible))
                ClearRectangleFromLayer(layer.Surface, x, y, width, height);
        }
        else ClearRectangleFromLayer(ActiveLayer, x, y, width, height);

        selectedImage = new WpfImage
        {
            Source = crop, Width = cropW, Height = cropH,
            Stretch = Stretch.Fill, IsHitTestVisible = false
        };
        Canvas.SetLeft(selectedImage, cropX);
        Canvas.SetTop(selectedImage, cropY);
        ActiveLayer.Children.Add(selectedImage);
        selectionBounds = new Rect(cropX, cropY, cropW, cropH);
        DrawSelectionOverlay(true);
    }

    private void UpdateSelectedImageBounds()
    {
        if (selectedImage == null || selectionBounds.IsEmpty) return;
        selectedImage.Width = selectionBounds.Width;
        selectedImage.Height = selectionBounds.Height;
        Canvas.SetLeft(selectedImage, selectionBounds.Left);
        Canvas.SetTop(selectedImage, selectionBounds.Top);
        DrawSelectionOverlay(true);
    }

    private void UpdateSelectionFromPointer(System.Windows.Point point)
    {
        point.X = Math.Clamp(point.X, 0, DrawingCanvas.Width);
        point.Y = Math.Clamp(point.Y, 0, DrawingCanvas.Height);
        if (selectionDragMode == SelectionDragMode.Create)
        {
            selectionBounds = new Rect(selectionStartPoint, point);
            DrawSelectionOverlay(false);
            return;
        }
        if (selectionDragMode == SelectionDragMode.Move && selectedImage != null)
        {
            double dx = point.X - selectionStartPoint.X, dy = point.Y - selectionStartPoint.Y;
            double left = Math.Clamp(selectionStartBounds.Left + dx, 0,
                Math.Max(0, DrawingCanvas.Width - selectionStartBounds.Width));
            double top = Math.Clamp(selectionStartBounds.Top + dy, 0,
                Math.Max(0, DrawingCanvas.Height - selectionStartBounds.Height));
            selectionBounds = new Rect(left, top, selectionStartBounds.Width, selectionStartBounds.Height);
            UpdateSelectedImageBounds();
            return;
        }
        if (selectionDragMode != SelectionDragMode.Resize || selectedImage == null) return;

        double l = selectionStartBounds.Left, r = selectionStartBounds.Right;
        double t = selectionStartBounds.Top, b = selectionStartBounds.Bottom;
        double dxResize = point.X - selectionStartPoint.X, dyResize = point.Y - selectionStartPoint.Y;
        // Eckpunkte skalieren proportional (X und Y bleiben im gleichen Verhältnis).
        // Seitenmitten verändern weiterhin nur eine Achse.
        double originalWidth = selectionStartBounds.Width;
        double originalHeight = selectionStartBounds.Height;

        bool isCorner =
            activeSelectionHandle == SelectionHandle.NorthWest ||
            activeSelectionHandle == SelectionHandle.NorthEast ||
            activeSelectionHandle == SelectionHandle.SouthEast ||
            activeSelectionHandle == SelectionHandle.SouthWest;

        if (isCorner && originalWidth > 0 && originalHeight > 0)
        {
            double horizontalChange = dxResize / originalWidth;
            double verticalChange = dyResize / originalHeight;

            // Beide Achsen erhalten denselben Skalierungsfaktor.
            double scaleChange = activeSelectionHandle switch
            {
                SelectionHandle.NorthWest => Math.Max(-horizontalChange, -verticalChange),
                SelectionHandle.NorthEast => Math.Max(horizontalChange, -verticalChange),
                SelectionHandle.SouthEast => Math.Max(horizontalChange, verticalChange),
                SelectionHandle.SouthWest => Math.Max(-horizontalChange, verticalChange),
                _ => 0
            };

            double scale = Math.Max(0.01, 1 + scaleChange);

            // Gegenüberliegende Ecke bleibt fest.
            double maxWidth = activeSelectionHandle == SelectionHandle.NorthWest ||
                              activeSelectionHandle == SelectionHandle.SouthWest
                ? selectionStartBounds.Right
                : DrawingCanvas.Width - selectionStartBounds.Left;
            double maxHeight = activeSelectionHandle == SelectionHandle.NorthWest ||
                               activeSelectionHandle == SelectionHandle.NorthEast
                ? selectionStartBounds.Bottom
                : DrawingCanvas.Height - selectionStartBounds.Top;

            scale = Math.Min(scale, Math.Min(maxWidth / originalWidth, maxHeight / originalHeight));

            double newWidth = Math.Max(1, originalWidth * scale);
            double newHeight = Math.Max(1, originalHeight * scale);

            switch (activeSelectionHandle)
            {
                case SelectionHandle.NorthWest:
                    l = selectionStartBounds.Right - newWidth;
                    t = selectionStartBounds.Bottom - newHeight;
                    break;
                case SelectionHandle.NorthEast:
                    r = selectionStartBounds.Left + newWidth;
                    t = selectionStartBounds.Bottom - newHeight;
                    break;
                case SelectionHandle.SouthEast:
                    r = selectionStartBounds.Left + newWidth;
                    b = selectionStartBounds.Top + newHeight;
                    break;
                case SelectionHandle.SouthWest:
                    l = selectionStartBounds.Right - newWidth;
                    b = selectionStartBounds.Top + newHeight;
                    break;
            }
        }
        else
        {
            switch (activeSelectionHandle)
            {
                case SelectionHandle.North: t = Math.Clamp(t + dyResize, 0, b - 1); break;
                case SelectionHandle.East: r = Math.Clamp(r + dxResize, l + 1, DrawingCanvas.Width); break;
                case SelectionHandle.South: b = Math.Clamp(b + dyResize, t + 1, DrawingCanvas.Height); break;
                case SelectionHandle.West: l = Math.Clamp(l + dxResize, 0, r - 1); break;
            }
        }
        selectionBounds = new Rect(l, t, r - l, b - t);
        UpdateSelectedImageBounds();
    }

    // --------------------------------------------------
    // ZEICHNEN
    // --------------------------------------------------

    private void DrawingCanvas_MouseDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
            return;

        EnsureLayers();
        System.Windows.Point position = e.GetPosition(DrawingCanvas);
        if (position.X < 0 || position.Y < 0 ||
            position.X >= DrawingCanvas.Width || position.Y >= DrawingCanvas.Height)
            return;

        if (currentTool == EditorTool.Eyedropper)
        {
            PickColorAt(position);
            e.Handled = true;
            return;
        }

        if (currentTool == EditorTool.Select && !pixelMode)
        {
            SelectionHandle handle = GetSelectionHandle(position);
            if (selectedImage != null && handle != SelectionHandle.None)
            {
                SaveUndoSnapshot();
                selectionDragMode = SelectionDragMode.Resize;
                activeSelectionHandle = handle;
                selectionStartPoint = position;
                selectionStartBounds = selectionBounds;
            }
            else if (selectedImage != null && selectionBounds.Contains(position))
            {
                SaveUndoSnapshot();
                selectionDragMode = SelectionDragMode.Move;
                selectionStartPoint = position;
                selectionStartBounds = selectionBounds;
            }
            else BeginSelectionRectangle(position);

            DrawingCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (currentTool == EditorTool.Line)
        {
            if (pixelMode)
            {
                if (pixelLinePoints.Count == 0)
                {
                    SaveUndoSnapshot();
                    pixelStrokeVisited.Clear();
                    if (currentTool == EditorTool.Eraser)
                        PrepareEraserBitmap();
                    var firstCell = GetPixelCell(position);
                    System.Windows.Point firstPoint = new(firstCell.X + 0.5, firstCell.Y + 0.5);
                    pixelLinePoints.Add(firstPoint);
                    if (currentTool == EditorTool.Eraser)
                        ErasePixelBlock(firstCell.X, firstCell.Y);
                    else
                        PaintPixelBlock(firstCell.X, firstCell.Y);
                }
                else
                {
                    System.Windows.Point previousPoint = pixelLinePoints[pixelLinePoints.Count - 1];
                    position = SnapLinePoint(previousPoint, position);
                    var cell = GetPixelCell(position);
                    System.Windows.Point nextPoint = new(cell.X + 0.5, cell.Y + 0.5);
                    DrawPixelLine(previousPoint, nextPoint);
                    pixelLinePoints.Add(nextPoint);
                }
                UpdateLinePreview(position);
                PreviewHelpForEditor("Pixel-Linie: Klicke weitere Punkte. Enter oder Escape beendet die Linie.");
                e.Handled = true;
                return;
            }

            if (currentStroke == null)
            {
                SaveUndoSnapshot();
                currentStroke = new Polyline
                {
                    Stroke = new SolidColorBrush(GetEditorStrokeColor()),
                    StrokeThickness = Math.Clamp(PenSizeSlider.Value, 1, 32),
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Points = new PointCollection(),
                    IsHitTestVisible = false
                };
                ApplyBrushStyle(currentStroke);
                ActiveLayer.Children.Add(currentStroke);
            }

            if (currentStroke.Points.Count > 0)
            {
                System.Windows.Point previousPoint = currentStroke.Points[currentStroke.Points.Count - 1];
                position = SnapLinePoint(previousPoint, position);
            }

            currentStroke.Points.Add(position);
            UpdateLinePreview(position);
            PreviewHelpForEditor("Linie: Klicke weitere Punkte. Enter oder Escape schließt ab.");
            e.Handled = true;
            return;
        }

        SaveUndoSnapshot();
        if (currentTool == EditorTool.Fill)
        {
            FillAt(position);
            e.Handled = true;
            return;
        }

        if (pixelMode)
        {
            isDrawing = true;
            pixelStrokeVisited.Clear();
            if (currentTool == EditorTool.Eraser)
                PrepareEraserBitmap();
            ApplyPixelToolAt(position);
            DrawingCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (currentTool == EditorTool.Eraser)
        {
            isDrawing = true;
            PrepareEraserBitmap();
            EraseAt(position);
            DrawingCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        isDrawing = true;
        currentStroke = new Polyline
        {
            Stroke = new SolidColorBrush(GetEditorStrokeColor()),
            StrokeThickness = Math.Clamp(PenSizeSlider.Value, 1, 32),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Points = new PointCollection { position },
            IsHitTestVisible = false
        };
        ApplyBrushStyle(currentStroke);
        ActiveLayer.Children.Add(currentStroke);
        mirrorStroke = null;
        if (SymmetryCheckBox?.IsChecked == true)
        {
            mirrorStroke = new Polyline
            {
                Stroke = new SolidColorBrush(GetEditorStrokeColor()),
                StrokeThickness = currentStroke.StrokeThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection { new System.Windows.Point(DrawingCanvas.Width - position.X, position.Y) },
                IsHitTestVisible = false
            };
            ApplyBrushStyle(mirrorStroke);
            ActiveLayer.Children.Add(mirrorStroke);
        }
        DrawingCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void DrawingCanvas_MouseMove(
        object sender,
        System.Windows.Input.MouseEventArgs e)
    {
        if (currentTool == EditorTool.Select && !pixelMode)
        {
            if (selectionDragMode != SelectionDragMode.None && e.LeftButton == MouseButtonState.Pressed)
                UpdateSelectionFromPointer(e.GetPosition(DrawingCanvas));
            return;
        }

        if (currentTool == EditorTool.Line)
        {
            if (currentStroke != null || pixelLinePoints.Count > 0)
                UpdateLinePreview(e.GetPosition(DrawingCanvas));
            return;
        }

        if (!isDrawing)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FinishDrawing();
            return;
        }

        System.Windows.Point position = e.GetPosition(DrawingCanvas);

        position.X = Math.Clamp(position.X, 0, DrawingCanvas.Width);
        position.Y = Math.Clamp(position.Y, 0, DrawingCanvas.Height);

        if (pixelMode)
        {
            ApplyPixelToolAt(position);
        }
        else if (currentTool == EditorTool.Pen)
        {
            currentStroke?.Points.Add(position);
            if (mirrorStroke != null)
                mirrorStroke.Points.Add(new System.Windows.Point(DrawingCanvas.Width - position.X, position.Y));
        }
        else if (currentTool == EditorTool.Eraser)
        {
            EraseAt(position);
        }
    }

    private void DrawingCanvas_MouseUp(
        object sender,
        MouseButtonEventArgs e)
    {
        if (currentTool == EditorTool.Select && !pixelMode)
        {
            if (selectionDragMode == SelectionDragMode.Create)
                ExtractSelection();
            selectionDragMode = SelectionDragMode.None;
            activeSelectionHandle = SelectionHandle.None;
            if (DrawingCanvas.IsMouseCaptured) DrawingCanvas.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }
        if (currentTool != EditorTool.Line)
            FinishDrawing();
    }

    private void FinishDrawing()
    {
        isDrawing = false;
        currentStroke = null;
        mirrorStroke = null;
        eraserBitmap = null;
        pixelStrokeVisited.Clear();

        if (DrawingCanvas != null && DrawingCanvas.IsMouseCaptured)
            DrawingCanvas.ReleaseMouseCapture();
    }

    // --------------------------------------------------
    // PIXEL-RADIERER
    // --------------------------------------------------

    private void PrepareEraserBitmap()
    {
        if (eraserBitmap != null || DrawingCanvas == null)
            return;

        int width = Math.Clamp(
            (int)Math.Round(DrawingCanvas.Width),
            MinimumCanvasSize,
            MaximumCanvasSize);

        int height = Math.Clamp(
            (int)Math.Round(DrawingCanvas.Height),
            MinimumCanvasSize,
            MaximumCanvasSize);

        var rendered = new RenderTargetBitmap(
            width,
            height,
            96,
            96,
            PixelFormats.Pbgra32);

        // Begrenzungen aus allen aktuell sichtbaren Ebenen berücksichtigen.
        rendered.Render(DrawingCanvas);

        eraserBitmap = new WriteableBitmap(rendered);

        ActiveLayer.Children.Clear();

        var image = new WpfImage
        {
            Source = eraserBitmap,
            Width = width,
            Height = height,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };

        ActiveLayer.Children.Add(image);
    }

    private void EraseAt(System.Windows.Point position)
    {
        if (eraserBitmap == null)
            return;

        int width = eraserBitmap.PixelWidth;
        int height = eraserBitmap.PixelHeight;

        double scaleX = width / Math.Max(1, DrawingCanvas.Width);
        double scaleY = height / Math.Max(1, DrawingCanvas.Height);

        int centerX = (int)Math.Round(position.X * scaleX);
        int centerY = (int)Math.Round(position.Y * scaleY);

        double radius = Math.Clamp(
            EraserSizeSlider.Value / 2d,
            0.5,
            32);

        radius *= (scaleX + scaleY) / 2d;

        int pixelRadius = (int)Math.Ceiling(radius);

        int left = Math.Max(0, centerX - pixelRadius);
        int top = Math.Max(0, centerY - pixelRadius);

        int right = Math.Min(width - 1, centerX + pixelRadius);
        int bottom = Math.Min(height - 1, centerY + pixelRadius);

        int regionWidth = right - left + 1;
        int regionHeight = bottom - top + 1;

        int stride = regionWidth * 4;
        byte[] pixels = new byte[stride * regionHeight];

        var rect = new Int32Rect(
            left,
            top,
            regionWidth,
            regionHeight);

        eraserBitmap.CopyPixels(rect, pixels, stride, 0);

        for (int y = 0; y < regionHeight; y++)
        {
            for (int x = 0; x < regionWidth; x++)
            {
                int absoluteX = left + x;
                int absoluteY = top + y;

                double dx = absoluteX - centerX;
                double dy = absoluteY - centerY;

                if (dx * dx + dy * dy > radius * radius)
                    continue;

                int index = y * stride + x * 4;

                pixels[index] = 0;
                pixels[index + 1] = 0;
                pixels[index + 2] = 0;
                pixels[index + 3] = 0;
            }
        }

        eraserBitmap.WritePixels(rect, pixels, stride, 0);
    }

    // --------------------------------------------------
    // FÜLLEIMER
    // --------------------------------------------------

    private void FillAt(System.Windows.Point position)
    {
        if (DrawingCanvas == null)
            return;

        EnsureLayers();

        int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
        int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
        int seedX = (int)Math.Floor(position.X * width / Math.Max(1.0, DrawingCanvas.Width));
        int seedY = (int)Math.Floor(position.Y * height / Math.Max(1.0, DrawingCanvas.Height));

        if (seedX < 0 || seedY < 0 || seedX >= width || seedY >= height)
            return;

        // Für die Erkennung wird das sichtbare Gesamtbild gerendert, nicht nur
        // die aktive Ebene. So können Konturen auf einer anderen sichtbaren
        // Ebene den Füllbereich ebenfalls begrenzen. Die Füllung selbst wird
        // anschließend weiterhin ausschließlich auf der aktiven Ebene abgelegt.
        var rendered = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(DrawingCanvas);

        int stride = width * 4;
        byte[] sourcePixels = new byte[stride * height];
        rendered.CopyPixels(sourcePixels, stride, 0);

        int seedIndex = seedY * stride + seedX * 4;
        byte targetB = sourcePixels[seedIndex];
        byte targetG = sourcePixels[seedIndex + 1];
        byte targetR = sourcePixels[seedIndex + 2];
        byte targetA = sourcePixels[seedIndex + 3];

        int colorTolerance = (int)Math.Clamp(FillToleranceSlider?.Value ?? 24, 0, 100);
        const byte transparentThreshold = 16;

        bool MatchesTarget(int pixelIndex)
        {
            byte a = sourcePixels[pixelIndex + 3];
            if (targetA < transparentThreshold)
                return a < transparentThreshold;

            if (a < transparentThreshold || Math.Abs(a - targetA) > colorTolerance)
                return false;

            return Math.Abs(sourcePixels[pixelIndex] - targetB) <= colorTolerance
                && Math.Abs(sourcePixels[pixelIndex + 1] - targetG) <= colorTolerance
                && Math.Abs(sourcePixels[pixelIndex + 2] - targetR) <= colorTolerance;
        }

        // Vier-Nachbarn-Flood-Fill: Diagonal benachbarte Bereiche gelten nicht
        // automatisch als verbunden. So bleiben geschlossene Konturen erhalten.
        bool[] visited = new bool[width * height];
        int[] queue = new int[width * height];
        int head = 0;
        int tail = 0;
        int seed = seedY * width + seedX;
        visited[seed] = true;
        queue[tail++] = seed;

        while (head < tail)
        {
            int current = queue[head++];
            int x = current % width;
            int y = current / width;

            void TryAdd(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= width || ny >= height)
                    return;

                int next = ny * width + nx;
                if (visited[next])
                    return;

                int pixelIndex = next * 4;
                if (!MatchesTarget(pixelIndex))
                    return;

                visited[next] = true;
                queue[tail++] = next;
            }

            TryAdd(x - 1, y);
            TryAdd(x + 1, y);
            TryAdd(x, y - 1);
            TryAdd(x, y + 1);
        }

        if (tail == 0)
            return;

        // Nur die gefundenen Pixel werden eingefärbt; alle anderen bleiben transparent.
        byte[] fillPixels = new byte[stride * height];
        byte alpha = currentColor.A;
        byte blue = (byte)(currentColor.B * alpha / 255);
        byte green = (byte)(currentColor.G * alpha / 255);
        byte red = (byte)(currentColor.R * alpha / 255);

        for (int i = 0; i < visited.Length; i++)
        {
            if (!visited[i])
                continue;

            int pixelIndex = i * 4;
            fillPixels[pixelIndex] = blue;
            fillPixels[pixelIndex + 1] = green;
            fillPixels[pixelIndex + 2] = red;
            fillPixels[pixelIndex + 3] = alpha;
        }

        BitmapSource fillBitmap = BitmapSource.Create(
            width, height, 96, 96, PixelFormats.Pbgra32, null, fillPixels, stride);
        fillBitmap.Freeze();

        var fillImage = new WpfImage
        {
            Source = fillBitmap,
            Width = DrawingCanvas.Width,
            Height = DrawingCanvas.Height,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };

        // Die Füllung muss über dem Basisbild liegen, sonst wird sie vom
        // darunterliegenden Bild vollständig verdeckt. Transparente Pixel der
        // Füll-Bitmap lassen vorhandene Konturen und andere Zeichnungen sichtbar.
        ActiveLayer.Children.Add(fillImage);
    }

    // --------------------------------------------------
    // ZEICHENFLÄCHE
    // --------------------------------------------------

    private void CanvasSize_Changed(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (DrawingCanvas == null)
            return;

        if (CanvasSizeBox.SelectedItem is not ComboBoxItem item)
            return;

        string value = item.Content?.ToString() ?? "256 × 256";

        string[] parts = value.Split('×');

        if (parts.Length != 2)
            return;

        if (!int.TryParse(parts[0].Trim(), out int width))
            return;

        if (!int.TryParse(parts[1].Trim(), out int height))
            return;

        SetCanvasSize(width, height);
    }

    private void CustomCanvasSize_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (!int.TryParse(
            CustomCanvasSizeBox.Text,
            out int size))
        {
            WpfMessageBox.Show(
                "Bitte gib eine gültige Zahl ein.",
                "NOVA CURSORS");

            return;
        }

        size = Math.Clamp(
            size,
            MinimumCanvasSize,
            MaximumCanvasSize);

        CustomCanvasSizeBox.Text = size.ToString();

        SetCanvasSize(size, size);
    }

    private void SetCanvasSize(int width, int height)
    {
        if (DrawingCanvas == null)
            return;

        width = Math.Clamp(
            width,
            MinimumCanvasSize,
            MaximumCanvasSize);

        height = Math.Clamp(
            height,
            MinimumCanvasSize,
            MaximumCanvasSize);

        EnsureLayers();
        ClearSelectionState();
        SelectionOverlay.Width = width;
        SelectionOverlay.Height = height;
        DrawingCanvas.Width = width;
        DrawingCanvas.Height = height;
        DrawingZoomHost.Width = width;
        DrawingZoomHost.Height = height;
        PixelGridOverlay.Width = width;
        PixelGridOverlay.Height = height;

        foreach (EditorLayer layer in editorLayers)
        {
            layer.Surface.Width = width;
            layer.Surface.Height = height;
            layer.Surface.Children.Clear();
        }

        undoStack.Clear();
        redoStack.Clear();

        eraserBitmap = null;
        currentStroke = null;
        isDrawing = false;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        UpdatePixelGrid();
        UpdateLayerDisplay();
    }

    // --------------------------------------------------
    // IMPORTIEREN
    // --------------------------------------------------

    private void EditorImport_Click(
        object sender,
        RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Bilddateien|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            SaveUndoSnapshot();

            var bitmap = new BitmapImage();

            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(
                WpfPath.GetFullPath(dialog.FileName));
            bitmap.EndInit();
            bitmap.Freeze();

            double scale = Math.Min(
                (double)MaximumCanvasSize / bitmap.PixelWidth,
                (double)MaximumCanvasSize / bitmap.PixelHeight);

            double imageWidth = Math.Min(
                bitmap.PixelWidth,
                bitmap.PixelWidth * scale);

            double imageHeight = Math.Min(
                bitmap.PixelHeight,
                bitmap.PixelHeight * scale);

            var image = new WpfImage
            {
                Source = bitmap,
                Width = imageWidth,
                Height = imageHeight,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };

            Canvas.SetLeft(
                image,
                (DrawingCanvas.Width - imageWidth) / 2);

            Canvas.SetTop(
                image,
                (DrawingCanvas.Height - imageHeight) / 2);

            ActiveLayer.Children.Add(image);
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show(
                "Das Bild konnte nicht importiert werden:\n" + ex.Message,
                "NOVA CURSORS",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    // --------------------------------------------------
    // ZEICHENFLÄCHE ENTFERNEN
    // --------------------------------------------------

    private void ClearCanvas_Click(
        object sender,
        RoutedEventArgs e)
    {
        MessageBoxResult result = WpfMessageBox.Show(
            "Möchtest du wirklich die gesamte Zeichenfläche löschen?",
            "Zeichenfläche löschen",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
            return;

        ClearSelectionState();
        SaveUndoSnapshot();

        EnsureLayers();
        foreach (EditorLayer layer in editorLayers)
            layer.Surface.Children.Clear();

        eraserBitmap = null;
        currentStroke = null;
        pixelLinePoints.Clear();
        pixelStrokeVisited.Clear();
        RemoveLinePreview();
        isDrawing = false;
    }

    private void DrawingCanvas_PreviewMouseWheel(
        object sender,
        MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control)
            return;

        editorZoom = Math.Clamp(editorZoom + (e.Delta > 0 ? 0.1 : -0.1), 0.5, 8.0);
        DrawingZoomHost.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        DrawingZoomHost.RenderTransform = new ScaleTransform(editorZoom, editorZoom);
        ZoomText.Text = $"{(int)Math.Round(editorZoom * 100)} %";
        e.Handled = true;
    }

    // --------------------------------------------------
    // FARBPALETTE
    // --------------------------------------------------

    private void PaletteColor_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not WpfButton button ||
            button.Tag is not string hex)
            return;

        try
        {
            currentColor =
                (WpfColor)System.Windows.Media.ColorConverter.ConvertFromString(hex);

            CurrentColorPreview.Background =
                new SolidColorBrush(currentColor);

            RedBox.Text = currentColor.R.ToString();
            GreenBox.Text = currentColor.G.ToString();
            BlueBox.Text = currentColor.B.ToString();
        }
        catch
        {
            WpfMessageBox.Show(
                "Diese Farbe konnte nicht geladen werden.",
                "NOVA CURSORS");
        }
    }

    private void ApplyRgb_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (!byte.TryParse(RedBox.Text, out byte red) ||
            !byte.TryParse(GreenBox.Text, out byte green) ||
            !byte.TryParse(BlueBox.Text, out byte blue))
        {
            WpfMessageBox.Show(
                "Bitte gib für Rot, Grün und Blau jeweils einen Wert von 0 bis 255 ein.",
                "NOVA CURSORS");

            return;
        }

        currentColor = WpfColor.FromRgb(red, green, blue);

        CurrentColorPreview.Background =
            new SolidColorBrush(currentColor);
    }

    // --------------------------------------------------
    // REFERENZ
    // --------------------------------------------------

    private void ReferenceBackground_Click(
        object sender,
        RoutedEventArgs e)
    {
        DrawingCanvas.Background =
            new SolidColorBrush(
                WpfColor.FromRgb(80, 80, 80));
    }

    private void ReferenceForeground_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (!int.TryParse(CursorReferenceSizeBox.Text, out int cursorSize) ||
            cursorSize < 32 || cursorSize > 256)
        {
            WpfMessageBox.Show(
                "Bitte gib eine Cursorgröße zwischen 32 und 256 Pixeln ein.",
                "NOVA CURSORS");
            return;
        }

        var reference = new TextBlock
        {
            Text = "↖",
            Width = cursorSize,
            Height = cursorSize,
            FontSize = cursorSize,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 255, 255)),
            IsHitTestVisible = false
        };

        Canvas.SetLeft(reference, (DrawingCanvas.Width - cursorSize) / 2);
        Canvas.SetTop(reference, (DrawingCanvas.Height - cursorSize) / 2);
        ActiveLayer.Children.Add(reference);
    }

    private void HideReference_Click(
        object sender,
        RoutedEventArgs e)
    {
        DrawingCanvas.Background = WpfBrushes.Transparent;

        EnsureLayers();
        foreach (EditorLayer layer in editorLayers)
        {
            var references = layer.Surface.Children.OfType<TextBlock>().ToList();
            foreach (var reference in references)
                layer.Surface.Children.Remove(reference);
        }
    }

    // --------------------------------------------------
    // DESIGN SPEICHERN
    // --------------------------------------------------

    private void SaveEditorDesign_Click(object sender, RoutedEventArgs e)
    {
        ClearSelectionState();
        FinishLineIfNeeded();
        string name = NewDesignNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = "Mein Design";

        try
        {
            EnsureLayers();
            int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), MinimumCanvasSize, MaximumCanvasSize);
            int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), MinimumCanvasSize, MaximumCanvasSize);
            if (!int.TryParse(CursorReferenceSizeBox.Text, out int outputSize) || outputSize < 32 || outputSize > 256)
            {
                WpfMessageBox.Show("Bitte gib eine Cursorgröße zwischen 32 und 256 Pixeln ein.", "NOVA CURSORS");
                return;
            }

            Transform oldTransform = DrawingCanvas.RenderTransform;
            DrawingCanvas.RenderTransform = Transform.Identity;
            var sourceBitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            try { sourceBitmap.Render(DrawingCanvas); }
            finally { DrawingCanvas.RenderTransform = oldTransform; }

            var bitmap = new TransformedBitmap(sourceBitmap, new ScaleTransform((double)outputSize / width, (double)outputSize / height));
            bitmap.Freeze();
            string folder = WpfPath.Combine(root, "Images");
            Directory.CreateDirectory(folder);

            CursorDesign? design = editorIsNewDesign
                ? null
                : items.FirstOrDefault(x => x.Id == editorTargetDesignId);

            // Bei jedem Speichern eine neue Datei verwenden. Die bisherige PNG kann
            // noch von einer BitmapImage-Instanz oder einem anderen Prozess gesperrt sein.
            // So muss NOVA CURSORS keine geöffnete Bilddatei überschreiben.
            string filePath = WpfPath.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
            string temporaryPath = filePath + ".tmp.png";
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(temporaryPath))
                encoder.Save(stream);
            File.Move(temporaryPath, filePath);

            if (design == null)
            {
                design = new CursorDesign
                {
                    Name = name,
                    ImagePath = filePath,
                    Category = "Standard",
                    HotspotX = 0,
                    HotspotY = 0,
                    SizeLevel = Math.Clamp((int)Math.Round((outputSize - 32) / 16d) + 1, 1, 15)
                };
                items.Add(design);
            }
            else
            {
                design.Name = name;
                design.ImagePath = filePath;
                design.SizeLevel = Math.Clamp((int)Math.Round((outputSize - 32) / 16d) + 1, 1, 15);
            }

            editorTargetDesignId = design.Id;
            editorIsNewDesign = false;
            Save();
            RefreshCats();
            RefreshEditorCursorBox(design.Id);
            Choose(design);
            ShowSelection_Click(sender, e);
            WpfMessageBox.Show("Cursor wurde gespeichert.", "NOVA CURSORS");
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show("Das Design konnte nicht gespeichert werden:\n" + ex.Message, "NOVA CURSORS", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private Polyline? mirrorStroke;

    private void ApplyBrushStyle(Shape stroke)
    {
        string type = (BrushTypeCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Round";
        double hardness = Math.Clamp(BrushHardnessSlider?.Value ?? 100, 0, 100);
        PenLineCap cap = type == "Square" ? PenLineCap.Square : PenLineCap.Round;
        if (stroke is Polyline polyline)
        {
            polyline.StrokeStartLineCap = cap;
            polyline.StrokeEndLineCap = cap;
            polyline.StrokeLineJoin = type == "Square" ? PenLineJoin.Bevel : PenLineJoin.Round;
        }
        else if (stroke is System.Windows.Shapes.Line line)
        {
            line.StrokeStartLineCap = cap;
            line.StrokeEndLineCap = cap;
        }
        if (type == "Pencil")
        {
            stroke.StrokeThickness = Math.Max(1, stroke.StrokeThickness * 0.65);
            stroke.Opacity = 0.88;
        }
        else if (type == "Airbrush")
        {
            stroke.Opacity = 0.48;
            stroke.Effect = new System.Windows.Media.Effects.BlurEffect
            {
                Radius = Math.Max(2, (100 - hardness) / 9.0),
                KernelType = System.Windows.Media.Effects.KernelType.Gaussian
            };
        }
        else if (hardness < 100)
        {
            stroke.Effect = new System.Windows.Media.Effects.BlurEffect
            {
                Radius = (100 - hardness) / 35.0,
                KernelType = System.Windows.Media.Effects.KernelType.Gaussian
            };
        }
    }

    private WpfColor GetEditorStrokeColor()
    {
        double opacity = Math.Clamp(BrushOpacitySlider?.Value ?? 100, 5, 100) / 100.0;
        return WpfColor.FromArgb((byte)Math.Round(currentColor.A * opacity),
            currentColor.R, currentColor.G, currentColor.B);
    }

    private void EyedropperTool_Click(object sender, RoutedEventArgs e)
    {
        currentTool = EditorTool.Eyedropper;
        PreviewHelpForEditor("Pipette: Klicke auf eine sichtbare Farbe in der Zeichenfläche.");
    }

    private void PickColorAt(System.Windows.Point point)
    {
        try
        {
            int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
            int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(DrawingCanvas);
            int x = Math.Clamp((int)(point.X * width / DrawingCanvas.Width), 0, width - 1);
            int y = Math.Clamp((int)(point.Y * height / DrawingCanvas.Height), 0, height - 1);
            byte[] pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            byte a = pixel[3];
            if (a == 0) return;
            currentColor = WpfColor.FromArgb(a,
                (byte)Math.Clamp(pixel[2] * 255 / a, 0, 255),
                (byte)Math.Clamp(pixel[1] * 255 / a, 0, 255),
                (byte)Math.Clamp(pixel[0] * 255 / a, 0, 255));
            UpdateEditorColorUi();
            PreviewHelpForEditor("Farbe übernommen.");
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"Die Farbe konnte nicht übernommen werden: {ex.Message}",
                "NOVA Cursorstudio", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void UpdateEditorColorUi()
    {
        if (CurrentColorPreview != null) CurrentColorPreview.Background = new SolidColorBrush(currentColor);
        if (RedBox != null) RedBox.Text = currentColor.R.ToString();
        if (GreenBox != null) GreenBox.Text = currentColor.G.ToString();
        if (BlueBox != null) BlueBox.Text = currentColor.B.ToString();
    }

    private void AddPaletteColor_Click(object sender, RoutedEventArgs e)
    {
        if (PaletteGrid == null) return;
        string hex = currentColor.ToString();
        foreach (var child in PaletteGrid.Children)
            if (child is WpfButton existing && string.Equals(existing.Tag?.ToString(), hex, StringComparison.OrdinalIgnoreCase))
                return;
        var button = new WpfButton
        {
            Content = " ", Tag = hex,
            Background = new SolidColorBrush(currentColor),
            BorderBrush = WpfBrushes.White, BorderThickness = new Thickness(1),
            Margin = new Thickness(2), Height = 25,
            ToolTip = $"Gespeicherte Farbe {hex}"
        };
        button.Click += PaletteColor_Click;
        PaletteGrid.Children.Add(button);
    }

    private void ApplyGradient_Click(object sender, RoutedEventArgs e)
    {
        EnsureLayers();
        SaveUndoSnapshot();
        var gradient = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0.5),
            EndPoint = new System.Windows.Point(1, 0.5),
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };
        gradient.GradientStops.Add(new GradientStop(GetEditorStrokeColor(), 0));
        gradient.GradientStops.Add(new GradientStop(WpfColor.FromArgb(0, currentColor.R, currentColor.G, currentColor.B), 1));
        var rectangle = new WpfRectangle
        {
            Width = DrawingCanvas.Width, Height = DrawingCanvas.Height,
            Fill = gradient, IsHitTestVisible = false
        };
        ActiveLayer.Children.Add(rectangle);
        PreviewHelpForEditor("Farbverlauf wurde auf der aktiven Ebene angelegt.");
    }

    private void ExportEditorPng_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
            int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(DrawingCanvas);
            var dialog = new WpfSaveFileDialog
            {
                Title = "Cursor-Design als PNG exportieren",
                Filter = "PNG-Bild (*.png)|*.png",
                FileName = "NOVA-Cursor.png",
                AddExtension = true,
                DefaultExt = ".png"
            };
            if (dialog.ShowDialog(this) != true) return;
            using var stream = File.Create(dialog.FileName);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            PreviewHelpForEditor("PNG erfolgreich exportiert.");
        }
        catch (Exception ex)
        {
            WpfMessageBox.Show($"Der PNG-Export ist fehlgeschlagen: {ex.Message}",
                "NOVA Cursorstudio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ManageLayer_Click(object sender, RoutedEventArgs e)
    {
        EnsureLayers();
        var menu = new ContextMenu();
        var rename = new MenuItem { Header = "Aktive Ebene umbenennen" };
        rename.Click += (_, _) => RenameActiveLayer();
        var duplicate = new MenuItem { Header = "Aktive Ebene duplizieren" };
        duplicate.Click += (_, _) => DuplicateActiveLayer();
        var delete = new MenuItem { Header = "Aktive Ebene löschen" };
        delete.IsEnabled = editorLayers.Count > 1;
        delete.Click += (_, _) => DeleteActiveLayer();
        menu.Items.Add(rename); menu.Items.Add(duplicate); menu.Items.Add(delete);
        menu.PlacementTarget = sender as UIElement;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void RenameActiveLayer()
    {
        var dialog = new Window
        {
            Title = "Ebene umbenennen", Width = 330, Height = 145,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(WpfColor.FromRgb(23, 16, 39)),
            Foreground = WpfBrushes.White
        };
        var panel = new StackPanel { Margin = new Thickness(14) };
        var input = new WpfTextBox { Text = editorLayers[activeLayerIndex].Name, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(6) };
        var ok = new WpfButton { Content = "Übernehmen", IsDefault = true, Padding = new Thickness(8) };
        ok.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) { editorLayers[activeLayerIndex].Name = input.Text.Trim(); UpdateLayerDisplay(); dialog.DialogResult = true; dialog.Close(); } };
        panel.Children.Add(input); panel.Children.Add(ok); dialog.Content = panel;
        dialog.ShowDialog();
    }

    private void DuplicateActiveLayer()
    {
        EnsureLayers();
        SaveUndoSnapshot();
        var source = editorLayers[activeLayerIndex];
        int width = Math.Clamp((int)Math.Round(DrawingCanvas.Width), 1, MaximumCanvasSize);
        int height = Math.Clamp((int)Math.Round(DrawingCanvas.Height), 1, MaximumCanvasSize);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        Visibility oldVisibility = source.Surface.Visibility;
        source.Surface.Visibility = Visibility.Visible;
        bitmap.Render(source.Surface);
        source.Surface.Visibility = oldVisibility;
        var image = new WpfImage { Source = bitmap, Width = DrawingCanvas.Width, Height = DrawingCanvas.Height, Stretch = Stretch.Fill, IsHitTestVisible = false };
        AddLayerSurface(source.Name + " Kopie");
        activeLayerIndex = editorLayers.Count - 1;
        ActiveLayer.Children.Add(image);
        UpdateLayerDisplay();
    }

    private void DeleteActiveLayer()
    {
        if (editorLayers.Count <= 1) return;
        SaveUndoSnapshot();
        var removedSurface = editorLayers[activeLayerIndex].Surface;
        editorLayers.RemoveAt(activeLayerIndex);
        DrawingCanvas.Children.Remove(removedSurface);
        activeLayerIndex = Math.Clamp(activeLayerIndex, 0, editorLayers.Count - 1);
        UpdateLayerDisplay();
    }
}
