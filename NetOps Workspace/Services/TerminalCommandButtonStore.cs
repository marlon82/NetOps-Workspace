using ACLISessionManager.Wpf.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TerminalCommandButtonStore
    {
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "terminal-buttons.json");
        public static List<TerminalCommandButton> Load()
        {
            try { return File.Exists(FileName) ? JsonConvert.DeserializeObject<List<TerminalCommandButton>>(File.ReadAllText(FileName)) ?? new List<TerminalCommandButton>() : new List<TerminalCommandButton>(); }
            catch { return new List<TerminalCommandButton>(); }
        }
        public static void Save(IEnumerable<TerminalCommandButton> buttons)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            File.WriteAllText(FileName, JsonConvert.SerializeObject(buttons, Formatting.Indented));
        }
    }
}
