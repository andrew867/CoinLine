using HostPlatform.Tools.SeedDiscovery;
using Xunit;

namespace HostPlatform.Tools.SeedDiscovery.Tests;

public sealed class DiscoveryTests
{
    private const string File="backend/src/Fixture/Seed.cs";
    private static DiscoveryLock Scan(string source)=>Discovery.Discover([new(File,source)]);

    [Fact]
    public void New_conditional_producer_writing_the_same_entity_is_discovered()
    {
        const string original="class Seed { void Apply(Db db) { db.Customers.Add(new Customer()); } }";
        const string changed="class Seed { void Apply(Db db) { db.Customers.Add(new Customer()); if (db.Demo) db.Customers.Add(new Customer()); } }";
        var before=Scan(original); var after=Scan(changed);
        Assert.Equal(before.Sources[0].Calls,after.Sources[0].Calls);
        Assert.Equal(0,before.Sources[0].Branches);
        Assert.Equal(1,after.Sources[0].Branches);
        var drift=Assert.Single(Discovery.Compare(before,after));
        Assert.Contains("Seed.Apply(Db)",drift.Methods);
    }

    [Fact]
    public void Changed_values_and_new_helpers_cannot_hide_behind_an_existing_entity_catalogue()
    {
        const string original="class Seed { void Apply(Db db) { db.Customers.Add(new Customer { Code = \"first\" }); } }";
        const string value="class Seed { void Apply(Db db) { db.Customers.Add(new Customer { Code = \"second\" }); } }";
        Assert.Single(Discovery.Compare(Scan(original),Scan(value)));
        var helper=Discovery.Discover([new(File,original),
            new("backend/src/Fixture/Helper.cs","class Helper { void More(Db db) { db.Customers.Add(new Customer()); } }")]);
        Assert.Contains(Discovery.Compare(Scan(original),helper),change=>change.Status=="added");
    }

    [Fact]
    public void Startup_registration_and_configuration_drift_are_fenced()
    {
        var before=Discovery.Discover([new("backend/src/Api/Program.cs","builder.Services.AddHostedService<One>();"),
            new("docker/compose.yml","DEMO: false\n")]);
        var after=Discovery.Discover([new("backend/src/Api/Program.cs","builder.Services.AddHostedService<Two>();"),
            new("docker/compose.yml","DEMO: true\n")]);
        Assert.Equal(2,Discovery.Compare(before,after).Length);
    }

    [Fact]
    public void Disabled_preprocessor_seed_branches_are_not_dropped()
    {
        const string original="class S { void Apply() {\n#if FUTURE\n Save(1);\n#endif\n} }";
        const string changed="class S { void Apply() {\n#if FUTURE\n Save(2);\n#endif\n} }";
        Assert.Single(Discovery.Compare(Scan(original),Scan(changed)));
    }

    [Fact]
    public void Formatting_and_comments_do_not_create_csharp_drift_or_expose_literals()
    {
        const string first="class Seed { void Apply() { Save(\"private-fixture-value\"); } }";
        const string second="/// <summary>explanation</summary>\nclass Seed\n{ void Apply() { /* note */ Save(\"private-fixture-value\"); } }";
        var before=Scan(first); var after=Scan(second);
        Assert.Empty(Discovery.Compare(before,after));
        var json=System.Text.Json.JsonSerializer.Serialize(before,Discovery.Json);
        Assert.DoesNotContain("private-fixture-value",json);
        Assert.Contains("Save",json);
    }

    [Fact]
    public void Invalid_syntax_and_unsupported_lock_versions_fail_closed()
    {
        Assert.Throws<InvalidOperationException>(()=>Scan("class {"));
        var baseline=Scan("class S {}");
        Assert.Throws<InvalidOperationException>(()=>Discovery.Compare(baseline with {SchemaVersion=2},baseline));
    }

    [Fact]
    public void Added_and_removed_inputs_and_changed_preprocessor_conditions_are_discovered()
    {
        var before=Scan("class S {}\n#if FIRST\nclass Hidden {}\n#endif");
        var after=Scan("class S {}\n#if SECOND\nclass Hidden {}\n#endif");
        Assert.Single(Discovery.Compare(before,after));
        var empty=Discovery.Discover([]);
        Assert.Equal("removed",Assert.Single(Discovery.Compare(before,empty)).Status);
        Assert.Equal("added",Assert.Single(Discovery.Compare(empty,before)).Status);
    }

    [Fact]
    public void Method_names_include_namespace_and_ignore_parameter_type_spacing()
    {
        var before=Scan("namespace Product.Seeding; class Seed { void Apply(Dictionary<string,int> data) {} }");
        var after=Scan("namespace Product.Seeding; class Seed { void Apply(Dictionary < string, int > data) {} }");
        Assert.Empty(Discovery.Compare(before,after));
        Assert.Equal("Product.Seeding.Seed.Apply(Dictionary<string,int>)",Assert.Single(before.Sources[0].Methods).Id);
    }

    [Fact]
    public void Compact_source_rows_round_trip_without_losing_review_metadata()
    {
        var inventory=Discovery.Discover([new(File,"namespace Product; class S { void Apply() { if (Enabled()) Save(); } }"),
            new("backend/src/Fixture/Other.cs","class Other {}")]);
        var json=Discovery.SerializeLock(inventory);
        var restored=System.Text.Json.JsonSerializer.Deserialize<DiscoveryLock>(json,Discovery.Json)!;
        Assert.Empty(Discovery.Compare(inventory,restored));
        Assert.DoesNotContain("\n      ",json);
        Assert.Equal(2,json.Split('\n').Count(line=>line.StartsWith("    {\"path\":",StringComparison.Ordinal)));
        var seed=restored.Sources.Single(row=>row.Path==File);
        Assert.Single(seed.Methods);
        Assert.Contains("Save",seed.Calls);
    }
}
