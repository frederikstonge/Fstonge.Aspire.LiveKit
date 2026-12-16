#if NET11_0_OR_GREATER
using System.Text.Json;
using Fstonge.Aspire.LiveKit.Example.ApiService;
using Fstonge.Aspire.Sdk.LiveKit;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Fstonge.Aspire.Sdk.LiveKit.Tests;

public sealed class LiveKitTokenEndpointsTests
{
    [Theory]
    [InlineData("example-room", new string[0])]
    [InlineData("support-python-voice-agent-123", new[] { "python-voice-agent" })]
    [InlineData("node-voice-agent", new[] { "node-voice-agent" })]
    [InlineData("python-voice-agent-node-voice-agent", new[] { "python-voice-agent", "node-voice-agent" })]
    [InlineData("Python-voice-agent", new string[0])]
    public void CreateToken_RequestsAgentsNamedInRoom(string room, string[] expectedAgents)
    {
        var options = Options.Create(new LiveKitOptions
        {
            WebSocketUrl = "ws://localhost:7880",
            ApiKey = "local-key",
            ApiSecret = "01234567890123456789012345678901"
        });
        var result = LiveKitTokenEndpoints.CreateToken(
            new CreateLiveKitTokenRequest($" {room} ", " Example "),
            new LiveKitAccessTokenFactory(options),
            options);

        var response = Assert.IsType<Ok<LiveKitTokenResponse>>(result.Result).Value!;
        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(response.ParticipantToken.Split('.')[1]));
        var root = payload.RootElement;
        Assert.Equal(room, root.GetProperty("video").GetProperty("room").GetString());
        Assert.Equal("Example", root.GetProperty("name").GetString());
        if (expectedAgents.Length == 0)
        {
            Assert.False(root.TryGetProperty("roomConfig", out _));
            return;
        }
        var agents = root.GetProperty("roomConfig").GetProperty("agents")
            .EnumerateArray().Select(agent => agent.GetProperty("agentName").GetString()).ToArray();
        Assert.Equal(expectedAgents, agents);
    }

    [Fact]
    public void CreateToken_RejectsInvalidRoomBeforeDispatch()
    {
        var options = Options.Create(new LiveKitOptions
        {
            ApiKey = "local-key",
            ApiSecret = "01234567890123456789012345678901"
        });
        var result = LiveKitTokenEndpoints.CreateToken(
            new CreateLiveKitTokenRequest(" ", "Example"),
            new LiveKitAccessTokenFactory(options),
            options);

        Assert.IsType<ValidationProblem>(result.Result);
    }
}
#endif
