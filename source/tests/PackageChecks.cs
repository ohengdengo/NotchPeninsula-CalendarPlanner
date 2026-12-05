using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

// One release gate for Windows build.ps1 and Linux CI/manual builds.
internal static class Program
{
    private const long DllLimit=5_000_000, ZipLimit=15_000_000;
    private static readonly string[] Files=
    ["CalendarPlanner.dll","plugin.json","README.md","MARKETPLACE.md","VALIDATION.md","PERFORMANCE.md",
     "API-REVIEW.md","LICENSE","TYME-LICENSE.txt","LUCIDE-LICENSE.txt","calendar-days.png"];

    private static void Require(bool condition,string error)
    {if(!condition)throw new InvalidDataException(error);}

    private static int Main(string[] args)
    {
        try { Pack(args);return 0; }
        catch(Exception ex) {Console.Error.WriteLine("PACKAGE FAIL: "+ex.Message);return 1;}
    }

    private static void Pack(string[] args)
    {
        Require(args.Length==1,"需要传入已编译的主 DLL 路径。");
        string project=Path.GetFullPath("CalendarPlanner.csproj");
        string version=XDocument.Load(project).Descendants("Version").Single().Value;
        Require(System.Text.RegularExpressions.Regex.IsMatch(version,@"^\d+\.\d+\.\d+$"),"项目版本号无效。");
        Require(File.ReadAllText("README.md").Contains("版本："+version),"README 版本不一致。");
        Require(File.ReadAllText("MARKETPLACE.md").Contains("版本：`"+version+"`"),"市场版本不一致。");
        var source=Path.GetFullPath(args[0]);
        Require(File.Exists(source),"找不到编译后的主 DLL。");
        CheckDll(source,version);
        var root=Path.GetFullPath("artifacts");
        var stage=Path.Combine(root,"CalendarPlanner");
        if(Directory.Exists(stage))Directory.Delete(stage,true);
        Directory.CreateDirectory(stage);
        foreach(var file in Files)
        {
            var from=file switch
            {
                "CalendarPlanner.dll"=>source,
                "calendar-days.png"=>Path.GetFullPath("assets/calendar-days.png"),
                _=>Path.GetFullPath(file)
            };
            File.Copy(from,Path.Combine(stage,file));
        }
        Require(Directory.GetFiles(stage).Select(Path.GetFileName).Order().SequenceEqual(Files.Order()),"安装目录文件清单不符。");
        Require(Directory.GetFiles(stage,"*.dll").Length==1,"安装目录应恰好包含一个主 DLL。");
        var dll=Path.Combine(stage,"CalendarPlanner.dll");
        CheckDll(dll,version);
        using(var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(stage,"plugin.json"))))
            Require(manifest.RootElement.GetProperty("dll").GetString()=="CalendarPlanner.dll","清单 DLL 名称不符。");
        var png=File.ReadAllBytes(Path.Combine(stage,"calendar-days.png"));
        Require(png.Length>1000 && png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),"图标不是有效的 PNG。");
        var zip=Path.Combine(root,$"CalendarPlanner-v{version}.zip");
        if(File.Exists(zip))File.Delete(zip);
        ZipFile.CreateFromDirectory(stage,zip,CompressionLevel.Optimal,includeBaseDirectory:true);
        Require(new FileInfo(zip).Length<ZipLimit,"ZIP 不得达到 15,000,000 字节。");
        using var archive=ZipFile.OpenRead(zip);
        string[] names=archive.Entries.Where(e=>!e.FullName.EndsWith('/')).Select(e=>e.FullName.Replace('\\','/')).Order().ToArray();
        Require(names.SequenceEqual(Files.Select(f=>"CalendarPlanner/"+f).Order()),"ZIP 文件清单不符或含多余文件。");
        var packed=archive.GetEntry("CalendarPlanner/CalendarPlanner.dll") ?? throw new InvalidDataException("ZIP 缺少主 DLL。");
        using var memory=new MemoryStream();using(var input=packed.Open())input.CopyTo(memory);
        var bytes=memory.ToArray();
        Require(bytes.LongLength<DllLimit,"ZIP 内 DLL 不得达到 5,000,000 字节。");
        using(var reader=new PEReader(new MemoryStream(bytes)))
            Require(reader.HasMetadata && reader.GetMetadataReader().GetAssemblyDefinition().Version.ToString(3)==version,"ZIP 内不是对应版本的托管程序集。");
        var hash=Convert.ToHexString(SHA256.HashData(bytes));
        Require(hash==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))),"ZIP 内外 DLL SHA-256 不一致。");
        var report=$"版本：{version}\nDLL：{new FileInfo(dll).Length} / {DllLimit} 字节\nZIP：{new FileInfo(zip).Length} / {ZipLimit} 字节\nDLL SHA-256：{hash}\n文件：{string.Join(", ",names)}\n";
        File.WriteAllText(Path.Combine(root,"package-audit.txt"),report);
        Console.WriteLine("PACKAGE PASS\n"+report);
    }

    private static void CheckDll(string path,string version)
    {
        Require(new FileInfo(path).Length<DllLimit,"DLL 不得达到 5,000,000 字节。");
        Require(AssemblyName.GetAssemblyName(path).Version?.ToString(3)==version,"程序集版本与项目不一致。");
    }
}
