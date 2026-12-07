using NetOps.Workspace.Services;
using System;
using System.Text.Json.Serialization;

namespace NetOps.Workspace.Models
{
    public sealed class XiqProfile
    {
        public string Name { get; set; }
        public string IP { get; set; }
        public string User { get; set; }
        public string Password { get; set; }
        public bool AcceptSelfSignedCertificate { get; set; }
        public string Path { get; set; }
        public string ConnectionRoute { get; set; } = "Default";
        public bool SessionCreds { get; set; }
        public string SessionUser { get; set; }
        public string SessionPassword { get; set; }
        public bool ImportProfiles { get; set; } = true;
        public bool? ClearSessionsBeforeSync { get; set; }
        public bool? IgnoreDeviceFamilies { get; set; }
        public string IgnoredDeviceFamilies { get; set; }
        public DateTime? LastSyncUtc { get; set; }

        [JsonIgnore]
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? IP : Name;

        [JsonIgnore]
        public string ConnectionSummary
        {
            get
            {
                try
                {
                    var relay = RelayRouteResolver.ResolveRoute(ConnectionRoute);
                    return (IP ?? "") + (relay == null ? "  |  Direct connection" : "  |  Relay: " + relay.Name);
                }
                catch
                {
                    return (IP ?? "") + "  |  Route unavailable";
                }
            }
        }

        [JsonIgnore]
        public string RelayStatus
        {
            get
            {
                try
                {
                    var relay = RelayRouteResolver.ResolveRoute(ConnectionRoute);
                    return relay == null
                        ? LocalizationService.Text("Inactive")
                        : LocalizationService.Text("Active") + " · " + relay.Name;
                }
                catch
                {
                    return LocalizationService.Text("Unavailable");
                }
            }
        }
    }
}
