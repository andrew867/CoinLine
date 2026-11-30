using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HostPlatform.Tools.SeedDiscovery;

public sealed record SourceInput(string Path, string Text);
public sealed record MethodShape(string Id, string TokenSha256, int Branches, int Mutations, string[] Calls);
public sealed record SourceShape(string Path, string Sha256, int Branches, int Mutations, string[] Calls, MethodShape[] Methods);
public sealed record DiscoveryLock(int SchemaVersion, string Scope, SourceShape[] Sources);
public sealed record DiscoveryChange(string Path, string Status, string[] Methods);

/// <summary>
/// Conservative shipped-source fence, independent of runtime entity names.
/// This inventories syntax and inputs; it does not claim semantic reachability or branch execution.
/// </summary>
public static class Discovery
{
    public const string Scope = "coinline-shipped-backend-and-startup-inputs-v1";
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static JsonSerializerOptions CompactJson { get; } = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> IgnoredDirectories = ["bin", "obj", "node_modules", ".git"];
    private static readonly HashSet<string> TextExtensions = [".csproj", ".props", ".targets", ".json", ".yml", ".yaml", ".sh", ".ps1", ".py", ".conf", ".sln", ".slnx"];

    public static string SerializeLock(DiscoveryLock inventory)
    {
        // One complete source row per line keeps generated review diffs bounded.
        return "{\n  \"schemaVersion\": " + JsonSerializer.Serialize(inventory.SchemaVersion) +
            ",\n  \"scope\": " + JsonSerializer.Serialize(inventory.Scope) + ",\n  \"sources\": [\n" +
            string.Join(",\n", inventory.Sources.Select(source => "    " + JsonSerializer.Serialize(source, CompactJson))) +
            "\n  ]\n}\n";
    }

    public static DiscoveryLock DiscoverRepository(string root)
    {
        root = Path.GetFullPath(root);
        if (!File.Exists(Path.Combine(root, "backend/HostPlatform.sln")))
            throw new InvalidOperationException("Choose the CoinLine repository root.");
        var paths = new List<string>();
        foreach (var directory in new[] { "backend", "docker", "scripts", "fixtures/seeds" })
        {
            var full = Path.Combine(root, directory);
            if (!Directory.Exists(full)) continue;
            paths.AddRange(Directory.EnumerateFiles(full, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
            }).Where(file => Included(Path.GetRelativePath(root,file).Replace('\\','/'))));
        }
        if (File.Exists(Path.Combine(root,"global.json"))) paths.Add(Path.Combine(root,"global.json"));
        paths.AddRange(Directory.EnumerateFiles(Path.Combine(root,".github/workflows"),"*",SearchOption.TopDirectoryOnly)
            .Where(file => TextExtensions.Contains(Path.GetExtension(file))));
        return Discover(paths.Distinct(StringComparer.Ordinal).Select(file =>
            new SourceInput(Path.GetRelativePath(root,file).Replace('\\','/'), File.ReadAllText(file))));
    }

    private static bool Included(string relative)
    {
        var segments = relative.Split('/');
        if (segments.Any(IgnoredDirectories.Contains)) return false;
        if (relative.StartsWith("backend/tests/", StringComparison.Ordinal)) return false;
        var extension = Path.GetExtension(relative);
        if (segments[0] == "scripts" && extension is not (".sh" or ".ps1" or ".py")) return false;
        return extension == ".cs" || TextExtensions.Contains(extension) || segments[^1].StartsWith("Dockerfile",StringComparison.Ordinal);
    }

    public static DiscoveryLock Discover(IEnumerable<SourceInput> source)
    {
        var rows = new List<SourceShape>();
        foreach (var input in source.OrderBy(input => input.Path,StringComparer.Ordinal))
        {
            if (Path.IsPathRooted(input.Path) || input.Path.Contains('\\') || input.Path.Split('/').Any(p => p is "" or "." or ".."))
                throw new InvalidOperationException("Discovery paths must be relative and normalized.");
            var text = input.Text.Replace("\r\n","\n").Replace("\r","\n");
            if (!input.Path.EndsWith(".cs",StringComparison.Ordinal))
            {
                rows.Add(new(input.Path,Hash(text),0,0,[],[]));
                continue;
            }
            var tree = CSharpSyntaxTree.ParseText(text,new CSharpParseOptions(LanguageVersion.Preview));
            if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new InvalidOperationException($"Cannot inventory invalid C# syntax in {input.Path}.");
            var root = tree.GetRoot();
            var methods = root.DescendantNodes().Where(node => node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax)
                .Select(node => new MethodShape(MethodId(node),TokenHash(node),BranchCount(node),MutationCount(node),Calls(node)))
                .OrderBy(method => method.Id,StringComparer.Ordinal).ThenBy(method => method.TokenSha256,StringComparer.Ordinal).ToArray();
            rows.Add(new(input.Path,TokenHash(root),BranchCount(root),MutationCount(root),Calls(root),methods));
        }
        if (rows.Select(row=>row.Path).Distinct(StringComparer.Ordinal).Count()!=rows.Count)
            throw new InvalidOperationException("Duplicate discovery source paths.");
        return new(1,Scope,rows.ToArray());
    }

    public static DiscoveryChange[] Compare(DiscoveryLock reviewed, DiscoveryLock current)
    {
        if(reviewed.SchemaVersion!=1 || current.SchemaVersion!=1 || reviewed.Scope!=Scope || current.Scope!=Scope)
            throw new InvalidOperationException("Unsupported discovery lock version.");
        var expected=reviewed.Sources.ToDictionary(row=>row.Path,StringComparer.Ordinal);
        var observed=current.Sources.ToDictionary(row=>row.Path,StringComparer.Ordinal);
        var changes=new List<DiscoveryChange>();
        foreach(var path in expected.Keys.Union(observed.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if(!expected.TryGetValue(path,out var before)) { changes.Add(new(path,"added",observed[path].Methods.Select(m=>m.Id).ToArray())); continue; }
            if(!observed.TryGetValue(path,out var after)) { changes.Add(new(path,"removed",before.Methods.Select(m=>m.Id).ToArray())); continue; }
            if(JsonSerializer.Serialize(before,Json)!=JsonSerializer.Serialize(after,Json))
            {
                var old=before.Methods.GroupBy(m=>m.Id).ToDictionary(g=>g.Key,g=>string.Join("/",g.Select(m=>m.TokenSha256)),StringComparer.Ordinal);
                var next=after.Methods.GroupBy(m=>m.Id).ToDictionary(g=>g.Key,g=>string.Join("/",g.Select(m=>m.TokenSha256)),StringComparer.Ordinal);
                changes.Add(new(path,"changed",old.Keys.Union(next.Keys,StringComparer.Ordinal)
                    .Where(id=>old.GetValueOrDefault(id)!=next.GetValueOrDefault(id)).Order(StringComparer.Ordinal).ToArray()));
            }
        }
        return changes.ToArray();
    }

    private static string MethodId(SyntaxNode node)
    {
        var namespaces=node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse()
            .Select(space=>string.Concat(space.Name.DescendantTokens().Select(token=>token.Text)));
        var owners=node.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(type=>type.Identifier.ValueText);
        var name=node switch
        {
            MethodDeclarationSyntax method=>method.Identifier.ValueText,
            ConstructorDeclarationSyntax constructor=>constructor.Identifier.ValueText,
            LocalFunctionStatementSyntax local=>local.Identifier.ValueText,
            _=>node.Kind().ToString()
        };
        var parameterList=node switch
        {
            BaseMethodDeclarationSyntax method=>method.ParameterList,
            LocalFunctionStatementSyntax local=>local.ParameterList,
            _=>null
        };
        var parameters=parameterList==null?"":string.Join(",",parameterList.Parameters.Select(parameter=>parameter.Type==null
            ? "" : string.Concat(parameter.Type.DescendantTokens().Select(token=>token.Text))));
        return string.Join(".",namespaces.Concat(owners).Append(name))+"("+parameters+")";
    }

    private static int BranchCount(SyntaxNode node) => node.DescendantNodesAndSelf().Count(part => part is
        IfStatementSyntax or ElseClauseSyntax or SwitchStatementSyntax or SwitchExpressionSyntax or
        SwitchSectionSyntax or SwitchExpressionArmSyntax or ConditionalExpressionSyntax or
        ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax or
        CatchClauseSyntax or WhenClauseSyntax);

    private static int MutationCount(SyntaxNode node) => node.DescendantNodesAndSelf().Count(part =>
        part is AssignmentExpressionSyntax ||
        part.IsKind(SyntaxKind.PreIncrementExpression) || part.IsKind(SyntaxKind.PostIncrementExpression) ||
        part.IsKind(SyntaxKind.PreDecrementExpression) || part.IsKind(SyntaxKind.PostDecrementExpression) ||
        part is InvocationExpressionSyntax call && CallName(call) is
            "Add" or "AddRange" or "Remove" or "RemoveRange" or "Update" or "UpdateRange" or
            "SaveChanges" or "SaveChangesAsync" or "ExecuteSqlRaw" or "ExecuteSqlRawAsync" or
            "ExecuteUpdate" or "ExecuteUpdateAsync" or "InsertData" or "MigrateAsync" or "EnsureCreatedAsync");

    private static string[] Calls(SyntaxNode node) => node.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
        .Select(CallName).Where(name=>name.Length>0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private static string CallName(InvocationExpressionSyntax call) => call.Expression switch
    {
        MemberAccessExpressionSyntax member=>member.Name.Identifier.ValueText,
        SimpleNameSyntax name=>name.Identifier.ValueText,
        _=>"indirect"
    };

    private static string TokenHash(SyntaxNode node)
    {
        var tokens=node.DescendantTokens(descendIntoTrivia:false).Select(token=>token.RawKind+":"+token.Text);
        var directives=node.DescendantTrivia(descendIntoTrivia:true)
            .Where(trivia=>trivia.IsDirective).Select(trivia=>trivia.ToFullString().Trim());
        // Disabled preprocessor branches are also reviewed, even when this host does not execute them.
        var disabled=node.DescendantTrivia(descendIntoTrivia:true).Where(trivia=>trivia.IsKind(SyntaxKind.DisabledTextTrivia)).Select(trivia=>trivia.ToFullString());
        return Hash(string.Join("\n",tokens)+"\n#directives\n"+string.Join("\n",directives)+"\n#disabled\n"+string.Join("\n",disabled));
    }
    private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
