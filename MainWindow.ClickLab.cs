using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NOVACursors;

public partial class MainWindow
{
    private DispatcherTimer? clickLabCountdownTimer;
    private DispatcherTimer? clickLabPointTimer;
    private Ellipse? clickLabTarget;
    private int clickLabCountdown, clickLabHits, clickLabMisses, clickLabGoal = 20;
    private bool clickLabRunning;
    private static readonly Random clickLabRandom = new();

    private void ShowClickLab_Click(object sender, RoutedEventArgs e)
    {
                DashboardViewHost.Visibility = Visibility.Collapsed;
SelectionView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Collapsed;
        BackgroundDesignView.Visibility = Visibility.Collapsed;
        MusicView.Visibility = Visibility.Collapsed;
        CursorAnimationView.Visibility = Visibility.Collapsed;
        ClickLabView.Visibility = Visibility.Visible;
        DreamixAIView.Visibility = Visibility.Collapsed;
        ApplyButton.Visibility = Visibility.Collapsed;
        SelectionTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40,24,63));
        EditorTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40,24,63));
        BackgroundDesignTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40,24,63));
        MusicTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40,24,63));
        CursorAnimationTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(40,24,63));
        ClickLabTabButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(113,54,168));
        UpdateClickLabSettingsText();
    }

    private void ClickLabSizeSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateClickLabSettingsText();
        if (clickLabRunning && clickLabTarget != null)
        {
            clickLabTarget.Width = ClickLabSizeSlider.Value;
            clickLabTarget.Height = ClickLabSizeSlider.Value;
            PlaceClickLabTarget();
        }
    }

    private void ClickLabSpeedSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateClickLabSettingsText();
        if (clickLabRunning && clickLabPointTimer != null)
            clickLabPointTimer.Interval = TimeSpan.FromSeconds(ClickLabSpeedSlider.Value);
    }

    private void UpdateClickLabSettingsText()
    {
        if (ClickLabSizeText != null) ClickLabSizeText.Text = $"{(int)ClickLabSizeSlider.Value} px";
        if (ClickLabSpeedText != null) ClickLabSpeedText.Text = $"{ClickLabSpeedSlider.Value:0.0} Sekunden";
    }

    private void ClickLabStart_Click(object sender, RoutedEventArgs e)
    {
        StopClickLabTimers();
        if (!int.TryParse(ClickLabGoalBox.Text, out clickLabGoal) || clickLabGoal < 1 || clickLabGoal > 1000)
        {
            ClickLabStatusText.Text = "Bitte gib eine Trefferzahl zwischen 1 und 1000 ein.";
            clickLabGoal = 20;
            return;
        }
        clickLabHits = clickLabMisses = 0;
        clickLabRunning = false;
        ClickLabCanvas.Children.Clear(); clickLabTarget = null;
        ClickLabInstructionText.Text = "Mach dich bereit!";
        ClickLabCountdownText.Text = "3";
        ClickLabStatusText.Text = "Die Runde beginnt gleich …";
        ClickLabStartButton.IsEnabled = false;
        UpdateClickLabScore();
        clickLabCountdown = 3;
        clickLabCountdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clickLabCountdownTimer.Tick += ClickLabCountdown_Tick;
        clickLabCountdownTimer.Start();
    }

    private void ClickLabCountdown_Tick(object? sender, EventArgs e)
    {
        if (clickLabCountdown > 1) { clickLabCountdown--; ClickLabCountdownText.Text = clickLabCountdown.ToString(); return; }
        clickLabCountdownTimer?.Stop();
        ClickLabCountdownText.Text = "START!";
        ClickLabInstructionText.Text = "Klicke den violetten Punkt, bevor er verschwindet!";
        clickLabRunning = true;
        SpawnClickLabTarget();
        clickLabPointTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(ClickLabSpeedSlider.Value) };
        clickLabPointTimer.Tick += ClickLabPointTimer_Tick;
        clickLabPointTimer.Start();
        ClickLabStatusText.Text = "Los geht's!";
    }

    private void SpawnClickLabTarget()
    {
        if (!clickLabRunning) return;
        ClickLabCanvas.UpdateLayout();
        double size = ClickLabSizeSlider.Value;
        if (ClickLabCanvas.ActualWidth < size + 8 || ClickLabCanvas.ActualHeight < size + 8) return;
        if (clickLabTarget != null) ClickLabCanvas.Children.Remove(clickLabTarget);
        clickLabTarget = new Ellipse { Width=size, Height=size, Fill=new SolidColorBrush(System.Windows.Media.Color.FromRgb(192,132,252)), Stroke=System.Windows.Media.Brushes.White, StrokeThickness=2, Cursor=System.Windows.Input.Cursors.Hand, ToolTip="Punkt anklicken" };
        clickLabTarget.MouseLeftButtonDown += ClickLabTarget_Click;
        ClickLabCanvas.Children.Add(clickLabTarget);
        PlaceClickLabTarget();
    }

    private void PlaceClickLabTarget()
    {
        if (clickLabTarget == null) return;
        double maxX=Math.Max(0,ClickLabCanvas.ActualWidth-clickLabTarget.Width), maxY=Math.Max(0,ClickLabCanvas.ActualHeight-clickLabTarget.Height);
        Canvas.SetLeft(clickLabTarget,clickLabRandom.NextDouble()*maxX);
        Canvas.SetTop(clickLabTarget,clickLabRandom.NextDouble()*maxY);
    }

    private void ClickLabTarget_Click(object sender, MouseButtonEventArgs e)
    {
        if (!clickLabRunning || sender != clickLabTarget) return;
        e.Handled=true; clickLabHits++;
        // Nach jedem Treffer beginnt die Zeit bis zum Verschwinden von vorn.
        if (clickLabPointTimer != null)
        {
            clickLabPointTimer.Stop();
            clickLabPointTimer.Interval = TimeSpan.FromSeconds(ClickLabSpeedSlider.Value);
            clickLabPointTimer.Start();
        }
        if (clickLabHits >= clickLabGoal) { FinishClickLab(true); return; }
        SpawnClickLabTarget(); UpdateClickLabScore();
    }

    private void ClickLabCanvas_Click(object sender, MouseButtonEventArgs e)
    {
        if (!clickLabRunning) return;
        clickLabMisses++; UpdateClickLabScore();
    }

    private void ClickLabPointTimer_Tick(object? sender, EventArgs e)
    {
        if (!clickLabRunning) return;
        clickLabMisses++; SpawnClickLabTarget(); UpdateClickLabScore();
    }

    private void UpdateClickLabScore()
    {
        int attempts=clickLabHits+clickLabMisses;
        double accuracy=attempts==0?0:(double)clickLabHits/attempts*100;
        ClickLabAccuracyText.Text=$"{accuracy:0.#} %";
        ClickLabScoreText.Text=$"{clickLabHits} / {clickLabGoal} Treffer";
    }

    private void FinishClickLab(bool completed)
    {
        clickLabRunning=false; StopClickLabTimers();
        if (clickLabTarget!=null) { ClickLabCanvas.Children.Remove(clickLabTarget); clickLabTarget=null; }
        ClickLabStartButton.IsEnabled=true;
        ClickLabCountdownText.Text=completed?"GESCHAFFT!":"ENDE";
        ClickLabInstructionText.Text=completed?"Du hast alle Punkte getroffen!":"Die Runde wurde beendet.";
        UpdateClickLabScore();
        ClickLabStatusText.Text=completed?$"Fertig! Deine Trefferquote: {ClickLabAccuracyText.Text}":"Runde beendet.";
    }

    private void StopClickLabTimers()
    {
        if (clickLabCountdownTimer!=null) { clickLabCountdownTimer.Stop(); clickLabCountdownTimer.Tick-=ClickLabCountdown_Tick; clickLabCountdownTimer=null; }
        if (clickLabPointTimer!=null) { clickLabPointTimer.Stop(); clickLabPointTimer.Tick-=ClickLabPointTimer_Tick; clickLabPointTimer=null; }
    }
}
