using NetOps.Workspace.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace NetOps.Workspace.Services
{
    internal static class TerminalCommandButtonStore
    {
        private static string FileName => Path.Combine(ApplicationDataPath.Root, "terminal-buttons.json");
        public static List<TerminalCommandBar> LoadBars()
        {
            try
            {
                if (!File.Exists(FileName)) return new List<TerminalCommandBar> { new TerminalCommandBar() };
                var token = JToken.Parse(File.ReadAllText(FileName));
                if (token is JArray array && array.First is JObject first && first["Command"] != null)
                    return new List<TerminalCommandBar> { new TerminalCommandBar { Buttons = array.ToObject<List<TerminalCommandButton>>() ?? new List<TerminalCommandButton>() } };
                var bars = token.ToObject<List<TerminalCommandBar>>() ?? new List<TerminalCommandBar>();
                foreach (var bar in bars) { bar.Id = string.IsNullOrWhiteSpace(bar.Id) ? Guid.NewGuid().ToString("N") : bar.Id; bar.Name = string.IsNullOrWhiteSpace(bar.Name) ? "Button bar" : bar.Name; bar.Buttons ??= new List<TerminalCommandButton>(); }
                return bars.Count > 0 ? bars : new List<TerminalCommandBar> { new TerminalCommandBar() };
            }
            catch { return new List<TerminalCommandBar> { new TerminalCommandBar() }; }
        }
        public static void SaveBars(IEnumerable<TerminalCommandBar> bars)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            File.WriteAllText(FileName, JsonConvert.SerializeObject(bars, Formatting.Indented));
        }
    }
}
