using Microsoft.Win32;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NOVACursors;

public partial class MainWindow : Window
{
    private sealed class MusicTrack
    {
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string? Path { get; set; }
        public string FileStatus
        {
            get
            {
                string? resolved = MainWindow.ResolveMusicFile(Path);
                return string.IsNullOrWhiteSpace(resolved) || !File.Exists(resolved)
                    ? "Keine Audiodatei zugewiesen – Datei auswählen"
                    : "Audiodatei bereit";
            }
        }
    }

    private readonly ObservableCollection<MusicTrack> musicTracks = new();
    private readonly MediaPlayer musicPlayer = new();
    private readonly string musicSettingsPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS", "music-playlist.json");
    private readonly string robloxAutoPlayPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS", "music-roblox-autoplay.txt");
    private readonly string repeatCurrentTrackPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NOVA CURSORS", "music-repeat-current-track.txt");
    private readonly DispatcherTimer robloxDetectionTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool robloxWasRunning;
    private bool musicPageInitialized;
    private FileSystemWatcher? musicFolderWatcher;

    private void InitializeMusicFeature()
    {
        MusicTrackList.ItemsSource = musicTracks;
        musicPlayer.Volume = MusicVolumeSlider.Value;
        musicPlayer.MediaEnded += (_, _) =>
        {
            Dispatcher.Invoke(() =>
            {
                if (RepeatCurrentTrackCheckBox?.IsChecked == true)
                    PlaySelectedMusic();
                else
                    PlayNextMusicTrack();
            });
        };
        robloxDetectionTimer.Tick += (_, _) =>
        {
            bool running = Process.GetProcessesByName("RobloxPlayerBeta").Any();
            if (running && !robloxWasRunning && RobloxAutoPlayCheckBox.IsChecked == true)
            {
                if (MusicTrackList.SelectedItem == null && musicTracks.Count > 0)
                    MusicTrackList.SelectedIndex = 0;
                PlaySelectedMusic();
            }
            robloxWasRunning = running;
        };
        LoadMusicPlaylist();
        ScanMusicFolder();
        StartMusicFolderWatcher();
        try
        {
            RobloxAutoPlayCheckBox.IsChecked = File.Exists(robloxAutoPlayPath) &&
                File.ReadAllText(robloxAutoPlayPath).Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        catch { RobloxAutoPlayCheckBox.IsChecked = false; }
        try
        {
            RepeatCurrentTrackCheckBox.IsChecked = File.Exists(repeatCurrentTrackPath) &&
                File.ReadAllText(repeatCurrentTrackPath).Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        catch { RepeatCurrentTrackCheckBox.IsChecked = false; }
        robloxDetectionTimer.Start();
        musicPageInitialized = true;
    }

    private static string? ResolveMusicFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (System.IO.Path.IsPathRooted(path)) return path;
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, path));
    }

    private void LoadMusicPlaylist()
    {
        try
        {
            if (File.Exists(musicSettingsPath))
            {
                var saved = JsonSerializer.Deserialize<MusicTrack[]>(File.ReadAllText(musicSettingsPath));
                if (saved != null)
                    foreach (var track in saved) musicTracks.Add(track);
            }
        }
        catch { musicTracks.Clear(); }

        // Die beiden mitgelieferten Songs werden automatisch zugeordnet.
        // Bereits vom Benutzer ausgewählte Dateien bleiben erhalten.
        AddOrUpdateBundledTrack("It's Just a Burning Memory", "The Caretaker",
            "Assets/Music/Its-Just-a-Burning-Memory.mp3");
        AddOrUpdateBundledTrack("Snowfall", "Øneheart & reidenshi",
            "Assets/Music/Snowfall.mp3");

        // Diese vier alten Song-Karten vollständig entfernen und nicht erneut importieren.
        string[] removedTitles =
        {
            "Close Eyes",
            "Lost Within",
            "Missing You",
            "Resonance"
        };
        foreach (string removedTitle in removedTitles)
        {
            var oldTracks = musicTracks
                .Where(t => string.Equals(t.Title, removedTitle, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var oldTrack in oldTracks)
                musicTracks.Remove(oldTrack);
        }
        SaveMusicPlaylist();
    }

    private string MusicFolderPath => System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Music");

    // Vergleicht den tatsächlichen Dateiinhalt statt nur Dateinamen.
    private static string? GetMusicFileHash(string? path)
    {
        string? resolved = ResolveMusicFile(path);
        if (string.IsNullOrWhiteSpace(resolved) || !File.Exists(resolved)) return null;
        try
        {
            using var stream = File.OpenRead(resolved);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch { return null; }
    }

    private bool IsDuplicateMusicFile(string file, MusicTrack? except = null)
    {
        string? hash = GetMusicFileHash(file);
        if (hash == null) return false;
        foreach (var track in musicTracks)
        {
            if (ReferenceEquals(track, except)) continue;
            if (string.Equals(GetMusicFileHash(track.Path), hash, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void ScanMusicFolder()
    {
        try
        {
            Directory.CreateDirectory(MusicFolderPath);
            string[] supportedExtensions = { ".mp3", ".wav", ".wma" };

            foreach (string file in Directory.EnumerateFiles(MusicFolderPath)
                         .Where(f => supportedExtensions.Contains(System.IO.Path.GetExtension(f),
                             StringComparer.OrdinalIgnoreCase)))
            {
                string fullPath = System.IO.Path.GetFullPath(file);
                string relativePath = System.IO.Path.Combine("Assets", "Music",
                    System.IO.Path.GetFileName(file));
                string title = System.IO.Path.GetFileNameWithoutExtension(file);
                string[] removedLegacySongs =
                {
                    "A Himitsu - Lost Within",
                    "Close Eyes - Slowed + Reverb - DVRST",
                    "Purrple Cat - Missing you",
                    "Resonance - Home"
                };
                if (removedLegacySongs.Contains(title, StringComparer.OrdinalIgnoreCase) ||
                    new[] { "Close Eyes", "Lost Within", "Missing You", "Resonance" }
                        .Contains(title, StringComparer.OrdinalIgnoreCase))
                    continue;

                if (IsDuplicateMusicFile(fullPath))
                    continue; // Zweite identische Datei nicht als Song aufnehmen.

                var existingByPath = musicTracks.FirstOrDefault(t =>
                {
                    string? resolved = ResolveMusicFile(t.Path);
                    return !string.IsNullOrWhiteSpace(resolved) &&
                           string.Equals(System.IO.Path.GetFullPath(resolved), fullPath,
                               StringComparison.OrdinalIgnoreCase);
                });

                if (existingByPath != null)
                    continue;

                // If a prepared playlist entry has the same title, attach the file to it.
                var existingByTitle = musicTracks.FirstOrDefault(t =>
                    string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase));

                if (existingByTitle != null)
                {
                    existingByTitle.Path = relativePath;
                    if (string.IsNullOrWhiteSpace(existingByTitle.Artist) ||
                        existingByTitle.Artist == "Eigene Datei")
                        existingByTitle.Artist = "Aus Musikordner";
                }
                else
                {
                    musicTracks.Add(new MusicTrack
                    {
                        Title = title,
                        Artist = "Aus Musikordner",
                        Path = relativePath
                    });
                }
            }

            RefreshMusicList();
            SaveMusicPlaylist();
        }
        catch (Exception ex)
        {
            if (MusicStatusText != null)
                MusicStatusText.Text = "Musikordner konnte nicht eingelesen werden: " + ex.Message;
        }
    }

    private void StartMusicFolderWatcher()
    {
        try
        {
            Directory.CreateDirectory(MusicFolderPath);
            musicFolderWatcher?.Dispose();
            musicFolderWatcher = new FileSystemWatcher(MusicFolderPath)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };

            FileSystemEventHandler changed = (_, _) =>
                Dispatcher.BeginInvoke(new Action(ScanMusicFolder));
            RenamedEventHandler renamed = (_, _) =>
                Dispatcher.BeginInvoke(new Action(ScanMusicFolder));

            musicFolderWatcher.Created += changed;
            musicFolderWatcher.Changed += changed;
            musicFolderWatcher.Renamed += renamed;
        }
        catch (Exception ex)
        {
            if (MusicStatusText != null)
                MusicStatusText.Text = "Musikordner-Überwachung konnte nicht gestartet werden: " + ex.Message;
        }
    }

    private void AddDefaultTrackIfMissing(string title, string artist)
    {
        if (!musicTracks.Any(t => string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase)))
            musicTracks.Add(new MusicTrack { Title = title, Artist = artist });
    }

    private void AddOrUpdateBundledTrack(string title, string artist, string relativePath)
    {
        var existing = musicTracks.FirstOrDefault(t =>
            string.Equals(t.Title, title, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            musicTracks.Insert(title == "It's Just a Burning Memory" ? 0 : Math.Min(1, musicTracks.Count),
                new MusicTrack { Title = title, Artist = artist, Path = relativePath });
        }
        else
        {
            existing.Artist = artist;
            if (string.IsNullOrWhiteSpace(existing.Path) || !File.Exists(ResolveMusicFile(existing.Path)!))
                existing.Path = relativePath;
        }
    }

    private void SaveMusicPlaylist()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(musicSettingsPath)!);
            File.WriteAllText(musicSettingsPath,
                JsonSerializer.Serialize(musicTracks, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { MusicStatusText.Text = "Playlist konnte nicht gespeichert werden: " + ex.Message; }
    }

    private void ShowMusic_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Visible;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Collapsed;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ClickLabTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        CursorAnimationTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        ApplyButton.Visibility = Visibility.Collapsed;
        SelectionTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        EditorTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40, 24, 63));
        MusicTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(113, 54, 168));
        if (!musicPageInitialized) InitializeMusicFeature();
    }

    private void MusicTrackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MusicTrackList.SelectedItem is MusicTrack track)
            NowPlayingText.Text = track.Title + "\n" + track.Artist;
    }

    private MusicTrack? SelectedMusicTrack => MusicTrackList.SelectedItem as MusicTrack;

    private void MusicAssignFile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedMusicTrack == null)
        {
            MusicStatusText.Text = "Wähle zuerst einen Song aus der Liste aus.";
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Audiodatei für diesen Song auswählen",
            Filter = "Audiodateien|*.mp3;*.wav;*.wma|Alle Dateien|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            SelectedMusicTrack.Path = dialog.FileName;
            RefreshMusicList();
            SaveMusicPlaylist();
            MusicStatusText.Text = "Audiodatei zugewiesen: " + System.IO.Path.GetFileName(dialog.FileName);
        }
    }

    private void MusicImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Musikdateien importieren",
            Filter = "Audiodateien|*.mp3;*.wav;*.wma|Alle Dateien|*.*",
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            int imported = 0;
            int duplicates = 0;
            foreach (string file in dialog.FileNames)
            {
                if (IsDuplicateMusicFile(file))
                {
                    duplicates++;
                    continue;
                }

                musicTracks.Add(new MusicTrack
                {
                    Title = System.IO.Path.GetFileNameWithoutExtension(file),
                    Artist = "Eigene Datei",
                    Path = file
                });
                imported++;
            }
            RefreshMusicList();
            SaveMusicPlaylist();
            MusicStatusText.Text = duplicates > 0
                ? $"{imported} Song(s) importiert. {duplicates} Duplikat(e) automatisch übersprungen."
                : $"{imported} Song(s) importiert.";
        }
    }

    private void MusicDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not MusicTrack track) return;

        if (ReferenceEquals(MusicTrackList.SelectedItem, track))
        {
            musicPlayer.Stop();
            NowPlayingText.Text = "Kein Song ausgewählt";
        }

        musicTracks.Remove(track);
        RefreshMusicList();
        SaveMusicPlaylist();
        MusicStatusText.Text = $"\"{track.Title}\" aus der NOVA-Playlist entfernt. Die Originaldatei bleibt erhalten.";
    }

    private void MusicPlay_Click(object sender, RoutedEventArgs e) => PlaySelectedMusic();

    private void PlaySelectedMusic()
    {
        if (SelectedMusicTrack == null)
        {
            MusicStatusText.Text = "Wähle zuerst einen Song aus.";
            return;
        }
        string? audioFile = ResolveMusicFile(SelectedMusicTrack.Path);
        if (string.IsNullOrWhiteSpace(audioFile) || !File.Exists(audioFile))
        {
            MusicStatusText.Text = "Für diesen Titel ist noch keine Audiodatei hinterlegt. Klicke auf 'Audiodatei für Song auswählen'.";
            return;
        }
        try
        {
            musicPlayer.Stop();
            musicPlayer.Open(new Uri(audioFile, UriKind.Absolute));
            musicPlayer.Volume = MusicVolumeSlider.Value;
            musicPlayer.Play();
            MusicStatusText.Text = "Wird abgespielt – auch während Roblox im Vordergrund ist.";
        }
        catch (Exception ex) { MusicStatusText.Text = "Wiedergabe fehlgeschlagen: " + ex.Message; }
    }

    private void MusicPause_Click(object sender, RoutedEventArgs e) { musicPlayer.Pause(); MusicStatusText.Text = "Pausiert."; }
    private void MusicStop_Click(object sender, RoutedEventArgs e) { musicPlayer.Stop(); MusicStatusText.Text = "Wiedergabe gestoppt."; }
    private void MusicVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (musicPlayer != null) musicPlayer.Volume = e.NewValue;
    }

    private void PlayNextMusicTrack()
    {
        if (musicTracks.Count == 0) return;
        int next = (MusicTrackList.SelectedIndex + 1 + musicTracks.Count) % musicTracks.Count;
        MusicTrackList.SelectedIndex = next;
        PlaySelectedMusic();
    }

    private void MusicNext_Click(object sender, RoutedEventArgs e) => PlayNextMusicTrack();

    private void MusicPrevious_Click(object sender, RoutedEventArgs e)
    {
        if (musicTracks.Count == 0) return;
        int previous = (MusicTrackList.SelectedIndex - 1 + musicTracks.Count) % musicTracks.Count;
        MusicTrackList.SelectedIndex = previous;
        PlaySelectedMusic();
    }

    private void RefreshMusicList()
    {
        int index = MusicTrackList.SelectedIndex;
        MusicTrackList.Items.Refresh();
        if (index >= 0 && index < musicTracks.Count) MusicTrackList.SelectedIndex = index;
    }


    private void RepeatCurrentTrack_Changed(object sender, RoutedEventArgs e)
    {
        if (RepeatCurrentTrackCheckBox == null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(repeatCurrentTrackPath)!);
            File.WriteAllText(repeatCurrentTrackPath,
                RepeatCurrentTrackCheckBox.IsChecked == true ? "true" : "false");
        }
        catch (Exception ex)
        {
            MusicStatusText.Text = "Wiederholungs-Einstellung konnte nicht gespeichert werden: " + ex.Message;
            return;
        }

        if (MusicStatusText != null)
            MusicStatusText.Text = RepeatCurrentTrackCheckBox.IsChecked == true
                ? "Endloswiederholung für den aktuellen Song ist aktiviert."
                : "Endloswiederholung ist deaktiviert – danach folgt der nächste Song.";
    }

    private void RobloxAutoPlay_Changed(object sender, RoutedEventArgs e)
    {
        if (RobloxAutoPlayCheckBox == null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(robloxAutoPlayPath)!);
            File.WriteAllText(robloxAutoPlayPath, RobloxAutoPlayCheckBox.IsChecked == true ? "true" : "false");
        }
        catch { }
        if (MusicStatusText != null)
            MusicStatusText.Text = RobloxAutoPlayCheckBox.IsChecked == true
                ? "Autostart ist aktiviert: Musik startet, wenn Roblox geöffnet wird."
                : "Autostart für Roblox ist deaktiviert.";
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            robloxDetectionTimer.Stop();
            musicFolderWatcher?.Dispose();
            musicPlayer.Stop();
            musicPlayer.Close();
        }
        catch { }
    }
}
