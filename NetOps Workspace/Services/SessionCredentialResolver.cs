using ACLISessionManager.Wpf.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    internal sealed class ResolvedSessionCredentials
    {
        public string User { get; init; }
        public string Password { get; init; }
        public string SourceName { get; init; }
    }

    internal static class SessionCredentialResolver
    {
        public static ResolvedSessionCredentials Resolve(SessionNode node)
        {
            if (node?.TransientCredentials != null) return node.TransientCredentials;
            if (node == null || string.IsNullOrWhiteSpace(node.FilePath) || !File.Exists(node.FilePath)) return null;
            var values = File.ReadLines(node.FilePath, Encoding.Default)
                .Select(line => new { Line = line, Separator = line.IndexOf('=') }).Where(item => item.Separator > 0)
                .GroupBy(item => item.Line.Substring(0, item.Separator).Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last().Line.Substring(group.Last().Separator + 1).Trim(), StringComparer.OrdinalIgnoreCase);
            string Value(string key) => values.TryGetValue(key, out var value) ? value : "";
            int.TryParse(Value("profile"), out var profileId);
            if (profileId > 0)
            {
                var profile = ProfileRepository.Load().FirstOrDefault(item => item.Id == profileId);
                if (profile == null) return null;
                return new ResolvedSessionCredentials { User = profile.User, Password = ProfileRepository.DecryptPassword(profile.EncryptedPassword), SourceName = "CLI profile " + profile.Name };
            }
            return new ResolvedSessionCredentials { User = Value("username"), Password = ProfileRepository.DecryptPassword(Value("password")), SourceName = "Session credentials" };
        }
    }
}
