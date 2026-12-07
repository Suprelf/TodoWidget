using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DeskTodo.Core
{
    /// <summary>Reads and writes tasks.json. Writes go to a temp file first so a crash cannot corrupt the data.</summary>
    public static class Storage
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping   // keep Cyrillic etc. readable in the file
        };

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskTodo");

        public static string DefaultPath => Path.Combine(DefaultFolder, "tasks.json");

        public static Store Parse(string json)
        {
            var store = JsonSerializer.Deserialize<Store>(json, Options) ?? new Store();
            store.Settings ??= new Settings();
            store.Tasks ??= new System.Collections.Generic.List<TaskItem>();
            store.History ??= new System.Collections.Generic.List<TaskItem>();
            Fix(store.Tasks);
            Fix(store.History);

            // Files from version 1 carry the old default text size; move them to the new, larger default.
            if (store.Version < 2)
            {
                if (store.Settings.FontSize == 13) store.Settings.FontSize = 15;
                store.Version = 2;
            }
            return store;
        }

        private static void Fix(System.Collections.Generic.List<TaskItem> items)
        {
            items.RemoveAll(t => t == null);
            foreach (var t in items)
            {
                if (string.IsNullOrEmpty(t.Id)) t.Id = Guid.NewGuid().ToString("N");
                t.Text ??= "";
                t.Subtasks ??= new System.Collections.Generic.List<TaskItem>();
                Fix(t.Subtasks);
            }
        }

        public static string Serialize(Store store) => JsonSerializer.Serialize(store, Options);

        /// <summary>Loads the file. A broken file is kept aside as tasks.broken-*.json and an empty list is returned.</summary>
        public static Store Load(string path)
        {
            if (!File.Exists(path)) return new Store();
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (Exception)
            {
                try
                {
                    var aside = Path.Combine(Path.GetDirectoryName(path)!,
                        "tasks.broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
                    File.Copy(path, aside, true);
                }
                catch { /* nothing more we can do */ }

                var bak = path + ".bak";
                if (File.Exists(bak))
                {
                    try { return Parse(File.ReadAllText(bak)); } catch { }
                }
                return new Store();
            }
        }

        public static void Save(string path, Store store)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Serialize(store));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
        }
    }
}
