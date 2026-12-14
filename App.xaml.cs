
using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace NOVACursors;

public partial class App : System.Windows.Application
{
    private Forms.NotifyIcon? trayIcon;
    private bool exitRequested;

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        try
        {
            // Die Anwendung bleibt aktiv, wenn das Fenster ausgeblendet wird.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var window = new MainWindow();
            MainWindow = window;

            window.Closing += Window_Closing;

            var iconResource = GetResourceStream(new Uri("pack://application:,,,/Assets/NOVA-AppIcon.ico", UriKind.Absolute));
            if (iconResource == null)
                throw new InvalidOperationException("Assets/NOVA-AppIcon.ico wurde nicht als WPF-Ressource gefunden.");

            using var iconMemory = new MemoryStream();
            using (iconResource.Stream)
                iconResource.Stream.CopyTo(iconMemory);
            iconMemory.Position = 0;
            using var loadedIcon = new System.Drawing.Icon(iconMemory);
            trayIcon = new Forms.NotifyIcon
            {
                Icon = (System.Drawing.Icon)loadedIcon.Clone(),
                Text = "NOVA CURSORS",
                Visible = true
            };

            var menu = new Forms.ContextMenuStrip();

            menu.Items.Add("NOVA CURSORS öffnen", null, (_, _) =>
            {
                ShowMainWindow();
            });

            menu.Items.Add("NOVA CURSORS beenden", null, (_, _) =>
            {
                exitRequested = true;
                Shutdown();
            });

            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += (_, _) => ShowMainWindow();

            window.Show();
        }
        catch (Exception ex)
        {
           System.Windows.MessageBox.Show(
                "NOVA CURSORS konnte nicht gestartet werden.\n\n" +
                ex.Message + "\n\nDetails: " + ex,
                "NOVA CURSORS – Startfehler",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!exitRequested)
        {
            // Das Fenster wird versteckt, NOVA bleibt im Hintergrund.
            e.Cancel = true;
            MainWindow?.Hide();
        }
    }

    private void ShowMainWindow()
    {
        if (MainWindow == null)
            return;

        MainWindow.Show();
        MainWindow.WindowState = WindowState.Normal;
        MainWindow.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (trayIcon != null)
        {
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayIcon = null;
        }

        base.OnExit(e);
    }
}
