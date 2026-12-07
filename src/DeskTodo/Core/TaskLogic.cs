using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace DeskTodo.Core
{
    /// <summary>All task rules. No UI code here, so it can be tested on its own.</summary>
    public static class TaskLogic
    {
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");
        private static readonly Regex UrlInText = new Regex(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string FormatDate(DateTime d) => d.ToString("d MMM yyyy", En);
        public static string FormatShortDate(DateTime d) => d.ToString("d MMM", En);

        /// <summary>Long term first, then overdue, today, tomorrow, then each later date.</summary>
        public static List<TaskSection> BuildSections(IEnumerable<TaskItem> tasks, DateTime today)
        {
            today = today.Date;
            var longTerm = new TaskSection { Kind = SectionKind.LongTerm, Title = "Long term tasks" };
            var overdue = new TaskSection { Kind = SectionKind.Overdue, Title = "Overdue" };
            var todaySec = new TaskSection { Kind = SectionKind.Today, Title = "Today", Date = today };
            var tomorrow = new TaskSection { Kind = SectionKind.Tomorrow, Title = "Tomorrow", Date = today.AddDays(1) };
            var dated = new SortedDictionary<DateTime, TaskSection>();

            foreach (var t in tasks)
            {
                var d = t.DeadlineDate;
                if (d == null) longTerm.Items.Add(t);
                else if (d.Value < today) overdue.Items.Add(t);
                else if (d.Value == today) todaySec.Items.Add(t);
                else if (d.Value == today.AddDays(1)) tomorrow.Items.Add(t);
                else
                {
                    if (!dated.TryGetValue(d.Value, out var s))
                    {
                        s = new TaskSection { Kind = SectionKind.Date, Title = FormatDate(d.Value), Date = d.Value };
                        dated[d.Value] = s;
                    }
                    s.Items.Add(t);
                }
            }

            overdue.Items.Sort((a, b) => Nullable.Compare(a.DeadlineDate, b.DeadlineDate));

            var result = new List<TaskSection> { longTerm };          // always shown, even when empty
            if (overdue.Items.Count > 0) result.Add(overdue);
            if (todaySec.Items.Count > 0) result.Add(todaySec);
            if (tomorrow.Items.Count > 0) result.Add(tomorrow);
            result.AddRange(dated.Values);
            return result;
        }

        public static TaskItem? FindById(IEnumerable<TaskItem> roots, string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var t in roots)
            {
                if (t.Id == id) return t;
                var hit = FindById(t.Subtasks, id);
                if (hit != null) return hit;
            }
            return null;
        }

        public static TaskItem? FindParent(IEnumerable<TaskItem> roots, TaskItem item)
        {
            foreach (var t in roots)
            {
                if (t.Subtasks.Contains(item)) return t;
                var hit = FindParent(t.Subtasks, item);
                if (hit != null) return hit;
            }
            return null;
        }

        private static void SetDoneDeep(TaskItem item, bool done)
        {
            item.Done = done;
            foreach (var s in item.Subtasks) SetDoneDeep(s, done);
        }

        /// <summary>
        /// Tick or untick a task. Ticking a parent ticks everything under it.
        /// When the last open subtask is ticked the parent is ticked too; unticking reopens the parents.
        /// </summary>
        public static void SetDone(Store store, TaskItem item, bool done)
        {
            if (done) SetDoneDeep(item, true);
            else item.Done = false;

            var parent = FindParent(store.Tasks, item);
            while (parent != null)
            {
                if (done)
                {
                    if (!parent.Subtasks.All(s => s.Done)) break;
                    parent.Done = true;
                }
                else
                {
                    parent.Done = false;
                }
                parent = FindParent(store.Tasks, parent);
            }
        }

        /// <summary>Move finished top-level tasks to history. Returns how many moved.</summary>
        public static int ArchiveCompleted(Store store, DateTime now)
        {
            var done = store.Tasks.Where(t => t.Done).ToList();
            foreach (var t in done)
            {
                store.Tasks.Remove(t);
                t.ClosedAt = now;
                t.Removed = false;
                t.ParentId = null;
                store.History.Insert(0, t);
            }
            TrimHistory(store);
            return done.Count;
        }

        /// <summary>
        /// The "−" button: take a task (or subtask) out of the list. It stays in history,
        /// as "completed" if it was ticked and as "removed" otherwise.
        /// </summary>
        public static void Remove(Store store, TaskItem item, DateTime now)
        {
            var parent = FindParent(store.Tasks, item);
            if (parent != null)
            {
                parent.Subtasks.Remove(item);
                item.ParentId = parent.Id;
            }
            else
            {
                if (!store.Tasks.Remove(item)) return;
                item.ParentId = null;
            }
            item.Removed = !item.Done;
            item.ClosedAt = now;
            store.History.Insert(0, item);
            TrimHistory(store);
        }

        /// <summary>Bring a task back from history as an open task.</summary>
        public static void Restore(Store store, TaskItem item)
        {
            if (!store.History.Remove(item)) return;
            item.Done = false;
            item.Removed = false;
            item.ClosedAt = null;

            var parent = FindById(store.Tasks, item.ParentId);
            item.ParentId = null;
            if (parent != null)
            {
                parent.Subtasks.Add(item);
                parent.Collapsed = false;
                var p = parent;                       // an open subtask reopens its parents
                while (p != null) { p.Done = false; p = FindParent(store.Tasks, p); }
            }
            else
            {
                store.Tasks.Add(item);
            }
        }

        public static void AddSubtask(Store store, TaskItem parent, TaskItem child)
        {
            parent.Subtasks.Add(child);
            parent.Collapsed = false;
            var p = parent;
            while (p != null) { p.Done = false; p = FindParent(store.Tasks, p); }
        }

        private static void TrimHistory(Store store)
        {
            int limit = Math.Max(10, store.Settings.HistoryLimit);
            if (store.History.Count > limit)
                store.History.RemoveRange(limit, store.History.Count - limit);
        }

        public static (int done, int total) Progress(TaskItem item) =>
            (item.Subtasks.Count(s => s.Done), item.Subtasks.Count);

        public static int CountDescendants(TaskItem item) =>
            item.Subtasks.Sum(s => 1 + CountDescendants(s));

        /// <summary>Only web links are allowed; "example.com" becomes "https://example.com".</summary>
        public static string? NormalizeUrl(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (!s.Contains("://")) s = "https://" + s;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
            if (string.IsNullOrEmpty(uri.Host) || uri.Host.Contains(' ')) return null;
            return uri.AbsoluteUri;
        }

        /// <summary>The task's link: its Link field, or the first http(s) address in its text.</summary>
        public static string? ExtractUrl(TaskItem item)
        {
            var url = NormalizeUrl(item.Url);
            if (url != null) return url;
            var m = UrlInText.Match(item.Text ?? "");
            return m.Success ? NormalizeUrl(m.Value.TrimEnd('.', ',', ';', ')', ']')) : null;
        }
    }
}
