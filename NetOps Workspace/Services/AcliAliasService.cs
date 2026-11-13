using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text;using System.Text.RegularExpressions;
namespace ACLISessionManager.Wpf.Services
{
    public sealed class AcliAliasEntry{public string Name{get;set;}public string Syntax{get;set;}public string Description{get;set;}public string Command{get;set;}public string Source{get;set;}}
    internal static class AcliAliasService
    {
        public static string PersonalFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".acli","merge.alias");
        public static List<AcliAliasEntry> Load()
        {
            var files=new List<(string Path,string Source)>();var installed=Path.Combine(IntegratedTerminalService.AcliFolder,"acli.alias");if(File.Exists(installed))files.Add((installed,"ACLI default"));
            var personalAcli=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".acli","acli.alias");if(File.Exists(personalAcli))files.Add((personalAcli,"Personal ACLI"));if(File.Exists(PersonalFile))files.Add((PersonalFile,"Personal merge"));
            return files.SelectMany(file=>Parse(file.Path,file.Source)).GroupBy(item=>item.Name,StringComparer.OrdinalIgnoreCase).Select(group=>group.Last()).OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        private static IEnumerable<AcliAliasEntry> Parse(string path,string source)
        {
            var lines=File.ReadAllLines(path,Encoding.Default);for(var index=0;index<lines.Length;index++)
            {
                var line=lines[index];if(string.IsNullOrWhiteSpace(line)||char.IsWhiteSpace(line[0])||line.TrimStart().StartsWith("#")||line.StartsWith("$")||line.StartsWith(":"))continue;
                var syntax=line;var equals=syntax.IndexOf('=');if(equals>=0)syntax=syntax.Substring(0,equals);var description=Regex.Match(syntax,"~:\\s*\"(?<text>.*?)\"");if(description.Success)syntax=syntax.Substring(0,description.Index);syntax=syntax.Trim();var name=syntax.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();if(string.IsNullOrWhiteSpace(name))continue;
                var block=new List<string>{line.TrimEnd()};var next=index+1;while(next<lines.Length&&(string.IsNullOrWhiteSpace(lines[next])||char.IsWhiteSpace(lines[next][0]))){if(!string.IsNullOrWhiteSpace(lines[next]))block.Add(lines[next].TrimEnd());next++;}index=next-1;
                var blockText=string.Join(Environment.NewLine,block);var blockDescription=Regex.Match(blockText,"~:\\s*\"(?<text>.*?)\"").Groups["text"].Value;var command=equals>=0?line.Substring(equals+1).Trim():string.Join(Environment.NewLine,block.Skip(1).Where(value=>!value.TrimStart().StartsWith("~:")&&!value.TrimStart().StartsWith("?:")));
                yield return new AcliAliasEntry{Name=name,Syntax=syntax,Description=blockDescription,Command=command,Source=source};
            }
        }
        public static void Add(string syntax,string command,string description)
        {
            syntax=(syntax??"").Trim();command=(command??"").Trim();if(string.IsNullOrWhiteSpace(syntax)||string.IsNullOrWhiteSpace(command)||syntax.Contains("=")||syntax.Contains("\r")||syntax.Contains("\n"))throw new InvalidDataException("Alias name/syntax and command are required.");
            var name=syntax.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries)[0];if(!Regex.IsMatch(name,@"^[A-Za-z0-9_.-]+$"))throw new InvalidDataException("The alias name contains unsupported characters.");
            if(Load().Any(item=>item.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("An alias with this name already exists: "+name);
            Directory.CreateDirectory(Path.GetDirectoryName(PersonalFile));if(!File.Exists(PersonalFile))File.WriteAllLines(PersonalFile,new[]{"# Personal aliases managed by ACLI Session Manager",""},Encoding.Default);
            File.AppendAllLines(PersonalFile,Serialize(syntax,command,description),Encoding.Default);
        }
        public static void Update(AcliAliasEntry original,string syntax,string command,string description)
        {
            if(original==null)throw new ArgumentNullException(nameof(original));syntax=(syntax??"").Trim();command=(command??"").Trim();
            if(string.IsNullOrWhiteSpace(syntax)||string.IsNullOrWhiteSpace(command)||syntax.Contains("=")||syntax.Contains("\r")||syntax.Contains("\n"))throw new InvalidDataException("Alias name/syntax and command are required.");
            var name=syntax.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries)[0];if(!Regex.IsMatch(name,@"^[A-Za-z0-9_.-]+$"))throw new InvalidDataException("The alias name contains unsupported characters.");
            if(!name.Equals(original.Name,StringComparison.OrdinalIgnoreCase)&&Load().Any(item=>item.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("An alias with this name already exists: "+name);
            Directory.CreateDirectory(Path.GetDirectoryName(PersonalFile));var lines=File.Exists(PersonalFile)?File.ReadAllLines(PersonalFile,Encoding.Default).ToList():new List<string>{"# Personal aliases managed by ACLI Session Manager",""};
            RemoveAliasBlock(lines,original.Name);
            lines.AddRange(Serialize(syntax,command,description));
            File.WriteAllLines(PersonalFile,lines,Encoding.Default);
        }
        private static IEnumerable<string> Serialize(string syntax,string command,string description)
        {
            var safeDescription=(description??"").Replace("\r"," ").Replace("\n"," ").Replace('"','\'').Trim();var commands=(command??"").Replace("\r","").Split('\n');
            if(commands.Length==1)return new[]{syntax+(safeDescription.Length>0?" ~:\""+safeDescription+"\"":"")+" = "+commands[0].Trim()};
            var result=new List<string>{syntax};if(safeDescription.Length>0)result.Add("\t~:\""+safeDescription+"\"");result.AddRange(commands.Where(line=>!string.IsNullOrWhiteSpace(line)).Select(line=>char.IsWhiteSpace(line[0])?line:"\t"+line));return result;
        }
        private static void RemoveAliasBlock(List<string> lines,string name)
        {
            for(var index=0;index<lines.Count;index++)
            {
                var line=lines[index];if(string.IsNullOrWhiteSpace(line)||char.IsWhiteSpace(line[0])||line.TrimStart().StartsWith("#"))continue;
                var current=line.Split(new[]{' ','\t','='},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();if(!string.Equals(current,name,StringComparison.OrdinalIgnoreCase))continue;
                var end=index+1;while(end<lines.Count&&(string.IsNullOrWhiteSpace(lines[end])||char.IsWhiteSpace(lines[end][0])))end++;lines.RemoveRange(index,end-index);return;
            }
        }
    }
}
