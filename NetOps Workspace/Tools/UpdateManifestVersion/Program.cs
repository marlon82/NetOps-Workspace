using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.Title = "ACLI Session Manager - Update Version";
        try
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string exePath = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(baseDirectory, "ACLI Session Manager.exe");
            string updatePath = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(baseDirectory, "ACLISessionMgr.update");

            if (!File.Exists(exePath)) throw new FileNotFoundException("ACLI Session Manager.exe wurde nicht gefunden.", exePath);
            if (!File.Exists(updatePath)) throw new FileNotFoundException("ACLISessionMgr.update wurde nicht gefunden.", updatePath);

            string version = NormalizeVersion(FileVersionInfo.GetVersionInfo(exePath).FileVersion);
            string content = File.ReadAllText(updatePath);

            content = ReplaceExactlyOnce(content, @"(?<prefix><version>\s*)[^<]+(?<suffix>\s*</version>)", version, "<version>");
            content = ReplaceExactlyOnce(content, @"(?<prefix>/releases/download/v)[^/]+(?<suffix>/)", version, "Download-URL");
            content = ReplaceExactlyOnce(content, @"(?<prefix>/releases/tag/v)[^<\s]+", version, "Changelog-URL", false);

            string backupPath = updatePath + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
            string temporaryPath = updatePath + ".tmp";
            File.Copy(updatePath, backupPath, false);
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
            File.Replace(temporaryPath, updatePath, null);

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("ACLISessionMgr.update wurde erfolgreich aktualisiert.");
            Console.ResetColor();
            Console.WriteLine();
            Console.WriteLine("Version:   " + version);
            Console.WriteLine("EXE:       " + exePath);
            Console.WriteLine("Update:    " + updatePath);
            Console.WriteLine("Sicherung: " + backupPath);
            PauseWhenStartedInteractively();
            return 0;
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("Die Update-Datei konnte nicht angepasst werden.");
            Console.ResetColor();
            Console.WriteLine();
            Console.WriteLine(ex.Message);
            PauseWhenStartedInteractively();
            return 1;
        }
    }

    private static string NormalizeVersion(string value)
    {
        Match match = Regex.Match(value ?? string.Empty, @"\d+\.\d+\.\d+\.\d+");
        if (!match.Success) throw new InvalidDataException("In der EXE wurde keine vierteilige Dateiversion gefunden.");
        return match.Value;
    }

    private static string ReplaceExactlyOnce(string content, string pattern, string version, string field, bool hasSuffix = true)
    {
        Regex regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (regex.Matches(content).Count != 1)
            throw new InvalidDataException("Die Versionsstelle '" + field + "' wurde nicht genau einmal gefunden. Die Datei wurde nicht geändert.");

        return regex.Replace(content, delegate(Match match)
        {
            string prefix = match.Groups["prefix"].Value;
            string suffix = hasSuffix ? match.Groups["suffix"].Value : string.Empty;
            return prefix + version + suffix;
        }, 1);
    }

    private static void PauseWhenStartedInteractively()
    {
        if (!Console.IsInputRedirected)
        {
            Console.WriteLine();
            Console.Write("Zum Schließen eine Taste drücken ...");
            Console.ReadKey(true);
        }
    }
}
