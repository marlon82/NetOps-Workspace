using ACLISessionManager.Wpf.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace ACLISessionManager.Wpf.Services
{
    public static class TerminalHighlightRuleService
    {
        private static string FileName=>Path.Combine(ApplicationDataPath.Root,"terminal-highlighting.json");
        public static List<TerminalHighlightRule> Load()
        {
            try
            {
                if(File.Exists(FileName))
                {
                    var saved=JsonConvert.DeserializeObject<List<TerminalHighlightRule>>(File.ReadAllText(FileName)) ?? new List<TerminalHighlightRule>();
                    foreach(var standard in Defaults())if(!saved.Exists(rule=>string.Equals(rule.Name,standard.Name,StringComparison.OrdinalIgnoreCase)))saved.Add(standard);
                    return saved;
                }
            }
            catch { }
            return Defaults();
        }
        public static void Save(IEnumerable<TerminalHighlightRule> rules){Directory.CreateDirectory(Path.GetDirectoryName(FileName));File.WriteAllText(FileName,JsonConvert.SerializeObject(rules,Formatting.Indented));}
        public static List<TerminalHighlightRule> Defaults()=>new()
        {
            new(){Name="IPv4 address",Pattern=@"\b(?:\d{1,3}\.){3}\d{1,3}\b",LightColor="#006F78",DarkColor="#72D5E3"},
            new(){Name="IPv6 address",Pattern=@"(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{0,4}:){2,7}[0-9A-Fa-f]{0,4}(?![0-9A-Fa-f:])",LightColor="#006F78",DarkColor="#72D5E3"},
            new(){Name="MAC address",Pattern=@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b",LightColor="#7A3E9D",DarkColor="#D98CFF"},
            new(){Name="Interface ports",Pattern=@"(?<![\w./])\d+/\d+(?:/\d+)?(?![\w/])",LightColor="#2459A9",DarkColor="#6EA8FE"},
            new(){Name="Errors",Pattern=@"\b(error|failed|failure|invalid|denied)\b",LightColor="#B42318",DarkColor="#FF6B6B"},
            new(){Name="Operational state",Pattern=@"\b(up|connected|success|enabled)\b",LightColor="#237A35",DarkColor="#7BD88F"}
        };
    }
}
