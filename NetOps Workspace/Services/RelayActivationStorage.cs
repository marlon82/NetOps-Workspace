using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace ACLISessionManager.Wpf.Services
{
    internal static class RelayActivationStorage
    {
        public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetOps Workspace", "FeatureAccess");
        public static DataProtectionScope Scope => DataProtectionScope.LocalMachine;
        public static void EnsureDirectory()
        {
            if (Directory.Exists(Root)) return;
            var directory = Directory.CreateDirectory(Root);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            void Allow(SecurityIdentifier sid, FileSystemRights rights) => security.AddAccessRule(new FileSystemAccessRule(sid, rights, inheritance, PropagationFlags.None, AccessControlType.Allow));
            using var identity = WindowsIdentity.GetCurrent();
            Allow(identity.User, FileSystemRights.FullControl);
            Allow(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl);
            Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
            Allow(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute);
            directory.SetAccessControl(security);
        }
    }
}
