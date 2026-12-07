using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DeskTodo.Core;
using Microsoft.Win32;

namespace DeskTodo
{
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

        private static readonly Brush HoverBrush = Frozen(Color.FromArgb(0x24, 255, 255, 255));
        private static readonly Brush DimText = Frozen(Color.FromArgb(0xB0, 255, 255, 255));
        private static readonly Brush LineBrush = Frozen(Color.FromArgb(0x66, 255, 255, 255));
        private static readonly Brush WarnBrush = Frozen(Color.FromRgb(0xFF, 0xB3, 0xA6));
        private static readonly Brush CheckBorder = Frozen(Color.FromArgb(0xE6, 255, 255, 255));
        private static readonly Brush CheckEmpty = Frozen(Color.FromArgb(0x18, 255, 255, 255));
        private static readonly Brush CheckFilled = Frozen(Color.FromArgb(0x60, 255, 255, 255));
        private static readonly Brush ChipOff = Frozen(Color.FromArgb(0x22, 255, 255, 255));
        private static readonly Brush ChipOn = Frozen(Color.FromArgb(0x70, 255, 255, 255));
        private static readonly Brush NearClear = Frozen(Color.FromArgb(0x01, 0, 0, 0));    // invisible, but still takes clicks
        private static readonly Brush PanelGlass = Frozen(Color.FromArgb(0x38, 0, 0, 0));
        private static readonly Brush PanelPlain = Frozen(Color.FromArgb(0x78, 0, 0, 0));

        private const double BaseFontSize = 15;
        private double _scale = 1;

        private readonly string _dataPath = Storage.DefaultPath;
        private Store _store;
        private DesktopPin? _pin;

        private readonly Style _iconBtn;
        private readonly Style _chip;
        private readonly FontFamily _iconFont;
        private readonly FontFamily _menuFont = new FontFamily("Segoe UI");

        private readonly DispatcherTimer _watchTimer;     // new day? new wallpaper?
        private readonly DispatcherTimer _glassTimer;     // delayed glass refresh after a system change

        private bool _showHistory;
        private DateTime _today = DateTime.Today;
        private string _wallpaperSignature = "";
        private Rect _lastWorkArea;

        // Add / edit form state
        private TaskItem? _editItem;
        private TaskItem? _editParent;
        private DateTime? _editDate;
        private bool _calendarBusy;

        public MainWindow()
        {
            InitializeComponent();

            _iconBtn = (Style)FindResource("IconBtn");
            _chip = (Style)FindResource("Chip");
            _iconFont = (FontFamily)FindResource("IconFont");

            _store = Storage.Load(_dataPath);


            _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _watchTimer.Tick += (_, __) => Watch();
            _watchTimer.Start();

            _glassTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _glassTimer.Tick += (_, __) => { _glassTimer.Stop(); ApplyAll(); };

            Root.SizeChanged += (_, __) => UpdateClip();
            SystemEvents.UserPreferenceChanged += OnSystemChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            ApplyLayout();
            ApplyBackground();
            Render();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _pin = new DesktopPin(this, _store.Settings.AlwaysOnTop);
            _pin.Attach();
            UpdateGlass();
        }

        // ------------------------------------------------------------------ placement and glass

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static Effect Shadow(double blur, double depth, double opacity)
        {
            var fx = new DropShadowEffect { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity, Color = Colors.Black };
            fx.Freeze();
            return fx;
        }

        private bool IsGlass => string.Equals(_store.Settings.Background, "glass", StringComparison.OrdinalIgnoreCase);

        /// <summary>Glass pane, or no background with a stronger shadow under the text.</summary>
        private void ApplyBackground()
        {
            bool glass = IsGlass;
            GlassLayer.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
            Rim.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;

            // A fully transparent window lets clicks fall through to the desktop; an almost-clear fill keeps rows clickable.
            Root.Background = NearClear;

            if (glass)
            {
                HeaderRow.Effect = Shadow(4, 1, 0.6);
                ListPanel.Effect = Shadow(4, 1, 0.6);
                ContentPanel.Effect = null;
            }
            else
            {
                HeaderRow.Effect = Shadow(4, 1, 0.95);
                ListPanel.Effect = Shadow(4, 1, 0.95);
                ContentPanel.Effect = Shadow(10, 0, 0.55);       // soft dark halo around every letter
            }
            EditorPanel.Background = glass ? PanelGlass : PanelPlain;
            SettingsPanel.Background = glass ? PanelGlass : PanelPlain;
        }

        private void ApplyAll()
        {
            ApplyLayout();
            ApplyBackground();
            UpdateGlass();
        }

        private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);

        /// <summary>Top right corner of the work area (the screen minus the taskbar).</summary>
        private void ApplyLayout()
        {
            var s = _store.Settings;
            var wa = SystemParameters.WorkArea;
            _lastWorkArea = wa;

            // Everything inside is drawn at the normal size and then scaled, so icons, buttons,
            // checkboxes and spacing grow together with the text.
            _scale = Clamp(s.FontSize, 10, 24) / BaseFontSize;
            ContentPanel.LayoutTransform = Math.Abs(_scale - 1) < 0.001 ? Transform.Identity : new ScaleTransform(_scale, _scale);
            TextOptions.SetTextFormattingMode(this, Math.Abs(_scale - 1) < 0.001 ? TextFormattingMode.Display : TextFormattingMode.Ideal);

            Width = Clamp(s.Width * _scale, 240, Math.Max(240, wa.Width - 40));
            Left = wa.Right - Width - Math.Max(0, s.MarginRight);
            Top = wa.Top + Math.Max(0, s.MarginTop);
            MaxHeight = Math.Max(200, wa.Height - Math.Max(0, s.MarginTop) - 16);
            Rim.CornerRadius = new CornerRadius(Clamp(s.CornerRadius, 0, 40) * _scale);
            UpdateClip();
        }

        private void UpdateClip()
        {
            double r = Clamp(_store.Settings.CornerRadius, 0, 40) * _scale;
            if (Root.ActualWidth <= 0 || Root.ActualHeight <= 0) return;
            var g = new RectangleGeometry(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight), r, r);
            g.Freeze();
            GlassLayer.Clip = g;
        }

        /// <summary>Re-reads the wallpaper and rebuilds the blurred strip behind the widget.</summary>
        private void UpdateGlass()
        {
            if (!IsGlass)
            {
                GlassImage.Source = null;      // no wallpaper kept in memory when the glass is off
                _wallpaperSignature = "";
                return;
            }
            try
            {
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget == null) return;
                double scale = source.CompositionTarget.TransformToDevice.M11;
                if (scale <= 0) scale = 1;

                int x = (int)Math.Round(Left * scale);
                int y = (int)Math.Round(Top * scale);
                int w = Math.Max(1, (int)Math.Round(Width * scale));
                int h = Math.Max(1, (int)Math.Round(MaxHeight * scale));
                int screenW = (int)Math.Round(SystemParameters.PrimaryScreenWidth * scale);
                int screenH = (int)Math.Round(SystemParameters.PrimaryScreenHeight * scale);
                int blur = (int)Math.Round(Clamp(_store.Settings.BlurRadius, 0, 80) * scale);

                var glass = Glass.Build(x, y, w, h, screenW, screenH, blur, 96.0 * scale);
                if (glass == null)
                {
                    GlassImage.Source = null;
                    GlassFallback.Visibility = Visibility.Visible;
                    DimLayer.Opacity = 0.1;
                }
                else
                {
                    GlassImage.Source = glass.Image;
                    GlassImage.Width = w / scale;
                    GlassImage.Height = h / scale;
                    GlassFallback.Visibility = Visibility.Collapsed;
                    DimLayer.Opacity = Blur.DimFor(glass.Brightness, _store.Settings.ExtraDim);
                }
                _wallpaperSignature = Glass.Signature();
            }
            catch (Exception ex)
            {
                App.Log(ex);
            }
        }

        private void Watch()
        {
            if (DateTime.Today != _today)
            {
                _today = DateTime.Today;
                Render();                               // "Tomorrow" became "Today"
            }
            if (SystemParameters.WorkArea != _lastWorkArea)
            {
                ApplyAll();
            }
            else if (IsGlass && Glass.Signature() != _wallpaperSignature)
            {
                UpdateGlass();
            }
        }

        private void OnSystemChanged(object sender, UserPreferenceChangedEventArgs e) =>
            Dispatcher.BeginInvoke(new Action(() => { _glassTimer.Stop(); _glassTimer.Start(); }));

        private void OnDisplayChanged(object? sender, EventArgs e) =>
            Dispatcher.BeginInvoke(new Action(() => { _glassTimer.Stop(); _glassTimer.Start(); }));

        // ------------------------------------------------------------------ data

        private void Save()
        {
            try { Storage.Save(_dataPath, _store); }
            catch (Exception ex) { App.Log(ex); }
        }

        internal void Shutdown()
        {
            SystemEvents.UserPreferenceChanged -= OnSystemChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            _watchTimer.Stop();
            _pin?.Dispose();
            Save();
        }

        internal void Peek() => _pin?.Peek();

        internal void AddFromTray()
        {
            Peek();
            ShowEditor(null, null, null);
        }

        // ------------------------------------------------------------------ drawing the list

        private void Render()
        {
            ListPanel.Children.Clear();
            if (_showHistory)
            {
                HeaderTitle.Text = "History";
                HistoryBtn.Content = "";          // back arrow
                HistoryBtn.ToolTip = "Back to tasks";
                RenderHistory();
            }
            else
            {
                HeaderTitle.Text = DateTime.Now.ToString("dddd, d MMMM", En);
                HistoryBtn.Content = "";
                HistoryBtn.ToolTip = "History";
                RenderTasks();
            }
        }

        private void RenderTasks()
        {
            foreach (var section in TaskLogic.BuildSections(_store.Tasks, DateTime.Today))
            {
                ListPanel.Children.Add(BuildSectionHeader(section));
                foreach (var item in section.Items) AddRows(item, 0, section);
            }

            int finished = _store.Tasks.Count(t => t.Done);
            if (finished > 0)
            {
                var hide = new Button
                {
                    Style = _chip,
                    Content = "Hide completed (" + finished + ")",
                    ToolTip = "Move ticked tasks to history",
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(2, 12, 0, 0)
                };
                hide.Click += (_, __) => HideCompleted();
                ListPanel.Children.Add(hide);
            }

            if (_store.Tasks.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "No tasks yet. Press + to add one.",
                    Foreground = DimText,
                    FontStyle = FontStyles.Italic,
                    Margin = new Thickness(4, 2, 4, 4),
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        private void AddRows(TaskItem item, int depth, TaskSection section)
        {
            ListPanel.Children.Add(BuildRow(item, depth, section));
            if (item.Collapsed) return;
            foreach (var sub in item.Subtasks) AddRows(sub, depth + 1, section);
        }

        private Button IconButton(string glyph, double size, double fontSize, string tip)
        {
            return new Button
            {
                Style = _iconBtn,
                Content = glyph,
                Width = size,
                Height = size,
                FontSize = fontSize,
                ToolTip = tip
            };
        }

        /// <summary>"──── LONG TERM TASKS ──── +"</summary>
        private UIElement BuildSectionHeader(TaskSection section)
        {
            var grid = new Grid { Margin = new Thickness(2, 8, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });

            bool overdue = section.Kind == SectionKind.Overdue;
            Brush color = overdue ? WarnBrush : Brushes.White;

            var left = new Border { Height = 1, Background = LineBrush, VerticalAlignment = VerticalAlignment.Center };
            var right = new Border { Height = 1, Background = LineBrush, VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock
            {
                Text = section.Title.ToUpperInvariant(),
                FontSize = Math.Max(9, FontSize - 2),
                FontWeight = FontWeights.SemiBold,
                Foreground = color,
                Opacity = 0.9,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(title, 1);
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(title);
            grid.Children.Add(right);

            if (!overdue)
            {
                var date = section.Date;
                var add = IconButton("", 20, 10, "Add task here");
                add.Opacity = 0.75;
                add.HorizontalAlignment = HorizontalAlignment.Right;
                add.Click += (_, __) => ShowEditor(null, null, date);
                Grid.SetColumn(add, 3);
                grid.Children.Add(add);
            }
            return grid;
        }

        /// <summary>One task line: [▸] [☐] text … [+] [✎] [−]</summary>
        private UIElement BuildRow(TaskItem item, int depth, TaskSection section)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // expand / collapse
            if (item.Subtasks.Count > 0)
            {
                var chevron = IconButton(item.Collapsed ? "" : "", 16, 8,
                    item.Collapsed ? "Show subtasks" : "Hide subtasks");
                chevron.VerticalAlignment = VerticalAlignment.Top;
                chevron.Margin = new Thickness(0, 3, 0, 0);
                chevron.Click += (_, __) => { item.Collapsed = !item.Collapsed; Save(); Render(); };
                Grid.SetColumn(chevron, 0);
                grid.Children.Add(chevron);
            }

            // checkbox
            var check = BuildCheck(item.Done);
            check.MouseLeftButtonUp += (_, e) => { e.Handled = true; Toggle(item); };
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);

            // text (+ link mark, + subtask progress)
            string? url = TaskLogic.ExtractUrl(item);
            var text = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(5, 3, 4, 3)
            };
            var run = new Run(item.Text);
            if (item.Done)
            {
                run.TextDecorations = TextDecorations.Strikethrough;
                text.Opacity = 0.5;
            }
            else if (url != null)
            {
                run.TextDecorations = TextDecorations.Underline;
            }
            text.Inlines.Add(run);
            if (url != null)
            {
                text.Inlines.Add(new Run("  "));
                text.Inlines.Add(new Run("")
                {
                    FontFamily = _iconFont,
                    FontSize = Math.Max(8, FontSize - 3),
                    Foreground = DimText,
                    BaselineAlignment = BaselineAlignment.Center
                });
                text.Cursor = Cursors.Hand;
                text.ToolTip = url;
                text.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenUrl(url); };
            }
            var (doneCount, total) = TaskLogic.Progress(item);
            if (total > 0)
            {
                text.Inlines.Add(new Run("   " + doneCount + "/" + total)
                {
                    FontSize = Math.Max(8, FontSize - 2.5),
                    Foreground = DimText
                });
            }
            Grid.SetColumn(text, 2);
            grid.Children.Add(text);

            // date label: for overdue tasks, and for subtasks that have their own deadline
            var deadline = item.DeadlineDate;
            if (deadline != null && !item.Done && (depth > 0 || section.Kind == SectionKind.Overdue))
            {
                bool late = deadline.Value < DateTime.Today;
                var label = new TextBlock
                {
                    Text = TaskLogic.FormatShortDate(deadline.Value),
                    FontSize = Math.Max(8, FontSize - 2.5),
                    Foreground = late ? WarnBrush : DimText,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(2, 5, 4, 0)
                };
                Grid.SetColumn(label, 3);
                grid.Children.Add(label);
            }

            // buttons
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            var addSub = IconButton("", 22, 11, "Add subtask");
            var edit = IconButton("", 22, 11, "Edit");
            var remove = IconButton("", 22, 11, item.Done ? "Hide (move to history)" : "Remove");
            addSub.Visibility = Visibility.Hidden;
            edit.Visibility = Visibility.Hidden;
            remove.Opacity = 0.55;
            addSub.Click += (_, __) => ShowEditor(null, item, null);
            edit.Click += (_, __) => ShowEditor(item, null, null);
            remove.Click += (_, __) => RemoveTask(item);
            buttons.Children.Add(addSub);
            buttons.Children.Add(edit);
            buttons.Children.Add(remove);
            Grid.SetColumn(buttons, 4);
            grid.Children.Add(buttons);

            var row = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(1, 1, 1, 1),
                Margin = new Thickness(depth * 16, 0, 0, 0),
                Child = grid
            };
            row.MouseEnter += (_, __) =>
            {
                row.Background = HoverBrush;
                addSub.Visibility = Visibility.Visible;
                edit.Visibility = Visibility.Visible;
                remove.Opacity = 1;
            };
            row.MouseLeave += (_, __) =>
            {
                row.Background = Brushes.Transparent;
                addSub.Visibility = Visibility.Hidden;
                edit.Visibility = Visibility.Hidden;
                remove.Opacity = 0.55;
            };

            var menu = NewMenu();
            menu.Items.Add(MenuEntry(item.Done ? "Mark as not done" : "Mark as done", () => Toggle(item)));
            menu.Items.Add(MenuEntry("Edit", () => ShowEditor(item, null, null)));
            menu.Items.Add(MenuEntry("Add subtask", () => ShowEditor(null, item, null)));
            if (url != null) menu.Items.Add(MenuEntry("Open link", () => OpenUrl(url)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(item.Done ? "Hide (move to history)" : "Remove", () => RemoveTask(item)));
            row.ContextMenu = menu;

            return row;
        }

        private FrameworkElement BuildCheck(bool done)
        {
            var box = new Border
            {
                Width = 17,
                Height = 17,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1.5),
                BorderBrush = CheckBorder,
                Background = done ? CheckFilled : CheckEmpty
            };
            if (done)
            {
                box.Child = new TextBlock
                {
                    Text = "",
                    FontFamily = _iconFont,
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            // A slightly larger invisible area so the box is easy to hit.
            return new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(3, 4, 2, 3),
                VerticalAlignment = VerticalAlignment.Top,
                Cursor = Cursors.Hand,
                Child = box,
                ToolTip = done ? "Mark as not done" : "Mark as done"
            };
        }

        private void RenderHistory()
        {
            if (_store.History.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "Nothing here yet. Completed and removed tasks will appear here.",
                    Foreground = DimText,
                    FontStyle = FontStyles.Italic,
                    Margin = new Thickness(4, 8, 4, 4),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            const int shown = 300;
            foreach (var item in _store.History.Take(shown).ToList())
                ListPanel.Children.Add(BuildHistoryRow(item));

            if (_store.History.Count > shown)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "+ " + (_store.History.Count - shown) + " older entries (all are in tasks.json)",
                    Foreground = DimText,
                    Margin = new Thickness(4, 6, 4, 0)
                });
            }

            var clear = new Button
            {
                Style = _chip,
                Content = "Clear history",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(2, 10, 0, 0)
            };
            clear.Click += (_, __) =>
            {
                var answer = System.Windows.MessageBox.Show(
                    "Delete all " + _store.History.Count + " history entries? This cannot be undone.",
                    "DeskTodo", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.OK) return;
                _store.History.Clear();
                Save();
                Render();
            };
            ListPanel.Children.Add(clear);
        }

        private UIElement BuildHistoryRow(TaskItem item)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mark = new TextBlock
            {
                Text = item.Removed ? "" : "",
                FontFamily = _iconFont,
                FontSize = 11,
                Foreground = DimText,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0)
            };
            Grid.SetColumn(mark, 0);
            grid.Children.Add(mark);

            var block = new StackPanel { Margin = new Thickness(2, 2, 4, 3) };
            block.Children.Add(new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap });
            string info = (item.Removed ? "Removed" : "Completed");
            if (item.ClosedAt != null) info += " " + item.ClosedAt.Value.ToString("d MMM yyyy, HH:mm", En);
            int subs = TaskLogic.CountDescendants(item);
            if (subs > 0) info += "  ·  " + subs + (subs == 1 ? " subtask" : " subtasks");
            var due = item.DeadlineDate;
            if (due != null) info += "  ·  due " + TaskLogic.FormatShortDate(due.Value);
            block.Children.Add(new TextBlock
            {
                Text = info,
                FontSize = Math.Max(8, FontSize - 2.5),
                Foreground = DimText,
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(block, 1);
            grid.Children.Add(block);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) };
            var restore = IconButton("", 20, 10, "Restore to the task list");
            var delete = IconButton("", 20, 10, "Delete forever");
            restore.Click += (_, __) => { TaskLogic.Restore(_store, item); Save(); Render(); };
            delete.Click += (_, __) => { _store.History.Remove(item); Save(); Render(); };
            buttons.Children.Add(restore);
            buttons.Children.Add(delete);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);

            var row = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(1),
                Margin = new Thickness(0, 2, 0, 0),
                Child = grid
            };
            row.MouseEnter += (_, __) => row.Background = HoverBrush;
            row.MouseLeave += (_, __) => row.Background = Brushes.Transparent;
            return row;
        }

        // ------------------------------------------------------------------ actions

        private void Toggle(TaskItem item)
        {
            TaskLogic.SetDone(_store, item, !item.Done);
            Save();
            Render();       // ticked tasks stay in the list, crossed out, until hidden by hand
        }

        /// <summary>Moves every ticked top-level task (with its subtasks) to history.</summary>
        private void HideCompleted()
        {
            if (_editItem != null || _editParent != null) HideEditor();
            if (TaskLogic.ArchiveCompleted(_store, DateTime.Now) == 0) return;
            Save();
            Render();
        }

        private void RemoveTask(TaskItem item)
        {
            if (_editItem != null && (ReferenceEquals(_editItem, item) || TaskLogic.FindById(item.Subtasks, _editItem.Id) != null)) HideEditor();
            if (_editParent != null && (ReferenceEquals(_editParent, item) || TaskLogic.FindById(item.Subtasks, _editParent.Id) != null)) HideEditor();
            TaskLogic.Remove(_store, item, DateTime.Now);
            Save();
            Render();
        }

        private static void OpenUrl(string url)
        {
            var safe = TaskLogic.NormalizeUrl(url);     // web links only
            if (safe == null) return;
            try
            {
                Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.Log(ex);
            }
        }

        // ------------------------------------------------------------------ add / edit form

        private void ShowEditor(TaskItem? item, TaskItem? parent, DateTime? presetDate)
        {
            if (_showHistory) { _showHistory = false; Render(); }
            SettingsPanel.Visibility = Visibility.Collapsed;

            _editItem = item;
            _editParent = parent;

            if (item != null)
            {
                EditorTitle.Text = "Edit task";
                TaskText.Text = item.Text;
                UrlInput.Text = item.Url ?? "";
                _editDate = item.DeadlineDate;
            }
            else
            {
                EditorTitle.Text = parent != null ? "New subtask of: " + parent.Text : "New task";
                TaskText.Text = "";
                UrlInput.Text = "";
                _editDate = presetDate;
            }
            UpdateChips();

            EditorPanel.Visibility = Visibility.Visible;
            Activate();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                TaskText.Focus();
                Keyboard.Focus(TaskText);
                TaskText.CaretIndex = TaskText.Text.Length;
            }), DispatcherPriority.Input);
        }

        private void HideEditor()
        {
            CalendarPopup.IsOpen = false;
            EditorPanel.Visibility = Visibility.Collapsed;
            _editItem = null;
            _editParent = null;
        }

        private void SaveEditor(bool keepOpen)
        {
            string text = (TaskText.Text ?? "").Trim();
            if (text.Length == 0)
            {
                TaskText.Focus();
                return;
            }
            string link = (UrlInput.Text ?? "").Trim();

            var parent = _editParent;
            var date = _editDate;
            bool wasNew = _editItem == null;

            if (_editItem != null)
            {
                _editItem.Text = text;
                _editItem.Url = link.Length > 0 ? link : null;
                _editItem.DeadlineDate = date;
            }
            else
            {
                var task = new TaskItem { Text = text, Url = link.Length > 0 ? link : null };
                task.DeadlineDate = date;
                if (parent != null && TaskLogic.FindById(_store.Tasks, parent.Id) != null)
                    TaskLogic.AddSubtask(_store, parent, task);
                else
                    _store.Tasks.Add(task);
            }

            Save();
            HideEditor();
            Render();

            if (keepOpen && wasNew) ShowEditor(null, parent, date);    // Ctrl+Enter: add several in a row
        }

        private void UpdateChips()
        {
            var today = DateTime.Today;
            bool none = _editDate == null;
            bool isToday = _editDate == today;
            bool isTomorrow = _editDate == today.AddDays(1);
            bool other = !none && !isToday && !isTomorrow;

            ChipNone.Background = none ? ChipOn : ChipOff;
            ChipToday.Background = isToday ? ChipOn : ChipOff;
            ChipTomorrow.Background = isTomorrow ? ChipOn : ChipOff;
            ChipPick.Background = other ? ChipOn : ChipOff;
            ChipPick.Content = other ? TaskLogic.FormatDate(_editDate!.Value) : "Pick date…";
        }

        private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SaveEditor((Keyboard.Modifiers & ModifierKeys.Control) != 0);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideEditor();
            }
        }

        private void EditorSave_Click(object sender, RoutedEventArgs e) => SaveEditor(false);
        private void EditorCancel_Click(object sender, RoutedEventArgs e) => HideEditor();

        private void ChipNone_Click(object sender, RoutedEventArgs e) { _editDate = null; UpdateChips(); }
        private void ChipToday_Click(object sender, RoutedEventArgs e) { _editDate = DateTime.Today; UpdateChips(); }
        private void ChipTomorrow_Click(object sender, RoutedEventArgs e) { _editDate = DateTime.Today.AddDays(1); UpdateChips(); }

        private void ChipPick_Click(object sender, RoutedEventArgs e)
        {
            _calendarBusy = true;
            try
            {
                CalendarCtl.SelectedDate = _editDate;
                CalendarCtl.DisplayDate = _editDate ?? DateTime.Today;
            }
            finally
            {
                _calendarBusy = false;
            }
            CalendarPopup.IsOpen = true;
        }

        private void CalendarCtl_SelectedDatesChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_calendarBusy || CalendarCtl.SelectedDate == null) return;
            _editDate = CalendarCtl.SelectedDate.Value.Date;
            CalendarPopup.IsOpen = false;
            Mouse.Capture(null);                        // the calendar otherwise keeps the mouse after a click
            UpdateChips();
        }

        // ------------------------------------------------------------------ header buttons and menu

        private void AddBtn_Click(object sender, RoutedEventArgs e) => ShowEditor(null, null, null);

        private void HistoryBtn_Click(object sender, RoutedEventArgs e)
        {
            _showHistory = !_showHistory;
            if (_showHistory) HideEditor();
            Scroller.ScrollToTop();
            Render();
        }

        private ContextMenu NewMenu()
        {
            return new ContextMenu
            {
                Foreground = SystemColors.MenuTextBrush,
                FontFamily = _menuFont,
                FontSize = 12 * _scale,
                FontWeight = FontWeights.Normal
            };
        }

        private static MenuItem MenuEntry(string header, Action action)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, __) => action();
            return mi;
        }

        private void MenuBtn_Click(object sender, RoutedEventArgs e)
        {
            var menu = NewMenu();
            menu.Items.Add(MenuEntry("Add task", () => ShowEditor(null, null, null)));
            menu.Items.Add(MenuEntry("Settings…", ShowSettings));
            menu.Items.Add(MenuEntry(_showHistory ? "Back to tasks" : "History of completed tasks", () => HistoryBtn_Click(this, new RoutedEventArgs())));
            var hideDone = MenuEntry("Hide completed tasks", HideCompleted);
            hideDone.IsEnabled = _store.Tasks.Any(t => t.Done);
            menu.Items.Add(hideDone);
            menu.Items.Add(new Separator());

            var auto = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = Autostart.IsEnabled() };
            auto.Click += (_, __) => Autostart.Set(auto.IsChecked);
            menu.Items.Add(auto);

            menu.Items.Add(MenuEntry("Open data folder", OpenDataFolder));
            menu.Items.Add(MenuEntry("Export…", Export));
            menu.Items.Add(MenuEntry("Import…", Import));
            menu.Items.Add(MenuEntry("Reload settings and glass", ReloadFromDisk));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry("Exit", () => System.Windows.Application.Current.Shutdown()));

            menu.PlacementTarget = MenuBtn;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------------ settings panel

        private void ShowSettings()
        {
            HideEditor();
            if (_showHistory) { _showHistory = false; Render(); }
            UpdateSettingsPanel();
            SettingsPanel.Visibility = Visibility.Visible;
        }

        private void UpdateSettingsPanel()
        {
            SizeValue.Text = Clamp(_store.Settings.FontSize, 10, 24).ToString("0.#", CultureInfo.InvariantCulture);
            BgNone.Background = IsGlass ? ChipOff : ChipOn;
            BgGlass.Background = IsGlass ? ChipOn : ChipOff;
        }

        private void SetSize(double size)
        {
            _store.Settings.FontSize = Clamp(Math.Round(size), 10, 24);
            Save();
            ApplyAll();
            UpdateSettingsPanel();
        }

        private void SetBackground(string mode)
        {
            _store.Settings.Background = mode;
            Save();
            ApplyAll();
            UpdateSettingsPanel();
        }

        private void SizeDown_Click(object sender, RoutedEventArgs e) => SetSize(_store.Settings.FontSize - 1);
        private void SizeUp_Click(object sender, RoutedEventArgs e) => SetSize(_store.Settings.FontSize + 1);
        private void SizeReset_Click(object sender, RoutedEventArgs e) => SetSize(BaseFontSize);
        private void BgNone_Click(object sender, RoutedEventArgs e) => SetBackground("none");
        private void BgGlass_Click(object sender, RoutedEventArgs e) => SetBackground("glass");
        private void SettingsDone_Click(object sender, RoutedEventArgs e) => SettingsPanel.Visibility = Visibility.Collapsed;

        private void OpenDataFolder()
        {
            try
            {
                Save();
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Storage.DefaultFolder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { App.Log(ex); }
        }

        private void Export()
        {
            try
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = "desktodo-" + DateTime.Now.ToString("yyyy-MM-dd") + ".json",
                    Filter = "JSON file (*.json)|*.json"
                };
                if (dlg.ShowDialog() == true) File.WriteAllText(dlg.FileName, Storage.Serialize(_store));
            }
            catch (Exception ex)
            {
                App.Log(ex);
                System.Windows.MessageBox.Show("Export failed: " + ex.Message, "DeskTodo");
            }
        }

        private void Import()
        {
            try
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "JSON file (*.json)|*.json|All files (*.*)|*.*" };
                if (dlg.ShowDialog() != true) return;

                var imported = Storage.Parse(File.ReadAllText(dlg.FileName));
                var answer = System.Windows.MessageBox.Show(
                    "Replace the current list with the imported one?\n\n" +
                    imported.Tasks.Count + " tasks and " + imported.History.Count + " history entries will be loaded. " +
                    "The current list is kept as tasks.json.bak in the data folder.",
                    "DeskTodo", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (answer != MessageBoxResult.OK) return;

                HideEditor();
                _store = imported;
                Save();
                ApplyAll();
                Render();
            }
            catch (Exception ex)
            {
                App.Log(ex);
                System.Windows.MessageBox.Show("That file could not be imported: " + ex.Message, "DeskTodo");
            }
        }

        /// <summary>Picks up hand edits to tasks.json (for example changed settings) without restarting.</summary>
        private void ReloadFromDisk()
        {
            HideEditor();
            SettingsPanel.Visibility = Visibility.Collapsed;
            _store = Storage.Load(_dataPath);
            ApplyAll();
            Render();
        }
    }

    /// <summary>"Start with Windows" switch: an entry under the current user's Run key.</summary>
    internal static class Autostart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "DeskTodo";

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string;
            }
            catch { return false; }
        }

        public static void Set(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled)
                {
                    var exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe)) key.SetValue(Name, "\"" + exe + "\"");
                }
                else
                {
                    key.DeleteValue(Name, false);
                }
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }
}
