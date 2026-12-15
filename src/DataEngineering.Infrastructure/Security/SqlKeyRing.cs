using System.Xml.Linq;
using DataEngineering.Infrastructure.Storage;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.SqlClient;

namespace DataEngineering.Infrastructure.Security;

/// <summary>
/// The Data Protection key ring in the metadata database, so every web server decrypts the same secrets without a
/// shared folder. On first use, keys already in the keys folder are imported, so existing secrets stay readable.
/// Keys are protected at rest by the certificate when one is configured (KeyCertificateThumbprint); otherwise by the
/// database's own access control, as the keys folder was by its file permissions.
/// </summary>
public sealed class SqlKeyRing(string connectionString, string legacyFolder) : IXmlRepository
{
    private readonly object _gate = new();
    private bool _ready;

    public const string CreateSql = """
        IF SCHEMA_ID(N'de') IS NULL EXEC(N'CREATE SCHEMA de');
        IF OBJECT_ID(N'de.dp_keys', N'U') IS NULL
        CREATE TABLE de.dp_keys (
            name nvarchar(200) NOT NULL CONSTRAINT PK_de_dp_keys PRIMARY KEY,
            xml nvarchar(max) NOT NULL,
            created_utc datetime2(3) NOT NULL CONSTRAINT DF_de_dp_keys_created DEFAULT SYSUTCDATETIME());
        """;

    private SqlConnection Open()
    {
        var db = new SqlConnection(connectionString);
        db.Open();
        lock (_gate)
        {
            if (!_ready)
            {
                using (var cmd = db.CreateCommand()) { cmd.CommandText = CreateSql; cmd.ExecuteNonQuery(); }
                ImportFolder(db);
                _ready = true;
            }
        }
        return db;
    }

    /// <summary>Copies key files from the keys folder once (when the table has none of them).</summary>
    private void ImportFolder(SqlConnection db)
    {
        if (!Directory.Exists(legacyFolder)) return;
        foreach (var file in Directory.EnumerateFiles(legacyFolder, "*.xml"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "IF NOT EXISTS (SELECT 1 FROM de.dp_keys WHERE name = @n) INSERT de.dp_keys (name, xml) VALUES (@n, @x)";
            SqlMetadataStore.P(cmd, "@n", name);
            SqlMetadataStore.P(cmd, "@x", File.ReadAllText(file));
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT xml FROM de.dp_keys ORDER BY created_utc";
        using var r = cmd.ExecuteReader();
        var list = new List<XElement>();
        while (r.Read()) list.Add(XElement.Parse(r.GetString(0)));
        return list;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "IF NOT EXISTS (SELECT 1 FROM de.dp_keys WHERE name = @n) INSERT de.dp_keys (name, xml) VALUES (@n, @x)";
        SqlMetadataStore.P(cmd, "@n", string.IsNullOrWhiteSpace(friendlyName) ? Guid.NewGuid().ToString() : friendlyName);
        SqlMetadataStore.P(cmd, "@x", element.ToString(SaveOptions.DisableFormatting));
        cmd.ExecuteNonQuery();
    }
}
