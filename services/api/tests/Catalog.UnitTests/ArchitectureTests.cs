using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Catalog.UnitTests;

public static class RepoPaths
{
    public static string ApiRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Catalog.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("services/api nÃ£o encontrado.");
    }
}

public partial class ArchitectureTests
{
    private static string[] References(string project)
    {
        var path = Directory.GetFiles(Path.Combine(RepoPaths.ApiRoot(), project), "*.csproj").Single();
        return XDocument.Load(path).Descendants("ProjectReference")
            .Select(e => Path.GetFileNameWithoutExtension(((string)e.Attribute("Include")!).Replace('\\', '/')))
            .Order()
            .ToArray();
    }

    [Fact]
    public void Dependencias_entre_projetos_seguem_o_ADR()
    {
        Assert.Empty(References("src/Catalog.Domain"));
        Assert.Equal(["Catalog.Domain"], References("src/Catalog.Application"));
        // Api é a raiz de composição: referencia Application e Infrastructure (DI), nunca Domain direto.
        Assert.Equal(["Catalog.Application", "Catalog.Infrastructure"], References("src/Catalog.Api"));
        Assert.Equal(["Catalog.Application", "Catalog.Domain"], References("src/Catalog.Infrastructure"));
        // S3: a CLI do bootstrap e raiz de composicao propria, fora da API (sem referencia a Api nem ao Domain).
        Assert.Equal(["Catalog.Application", "Catalog.Infrastructure"], References("src/Catalog.Cli"));
    }

    [GeneratedRegex(@"\b(DateTime|DateTimeOffset)\s*\.\s*(UtcNow|Now|Today)\b", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ClockRegex();

    [Fact]
    public void Codigo_de_producao_nao_usa_relogio_do_sistema()
    {
        // Complementa o BannedApiAnalyzers (BannedSymbols.txt), que falha o build.
        var offenders = Directory.EnumerateFiles(Path.Combine(RepoPaths.ApiRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => ClockRegex().IsMatch(File.ReadAllText(f)))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Codigo_de_producao_nunca_le_tenant_de_cabecalho_query_ou_corpo()
    {
        // T5: o tenant so vem do claim do ticket + membership (TenantContextMiddleware). Nenhum arquivo de producao cita X-Tenant-*,
        // le "tenantId" de Query/Headers/Form ou monta TenantContext a partir de request.
        var sources = Directory.EnumerateFiles(Path.Combine(RepoPaths.ApiRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            // so codigo: comentarios (// e ///) podem citar o cabecalho para explicar que ele e ignorado
            .ToDictionary(f => f, f => string.Join(Environment.NewLine, File.ReadAllLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal))));
        Assert.NotEmpty(sources);
        var headerOrQuery = new Regex(@"(Headers|Query|Form)\s*\[\s*""[^""]*tenant", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        Assert.Empty(sources.Where(kv => kv.Value.Contains("X-Tenant", StringComparison.OrdinalIgnoreCase) || headerOrQuery.IsMatch(kv.Value)).Select(kv => kv.Key));

        // O tenant do banco (set_config) so sai do AuthenticatedTenant do contexto: nenhum arquivo da Api monta TenantContext.
        Assert.Empty(sources
            .Where(kv => kv.Key.Contains($"{Path.DirectorySeparatorChar}Catalog.Api{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(kv => kv.Value.Contains("new TenantContext(", StringComparison.Ordinal))
            .Select(kv => kv.Key));
    }

    [Fact]
    public void Analisador_de_APIs_proibidas_cobre_o_relogio()
    {
        var banned = File.ReadAllText(Path.Combine(RepoPaths.ApiRoot(), "BannedSymbols.txt"));
        foreach (var symbol in new[] { "DateTime.UtcNow", "DateTime.Now", "DateTimeOffset.UtcNow", "DateTimeOffset.Now" })
        {
            Assert.Contains(symbol, banned, StringComparison.Ordinal);
        }
    }
}
