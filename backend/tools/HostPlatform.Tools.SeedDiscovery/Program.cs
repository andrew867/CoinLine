using System.Text.Json;
using HostPlatform.Tools.SeedDiscovery;

if(args.Length!=3 || args[0] is not ("verify" or "write"))
{
    Console.Error.WriteLine("Usage: seed-discovery verify|write <repository-root> <lock-file>");
    return 2;
}
var current=Discovery.DiscoverRepository(args[1]);
if(args[0]=="write")
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
    File.WriteAllText(args[2],Discovery.SerializeLock(current));
    Console.WriteLine($"Wrote discovery lock for {current.Sources.Length} shipped source/input files. Review and commit its changes.");
    return 0;
}
if(!File.Exists(args[2])) { Console.Error.WriteLine("Reviewed discovery lock is missing."); return 1; }
var reviewed=JsonSerializer.Deserialize<DiscoveryLock>(File.ReadAllText(args[2]),Discovery.Json)
    ?? throw new InvalidOperationException("Invalid discovery lock.");
var changes=Discovery.Compare(reviewed,current);
Console.WriteLine(JsonSerializer.Serialize(new {schemaVersion=1,verified=changes.Length==0,sourceFiles=current.Sources.Length,changes},Discovery.Json));
return changes.Length==0?0:1;
