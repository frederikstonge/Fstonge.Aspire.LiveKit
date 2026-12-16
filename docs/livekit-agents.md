# LiveKit agents

LiveKit agents connect to the LiveKit server as workers and join rooms when
they receive jobs. The Aspire integration can run Python and Node.js agents as
local processes, run npm scripts, or build an agent container from a Dockerfile.
Agent resources appear under their LiveKit server in the Aspire dashboard.

For the LiveKit server and shared Redis setup, start with the
[getting-started guide](getting-started.md).

## Configure an agent in the AppHost

Add the hosting package namespace and register your LiveKit server as usual.
The example agents use Azure OpenAI for the LLM and speech. Create the API key
as a secret Aspire parameter and pass the deployment settings to each agent:

```csharp
var redis = builder.AddRedis("redis");
var livekit = builder.AddLiveKitServer("livekit")
    .WithLiveKitServerRedis(redis);

var azureKey = builder.AddParameter("azure-openai-api-key", secret: true);
var azureEndpoint = builder.AddParameter("azure-openai-endpoint");
var azureDeployment = builder.AddParameter("azure-openai-deployment");
var azureApiVersion = builder.AddParameter("azure-openai-api-version");
var azureSttDeployment = builder.AddParameter("azure-openai-stt-deployment");
var azureTtsDeployment = builder.AddParameter("azure-openai-tts-deployment");

var pythonAgent = livekit.AddPythonAgent(
        "python-voice-agent",
        "../Fstonge.Aspire.LiveKit.Example.PythonAgent",
        scriptPath: "main.py")
    .WithEnvironment("AZURE_OPENAI_API_KEY", azureKey)
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureEndpoint)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureDeployment)
    .WithEnvironment("OPENAI_API_VERSION", azureApiVersion)
    .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureSttDeployment)
    .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureTtsDeployment);

var nodeAgent = livekit.AddNpmAgent(
        "node-voice-agent",
        "../Fstonge.Aspire.LiveKit.Example.NodeAgent")
    .WithEnvironment("AZURE_OPENAI_API_KEY", azureKey)
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureEndpoint)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureDeployment)
    .WithEnvironment("OPENAI_API_VERSION", azureApiVersion)
    .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureSttDeployment)
    .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureTtsDeployment);
```

Add only the agent resources you intend to run. Keep provider keys in Aspire
secret parameters or another secret store; do not put real keys in source
control or pass them to browser clients.

For local development, set the secret in the AppHost project's user secrets
from the repository root:

```powershell
dotnet user-secrets set "Parameters:azure-openai-api-key" "<your-azure-openai-api-key>" `
  --project example/Fstonge.Aspire.LiveKit.Example.AppHost
```

Set the remaining parameters through the Aspire dashboard or AppHost
configuration, for example:

```json
{
  "Parameters": {
    "azure-openai-endpoint": "https://<resource>.openai.azure.com/",
    "azure-openai-deployment": "<model-deployment-name>",
    "azure-openai-api-version": "<tts-api-version>",
    "azure-openai-stt-deployment": "<speech-to-text-deployment>",
    "azure-openai-tts-deployment": "<text-to-speech-deployment>"
  }
}
```

Use deployment names, which can differ from model names. Deploy
`gpt-4o-mini-transcribe` for STT and `gpt-4o-mini-tts` for TTS in the same
resource as the LLM. Set the endpoint to the resource root or its
`/openai/v1/` URL. The LLM and STT use the v1 API without a dated API version;
TTS uses the dated API and requires a version supported by the TTS deployment.
All three share the API key. Both agents use the non-realtime
transcription endpoint, so they do not provide interim transcripts.

The hosting package also has `WithOpenAiApiKey`, `WithDeepgramApiKey`,
`WithCartesiaApiKey`, `WithElevenLabsApiKey`, and `WithAnthropicApiKey`
helpers for agents that use those providers.

## Choose how the agent runs

### Local Python process

Create a virtual environment and install the agent's dependencies in its
project directory before starting Aspire:

```powershell
cd example/Fstonge.Aspire.LiveKit.Example.PythonAgent
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
cd ..\..
```

`AddPythonAgent` uses that `.venv` automatically when present; otherwise it
looks for `python` on `PATH`. On macOS or Linux, the virtual environment
executable is `.venv/bin/python`.

### Local Node.js process

Install npm dependencies before starting Aspire:

```powershell
cd example/Fstonge.Aspire.LiveKit.Example.NodeAgent
npm install
cd ..\..
```

`AddNodeAgent` runs the configured JavaScript entry point with Node.js, which
must be on `PATH`. `AddNpmAgent` is an alternative when the project's `package.json`
defines the desired scripts; it runs `dev` in development by default and
`start` otherwise.

### Dockerfile container

Build an agent image from its Dockerfile and apply the provider key just as for
a local process:

```csharp
var pythonAgent = livekit.AddAgentDockerfile(
        "python-docker-agent",
        "../Fstonge.Aspire.LiveKit.Example.PythonAgent",
        dockerfilePath: "Dockerfile")
    .WithEnvironment("AZURE_OPENAI_API_KEY", azureKey)
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureEndpoint)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureDeployment)
    .WithEnvironment("OPENAI_API_VERSION", azureApiVersion)
    .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureSttDeployment)
    .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureTtsDeployment);
```

The context path must contain the Docker build context and the Dockerfile. For
a Dockerfile-based agent, its `CMD` or `ENTRYPOINT` determines how the worker
starts; Aspire does not replace it with the local process's `dev` or `start`
arguments. Install all runtime dependencies in the image. Docker must be
available to build and run the container.

## What Aspire configures

`AddPythonAgent`, `AddNodeAgent`, and `AddNpmAgent` automatically configure
each worker with:

- `LIVEKIT_URL`, `LIVEKIT_API_KEY`, and `LIVEKIT_API_SECRET` for the
  LiveKit server.
- `LIVEKIT_AGENT_NAME` using the Aspire resource name.
- `LIVEKIT_AGENT_DEV=true` in Development.
- A dependency on the LiveKit server.

The Python, Node.js, and npm helpers launch `dev` in Development and `start`
in other environments (unless you override the script or provide additional
arguments). With `AddAgentDockerfile`, Aspire provides the LiveKit environment
and dependency, but the Dockerfile controls the worker command.

Aspire does not install local Python or npm dependencies for process-based
agents. It also does not infer provider keys from the agent code: pass each
required key explicitly using its `With...ApiKey` helper or configure the
environment variable yourself.

Agents use the server's internal Aspire endpoint even when public client URLs
are configured with `WithLiveKitServerPublicUrls`. Process-based agents are
local executables; container deployments need an agent image or Dockerfile.
Structured log forwarding runs in the AppHost, not in deployed agents.

## Use the repository example

The example AppHost has opt-in switches in
`example/Fstonge.Aspire.LiveKit.Example.AppHost/appsettings.json`:

```json
{
  "LiveKit": {
    "UseDockerImage": true,
    "EnablePythonAgent": false,
    "EnableNodeAgent": false
  }
}
```

Set either `EnablePythonAgent` or `EnableNodeAgent` to `true` to run that
agent. Set `UseDockerImage` to `true` to build from its Dockerfile; set it to
`false` to run the process directly on the host. The example's
`appsettings.Development.json` enables both agents in Docker by default. Supply
the Azure OpenAI secret and all deployment and API version parameters before
starting the AppHost.

Run the AppHost from the repository root:

```powershell
dotnet run --project example/Fstonge.Aspire.LiveKit.Example.AppHost
```

Use the Aspire dashboard to inspect agent resource state and logs. Agent logs
are supported by the structured log forwarder for both executable and
containerized agents, like the other resource types in this integration. A
running agent worker still needs to receive a job in a room; verify that your
client connects to the same LiveKit server and requests or dispatches the agent
as appropriate for your LiveKit setup.

The development token endpoint requests the example agents whose full dispatch
names appear in the room name, using case-sensitive matching. For example,
`support-python-voice-agent-123` requests `python-voice-agent`; a room name
containing both `python-voice-agent` and `node-voice-agent` requests both.
Enable the corresponding agent in the AppHost. LiveKit applies the token's agent
dispatch configuration only when that participant creates the room; it is ignored
if the room already exists. Use the dispatch API for an existing room.
