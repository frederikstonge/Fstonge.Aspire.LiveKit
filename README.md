# Fstonge.Aspire.LiveKit

Self-host LiveKit with .NET Aspire, and configure the LiveKit .NET server SDK
from the same settings in your application.

The repository contains three packages:

- `Fstonge.Aspire.Hosting.LiveKit` adds the LiveKit server and optional Ingress,
  Egress, and SIP containers to an Aspire AppHost.
- `Fstonge.Aspire.Sdk.LiveKit` configures the upstream
  `Livekit.Server.Sdk.Dotnet` client in a .NET application.
- `Fstonge.Aspire.Rtc.LiveKit` configures the upstream
  `Livekit.Rtc.Dotnet` client and provides a factory for participant room
  connections.

## Documentation

- [Getting started](docs/getting-started.md)
- [Deployment](docs/deployment.md)
- [Optional services](docs/optional-services.md)
- [LiveKit agents](docs/livekit-agents.md)
- [Image configuration](docs/image-configuration.md)
- [Ports](docs/ports.md)

## Getting started

### AppHost

Add the hosting integration and Aspire Redis integration to your AppHost
project. Add a LiveKit server with a shared Redis resource:

```csharp
var redis = builder.AddRedis("redis");

var livekit = builder.AddLiveKitServer("livekit")
    .WithLiveKitServerRedis(redis);

var api = builder.AddDotnetProject(
    "api", 
    "../api/api.csproj")
    .WithLiveKitServerReference(livekit, includeCredentials: true)
    .WaitFor(livekit);
```

`AddLiveKitServer("livekit")` requires no API key or API secret arguments; it
generates both as secret Aspire parameters. During local runs, Aspire persists
the generated values in the AppHost project's user secrets, so they remain
stable across restarts without prompting. You can optionally supply your own
secret parameters:

```csharp
var apiKey = builder.AddParameter("livekit-api-key", secret: true);
var apiSecret = builder.AddParameter("livekit-api-secret", secret: true);

var livekit = builder.AddLiveKitServer("livekit", apiKey, apiSecret, version: "v1.9.0")
    .WithLiveKitServerRedis(redis);
```

`WithLiveKitServerReference` provides the server URL. Credentials are only passed to
the application when `includeCredentials` is `true`; use this only for trusted
server-side applications. Never send the API secret to browsers or other
untrusted clients. Issue short-lived access tokens from a trusted backend.

The server API listens on HTTP port 7880, TCP RTC port 7881, and UDP RTC mux
port 7882 by default. These can be overridden with the `httpPort`,
`rtcTcpPort`, and `rtcUdpPort` arguments to `AddLiveKitServer`. Embedded TURN is
optional:

```csharp
var livekit = builder.AddLiveKitServer("livekit")
    .WithLiveKitServerRedis(redis)
    .WithLiveKitServerTurn(udpPort: 3478);
```

Ingress, Egress, and SIP resources created from a LiveKit resource appear
nested under that server in the Aspire dashboard.

LiveKit server JSON console output is enabled by default. Enable JSON output
for Ingress, Egress, or SIP with `.WithJsonLogging()`:

```csharp
var livekit = builder.AddLiveKitServer("livekit")
    .WithLiveKitServerRedis(redis);

var egress = livekit.AddEgress("egress", redis)
    .WithJsonLogging();
```

Use `WithLiveKitServerConfiguration`, `WithIngressConfiguration`,
`WithEgressConfiguration`, and `WithSipConfiguration` with a callback to set
the generated upstream configuration models. Use `WithLiveKitServerAdditionalConfiguration`,
`WithIngressAdditionalConfiguration`, `WithEgressAdditionalConfiguration`,
and `WithSipAdditionalConfiguration` for top-level YAML settings not present
in the generated models; Aspire-managed settings cannot be overridden. See the
[image configuration reference](docs/image-configuration.md)
for all settings directly exposed by this package and links to the upstream
configuration references.

Aspire captures the container's console output. To also export logs to the
dashboard's Structured Logs view over OTLP, call `.WithStructuredLogs()` on a
LiveKit, Ingress, Egress, or SIP resource. This enables JSON logging for that
resource; JSON records are forwarded with parsed fields, while plain-text
companion logs are forwarded as message-only records. The log forwarder also
supports agent resources, including Python and Node.js agents, and associates
each instance's logs with its Aspire resource. An OTLP endpoint must be
configured on the AppHost.

Use `WithLiveKitServerTurnTls` to configure embedded TURN/TLS. Mount its certificate and
private key into the LiveKit container at the configured paths. Aspire's local
port bindings do not configure public DNS, firewalls, TLS termination, or
production load balancing.

### Deployment configuration

Use parameters for the public addresses returned to clients. These are separate
from the Aspire endpoint used by Ingress, Egress, SIP, and agents:

```csharp
var publicUrl = builder.AddParameter("livekit-public-url");
var publicWebSocketUrl = builder.AddParameter("livekit-public-ws-url");

var livekit = builder.AddLiveKitServer("livekit", version: "<pinned-version>")
    .WithLiveKitServerRedis(redis)
    .WithLiveKitServerPublicUrls(publicUrl, publicWebSocketUrl)
    .WithLiveKitServerConfiguration(c => c.Rtc.UseExternalIp = true);
```

Set the parameters to the externally reachable HTTP(S) API and WS(S) signaling
URLs; use HTTPS and WSS for production. References added with
`WithLiveKitServerReference` receive these public URLs, so configure trusted
server applications to reach them as well. Companion services and agents use
the internal Aspire endpoint instead. Configure DNS, TLS termination, public
IP advertisement, firewall rules, and TCP/UDP routing for the selected target.
Supply persistent API credentials through a deployment secret store and pin
all service images. Generated API credentials are alphanumeric. If supplying
your own, use single-line alphanumeric values: credentials are interpolated
into YAML and characters such as quotes and backslashes are not escaped.

The default server uses a single UDP mux port. To use a UDP media range
instead, call `.WithLiveKitServerRtcPortRange(50000, 60000)`. This disables
the mux endpoint; the deployment platform must publish and route the whole
range. SIP RTP ranges also require platform-specific publishing. Aspire
publishing alone does not provision this networking. Explicitly expose the
required endpoints in the deployment target and inspect the resulting protocol
and port mappings. See the [deployment guide](docs/deployment.md) for Aspire
AppHost customization examples and platform-specific limitations.

`WithStructuredLogs` forwards the AppHost's local resource log stream; it
does not deploy a log forwarder or start one while publishing. Configure log
collection on the deployment platform. Process-based agents are local
executables; use an appropriately containerized agent for container deployment.

### .NET API service

Add a reference to `Fstonge.Aspire.Sdk.LiveKit` and register the SDK:

```csharp
builder.Services.AddLiveKitSdk(builder.Configuration);
```

The wrapper reads the following root configuration keys, including
environment variables, or values in the `LiveKit` configuration section:

| Key | Required | Validation |
|---|---|---|
| `LIVEKIT_URL` | Yes | Absolute HTTP or HTTPS API URL |
| `LIVEKIT_API_KEY` | Yes | Must be configured |
| `LIVEKIT_API_SECRET` | Yes | Must be configured and at least 32 bytes |

The SDK registers `IAccessTokenFactory` as a singleton for creating
`AccessToken` values from the configured API key and secret:

```csharp
var tokenFactory = serviceProvider.GetRequiredService<IAccessTokenFactory>();
var accessToken = tokenFactory.GetAccessToken();
```

`IRoomManagementService` is registered as an HTTP-backed wrapper around the
LiveKit room-management API, which is useful for trusted backend workflows
that create rooms, list participants, update metadata, or delete rooms:

```csharp
var roomService = serviceProvider.GetRequiredService<IRoomManagementService>();
var room = await roomService.CreateRoomAsync(new CreateRoomRequest { Name = "demo-room" });

await roomService.DeleteRoomAsync(new DeleteRoomRequest { Room = room.Name });
```

Settings are validated when the host starts or the client is resolved.
Validation messages identify missing or invalid settings without exposing
credential values.

The example API registers a startup background service that creates a
temporary room, joins it using the RTC SDK, disconnects, and deletes the room.

The wrapper targets .NET 10 and uses the generic Microsoft.Extensions
configuration and dependency-injection abstractions. It can be used in ASP.NET
Core, worker, and console applications without depending on the ASP.NET Core
shared framework.

### RTC participant connection

To connect a .NET application to a room as a participant, reference
`Fstonge.Aspire.Rtc.LiveKit` and register its factory:

```csharp
builder.Services.AddLiveKitRtcSdk(builder.Configuration);
```

The RTC integration uses the same `LIVEKIT_URL`/`LiveKit:Url` setting and
normalizes HTTP(S) URLs to WS(S). Request a short-lived participant token from
a trusted backend, then connect with a fresh room:

```csharp
var roomFactory = serviceProvider.GetRequiredService<ILiveKitRtcRoomFactory>();
var room = await roomFactory.ConnectAsync(participantToken);
try
{
    // Interact with the connected participant and tracks.
}
finally
{
    room.Dispose();
}
```

Each connected room belongs to the caller and must be disposed. The RTC
integration does not need or accept the server API secret. The upstream RTC
package includes native FFI binaries, so check supported operating systems and
architectures for the target deployment.

## Optional services

Ingress, Egress, and SIP are separate resources. Each requires the same Redis
resource used by LiveKit and starts only when explicitly added.

### Ingress

Provide externally reachable RTMP and WHIP URLs:

```csharp
livekit.AddIngress(
    "ingress",
    redis,
    rtmpBaseUrl: "rtmp://localhost:1935/live",
    whipBaseUrl: "http://localhost:8080/whip");
```

RTMP uses TCP port 1935 by default. WHIP uses TCP port 8080 and UDP port 7885.
The advertised base URLs must be reachable by publishers; local container
networking alone does not make them public.

### Egress

Add Egress independently and optionally configure health and metrics ports:

```csharp
var egress = livekit.AddEgress(
    "egress",
    redis,
    healthPort: 8081,
    prometheusPort: 9090);
```

For local file output, mount a host directory into the Egress container and
use a matching container path in file-output requests:

```csharp
var egress = livekit.AddEgress("egress", redis)
    .WithEgressLocalOutputDirectory("./recordings", "/out");
```

S3-compatible and Azure Blob Storage settings can be supplied through the
typed storage methods. Supply credentials as secret Aspire parameters. These
methods do not create buckets or containers, provision credentials, or
configure a recording destination on a request.

### SIP

Add SIP independently and configure its signaling and RTP ports:

```csharp
var sip = livekit.AddSip(
    "sip",
    redis,
    sipPort: 5060,
    rtpPortStart: 10000,
    rtpPortEnd: 20000,
    healthPort: 8082);
```

SIP signaling uses UDP and TCP by default; optional TLS can be enabled with
`WithSipTls`, with certificate files mounted into the container. SIP providers,
trunks, and dispatch rules must be configured separately. SIP and RTP require
appropriate public routing and firewall access; Aspire endpoint bindings do
not configure external telephony networking. A default RTP range represents
many UDP ports and cannot be exposed as individual Aspire endpoints; arrange
range publishing through your deployment platform.

## Versioning and further guidance

Container image tags default to mutable `latest`. Pass explicit versions to
`AddLiveKitServer`, `AddIngress`, `AddEgress`, or `AddSip` for repeatable deployments.
The server, companion images, Aspire integration, and SDK wrapper can be
versioned independently.

The [example AppHost](example/Fstonge.Aspire.LiveKit.Example.AppHost/AppHost.cs)
shows a working setup.

### React room example

Install the frontend dependencies with `npm install` in
`example/Fstonge.Aspire.LiveKit.Example.Web`, then start the example AppHost
with a Development launch profile and open the **web** resource from the
Aspire dashboard. Enter a room and name
to join; another browser or an enabled voice agent can join the same room.
The browser requests microphone permission and the conference controls can
enable video and screen sharing.

The token endpoint is available only in the API's Development environment and
is intentionally unauthenticated for local demonstration. Do not expose it to
untrusted networks or use it in production: implement authentication and
authorization before issuing tokens in a real application. The returned
LiveKit URL is intended for a browser on the same machine as the AppHost.
The Vite API proxy is for local development; production hosting needs its own
API routing and browser-reachable LiveKit URL.

The AppHost's development settings advertise `127.0.0.1` for browser media.
Containerized agents cannot use that loopback address. For those, set
`LiveKit:AdvertisedIp` to an IP reachable by both the browser and agents.
Network routing and firewall access to the RTC ports are still required.

## Acknowledgements

A huge thank-you to [Pablo Fuente (@pabloFuente)](https://github.com/pabloFuente)
for creating the excellent .NET LiveKit SDKs this project builds on:

- [`Livekit.Server.Sdk.Dotnet`](https://github.com/pabloFuente/livekit-server-sdk-dotnet/tree/main/LivekitApi),
  which powers the server API integration.
- [`Livekit.Rtc.Dotnet`](https://github.com/pabloFuente/livekit-server-sdk-dotnet/tree/main/LivekitRtc),
  which powers the RTC participant integration.

Pablo's work brings LiveKit's server-management and real-time communication
capabilities to .NET. We are deeply grateful for the engineering, care, and
open-source contribution behind these libraries, and for making this Aspire
integration possible.
