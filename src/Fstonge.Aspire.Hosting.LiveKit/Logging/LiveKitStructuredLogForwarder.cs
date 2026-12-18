using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using System.Net.Sockets;

namespace Aspire.Hosting;

internal sealed class LiveKitStructuredLogForwarder(
    IResource resource,
    ResourceLoggerService resourceLoggerService,
    ResourceNotificationService resourceNotificationService,
    IConfiguration configuration,
    ILogger<LiveKitStructuredLogForwarder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        var endpointValue = configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"]
            ?? configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]
            ?? configuration["ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL"];
        if (!Uri.TryCreate(endpointValue, UriKind.Absolute, out var endpoint))
        {
            throw new InvalidOperationException(
                $"Structured log forwarding is enabled for resource '{resource.Name}', but no valid OTLP endpoint is configured. "
                + "Set OTEL_EXPORTER_OTLP_LOGS_ENDPOINT, OTEL_EXPORTER_OTLP_ENDPOINT, "
                + "or ASPIRE_DASHBOARD_OTLP_ENDPOINT_URL.");
        }

        var headers = GetHeaders(configuration);
        var protocol = GetProtocol(configuration, endpointValue!);
        using var watchCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var forwarders = new Dictionary<string, Task>(StringComparer.Ordinal);

        try
        {
            await foreach (var resourceEvent in resourceNotificationService.WatchAsync(watchCancellation.Token))
            {
                if (resourceEvent.Resource != resource || forwarders.ContainsKey(resourceEvent.ResourceId))
                {
                    continue;
                }

                forwarders.Add(resourceEvent.ResourceId, ForwardInstanceAsync(resourceEvent.ResourceId));
            }
        }
        catch (OperationCanceledException) when (watchCancellation.IsCancellationRequested)
        {
        }
        finally
        {
            await watchCancellation.CancelAsync();
            await Task.WhenAll(forwarders.Values);
        }

        async Task ForwardInstanceAsync(string resourceId)
        {
            try
            {
                await ForwardLogsAsync(resourceId, endpoint, headers, protocol, watchCancellation.Token);
            }
            catch
            {
                await watchCancellation.CancelAsync();
                throw;
            }
        }
    }

    private async Task ForwardLogsAsync(
        string resourceId,
        Uri endpoint,
        string? headers,
        OtlpExportProtocol protocol,
        CancellationToken stoppingToken)
    {
        var resourcePrefix = resource.Name + "-";
        var instanceId = resourceId.StartsWith(resourcePrefix, StringComparison.Ordinal)
            ? resourceId[resourcePrefix.Length..]
            : null;
        var serviceName = instanceId is not null || resourceId == resource.Name ? resource.Name : resourceId;
        var attributes = ResourceBuilder.CreateDefault().Build().Attributes
            .Where(attribute => attribute.Key != "service.instance.id");
        var resourceBuilder = ResourceBuilder.CreateEmpty()
            .AddAttributes(attributes)
            .AddService(serviceName, autoGenerateServiceInstanceId: false, serviceInstanceId: instanceId);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOpenTelemetry().WithLogging(
            logging =>
            {
                logging.SetResourceBuilder(
                    resourceBuilder);
                logging.AddOtlpExporter(exporter =>
                {
                    exporter.Endpoint = endpoint;
                    exporter.Headers = headers;
                    exporter.Protocol = protocol;
                });
            },
            options =>
            {
                options.IncludeFormattedMessage = true;
                options.IncludeScopes = true;
                options.ParseStateValues = true;
            });

        using var serviceProvider = services.BuildServiceProvider();
        var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();
        var resourceLogger = loggerFactory.CreateLogger($"LiveKit.{resource.Name}");
        var logParser = new LiveKitLogParser();
        logger.LogInformation(
            "Forwarding structured logs for resource {ResourceName} to OTLP endpoint {OtlpEndpoint}",
            resource.Name,
            endpoint);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var entries in resourceLoggerService.WatchAsync(resourceId).WithCancellation(stoppingToken))
                {
                    foreach (var entry in entries)
                    {
                        try
                        {
                            var record = logParser.Parse(entry.Content, entry.IsErrorMessage, entry.LineNumber);
                            using (resourceLogger.BeginScope(record.Properties))
                            {
                                resourceLogger.Log(record.Level, "{ResourceLogMessage}", record.Message);
                            }
                        }
                        catch (Exception ex) when (IsConnectionOrCancellationException(ex))
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            logger.LogDebug(
                                ex,
                                "Failed to parse or forward log record for resource {ResourceName}",
                                resource.Name);
                        }
                    }
                }

                break;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (IsConnectionOrCancellationException(ex))
            {
                logger.LogDebug(
                    ex,
                    "Log streaming for resource {ResourceName} was interrupted. Retrying.",
                    resource.Name);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(
                    ex,
                    "An unexpected error occurred while forwarding logs for resource {ResourceName}.",
                    resource.Name);
                throw;
            }
        }
    }

    internal static bool IsConnectionOrCancellationException(Exception ex)
    {
        if (ex is OperationCanceledException
            or IOException
            or SocketException
            or ObjectDisposedException)
        {
            return true;
        }

        if (ex.GetType().FullName?.StartsWith("StreamJsonRpc", StringComparison.Ordinal) == true)
        {
            return true;
        }

        if (ex is AggregateException agg)
        {
            return agg.InnerExceptions.Any(IsConnectionOrCancellationException);
        }

        return ex.InnerException is not null && IsConnectionOrCancellationException(ex.InnerException);
    }

    private static string? GetHeaders(IConfiguration configuration)
    {
        return configuration["OTEL_EXPORTER_OTLP_LOGS_HEADERS"]
            ?? configuration["OTEL_EXPORTER_OTLP_HEADERS"]
            ?? (configuration["AppHost:OtlpApiKey"] is { } apiKey
                ? $"x-otlp-api-key={apiKey}"
                : null);
    }

    private static OtlpExportProtocol GetProtocol(IConfiguration configuration, string endpoint)
    {
        var protocol = configuration["OTEL_EXPORTER_OTLP_LOGS_PROTOCOL"]
            ?? configuration["OTEL_EXPORTER_OTLP_PROTOCOL"];
        if (protocol is not null)
        {
            return protocol.ToLowerInvariant() switch
            {
                "grpc" => OtlpExportProtocol.Grpc,
                "http/protobuf" => OtlpExportProtocol.HttpProtobuf,
                _ => throw new InvalidOperationException(
                    $"Unsupported OTLP protocol '{protocol}'. Use 'grpc' or 'http/protobuf'.")
            };
        }

        return endpoint.EndsWith("/v1/logs", StringComparison.OrdinalIgnoreCase)
            ? OtlpExportProtocol.HttpProtobuf
            : OtlpExportProtocol.Grpc;
    }
}
