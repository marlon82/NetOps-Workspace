using ACLISessionManager.Wpf.Models;using System;using System.Collections.Generic;using System.Data;using System.IO;using System.IO.Compression;using System.Linq;using System.Security.Cryptography;using System.Text;using System.Text.Json;
namespace ACLISessionManager.Wpf.Services
{
 public sealed class ProfileStorageMigrationResult{public int Profiles{get;set;}public int PasswordsUpgraded{get;set;}public string BackupFile{get;set;}}
 public static class ProfileRepository
 {
  private static readonly byte[] PasswordEntropy=Encoding.UTF8.GetBytes("ACLI Session Manager password storage v1"),FileEntropy=Encoding.UTF8.GetBytes("ACLI Session Manager profile file v1"),Header=Encoding.ASCII.GetBytes("ASMPROF1");
  private static string Folder=>NetOpsDataPath.Root;
  public static string FileName=>Path.Combine(Folder,"Profiles.secure");
  private static string LegacyDataFile=>Path.Combine(Folder,"Profiles_dt.ini");
  private static string LegacySchemaFile=>Path.Combine(Folder,"Profiles_sh.ini");
  public static bool NeedsStorageMigration=>!File.Exists(FileName)&&File.Exists(LegacyDataFile);

  public static List<ConnectionProfile> Load()
  {
   if(NeedsStorageMigration)MigrateLegacyStorage();
   var values=File.Exists(FileName)?ReadSecure():new List<ConnectionProfile>();
   return new[]{new ConnectionProfile{Id=0,Name="No profile"}}.Concat(values.Where(profile=>profile.Id!=0)).ToList();
  }

  public static ProfileStorageMigrationResult MigrateLegacyStorage()
  {
   if(!NeedsStorageMigration)return new ProfileStorageMigrationResult();
   var profiles=ReadLegacy();var upgraded=0;
   foreach(var profile in profiles.Where(profile=>profile.Id!=0&&!string.IsNullOrWhiteSpace(profile.EncryptedPassword)&&!profile.EncryptedPassword.StartsWith("DPAPI1:",StringComparison.Ordinal)))
   {
    var clear=DecryptPassword(profile.EncryptedPassword);if(string.IsNullOrEmpty(clear))continue;profile.EncryptedPassword=EncryptPassword(clear);upgraded++;
   }
   Directory.CreateDirectory(Path.Combine(Folder,"Backups"));var backup=Path.Combine(Folder,"Backups","Profiles-before-secure-migration-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+".zip");
   using(var archive=ZipFile.Open(backup,ZipArchiveMode.Create)){archive.CreateEntryFromFile(LegacyDataFile,Path.GetFileName(LegacyDataFile));if(File.Exists(LegacySchemaFile))archive.CreateEntryFromFile(LegacySchemaFile,Path.GetFileName(LegacySchemaFile));}
   WriteSecure(profiles);var verified=ReadSecure();
   if(verified.Count!=profiles.Count||profiles.Any(source=>!verified.Any(target=>target.Id==source.Id&&target.Name==source.Name&&target.User==source.User&&target.EncryptedPassword==source.EncryptedPassword)))throw new InvalidDataException("The encrypted profile migration could not be verified. The legacy files were retained. Backup: "+backup);
   File.Delete(LegacyDataFile);if(File.Exists(LegacySchemaFile))File.Delete(LegacySchemaFile);
   AppendLog("Profile storage migrated to Profiles.secure. Profiles="+profiles.Count+", PasswordsUpgraded="+upgraded+", Backup="+backup);
   return new ProfileStorageMigrationResult{Profiles=profiles.Count,PasswordsUpgraded=upgraded,BackupFile=backup};
  }

  private static List<ConnectionProfile> ReadLegacy()
  {
   var result=new List<ConnectionProfile>();var data=new DataSet();data.ReadXml(LegacyDataFile);if(data.Tables.Count==0)return result;
   foreach(DataRow row in data.Tables[0].Rows){var id=Convert.ToInt32(row["ProfileID"]);if(id==0)continue;result.Add(new ConnectionProfile{Id=id,Name=Convert.ToString(row["name"]),User=Convert.ToString(row["user"]),EncryptedPassword=Convert.ToString(row["pass"])});}return result;
  }
  private static List<ConnectionProfile> ReadSecure()
  {
   var bytes=File.ReadAllBytes(FileName);if(bytes.Length<=Header.Length||!bytes.Take(Header.Length).SequenceEqual(Header))throw new InvalidDataException("The encrypted profile file has an invalid format.");
   try{var json=Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes.Skip(Header.Length).ToArray(),FileEntropy,DataProtectionScope.CurrentUser));return JsonSerializer.Deserialize<List<ConnectionProfile>>(json,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new InvalidDataException("The encrypted profile file contains no valid profiles.");}
   catch(CryptographicException ex){throw new InvalidDataException("The encrypted profile file cannot be decrypted for this Windows user.",ex);}
  }
  public static void Save(IEnumerable<ConnectionProfile> profiles)=>WriteSecure((profiles??Enumerable.Empty<ConnectionProfile>()).Where(profile=>profile.Id!=0).ToList());
  private static void WriteSecure(List<ConnectionProfile> profiles)
  {
   Directory.CreateDirectory(Folder);var json=JsonSerializer.Serialize(profiles);var protectedBytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(json),FileEntropy,DataProtectionScope.CurrentUser);var output=new byte[Header.Length+protectedBytes.Length];Buffer.BlockCopy(Header,0,output,0,Header.Length);Buffer.BlockCopy(protectedBytes,0,output,Header.Length,protectedBytes.Length);
   var temporary=FileName+".new";File.WriteAllBytes(temporary,output);try{if(File.Exists(FileName))File.Replace(temporary,FileName,null,true);else File.Move(temporary,FileName);}finally{if(File.Exists(temporary))File.Delete(temporary);}
  }
  public static string DecryptPassword(string value){if(string.IsNullOrEmpty(value))return "";try{if(value.StartsWith("DPAPI1:",StringComparison.Ordinal))return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value.Substring(7)),PasswordEntropy,DataProtectionScope.CurrentUser));return DecryptLegacyPassword(value);}catch{return "";}}
  private static string DecryptLegacyPassword(string value){if(value.Length<34||value.Length%2!=0)return "";var bytes=Enumerable.Range(0,value.Length/2).Select(index=>Convert.ToByte(value.Substring(index*2,2),16)).ToArray();var iv=bytes.Take(16).ToArray();var cipher=bytes.Skip(16).ToArray();using var md5=MD5.Create();using var aes=Aes.Create();var source=md5.ComputeHash(Encoding.ASCII.GetBytes("09325hiaf/T/(Â§gui23vatq3ab2q4ivq"));var key=new byte[32];Array.Copy(source,0,key,0,16);Array.Copy(source,0,key,15,16);aes.Key=key;aes.IV=iv;using var input=new MemoryStream(cipher);using var crypto=new CryptoStream(input,aes.CreateDecryptor(),CryptoStreamMode.Read);using var reader=new StreamReader(crypto,Encoding.UTF8);return reader.ReadToEnd();}
  public static string EncryptPassword(string value)=>"DPAPI1:"+Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value??""),PasswordEntropy,DataProtectionScope.CurrentUser));
  private static void AppendLog(string message){try{Directory.CreateDirectory(Folder);File.AppendAllText(Path.Combine(Folder,"log.txt"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" - Info - "+message+Environment.NewLine);}catch{}}
 }
}
