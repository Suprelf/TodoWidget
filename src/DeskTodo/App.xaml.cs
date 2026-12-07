using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DeskTodo.Core;

namespace DeskTodo
{
    public partial class App : System.Windows.Application
    {
        private Mutex? _mutex;
        private System.Windows.Forms.NotifyIcon? _tray;
        private MainWindow? _main;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Only one widget at a time.
            _mutex = new Mutex(true, "DeskTodo.SingleInstance.7c1b", out bool isNew);
            if (!isNew)
            {
                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnUnhandled;

            try
            {
                _main = new MainWindow();
                _main.Show();
                CreateTray();
            }
            catch (Exception ex)
            {
                Log(ex);
                System.Windows.MessageBox.Show("DeskTodo could not start:\n\n" + ex.Message +
                    "\n\nDetails were written to:\n" + LogPath, "DeskTodo");
                Shutdown();
            }
        }

        private void CreateTray()
        {
            try
            {
                System.Drawing.Icon icon;
                try
                {
                    var res = GetResourceStream(new Uri("pack://application:,,,/app.ico"));
                    icon = new System.Drawing.Icon(res.Stream, new System.Drawing.Size(16, 16));
                }
                catch
                {
                    icon = System.Drawing.SystemIcons.Application;
                }

                var menu = new System.Windows.Forms.ContextMenuStrip();
                menu.Items.Add("Add task", null, (_, __) => _main?.AddFromTray());
                menu.Items.Add("Bring to front for a moment", null, (_, __) => _main?.Peek());
                menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, __) => Shutdown());

                _tray = new System.Windows.Forms.NotifyIcon
                {
                    Icon = icon,
                    Text = "DeskTodo",
                    ContextMenuStrip = menu,
                    Visible = true
                };
                _tray.MouseClick += (_, a) =>
                {
                    if (a.Button == System.Windows.Forms.MouseButtons.Left) _main?.Peek();
                };
            }
            catch (Exception ex)
            {
                Log(ex);   // the widget works without a tray icon
            }
        }

        private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log(e.Exception);
            e.Handled = true;   // keep the widget alive; the error is in the log
        }

        internal static string LogPath => Path.Combine(Storage.DefaultFolder, "error.log");

        internal static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Storage.DefaultFolder);
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            _main?.Shutdown();
            base.OnExit(e);
        }
    }
}
