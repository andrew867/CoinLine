using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HostPlatform.Infrastructure.Persistence;

public sealed record SeedArtifactIdentity(string? SourceCommit, string SourceInventorySha256)
{
    /// <summary>Compare immutable assembly inputs with the independently selected release tuple.</summary>
    public void Check(bool required, string? expectedCommit, string? expectedInventory)
    {
        static bool Hex(string? value, int length) => value?.Length == length && value.All(char.IsAsciiHexDigit);
        if (!Hex(SourceInventorySha256, 64) || SourceCommit != null && !Hex(SourceCommit, 40))
            throw new InvalidOperationException("The packaged seed source identity is invalid.");
        if (required && (SourceCommit == null || expectedCommit == null || expectedInventory == null))
            throw new InvalidOperationException("Verified seed execution requires packaged build source and an expected release commit and inventory digest.");
        if (expectedCommit != null && (!Hex(expectedCommit, 40) ||
                !string.Equals(SourceCommit, expectedCommit, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The packaged build source differs from the expected release source.");
        if (expectedInventory != null && (!Hex(expectedInventory, 64) ||
                !string.Equals(SourceInventorySha256, expectedInventory, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("The packaged seed inventory differs from the expected release inventory.");
    }

    public static SeedArtifactIdentity Read()
    {
        var assembly = typeof(SeedArtifactIdentity).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var commit = Regex.Match(version, @"\+([a-fA-F0-9]{40})$");
        using var stream = assembly.GetManifestResourceStream("SeedSourceInventory")
            ?? throw new InvalidOperationException("The reviewed seed source inventory is missing from this artifact.");
        var digest = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return new(commit.Success ? commit.Groups[1].Value.ToLowerInvariant() : null, digest);
    }
}
