using OpsViz2.Core.Import;

namespace OpsViz2.Core.Tests;

public class ConnectionStringTests
{
    [Fact]
    public void Default_has_encrypt_off_and_trusted_certificate()
    {
        var cs = SqlTransferLoader.DefaultConnectionString;
        Assert.Contains("Encrypt=False", cs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TrustServerCertificate=True", cs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PISQL3", cs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normalize_strips_oledb_provider()
    {
        var cs = SqlTransferLoader.NormalizeConnectionString(
            "Provider=SQLOLEDB;Data Source=PISQL3;Initial Catalog=iomsdb;Integrated Security=SSPI");
        Assert.DoesNotContain("Provider", cs, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Data Source=PISQL3", cs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normalize_adds_encrypt_and_trust_if_missing()
    {
        var cs = SqlTransferLoader.NormalizeConnectionString("Data Source=SERVER;Initial Catalog=db;Integrated Security=SSPI");
        Assert.Contains("Encrypt=False", cs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TrustServerCertificate=True", cs, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Normalize_keeps_explicit_security_settings()
    {
        var cs = SqlTransferLoader.NormalizeConnectionString(
            "Data Source=SERVER;Initial Catalog=db;Encrypt=True;TrustServerCertificate=False");
        Assert.Contains("Encrypt=True", cs);
        Assert.Contains("TrustServerCertificate=False", cs);
        Assert.DoesNotContain("Encrypt=False", cs);
    }

    [Fact]
    public void OleDb_string_is_built_from_sqlclient_string()
    {
        var oledb = SqlTransferLoader.BuildOleDbConnectionString(
            "Data Source=PISQL3;Initial Catalog=iomsdb;Integrated Security=SSPI;Encrypt=False;TrustServerCertificate=True");
        Assert.StartsWith("Provider=SQLOLEDB", oledb);
        Assert.Contains("Data Source=PISQL3", oledb);
        Assert.Contains("Initial Catalog=iomsdb", oledb);
        Assert.Contains("Integrated Security=SSPI", oledb);
        Assert.DoesNotContain("Encrypt", oledb, StringComparison.OrdinalIgnoreCase);
    }
}
