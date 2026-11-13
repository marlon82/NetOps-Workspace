using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace ACLISessionManager.Wpf.Services
{
    public sealed class PasswordMigrationResult
    {
        public int TotalSessions { get; set; }
        public int MigratedSessions { get; set; }
        public int MigratedProfiles { get; set; }
        public int TotalProfiles { get; set; }
        public int AlreadyProtectedProfiles { get; set; }
        public int MigratedXiqProfiles { get; set; }
        public string BackupFile { get; set; }
        public bool Changed => MigratedSessions > 0 || MigratedProfiles > 0;
    }

    public static class PasswordMigrationService
    {
        public static bool NeedsMigration()
        {
            var settings = AppSettings.Load();
            var dataFolder = NetOpsDataPath.Resolve(settings);
            if (FindLegacySessions(Path.Combine(dataFolder, "Sessions")).Count > 0) return true;
            if (ProfileRepository.Load().Any(profile => profile.Id != 0 && IsLegacy(profile.EncryptedPassword) && !string.IsNullOrEmpty(ProfileRepository.DecryptPassword(profile.EncryptedPassword)))) return true;
            return XiqProfileRepository.IsLegacyFile;
        }

        public static PasswordMigrationResult Run(IProgress<string> progress = null)
        {
            progress?.Report(LocalizationService.Format("MigrationScanning"));
            var settings = AppSettings.Load();
            var dataFolder = NetOpsDataPath.Resolve(settings);
            var sessionsFolder = Path.Combine(dataFolder, "Sessions");
            var legacySessions = FindLegacySessions(sessionsFolder);
            var profiles = ProfileRepository.Load();
            var legacyProfiles = profiles.Where(profile => profile.Id != 0 && IsLegacy(profile.EncryptedPassword) && !string.IsNullOrEmpty(ProfileRepository.DecryptPassword(profile.EncryptedPassword))).ToList();
            var legacyXiqProfiles = XiqProfileRepository.IsLegacyFile;
            if (legacySessions.Count == 0 && legacyProfiles.Count == 0 && !legacyXiqProfiles) return new PasswordMigrationResult();

            var backupFolder = Path.Combine(dataFolder, "Backups");
            Directory.CreateDirectory(backupFolder);
            var backup = Path.Combine(backupFolder, "Sessions-before-DPAPI-migration-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            progress?.Report(LocalizationService.Format("MigrationBackup"));
            if (Directory.Exists(sessionsFolder)) ZipFile.CreateFromDirectory(sessionsFolder, backup, CompressionLevel.Optimal, false);
            else { using (ZipFile.Open(backup, ZipArchiveMode.Create)) { } }

            var result = new PasswordMigrationResult {
                BackupFile = backup,
                TotalSessions = CountSessionFiles(sessionsFolder),
                TotalProfiles = profiles.Count(profile => profile.Id != 0),
                AlreadyProtectedProfiles = profiles.Count(profile => profile.Id != 0 && (profile.EncryptedPassword ?? "").StartsWith("DPAPI1:", StringComparison.Ordinal))
            };
            var migratedSessionIndex = 0;
            foreach (var session in legacySessions)
            {
                migratedSessionIndex++;
                progress?.Report(LocalizationService.Format("MigrationSessions", migratedSessionIndex, legacySessions.Count));
                var lines = File.ReadAllLines(session, Encoding.Default);
                var changed = false;
                for (var index = 0; index < lines.Length; index++)
                {
                    if (!lines[index].StartsWith("password=", StringComparison.OrdinalIgnoreCase)) continue;
                    var stored = lines[index].Substring(lines[index].IndexOf('=') + 1);
                    if (!IsLegacy(stored)) continue;
                    var clear = ProfileRepository.DecryptPassword(stored); if (string.IsNullOrEmpty(clear)) continue;
                    lines[index] = "password=" + ProfileRepository.EncryptPassword(clear); changed = true;
                }
                if (changed) { AtomicWrite(session, lines); result.MigratedSessions++; }
            }
            if (legacyProfiles.Count > 0) progress?.Report(LocalizationService.Format("MigrationProfiles", legacyProfiles.Count));
            foreach (var profile in legacyProfiles) { var clear = ProfileRepository.DecryptPassword(profile.EncryptedPassword); profile.EncryptedPassword = ProfileRepository.EncryptPassword(clear); result.MigratedProfiles++; }
            if (result.MigratedProfiles > 0) ProfileRepository.Save(profiles.Where(profile => profile.Id != 0));
            if (legacyXiqProfiles) { progress?.Report(LocalizationService.Format("MigrationXiq")); result.MigratedXiqProfiles = XiqProfileRepository.Load().Count; }
            AppendLog(dataFolder, result);
            progress?.Report(LocalizationService.Format("MigrationVerify"));
            if (NeedsMigration()) throw new InvalidOperationException(LocalizationService.Format("MigrationVerifyFailed", backup));
            return result;
        }

        private static List<string> FindLegacySessions(string root)
        {
            if (!Directory.Exists(root)) return new List<string>();
            return Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories).Where(file =>
            {
                try { return File.ReadLines(file, Encoding.Default).Any(line => line.StartsWith("password=", StringComparison.OrdinalIgnoreCase) && IsLegacy(line.Substring(line.IndexOf('=') + 1)) && !string.IsNullOrEmpty(ProfileRepository.DecryptPassword(line.Substring(line.IndexOf('=') + 1)))); }
                catch { return false; }
            }).ToList();
        }
        private static int CountSessionFiles(string root)
        {
            if (!Directory.Exists(root)) return 0;
            try { return Directory.EnumerateFiles(root, "*.ini", SearchOption.AllDirectories).Count(file => !file.EndsWith("__FolderData__.ini", StringComparison.OrdinalIgnoreCase)); }
            catch { return 0; }
        }
        private static bool IsLegacy(string value) => !string.IsNullOrWhiteSpace(value) && !value.StartsWith("DPAPI1:", StringComparison.Ordinal);
        private static void AtomicWrite(string file, string[] lines)
        {
            var temporary = file + ".dpapi-new";
            File.WriteAllLines(temporary, lines, Encoding.Default);
            try { File.Replace(temporary, file, null); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        private static void AppendLog(string dataFolder, PasswordMigrationResult result)
        {
            try { File.AppendAllText(Path.Combine(dataFolder, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - Info - DPAPI migration completed. SessionsTotal=" + result.TotalSessions + ", SessionsWithLegacyPasswordsMigrated=" + result.MigratedSessions + ", ProfilesMigrated=" + result.MigratedProfiles + ", XiqProfilesMigrated=" + result.MigratedXiqProfiles + ", ProfilesTotal=" + result.TotalProfiles + ", ProfilesAlreadyProtected=" + result.AlreadyProtectedProfiles + ", Backup=" + result.BackupFile + Environment.NewLine); } catch { }
        }
    }
}
