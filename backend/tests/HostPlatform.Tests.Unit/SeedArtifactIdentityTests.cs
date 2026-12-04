using HostPlatform.Infrastructure.Persistence;

namespace HostPlatform.Tests.Unit;

public sealed class SeedArtifactIdentityTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";
    private const string Inventory = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void Required_release_check_needs_both_expected_inputs_and_actual_build_source()
    {
        new SeedArtifactIdentity(Commit, Inventory).Check(true, Commit, Inventory);
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(null, Inventory).Check(true, Commit, Inventory));
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(Commit, Inventory).Check(true, null, Inventory));
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(Commit, Inventory).Check(true, Commit, null));
    }

    [Fact]
    public void An_expected_runtime_value_cannot_fill_missing_or_conflicting_assembly_source()
    {
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(null, Inventory).Check(false, Commit, Inventory));
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(new string('a', 40), Inventory).Check(true, Commit, Inventory));
        Assert.Throws<InvalidOperationException>(() => new SeedArtifactIdentity(Commit, new string('a', 64)).Check(true, Commit, Inventory));
    }

    [Fact]
    public void Ordinary_unverified_artifact_remains_unverified_without_relabeling()
    {
        var artifact = new SeedArtifactIdentity(null, Inventory);
        artifact.Check(false, null, null);
        Assert.Null(artifact.SourceCommit);
    }

    [Fact]
    public void Packaged_inventory_matches_the_stream_used_by_new_execution_receipts()
    {
        var artifact = SeedArtifactIdentity.Read();
        var receipt = new SeedExecutionEvidence().Receipt("console-apply");
        Assert.Equal(artifact.SourceCommit, receipt.SourceCommit);
        Assert.Equal(artifact.SourceInventorySha256, receipt.SourceInventorySha256);
        Assert.Equal(64, artifact.SourceInventorySha256.Length);
    }
}
