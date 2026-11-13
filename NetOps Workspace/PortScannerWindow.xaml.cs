using ACLISessionManager.Wpf.Services;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace ACLISessionManager.Wpf
{
    public partial class PortScannerWindow : Window
    {
        private readonly ObservableCollection<PortScanResult> results=new();private readonly ICollectionView view;private CancellationTokenSource cancellation;
        private static readonly Dictionary<int,string> Services=new(){{20,"FTP data"},{21,"FTP"},{22,"SSH"},{23,"Telnet"},{25,"SMTP"},{53,"DNS"},{67,"DHCP"},{80,"HTTP"},{110,"POP3"},{123,"NTP"},{143,"IMAP"},{161,"SNMP"},{389,"LDAP"},{443,"HTTPS"},{445,"SMB"},{636,"LDAPS"},{3389,"RDP"},{5900,"VNC"},{8080,"HTTP alternate"},{8443,"HTTPS alternate"}};
        public PortScannerWindow(){InitializeComponent();ThemeWindowManager.Prepare(this);ConnectionRouteBox.ItemsSource=RelayRouteResolver.Choices();ConnectionRouteBox.SelectedIndex=0;view=CollectionViewSource.GetDefaultView(results);ResultsGrid.ItemsSource=view;SourceInitialized+=(_,__)=>{ThemeWindowManager.Apply(this);TaskbarWindowIdentity.Set(this,"NetOps.Workspace.PortScanner");};Loaded+=(_,__)=>LocalizationService.Apply(this);Closed+=(_,__)=>cancellation?.Cancel();OpenOnlyBox.Checked+=(_,__)=>view.Refresh();OpenOnlyBox.Unchecked+=(_,__)=>view.Refresh();view.Filter=x=>OpenOnlyBox?.IsChecked!=true||(x is PortScanResult r&&r.IsOpen);}
        private void PortsBox_KeyDown(object sender,KeyEventArgs e){if(e.Key==Key.Enter)Scan_Click(sender,e);}
        private async void Scan_Click(object sender,RoutedEventArgs e){try{var hosts=NetworkScanParser.ParseHosts(HostBox.Text,256);var ports=NetworkScanParser.ParsePorts(PortsBox.Text);if(hosts.Count==0||ports.Count==0)return;if((long)hosts.Count*ports.Count>20000)throw new InvalidOperationException("The scan contains more than 20,000 host/port combinations.");var selectedRoute=(ConnectionRouteBox.SelectedItem as RelayRouteChoice)?.Id??"Default";using var routeScope=RelayOperationContext.ForRoute(selectedRoute);results.Clear();cancellation?.Cancel();cancellation=new CancellationTokenSource();SetRunning(true);var total=hosts.Count*ports.Count;Progress.Maximum=total;var timeout=SelectedInt(TimeoutBox,500);var concurrency=SelectedInt(ParallelBox,128);using var gate=new SemaphoreSlim(concurrency);var completed=0;var open=0;var tasks=(from host in hosts from port in ports select RunOne(host,port,timeout,gate,cancellation.Token,()=>Interlocked.Increment(ref completed),()=>Interlocked.Increment(ref open),total)).ToArray();await Task.WhenAll(tasks);view.SortDescriptions.Clear();view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PortScanResult.Host),System.ComponentModel.ListSortDirection.Ascending));view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(PortScanResult.Port),System.ComponentModel.ListSortDirection.Ascending));}catch(OperationCanceledException){}catch(Exception ex){ModernMessageWindow.ShowMessage(this,"Port Scanner",ex.Message,ModernMessageKind.Warning);}finally{SetRunning(false);}}
        private async Task RunOne(string host,int port,int timeout,SemaphoreSlim gate,CancellationToken token,Func<int> completed,Func<int> opened,int total){var row=await ScanOneAsync(host,port,timeout,gate,token);if(row.IsOpen)opened();await Dispatcher.InvokeAsync(()=>results.Add(row));var done=completed();await Dispatcher.InvokeAsync(()=>{Progress.Value=done;SummaryText.Text=$"{done} / {total} scanned · {results.Count(x=>x.IsOpen)} open";});}
        private static async Task<PortScanResult> ScanOneAsync(string host,int port,int timeout,SemaphoreSlim gate,CancellationToken token){await gate.WaitAsync(token);try{var row=new PortScanResult{Host=host,Port=port,Service=Services.TryGetValue(port,out var service)?service:"—",Status="Closed / filtered"};try{var remote=await RelayNetworkProbe.RemotePortAsync(host,port,false,null,timeout,token);if(remote!=null){row.Address=remote.Address??"—";row.IsOpen=remote.Success;row.Status=remote.Status;row.ResponseTime=remote.Success?remote.RoundtripTime+" ms":"—";return row;}var addresses=await Dns.GetHostAddressesAsync(host,token);var address=addresses.FirstOrDefault(a=>a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);row.Address=address?.ToString()??"—";if(address==null)return row;using var client=new TcpClient(address.AddressFamily);var watch=Stopwatch.StartNew();using var timeoutCts=CancellationTokenSource.CreateLinkedTokenSource(token);timeoutCts.CancelAfter(timeout);await client.ConnectAsync(address,port,timeoutCts.Token);watch.Stop();row.IsOpen=true;row.Status="Open";row.ResponseTime=watch.ElapsedMilliseconds+" ms";}catch(OperationCanceledException)when(!token.IsCancellationRequested){}catch(SocketException){}catch{}return row;}finally{gate.Release();}}
        private void Cancel_Click(object sender,RoutedEventArgs e)=>cancellation?.Cancel();private void SetRunning(bool value){ScanButton.IsEnabled=!value;CancelButton.IsEnabled=value;Progress.Visibility=value?Visibility.Visible:Visibility.Collapsed;if(!value)cancellation=null;}private static int SelectedInt(ComboBox box,int fallback){var i=box.SelectedItem as ComboBoxItem;return int.TryParse(i?.Tag?.ToString()??i?.Content?.ToString(),out var v)?v:fallback;}
        private void Export_Click(object sender,RoutedEventArgs e){if(results.Count==0)return;var d=new SaveFileDialog{Filter="CSV files (*.csv)|*.csv",FileName="Port-Scan_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".csv"};if(d.ShowDialog(this)!=true)return;File.WriteAllText(d.FileName,"Host;IP Address;Port;Service;Status;Response Time\r\n"+string.Join("\r\n",results.Select(x=>$"{Csv(x.Host)};{Csv(x.Address)};{x.Port};{Csv(x.Service)};{Csv(x.Status)};{Csv(x.ResponseTime)}")),new UTF8Encoding(true));}private static string Csv(string v)=>"\""+(v??"").Replace("\"","\"\"")+"\"";
    }
    public sealed class PortScanResult{public string Host{get;set;}="";public string Address{get;set;}="—";public int Port{get;set;}public string Service{get;set;}="—";public string Status{get;set;}="";public string ResponseTime{get;set;}="—";public bool IsOpen{get;set;}}
}
