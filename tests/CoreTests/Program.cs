using System;
using System.IO;
using System.Linq;
using DeskTodo.Core;

// Plain checks for the task rules, storage and blur. Run with: dotnet run
static class Program
{
    static int _failed, _passed;
    static void Check(bool ok, string what)
    {
        if (ok) _passed++; else { _failed++; Console.WriteLine("FAIL: " + what); }
    }

    static TaskItem T(string text, DateTime? due = null) { var t = new TaskItem { Text = text }; t.DeadlineDate = due; return t; }

    static int Main()
    {
        var today = new DateTime(2026, 12, 7);

        // --- sections
        var s = new Store();
        s.Tasks.Add(T("later", today.AddDays(9)));
        s.Tasks.Add(T("long"));
        s.Tasks.Add(T("tom", today.AddDays(1)));
        s.Tasks.Add(T("late2", today.AddDays(-1)));
        s.Tasks.Add(T("late1", today.AddDays(-5)));
        s.Tasks.Add(T("now", today));
        s.Tasks.Add(T("day8b", today.AddDays(2)));
        var sec = TaskLogic.BuildSections(s.Tasks, today);
        Check(string.Join(",", sec.Select(x => x.Kind)) == "LongTerm,Overdue,Today,Tomorrow,Date,Date", "section order: " + string.Join(",", sec.Select(x => x.Kind)));
        Check(sec[1].Items[0].Text == "late1", "overdue sorted oldest first");
        Check(sec[4].Title == "9 Dec 2026" && sec[5].Title == "16 Dec 2026", "date titles: " + sec[4].Title + " / " + sec[5].Title);
        Check(TaskLogic.BuildSections(new TaskItem[0], today).Count == 1, "empty list still has Long term");

        // --- nested done rules
        s = new Store();
        var p = T("parent"); var a = T("a"); var b = T("b"); var b1 = T("b1"); var b2 = T("b2");
        b.Subtasks.Add(b1); b.Subtasks.Add(b2); p.Subtasks.Add(a); p.Subtasks.Add(b); s.Tasks.Add(p);
        TaskLogic.SetDone(s, b1, true);
        Check(!b.Done && !p.Done, "one of two subtasks done leaves parents open");
        TaskLogic.SetDone(s, b2, true);
        Check(b.Done && !p.Done, "all subtasks done closes direct parent only");
        TaskLogic.SetDone(s, a, true);
        Check(p.Done, "last subtask closes the top task");
        TaskLogic.SetDone(s, b1, false);
        Check(!b.Done && !p.Done && b2.Done && a.Done, "unticking reopens the chain");
        Check(TaskLogic.ArchiveCompleted(s, today) == 0, "open task is not archived");
        TaskLogic.SetDone(s, p, true);
        Check(b1.Done && b.Done, "ticking parent ticks everything below");
        Check(TaskLogic.ArchiveCompleted(s, today) == 1 && s.Tasks.Count == 0 && s.History.Count == 1, "archive moves to history");
        TaskLogic.Restore(s, p);
        Check(s.Tasks.Count == 1 && s.History.Count == 0 && !p.Done && p.ClosedAt == null, "restore brings it back open");

        // --- remove / restore subtask goes back under its parent
        TaskLogic.Remove(s, b, today);
        Check(p.Subtasks.Count == 1 && s.History[0] == b && !b.Removed && b.ParentId == p.Id, "hiding a ticked subtask files it as completed");
        TaskLogic.Restore(s, b);
        Check(p.Subtasks.Contains(b) && !b.Removed && b.ParentId == null, "restore subtask to parent");
        TaskLogic.Remove(s, b, today); TaskLogic.Remove(s, p, today);
        TaskLogic.Restore(s, b);
        Check(s.Tasks.Contains(b), "restore subtask whose parent is gone becomes top-level");
        var c = T("child"); TaskLogic.SetDone(s, b, true);
        TaskLogic.AddSubtask(s, b, c);
        Check(!b.Done, "adding a subtask reopens a done task");
        Check(TaskLogic.Progress(b) == (2, 3) || TaskLogic.Progress(b).total == 3, "progress counts");

        var open = T("open one"); s.Tasks.Add(open); TaskLogic.Remove(s, open, today);
        Check(open.Removed, "removing an open task files it as removed");
        var keep = new Store(); var k1 = T("k1"); var k2 = T("k2"); keep.Tasks.Add(k1); keep.Tasks.Add(k2);
        TaskLogic.SetDone(keep, k1, true);
        Check(keep.Tasks.Count == 2 && k1.Done, "ticked task stays in the list");
        Check(TaskLogic.ArchiveCompleted(keep, today) == 1 && keep.Tasks.Count == 1 && keep.Tasks[0] == k2 && !keep.History[0].Removed, "hide completed moves only ticked tasks");
        Check(Storage.Parse("{\"version\":1,\"settings\":{\"fontSize\":13}}").Settings.FontSize == 15, "v1 default font size upgraded");
        Check(Storage.Parse("{\"version\":1,\"settings\":{\"fontSize\":17}}").Settings.FontSize == 17, "custom font size kept");
        Check(Storage.Parse(Storage.Serialize(new Store { Settings = new Settings { FontSize = 13 } })).Settings.FontSize == 13, "v2 file with 13 kept");

        Check(Storage.Parse("{\"version\":2,\"settings\":{\"fontSize\":15}}").Settings.Background == "none", "no background is the default");
        Check(Storage.Parse(Storage.Serialize(new Store { Settings = new Settings { Background = "glass" } })).Settings.Background == "glass", "background setting saved");

        // --- history limit
        var h = new Store(); h.Settings.HistoryLimit = 10;
        for (int i = 0; i < 25; i++) { var t = T("t" + i); h.Tasks.Add(t); TaskLogic.Remove(h, t, today); }
        Check(h.History.Count == 10 && h.History[0].Text == "t24", "history trimmed, newest first");

        // --- links
        Check(TaskLogic.NormalizeUrl("example.com/x") == "https://example.com/x", "bare host gets https");
        Check(TaskLogic.NormalizeUrl("http://a.b/?q=1") == "http://a.b/?q=1", "http kept");
        Check(TaskLogic.NormalizeUrl("file:///C:/Windows/system32/calc.exe") == null, "file: refused");
        Check(TaskLogic.NormalizeUrl("javascript:alert(1)") == null, "javascript: refused");
        Check(TaskLogic.NormalizeUrl("C:\\Windows\\calc.exe") == null, "path refused: " + TaskLogic.NormalizeUrl("C:\\Windows\\calc.exe"));
        Check(TaskLogic.NormalizeUrl("  ") == null && TaskLogic.NormalizeUrl(null) == null, "empty");
        Check(TaskLogic.ExtractUrl(new TaskItem { Text = "read https://godotengine.org/docs. now" }) == "https://godotengine.org/docs", "url found in text");
        Check(TaskLogic.ExtractUrl(new TaskItem { Text = "plain" }) == null, "no url");
        Check(TaskLogic.ExtractUrl(new TaskItem { Text = "x http://in.text", Url = "mikrotik.com" }) == "https://mikrotik.com/", "link field wins");

        // --- storage round trip (incl. Cyrillic, nested)
        var dir = Path.Combine(Path.GetTempPath(), "desktodo-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "tasks.json");
        var st = new Store(); var root = T("Купити каву ☕", today); root.Url = "https://x.y"; root.Subtasks.Add(T("sub")); st.Tasks.Add(root);
        st.Settings.Width = 400;
        Storage.Save(path, st); Storage.Save(path, st);
        Check(File.Exists(path) && File.Exists(path + ".bak") && !File.Exists(path + ".tmp"), "save writes file + .bak, no temp left");
        Check(File.ReadAllText(path).Contains("Купити каву"), "non-latin text stored readable");
        var back = Storage.Load(path);
        Check(back.Tasks.Count == 1 && back.Tasks[0].Text == "Купити каву ☕" && back.Tasks[0].Subtasks.Count == 1
              && back.Tasks[0].DeadlineDate == today && back.Settings.Width == 400 && back.Tasks[0].Id == root.Id, "round trip");
        File.WriteAllText(path, "{ this is not json");
        var broken = Storage.Load(path);
        Check(broken.Tasks.Count == 1, "broken file falls back to .bak");
        Check(Directory.GetFiles(dir, "tasks.broken-*").Length == 1, "broken file kept aside");
        Check(Storage.Parse("{}").Tasks != null && Storage.Parse("{\"tasks\":[{\"text\":\"x\",\"subtasks\":null}]}").Tasks[0].Subtasks != null, "sparse json tolerated");
        Check(Storage.Load(Path.Combine(dir, "missing.json")).Tasks.Count == 0, "missing file = empty");
        Directory.Delete(dir, true);

        // --- blur
        int w = 40, hh = 30, stride = w * 4; var buf = new byte[stride * hh];
        for (int i = 0; i < buf.Length; i += 4) { buf[i] = 10; buf[i + 1] = 200; buf[i + 2] = 90; buf[i + 3] = 255; }
        Blur.Apply(buf, w, hh, stride, 6);
        Check(buf[0] == 10 && buf[1] == 200 && buf[2] == 90 && buf[stride * hh - 3] == 200, "flat colour unchanged by blur (edges too)");
        Array.Clear(buf); buf[(15 * w + 20) * 4 + 1] = 255;
        long before = 255; Blur.Apply(buf, w, hh, stride, 3);
        long after = 0; int peak = 0; for (int i = 1; i < buf.Length; i += 4) { after += buf[i]; peak = Math.Max(peak, buf[i]); }
        Check(peak < 40 && after > 0 && after <= before, "single pixel spreads out (peak " + peak + ", sum " + after + ")");
        var tiny = new byte[4 * 4 * 3]; Blur.Apply(tiny, 3, 4, 12, 50);
        Check(true, "radius larger than image does not crash");
        var white = Enumerable.Repeat((byte)255, 400).ToArray(); var black = new byte[400];
        Check(Blur.Brightness(white, 10, 10, 40) > 0.99 && Blur.Brightness(black, 10, 10, 40) < 0.01, "brightness range");
        Check(Blur.DimFor(1, 0) == 0.5 && Blur.DimFor(0, 0) == 0.06 && Blur.DimFor(1, 5) == 0.85, "dim bounds");

        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
