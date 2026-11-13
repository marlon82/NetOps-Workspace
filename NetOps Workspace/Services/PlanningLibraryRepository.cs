using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NetOps.Workspace.Services
{
    internal sealed class PlanningLibraryEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Kind { get; set; } = "Snippet";
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public List<string> VariableColumns { get; set; } = new List<string>();
        public bool AppendLineBreaks { get; set; } = true;
        public bool WriteToFile { get; set; }
        public bool SplitFiles { get; set; }
        public string FileExtension { get; set; } = "txt";
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    }

    internal static class PlanningLibraryRepository
    {
        private static readonly string FileName = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetOps Workspace", "configuration-library.json");

        internal static List<PlanningLibraryEntry> Load(string kind)
        {
            try
            {
                if (!File.Exists(FileName)) return new List<PlanningLibraryEntry>();
                return (JsonConvert.DeserializeObject<List<PlanningLibraryEntry>>(File.ReadAllText(FileName)) ?? new List<PlanningLibraryEntry>())
                    .Where(entry => string.Equals(entry.Kind, kind, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch { return new List<PlanningLibraryEntry>(); }
        }

        internal static void Save(string kind, IEnumerable<PlanningLibraryEntry> entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            var all = new List<PlanningLibraryEntry>();
            try
            {
                if (File.Exists(FileName)) all = JsonConvert.DeserializeObject<List<PlanningLibraryEntry>>(File.ReadAllText(FileName)) ?? all;
            }
            catch { }
            all.RemoveAll(entry => string.Equals(entry.Kind, kind, StringComparison.OrdinalIgnoreCase));
            all.AddRange(entries);
            var temporary = FileName + ".tmp";
            File.WriteAllText(temporary, JsonConvert.SerializeObject(all, Formatting.Indented), new UTF8Encoding(false));
            File.Move(temporary, FileName, true);
        }
    }
}
