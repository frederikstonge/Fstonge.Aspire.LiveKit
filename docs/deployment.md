# Deploying LiveKit with Aspire

The hosting integration models LiveKit containers, configuration, and endpoints.
The consuming AppHost selects the Aspire deployment target and configures
target-specific networking. No deployment-target integration is required by
the LiveKit hosting package itself.

Publishing an AppHost is not a connectivity test. Before deploying, verify that
the selected platform can route LiveKit's WebSocket signaling, TCP and UDP
media, and any optional service traffic. The upstream
[deployment](https://docs.livekit.io/transport/self-hosting/deployment/) and
[firewall](https://docs.livekit.io/transport/self-hosting/ports-firewall/)
guides describe the requirements.

## Shared configuration

Provide a public HTTPS API URL and WSS signaling URL with
`WithLiveKitServerPublicUrls`; applications using `WithLiveKitServerReference`
receive those addresses. Agents and companion containers use the internal
Aspire endpoint. Provide stable API credentials through secret parameters,
pin image versions, and configure shared Redis for distributed operation and
the optional services. See the [README](../README.md#deployment-configuration).

Provide DNS, a trusted TLS certificate, and a WebSocket-capable reverse proxy
or load balancer for signaling. YARP is one possible HTTP reverse proxy, not a
requirement; an HTTP proxy alone does not route the RTC or SIP UDP traffic.
Configure public IP advertisement and firewall rules appropriate to the
network topology. TURN/TLS can improve connectivity behind restrictive
firewalls and needs its own domain, certificate, and network routing.

The default server uses TCP 7881 and the UDP mux on 7882 for media. To use a
UDP range instead, call `WithLiveKitServerRtcPortRange(start, end)` and arrange
for the platform to publish the entire range. Optional Ingress and SIP
services have additional listener requirements; see
[optional services](optional-services.md). Configure advertised addresses
that are reachable from the actual clients or publishers, not `localhost`.

## Docker Compose

Add Docker support to the **consumer's AppHost** with `aspire add docker`.
The following illustrates the default server ports. The API port is bound to
the Docker host's loopback interface; provide a TLS-terminating reverse proxy
on that host to reach it. Adapt the addresses and ports for your environment.

```csharp
var builder = DistributedApplication.CreateBuilder(args);
builder.AddDockerComposeEnvironment("compose");

var redis = builder.AddRedis("redis");
var apiKey = builder.AddParameter("livekit-api-key", secret: true);
var apiSecret = builder.AddParameter("livekit-api-secret", secret: true);
var publicUrl = builder.AddParameter("livekit-public-url");
var publicWebSocketUrl = builder.AddParameter("livekit-public-ws-url");

var livekit = builder.AddLiveKitServer("livekit", apiKey, apiSecret, version: "v1.9.0")
    .WithLiveKitServerRedis(redis)
    .WithLiveKitServerPublicUrls(publicUrl, publicWebSocketUrl)
    .WithLiveKitServerConfiguration(c => c.Rtc.UseExternalIp = true);

livekit.PublishAsDockerComposeService((_, service) =>
{
    service.Ports.Add("127.0.0.1:7880:7880/tcp");
    service.Ports.Add("7881:7881/tcp");
    service.Ports.Add("7882:7882/udp");
});

builder.Build().Run();
```

In the tested Aspire 17.0.2 Compose publisher, automatically published UDP
endpoints were emitted without `/udp`. The callback above supplies the
protocol explicitly **in the AppHost**, so it is included in both
`aspire publish` and `aspire deploy`; do not also mark these endpoints
external without checking for duplicate mappings. If using a media range,
replace the 7882 mapping with the matching range, for example
`50000-60000:50000-60000/udp`. Large port ranges can be expensive for Docker
to publish; evaluate the target host's networking and capacity.

For optional services, add corresponding callbacks to their resource builders.
This example uses their default ports and assumes public ingress URLs and a
configured `redis` and `livekit`:

```csharp
var ingress = livekit.AddIngress(
    "ingress", redis, "rtmp://example.test/live", "https://example.test/whip");
ingress.PublishAsDockerComposeService((_, service) =>
{
    service.Ports.Add("1935:1935/tcp");
    service.Ports.Add("8080:8080/tcp");
    service.Ports.Add("7885:7885/udp");
});

var sip = livekit.AddSip("sip", redis);
sip.PublishAsDockerComposeService((_, service) =>
{
    service.Ports.Add("5060:5060/tcp");
    service.Ports.Add("5060:5060/udp");
    service.Ports.Add("10000-20000:10000-20000/udp");
});
```

The URLs above are placeholders. Configure TLS for public WHIP signaling,
firewall rules and routable media addresses; configure TURN, SIP TLS, and
their ports if used. Ingress's `rtc_config` is managed by this integration:
its external IP discovery setting cannot currently be set through the typed
or additional configuration APIs. Choose a network topology in which Ingress
advertises a reachable address, or address that limitation before relying on
WHIP through NAT.

Run `aspire publish` to inspect the generated Compose file and `aspire deploy`
to deploy using the selected container runtime. The runtime must be on the
intended deployment host; this does not provision a remote VM. Inspect the
generated port mappings, then test signaling and real media from outside the
host. The examples above were checked by publishing a model, not by deploying
or testing media.

## Kubernetes and AKS

Add the appropriate Aspire Kubernetes or AKS integration and environment to
the consumer AppHost. Aspire can publish a Helm chart or deploy it with
`aspire deploy`. Configure the generated workload and services through Aspire's
`PublishAsKubernetesService` customization and the platform's infrastructure.
LiveKit's [Kubernetes guide](https://docs.livekit.io/transport/self-hosting/kubernetes/)
requires host networking, describes node and ingress requirements, and states
that serverless and private clusters are not supported. Account for node-level
TCP/UDP routing, TLS, a reachable advertised IP, Redis, and graceful draining.

Alternatively, Aspire can install external Helm charts during deployment;
LiveKit maintains its own chart. Using that chart is a different deployment
model from publishing this integration's container resources: avoid deploying
both copies, and configure application references and credentials accordingly.
Neither Kubernetes path has been validated by this repository.

See Aspire's [Kubernetes deployment guide](https://aspire.dev/deployment/kubernetes/clusters/)
and [external Helm chart guide](https://aspire.dev/deployment/kubernetes/helm-charts/).

## Other cloud targets

For AWS or another container platform, select an Aspire deployment integration
and compute/networking configuration that supports LiveKit's required public
TCP and UDP traffic. Model any target-specific customization in the consumer
AppHost or its infrastructure, and validate the generated artifacts and media
path. No AWS deployment has been validated by this repository.

Azure Container Apps documents HTTP and TCP ingress, not UDP ingress. Do not
assume its standard ingress can expose LiveKit's UDP media or SIP RTP; select
and validate a compatible architecture instead. See
[Azure Container Apps ingress](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview).

## Operational checks

- Supply persistent secrets and avoid exposing API credentials to browsers.
  Custom API keys and secrets must be single-line alphanumeric values because
  their current YAML interpolation does not escape quotes or backslashes.
- Publish and inspect the target artifacts for every enabled service and port;
  verify DNS, TLS, firewall rules, advertised candidates, and both TCP and UDP
  connectivity from real client networks.
- Exercise a room with audio/video, plus TURN, Ingress, Egress, or SIP when
  enabled. HTTP health alone does not verify media.
- Configure production log collection on the target. `WithStructuredLogs`
  forwards the local AppHost resource stream, not deployed container logs.
  Containerize agents for container-based deployments.
