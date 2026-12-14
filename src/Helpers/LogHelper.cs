using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Extensibility;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace TSVN.Helpers;

public static class LogHelper
{
    private static TelemetryClient? _client;
    private const string ConnectionString = "InstrumentationKey=3baac5da-a1cb-461f-a82b-ff3d96ddef68;IngestionEndpoint=https://westeurope-0.in.applicationinsights.azure.com/;LiveEndpoint=https://westeurope.livediagnostics.monitor.azure.com/;ApplicationId=a07354ce-5706-4d24-be64-931abbfcb13d";

    public static void GetClient()
    {
        var config = TelemetryConfiguration.CreateDefault();
        config.ConnectionString = ConnectionString;

        _client = new TelemetryClient(config);
    }

    public static async Task LogException(
        string message,
        Exception exception)
    {
        LogToApplicationInsights(message, exception);
    }

    private static void LogToApplicationInsights(
        string message,
        Exception? exception = null)
    {
        try
        {
            if (_client == null)
            {
                GetClient();
            }

            if (_client == null)
            {
                return;
            }

            var properties = new Dictionary<string, string>
            {
                { "version", GetExecutingAssemblyVersion().ToString() },
                { "message", JsonSerializer.Serialize(message) },
            };

            if (exception == null)
            {
                _client.TrackEvent(message, properties);
            }
            else
            {
                _client.TrackException(exception, properties);
            }

            // Flush telemetry and wait briefly to ensure transmission
            _client.Flush();
            Thread.Sleep(100);
        }
        catch (Exception)
        {
            // Ignore errors while trying to log errors
        }
    }

    private static Version GetExecutingAssemblyVersion()
    {
        var ver = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location);

        // read what's defined in [assembly: AssemblyFileVersion("1.2.3.4")]
        return new Version(ver.ProductMajorPart, ver.ProductMinorPart, ver.ProductBuildPart, ver.ProductPrivatePart);
    }
}
