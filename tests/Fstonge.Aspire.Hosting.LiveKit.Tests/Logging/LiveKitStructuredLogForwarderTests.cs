using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Google.Protobuf;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Fstonge.Aspire.Hosting.LiveKit.Tests.Logging;

public sealed class LiveKitStructuredLogForwarderTests
{
    [Fact]
    public async Task StartAsync_ReportsMissingOtlpEndpoint()
    {
        var resource = DistributedApplicationBuilderTestHost.CreateBuilder().AddLiveKitServer("livekit").Resource;
        using var forwarder = new LiveKitStructuredLogForwarder(
            resource,
            null!,
            null!,
            new ConfigurationBuilder().Build(),
            NullLogger<LiveKitStructuredLogForwarder>.Instance);

        await forwarder.StartAsync(TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await forwarder.ExecuteTask!);

        Assert.Contains("no valid OTLP endpoint is configured", exception.Message);
        Assert.Contains("livekit", exception.Message);
    }

    [Fact]
    public async Task StartAsync_RejectsUnsupportedOtlpProtocol()
    {
        var resource = DistributedApplicationBuilderTestHost.CreateBuilder().AddLiveKitServer("livekit").Resource;
        using var forwarder = new LiveKitStructuredLogForwarder(
            resource,
            null!,
            null!,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = "http://localhost:4318",
                ["OTEL_EXPORTER_OTLP_LOGS_PROTOCOL"] = "unsupported"
            }).Build(),
            NullLogger<LiveKitStructuredLogForwarder>.Instance);

        await forwarder.StartAsync(TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await forwarder.ExecuteTask!);
        Assert.Contains("Unsupported OTLP protocol", exception.Message);
    }

    [Fact]
    public async Task StartAsync_ForwardsEachInstanceWithItsOwnResourceIdentity()
    {
        using var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var builder = DistributedApplicationBuilderTestHost.CreateBuilder();
        var resource = builder.AddLiveKitServer("livekit").Resource;
        using var serviceProvider = builder.Services.BuildServiceProvider();
        var resourceLoggerService = serviceProvider.GetRequiredService<ResourceLoggerService>();
        var notifications = serviceProvider.GetRequiredService<ResourceNotificationService>();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = $"http://127.0.0.1:{port}/v1/logs",
                ["OTEL_EXPORTER_OTLP_LOGS_PROTOCOL"] = "http/protobuf"
            })
            .Build();
        using var forwarder = new LiveKitStructuredLogForwarder(
            resource,
            resourceLoggerService,
            notifications,
            configuration,
            NullLogger<LiveKitStructuredLogForwarder>.Instance);
        var cancellationToken = TestContext.Current.CancellationToken;
        var exportTask = Task.Run(async () =>
        {
            var requests = new List<(Dictionary<string, string> Attributes, string Content)>();
            for (var i = 0; i < 4; i++)
            {
                var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body, cancellationToken);
                Assert.Equal("POST", context.Request.HttpMethod);
                var payload = body.ToArray();
                requests.Add((ReadResourceAttributes(payload), Encoding.UTF8.GetString(payload)));
                context.Response.StatusCode = (int)HttpStatusCode.OK;
                context.Response.Close();
            }
            return requests;
        });

        await forwarder.StartAsync(TestContext.Current.CancellationToken);
        foreach (var id in new[] { "livekit-first123", "livekit-second45", "custom-container", "livekit" })
        {
            await notifications.PublishUpdateAsync(resource, id, snapshot => snapshot with
            {
                State = KnownResourceStates.Running
            });
            resourceLoggerService.GetLogger(id).LogInformation("structured log from {Instance}", id);
        }

        var requests = await exportTask;
        Assert.Contains(requests, request => request.Attributes["service.name"] == "livekit"
            && request.Attributes.GetValueOrDefault("service.instance.id") == "first123"
            && request.Content.Contains("structured log from livekit-first123"));
        Assert.Contains(requests, request => request.Attributes["service.name"] == "livekit"
            && request.Attributes.GetValueOrDefault("service.instance.id") == "second45"
            && request.Content.Contains("structured log from livekit-second45"));
        Assert.Contains(requests, request => request.Attributes["service.name"] == "custom-container"
            && !request.Attributes.ContainsKey("service.instance.id")
            && request.Content.Contains("structured log from custom-container"));
        Assert.Contains(requests, request => request.Attributes["service.name"] == "livekit"
            && !request.Attributes.ContainsKey("service.instance.id")
            && request.Content.Contains("structured log from livekit"));
        await forwarder.StopAsync(cancellationToken);
    }

    private static Dictionary<string, string> ReadResourceAttributes(byte[] payload)
    {
        var attributes = new Dictionary<string, string>();
        var request = new CodedInputStream(payload);
        while (request.ReadTag() is var requestTag && requestTag != 0)
        {
            if (requestTag != 10)
            {
                request.SkipLastField();
                continue;
            }

            var resourceLogs = new CodedInputStream(request.ReadBytes().ToByteArray());
            while (resourceLogs.ReadTag() is var logsTag && logsTag != 0)
            {
                if (logsTag != 10)
                {
                    resourceLogs.SkipLastField();
                    continue;
                }

                var resource = new CodedInputStream(resourceLogs.ReadBytes().ToByteArray());
                while (resource.ReadTag() is var resourceTag && resourceTag != 0)
                {
                    if (resourceTag != 10)
                    {
                        resource.SkipLastField();
                        continue;
                    }

                    var attribute = new CodedInputStream(resource.ReadBytes().ToByteArray());
                    string? key = null;
                    string? value = null;
                    while (attribute.ReadTag() is var attributeTag && attributeTag != 0)
                    {
                        if (attributeTag == 10)
                        {
                            key = attribute.ReadString();
                        }
                        else if (attributeTag == 18)
                        {
                            var anyValue = new CodedInputStream(attribute.ReadBytes().ToByteArray());
                            if (anyValue.ReadTag() == 10)
                            {
                                value = anyValue.ReadString();
                            }
                        }
                        else
                        {
                            attribute.SkipLastField();
                        }
                    }

                    if (key is not null && value is not null)
                    {
                        attributes.Add(key, value);
                    }
                }
            }
        }

        return attributes;
    }

    [Fact]
    public void IsConnectionOrCancellationException_DetectsNestedConnectionFailures()
    {
        Assert.True(LiveKitStructuredLogForwarder.IsConnectionOrCancellationException(
            new AggregateException(new IOException("connection closed"))));
        Assert.True(LiveKitStructuredLogForwarder.IsConnectionOrCancellationException(
            new InvalidOperationException("outer", new SocketException())));
        Assert.False(LiveKitStructuredLogForwarder.IsConnectionOrCancellationException(
            new InvalidOperationException("configuration error")));
    }

    [Fact]
    public async Task StartAsync_CompletesGracefullyWhenCanceled()
    {
        var builder = DistributedApplicationBuilderTestHost.CreateBuilder();
        var resource = builder.AddLiveKitServer("livekit").Resource;
        using var serviceProvider = builder.Services.BuildServiceProvider();
        var resourceLoggerService = serviceProvider.GetRequiredService<ResourceLoggerService>();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"] = "http://127.0.0.1:4318/v1/logs",
                ["OTEL_EXPORTER_OTLP_LOGS_PROTOCOL"] = "http/protobuf"
            })
            .Build();

        using var cts = new CancellationTokenSource();
        using var forwarder = new LiveKitStructuredLogForwarder(
            resource,
            resourceLoggerService,
            serviceProvider.GetRequiredService<ResourceNotificationService>(),
            configuration,
            NullLogger<LiveKitStructuredLogForwarder>.Instance);

        await forwarder.StartAsync(cts.Token);
        await cts.CancelAsync();

        await forwarder.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.True(forwarder.ExecuteTask.IsCompleted);
    }

}
