using System.Security.Cryptography;
using System.Text.Json;

namespace HostPlatform.Infrastructure.Persistence;

/// <summary>Packages can include terminal access records. All package files are private operator exports.</summary>
public static class SeedContractFiles
{
    public static void EnsurePrivateDirectory(string directory)
    {
        Directory.CreateDirectory(directory);
        var info = new DirectoryInfo(directory);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Seed directory cannot be linked.");
        if (!OperatingSystem.IsWindows())
        {
            if ((File.GetUnixFileMode(directory) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static void WritePrivate(string path, string contents)
    {
        EnsurePrivateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("Seed file cannot be linked.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temporary, options))
        using (var writer = new StreamWriter(stream)) { writer.Write(contents); writer.Flush(); stream.Flush(true); }
        File.Move(temporary, path, true);
    }

    public static SeedContractManifest ReadManifest(string directory)
    {
        var file = DemoConfigurationSeed.CheckedFile(Path.GetFullPath(directory), "manifest.json");
        if (file.Length > 16 * 1024 * 1024) throw new InvalidOperationException("Seed manifest is too large.");
        var result = JsonSerializer.Deserialize<SeedContractManifest>(File.ReadAllText(file.FullName), SeedContractJson.Options)
            ?? throw new InvalidOperationException("Missing seed manifest.");
        result.Validate();
        if (result.DemoBundleDirectory != null)
        {
            if (result.DemoBundleDirectory != "demo-bundle") throw new InvalidOperationException("Invalid demo bundle directory.");
            DemoConfigurationSeed.ReadBundle(Path.Combine(directory, result.DemoBundleDirectory));
        }
        if (result.StarterRecipe != null) CompleteStarterSeed.Read(Path.GetFullPath(directory));
        foreach (var record in result.Records)
            foreach (var binary in record.Binaries.Values) ReadBinary(directory, binary);
        return result;
    }

    public static byte[] ReadBinary(string root, SeedBinary binary)
    {
        if (binary.File != $"payloads/{binary.Sha256}.bin" || binary.Sha256.Length != 64 ||
            binary.Sha256.Any(ch => !char.IsAsciiHexDigit(ch)) || binary.Length is < 0 or > 8 * 1024 * 1024)
            throw new InvalidOperationException("Invalid seed binary descriptor.");
        var file = DemoConfigurationSeed.CheckedFile(Path.GetFullPath(root), binary.File);
        if (file.Length != binary.Length) throw new InvalidOperationException("Seed binary length mismatch.");
        var bytes = File.ReadAllBytes(file.FullName);
        if (Digest(bytes) != binary.Sha256) throw new InvalidOperationException("Seed binary digest mismatch.");
        return bytes;
    }

    public static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static void Export(string directory, SeedContractManifest manifest)
    {
        EnsurePrivateDirectory(directory);
        if (File.Exists(Path.Combine(directory, "manifest.json")))
            throw new InvalidOperationException("Export into a new directory; existing packages are preserved.");
        var payloadDirectory = Path.Combine(directory, "payloads");
        EnsurePrivateDirectory(payloadDirectory);
        foreach (var record in manifest.Records)
        {
            foreach (var name in record.Values.Keys.ToArray())
            {
                // EF binary scalars serialize as base64. Use model-aware property selection, not string guessing.
                var type = typeof(HostPlatform.Domain.Customer).Assembly.GetTypes().Single(t => t.Name == record.Entity);
                if (type.GetProperty(name)?.PropertyType != typeof(byte[]) || record.Values[name].ValueKind == JsonValueKind.Null) continue;
                var bytes = record.Values[name].GetBytesFromBase64();
                var hash = Digest(bytes);
                var path = Path.Combine(payloadDirectory, hash + ".bin");
                var binary = new SeedBinary("payloads/" + hash + ".bin", bytes.Length, hash);
                if (!File.Exists(path))
                {
                    // Publish a complete private file by a same-directory rename, never by writing its final name.
                    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".pending";
                    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    try
                    {
                        using (var stream = new FileStream(temporary, options)) { stream.Write(bytes); stream.Flush(true); }
                        try { File.Move(temporary, path); }
                        catch (IOException) when (File.Exists(path))
                        {
                            // A concurrent publisher must have produced the exact declared bytes too.
                            ReadBinary(directory, binary);
                        }
                    }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
                ReadBinary(directory, binary);
                record.Values.Remove(name);
                record.Binaries.Add(name, binary);
            }
        }
        manifest.RecordsSha256 = SeedContractJson.Hash(manifest.Records);
        WritePrivate(Path.Combine(directory, "manifest.json"), SeedContractJson.Serialize(manifest));
    }
}
