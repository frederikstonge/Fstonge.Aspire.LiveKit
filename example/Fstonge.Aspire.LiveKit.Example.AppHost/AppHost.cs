using Aspire.Hosting;
using Microsoft.Extensions.Configuration;
using System.Net;

#pragma warning disable ASPIRERESOURCETRAITS001

var builder = DistributedApplication.CreateBuilder(args);

var cache = builder.AddRedis("cache")
    .WithTags("database");

var livekit = builder.AddLiveKitServer("livekit")
    .WithLiveKitServerRedis(cache)
    .WithStructuredLogs()
    .WithLiveKitServerConfiguration(config => 
    {
        config.LogLevel = "info";
    })
    .WithTags("livekit");

var advertisedIp = builder.Configuration["LiveKit:AdvertisedIp"];
if (!string.IsNullOrWhiteSpace(advertisedIp))
{
    if (!IPAddress.TryParse(advertisedIp, out _))
    {
        throw new InvalidOperationException("LiveKit:AdvertisedIp must be a valid IP address.");
    }

    livekit.WithArgs("--node-ip", advertisedIp);
}

livekit.AddIngress(
    "ingress",
    cache,
    rtmpBaseUrl: "rtmp://localhost:1935/live",
    whipBaseUrl: "http://localhost:8080/whip")
    .WithStructuredLogs()
    .WithIngressConfiguration(config =>
    {
        config.Logging.Level = "info";
        config.CpuCost.RtmpCpuCost = 2;
        config.CpuCost.WhipCpuCost = 2;
        config.CpuCost.WhipBypassTranscodingCpuCost = 0.1;
        config.CpuCost.UrlCpuCost = 2;
    })
    .WithTags("livekit");

livekit.AddEgress(
    "egress",
    cache,
    healthPort: 8081,
    prometheusPort: 9090)
    .WithStructuredLogs()
    .WithEgressConfiguration(config =>
    {
        config.Logging.Level = "info";
    })
    .WithTags("livekit");

livekit.AddSip(
    "sip",
    cache,
    sipPort: 5060,
    rtpPortStart: 10000,
    rtpPortEnd: 20000,
    healthPort: 8082)
    .WithStructuredLogs()
    .WithSipConfiguration(config =>
    {
        config.Logging.Level = "info";
    })
    .WithTags("livekit");

var enablePythonAgent = builder.Configuration.GetValue<bool>("LiveKit:EnablePythonAgent", false);
var enableNodeAgent = builder.Configuration.GetValue<bool>("LiveKit:EnableNodeAgent", false);

if (enablePythonAgent || enableNodeAgent)
{
    var azureOpenAiKey = builder.AddParameter("azure-openai-api-key", secret: true);
    var azureOpenAiEndpoint = builder.AddParameter("azure-openai-endpoint");
    var azureOpenAiDeployment = builder.AddParameter("azure-openai-deployment");
    var azureOpenAiApiVersion = builder.AddParameter("azure-openai-api-version");
    var azureOpenAiSttDeployment = builder.AddParameter("azure-openai-stt-deployment");
    var azureOpenAiTtsDeployment = builder.AddParameter("azure-openai-tts-deployment");
    var useDockerImage = builder.Configuration.GetValue<bool>("LiveKit:UseDockerImage", false);

    if (enablePythonAgent)
    {
        if (useDockerImage)
        {
            livekit.AddAgentDockerfile(
                "python-docker-voice-agent",
                "../Fstonge.Aspire.LiveKit.Example.PythonAgent",
                dockerfilePath: "Dockerfile")
                .WithEnvironment("AZURE_OPENAI_API_KEY", azureOpenAiKey)
                .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureOpenAiEndpoint)
                .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureOpenAiDeployment)
                .WithEnvironment("OPENAI_API_VERSION", azureOpenAiApiVersion)
                .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureOpenAiSttDeployment)
                .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureOpenAiTtsDeployment)
                .WithAgentStructuredLogs()
                .WithTags("agents");
        }
        else
        {
            livekit.AddPythonAgent(
            "python-voice-agent",
            "../Fstonge.Aspire.LiveKit.Example.PythonAgent",
            scriptPath: "main.py")
            .WithEnvironment("AZURE_OPENAI_API_KEY", azureOpenAiKey)
            .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureOpenAiEndpoint)
            .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureOpenAiDeployment)
            .WithEnvironment("OPENAI_API_VERSION", azureOpenAiApiVersion)
            .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureOpenAiSttDeployment)
            .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureOpenAiTtsDeployment)
            .WithAgentStructuredLogs()
            .WithTags("agents");
        }
    }

    if (enableNodeAgent)
    {
        if (useDockerImage)
        {
            livekit.AddAgentDockerfile(
                "node-docker-voice-agent",
                "../Fstonge.Aspire.LiveKit.Example.NodeAgent",
                dockerfilePath: "Dockerfile")
                .WithEnvironment("AZURE_OPENAI_API_KEY", azureOpenAiKey)
                .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureOpenAiEndpoint)
                .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureOpenAiDeployment)
                .WithEnvironment("OPENAI_API_VERSION", azureOpenAiApiVersion)
                .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureOpenAiSttDeployment)
                .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureOpenAiTtsDeployment)
                .WithAgentStructuredLogs()
                .WithTags("agents");
        }
        else
        {
            livekit.AddNpmAgent(
                "node-voice-agent",
                "../Fstonge.Aspire.LiveKit.Example.NodeAgent")
                .WithEnvironment("AZURE_OPENAI_API_KEY", azureOpenAiKey)
                .WithEnvironment("AZURE_OPENAI_ENDPOINT", azureOpenAiEndpoint)
                .WithEnvironment("AZURE_OPENAI_DEPLOYMENT", azureOpenAiDeployment)
                .WithEnvironment("OPENAI_API_VERSION", azureOpenAiApiVersion)
                .WithEnvironment("AZURE_OPENAI_STT_DEPLOYMENT", azureOpenAiSttDeployment)
                .WithEnvironment("AZURE_OPENAI_TTS_DEPLOYMENT", azureOpenAiTtsDeployment)
                .WithAgentStructuredLogs()
                .WithTags("agents");
        }
    }
}

var apiService = builder.AddDotnetProject(
    "apiservice", 
    "../Fstonge.Aspire.LiveKit.Example.ApiService/Fstonge.Aspire.LiveKit.Example.ApiService.csproj",
    options => options.LaunchProfileName = "https")
    .WithLiveKitServerReference(livekit, includeCredentials: true)
    .WaitFor(livekit)
    .WithHttpHealthCheck("/health")
    .WithTags("backend");

builder.AddViteApp("web", "../Fstonge.Aspire.LiveKit.Example.Web")
    .WithReference(apiService)
    .WaitFor(apiService)
    .WithUrlForEndpoint("http", url => url.DisplayText = "Web")
    .WithTags("frontend");

builder.Build().Run();
