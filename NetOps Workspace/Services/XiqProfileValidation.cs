using NetOps.Workspace.Models;

namespace NetOps.Workspace.Services
{
    public static class XiqProfileValidation
    {
        public static string SeparateSessionCredentialsError(XiqProfile profile)
        {
            if (profile?.SessionCreds != true) return null;
            if (string.IsNullOrWhiteSpace(profile.SessionUser) || string.IsNullOrEmpty(profile.SessionPassword))
                return "Separate imported-session credentials are enabled. Enter both the session username and session password, or disable this option.";
            return null;
        }
    }
}
