using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace DeskTodo.Core
{
    /// <summary>One task. Subtasks are tasks too, nested to any depth.</summary>
    public sealed class TaskItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; } = "";
        public string? Url { get; set; }

        /// <summary>Deadline as yyyy-MM-dd, or null for a long-term task.</summary>
        public string? Deadline { get; set; }

        public bool Done { get; set; }
        public bool Removed { get; set; }
        public bool Collapsed { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime? ClosedAt { get; set; }

        /// <summary>Only used in history: where a removed subtask came from.</summary>
        public string? ParentId { get; set; }

        public List<TaskItem> Subtasks { get; set; } = new List<TaskItem>();

        [JsonIgnore]
        public DateTime? DeadlineDate
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Deadline)) return null;
                return DateTime.TryParseExact(Deadline, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d) ? d.Date : (DateTime?)null;
            }
            set => Deadline = value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Look and placement. Edit in tasks.json while the app is closed.</summary>
    public sealed class Settings
    {
        public double Width { get; set; } = 360;
        public double MarginRight { get; set; } = 16;
        public double MarginTop { get; set; } = 16;
        public double CornerRadius { get; set; } = 18;
        /// <summary>Text size; icons, buttons, spacing and width scale with it (15 = normal).</summary>
        public double FontSize { get; set; } = 15;

        /// <summary>"none" = rows float on the wallpaper with shadowed text; "glass" = blurred glass pane.</summary>
        public string Background { get; set; } = "none";

        /// <summary>How strongly the wallpaper is blurred behind the panel (0 = clear glass).</summary>
        public double BlurRadius { get; set; } = 10;

        /// <summary>Extra darkening of the glass, 0..1, added on top of the automatic amount.</summary>
        public double ExtraDim { get; set; } = 0;

        /// <summary>Set true if the widget should float above all windows instead of sitting on the desktop.</summary>
        public bool AlwaysOnTop { get; set; } = false;

        public int HistoryLimit { get; set; } = 1000;
    }

    public sealed class Store
    {
        public int Version { get; set; } = 2;
        public Settings Settings { get; set; } = new Settings();
        public List<TaskItem> Tasks { get; set; } = new List<TaskItem>();
        public List<TaskItem> History { get; set; } = new List<TaskItem>();
    }

    public enum SectionKind { LongTerm, Overdue, Today, Tomorrow, Date }

    public sealed class TaskSection
    {
        public SectionKind Kind { get; set; }
        public string Title { get; set; } = "";
        public DateTime? Date { get; set; }
        public List<TaskItem> Items { get; } = new List<TaskItem>();
    }
}
