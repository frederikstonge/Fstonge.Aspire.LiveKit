using Fstonge.Aspire.Sdk.LiveKit;
using Livekit.Server.Sdk.Dotnet;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Fstonge.Aspire.LiveKit.Example.ApiService;

internal static class LiveKitTokenEndpoints
{
    public static void MapLiveKitTokenEndpoints(this WebApplication app)
    {
        app.MapPost("/api/livekit/token", Results<Ok<LiveKitTokenResponse>, ValidationProblem> (
            CreateLiveKitTokenRequest request,
            IAccessTokenFactory tokens,
            IOptions<LiveKitOptions> options) =>
        {
            var room = request.Room?.Trim();
            var name = request.Name?.Trim();
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrEmpty(room) || room.Length > 128)
                errors["room"] = ["Room must contain between 1 and 128 characters."];
            if (string.IsNullOrEmpty(name) || name.Length > 128)
                errors["name"] = ["Name must contain between 1 and 128 characters."];
            if (errors.Count > 0)
                return TypedResults.ValidationProblem(errors);

            var token = tokens.GetAccessToken()
                .WithIdentity(Guid.NewGuid().ToString("N"))
                .WithName(name!)
                .WithGrants(new VideoGrants { RoomJoin = true, Room = room! })
                .WithTtl(TimeSpan.FromMinutes(10))
                .ToJwt();

            return TypedResults.Ok(new LiveKitTokenResponse(options.Value.WebSocketUrl!, token));
        })
        .WithName("CreateLiveKitToken")
        .WithSummary("Issue a development-only LiveKit room token");
    }
}

/// <summary>Room and display name for the example participant.</summary>
internal sealed record CreateLiveKitTokenRequest(string? Room, string? Name);

/// <summary>Connection details for the example participant.</summary>
internal sealed record LiveKitTokenResponse(string ServerUrl, string ParticipantToken);
