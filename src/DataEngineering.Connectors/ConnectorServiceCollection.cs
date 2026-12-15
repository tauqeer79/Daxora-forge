using DataEngineering.Connectors.Abstractions;
using DataEngineering.Connectors.Dremio;
using DataEngineering.Connectors.Files;
using DataEngineering.Connectors.Oracle;
using DataEngineering.Connectors.SqlServer;

namespace DataEngineering.Connectors;

/// <summary>Built-in plugins. A new connector is one class implementing <see cref="IConnector"/> added here.</summary>
public static class BuiltInConnectors
{
    public static IReadOnlyList<IConnector> Create() =>
    [
        new ExcelConnector(),
        new CsvConnector(),
        new SqlServerConnector(),
        new OracleConnector(),
        new DremioConnector(),
        new Rest.RestConnector(),
        new Sql.PostgresConnector(),
        new Sql.MySqlConnector(),
        new Sql.OdbcConnector(),
        new Rest.ODataConnector(),
        new JsonFileConnector(),
        new ParquetConnector(),
        new CsvExportConnector(),
        new Cloud.CloudFileConnector(),
        new Sql.SnowflakeConnector(),
        new Sql.FabricConnector(),
        new Rest.SalesforceConnector(),
        new Rest.HubSpotConnector(),
        new Rest.DynamicsConnector(),
        new Rest.ShopifyConnector(),
        new Rest.ZendeskConnector(),
        new Rest.JiraConnector(),
        new Rest.ServiceNowConnector(),
        new Rest.StripeConnector(),
        new Rest.FreshdeskConnector(),
        new Rest.XeroConnector(),
        new Rest.SapConnector(),
        new Rest.NetSuiteConnector(),
        new Rest.GoogleAdsConnector(),
        new Rest.GoogleAnalyticsConnector(),
        new Rest.OdooConnector(),
        new Rest.BusinessCentralConnector(),
        new Rest.OracleFusionConnector(),
        new Rest.ZohoCrmConnector(),
        new Streaming.KafkaConnector(),
    ];
}
