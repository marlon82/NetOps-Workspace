using ACLISessionManager.Wpf.Services;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;

var target = IPAddress.Parse(args.Length > 0 ? args[0] : "192.168.0.2");
var profile = SnmpProfileRepository.Load().First(x => x.UseForDiscovery && x.Version != "SNMPv3");
Console.WriteLine($"Target={target} SNMP profile={profile.Name} ({profile.Version})");
var variables = new List<Variable>();
Messenger.Walk(profile.Version == "SNMPv1" ? VersionCode.V1 : VersionCode.V2,
    new IPEndPoint(target, 161), new OctetString(profile.Community ?? ""),
    new ObjectIdentifier(args.Length > 1 ? args[1] : "1.3.6.1.4.1.2272.1.17"), variables, 3000, WalkMode.WithinSubtree);
foreach (var variable in variables) Console.WriteLine(variable.Id + " = " + variable.Data + " [" + variable.Data.TypeCode + "]" + (variable.Data is OctetString octets ? " raw=" + Convert.ToHexString(octets.GetRaw()) : ""));
Console.WriteLine($"MLT variables={variables.Count}");
var progress = new Progress<string>(Console.WriteLine);
var devices = await SnmpTopologyDiscoveryService.DiscoverAsync(new[] { target }, new[] { profile }, progress, CancellationToken.None);
await SshProfileMatcher.MatchAsync(devices, progress, CancellationToken.None);
foreach (var device in devices)
{
    Console.WriteLine($"DEVICE {device.Name} {device.Address} {device.Description} SSH={device.MatchedSshProfileName ?? "none"}");
    foreach (var link in device.LldpLinks) Console.WriteLine($"  LINK {link.LocalPort} -> {link.Name} {link.Address} {link.RemotePort} MLT={link.MltId}:{link.MltName} SPEED={link.Speed} DUPLEX={link.Duplex} STATUS={link.AdminStatus}/{link.OperationalStatus} AUTOSENSE={link.AutoSenseStatus}");
}
