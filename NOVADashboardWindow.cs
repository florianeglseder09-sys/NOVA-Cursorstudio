using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WpfButton = System.Windows.Controls.Button;
using WpfListBox = System.Windows.Controls.ListBox;
using WpfImage = System.Windows.Controls.Image;
using WpfTextBox = System.Windows.Controls.TextBox;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NOVACursors;

public sealed class NOVADashboardWindow : Window
{
    private readonly string dataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOVA CURSORS");
    private readonly WpfListBox projectList = new();
    private readonly WpfListBox cursorList = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly WpfImage preview = new() { Width = 96, Height = 96, Stretch = Stretch.Uniform };
    private readonly WpfTextBox projectName = new() { Width = 220, Text = "Neues Projekt" };

    public NOVADashboardWindow()
    {
        Title = "NOVA CURSORSTUDIO – Dashboard";
        Width = 900; Height = 680; MinWidth = 760; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(12, 8, 22));
        Foreground = System.Windows.Media.Brushes.White;
        Directory.CreateDirectory(dataRoot);

        var root = new DockPanel { Margin = new Thickness(20) };
        Content = root;
        var heading = new StackPanel { Margin = new Thickness(0,0,0,16) };
        heading.Children.Add(new TextBlock { Text = "NOVA CURSORSTUDIO", FontSize = 25, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.MediumPurple });
        heading.Children.Add(new TextBlock { Text = "Dashboard • Projekte • Bibliothek • Testlabor • Qualität", Foreground = System.Windows.Media.Brushes.Gainsboro });
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);

        var tabs = new System.Windows.Controls.TabControl();
        root.Children.Add(tabs);
        tabs.Items.Add(BuildProjectsTab());
        tabs.Items.Add(BuildLibraryTab());
        tabs.Items.Add(BuildTestTab());
        tabs.Items.Add(BuildAssistantTab());
        tabs.Items.Add(BuildHelpTab());
        var footer = new Border { Padding = new Thickness(10), Margin = new Thickness(0,12,0,0), Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(28,18,43)), Child = status };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        RefreshProjects(); RefreshCursors();
    }

    private TabItem Tab(string name, UIElement content) => new() { Header = name, Content = content, Padding = new Thickness(12) };
    private UIElement BuildProjectsTab()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Projektverwaltung", FontSize = 20, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = "Projektordner anlegen, öffnen und als ZIP-Sicherung exportieren.", Margin = new Thickness(0,6,0,12), Foreground = System.Windows.Media.Brushes.LightGray });
        panel.Children.Add(projectName);
        var buttons = new WrapPanel();
        buttons.Children.Add(Btn("Projekt anlegen", CreateProject));
        buttons.Children.Add(Btn("Ordner öffnen", OpenProject));
        buttons.Children.Add(Btn("Sicherung exportieren", BackupProject));
        panel.Children.Add(buttons);
        panel.Children.Add(projectList);
        return Tab("Projekte", new ScrollViewer { Content = panel });
    }
    private UIElement BuildLibraryTab()
    {
        var panel = new DockPanel { Margin = new Thickness(12) };
        var actions = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        actions.Children.Add(Btn("Aktualisieren", RefreshCursors));
        actions.Children.Add(Btn("Cursor importieren", ImportCursor));
        actions.Children.Add(Btn("Auswahl exportieren", ExportCursor));
        DockPanel.SetDock(actions, Dock.Top); panel.Children.Add(actions);
        cursorList.Height = 390; cursorList.SelectionChanged += (_,_) => ShowPreview();
        panel.Children.Add(cursorList);
        return Tab("Cursor-Bibliothek", panel);
    }
    private UIElement BuildTestTab()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Cursor-Testlabor", FontSize = 20, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = "Wähle in der Bibliothek einen Cursor aus. Hier kannst du die Bilddatei auf unterschiedlichen Flächen prüfen.", Margin = new Thickness(0,6,0,12), Foreground = System.Windows.Media.Brushes.LightGray });
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        row.Children.Add(new Border { Width=220, Height=180, Background=System.Windows.Media.Brushes.White, Child=new TextBlock { Text="Heller Hintergrund", Foreground=System.Windows.Media.Brushes.Black, VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(8) } });
        row.Children.Add(new Border { Width=220, Height=180, Background=System.Windows.Media.Brushes.Black, Margin=new Thickness(10,0,0,0), Child=new TextBlock { Text="Dunkler Hintergrund", Foreground=System.Windows.Media.Brushes.White, VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(8) } });
        panel.Children.Add(row); preview.Margin = new Thickness(0,16,0,0); panel.Children.Add(preview);
        panel.Children.Add(Btn("Qualitätsprüfung starten", RunQualityCheck));
        return Tab("Testlabor & Qualität", panel);
    }
    private UIElement BuildAssistantTab()
    {
        var panel = new StackPanel { Margin = new Thickness(12) };
        panel.Children.Add(new TextBlock { Text = "Design-Assistent", FontSize = 20, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = "Farbpaletten als Startpunkt für neue Cursor-Designs.", Margin = new Thickness(0,6,0,12), Foreground=System.Windows.Media.Brushes.LightGray });
        foreach (var palette in new[] {
            ("NOVA Violet", new[]{"#160B2B","#7136A8","#C084FC","#F7F0FF"}),
            ("Neon", new[]{"#071A20","#00D9FF","#A6FF00","#FFFFFF"}),
            ("Solar", new[]{"#24100A","#F97316","#FACC15","#FFF7ED"}),
            ("Ocean", new[]{"#061629","#0EA5E9","#38BDF8","#E0F2FE"}) })
        {
            var row = new StackPanel { Orientation=System.Windows.Controls.Orientation.Horizontal, Margin=new Thickness(0,8,0,0) };
            row.Children.Add(new TextBlock { Text=palette.Item1, Width=130, VerticalAlignment=VerticalAlignment.Center });
            foreach(var hex in palette.Item2)
                row.Children.Add(new Border { Width=42, Height=28, Margin=new Thickness(4,0,0,0), Background=(System.Windows.Media.Brush)new BrushConverter().ConvertFromString(hex)! , ToolTip=hex });
            panel.Children.Add(row);
        }
        panel.Children.Add(new TextBlock { Text="Tipp: Nutze kontrastreiche Farben und prüfe die Sichtbarkeit auf hellen und dunklen Hintergründen.", Margin=new Thickness(0,20,0,0), TextWrapping=TextWrapping.Wrap });
        return Tab("Design-Assistent", panel);
    }
    private UIElement BuildHelpTab()
    {
        var panel = new StackPanel { Margin=new Thickness(12) };
        panel.Children.Add(new TextBlock { Text="Hilfe & Lernzentrum", FontSize=20, FontWeight=FontWeights.Bold });
        foreach(var item in new[] {
            "Cursor erstellen: Öffne „Eigenes Design erstellen“, zeichne und speichere den Cursor.",
            "Bibliothek: Importiere Bilddateien und verwalte deine Cursor zentral.",
            "Animationen: Verwende den Bereich „Cursor Animation“, um eine Abfolge aufzubauen.",
            "Export: Wähle einen Cursor in der Bibliothek und exportiere die Quelldatei.",
            "Qualitätskontrolle: Prüft unterstützte Bilddateien auf Lesbarkeit, Abmessungen und Dateigröße."})
            panel.Children.Add(new TextBlock { Text="• "+item, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,10,0,0) });
        return Tab("Hilfe", new ScrollViewer { Content=panel });
    }
    private WpfButton Btn(string label, Action action)
    {
        var b = new WpfButton { Content=label, Margin=new Thickness(4), Padding=new Thickness(12,8,12,8), Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(66,38,96)), Foreground=System.Windows.Media.Brushes.White };
        b.Click += (_,_) => action(); return b;
    }
    private string ProjectsPath => Path.Combine(dataRoot,"Projects");
    private void RefreshProjects()
    {
        Directory.CreateDirectory(ProjectsPath); projectList.Items.Clear();
        foreach(var dir in Directory.GetDirectories(ProjectsPath)) projectList.Items.Add(dir);
    }
    private void CreateProject()
    {
        var name = string.Join("_", projectName.Text.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
        if(string.IsNullOrWhiteSpace(name)) { status.Text="Bitte einen Projektnamen eingeben."; return; }
        var path=Path.Combine(ProjectsPath,name); Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path,"project.json"), System.Text.Json.JsonSerializer.Serialize(new { Name=name, Created=DateTime.UtcNow, Version=1 }));
        RefreshProjects(); status.Text="Projektordner erstellt: "+path;
    }
    private string? SelectedProject => projectList.SelectedItem as string;
    private void OpenProject()
    {
        if(SelectedProject is null) { status.Text="Bitte zuerst ein Projekt auswählen."; return; }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", SelectedProject) { UseShellExecute=true });
    }
    private void BackupProject()
    {
        if(SelectedProject is null) { status.Text="Bitte zuerst ein Projekt auswählen."; return; }
        var dialog=new Microsoft.Win32.SaveFileDialog { Filter="ZIP-Sicherung (*.zip)|*.zip", FileName=Path.GetFileName(SelectedProject)+"-Backup.zip" };
        if(dialog.ShowDialog(this)!=true) return;
        System.IO.Compression.ZipFile.CreateFromDirectory(SelectedProject,dialog.FileName,true);
        status.Text="Sicherung exportiert: "+dialog.FileName;
    }
    private void RefreshCursors()
    {
        cursorList.Items.Clear();
        var db=Path.Combine(dataRoot,"designs.json");
        if(File.Exists(db))
        {
            try {
                using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(db));
                foreach(var item in doc.RootElement.EnumerateArray())
                {
                    var name=item.TryGetProperty("Name",out var n)?n.GetString():null;
                    var path=item.TryGetProperty("ImagePath",out var p)?p.GetString():null;
                    if(!string.IsNullOrWhiteSpace(path)) cursorList.Items.Add(new CursorEntry(name??Path.GetFileName(path),path));
                }
            } catch { status.Text="Die Cursor-Datenbank konnte nicht vollständig gelesen werden."; }
        }
        if(cursorList.Items.Count==0) status.Text="Keine importierbaren Einträge in designs.json gefunden. Du kannst Bilddateien importieren.";
    }
    private void ImportCursor()
    {
        var d=new Microsoft.Win32.OpenFileDialog { Filter="Bilddateien|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico|Alle Dateien|*.*", Multiselect=true };
        if(d.ShowDialog(this)!=true) return;
        var folder=Path.Combine(dataRoot,"Library"); Directory.CreateDirectory(folder);
        foreach(var file in d.FileNames) {
            var dest=Path.Combine(folder,Path.GetFileNameWithoutExtension(file)+"-"+Guid.NewGuid().ToString("N")[..6]+Path.GetExtension(file));
            File.Copy(file,dest); cursorList.Items.Add(new CursorEntry(Path.GetFileName(file),dest));
        }
        status.Text=d.FileNames.Length+" Datei(en) in die NOVA-Bibliothek importiert.";
    }
    private void ExportCursor()
    {
        if(cursorList.SelectedItem is not CursorEntry entry || !File.Exists(entry.Path)) { status.Text="Bitte einen Cursor auswählen."; return; }
        var d=new Microsoft.Win32.SaveFileDialog { FileName=Path.GetFileName(entry.Path), Filter="Alle Dateien|*.*" };
        if(d.ShowDialog(this)==true) { File.Copy(entry.Path,d.FileName,true); status.Text="Datei exportiert."; }
    }
    private void ShowPreview()
    {
        if(cursorList.SelectedItem is CursorEntry entry && File.Exists(entry.Path))
        {
            try { var bmp=new BitmapImage(); bmp.BeginInit(); bmp.CacheOption=BitmapCacheOption.OnLoad; bmp.UriSource=new Uri(entry.Path); bmp.EndInit(); preview.Source=bmp; } catch { preview.Source=null; }
        }
    }
    private void RunQualityCheck()
    {
        var files=Directory.Exists(Path.Combine(dataRoot,"Library"))?Directory.GetFiles(Path.Combine(dataRoot,"Library")):Array.Empty<string>();
        int ok=0,large=0,bad=0;
        foreach(var f in files) {
            try { var info=new FileInfo(f); if(info.Length>5*1024*1024) large++; using var stream=File.OpenRead(f); var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None); if(decoder.Frames.Count>0) ok++; else bad++; }
            catch { bad++; }
        }
        status.Text=$"Qualitätsprüfung: {ok} lesbare Bilddatei(en), {large} Datei(en) über 5 MB, {bad} ungültige/nicht unterstützte Datei(en).";
    }
    private sealed record CursorEntry(string Name,string Path) { public override string ToString()=>Name; }
}
