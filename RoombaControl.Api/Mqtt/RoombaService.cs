using Microsoft.AspNetCore.SignalR;
using RoombaControl.Api.Hubs;
using RoombaSharp.Auth;
using RoombaSharp.Models;
using RoombaSharp.Mqtt;

namespace RoombaControl.Api.Mqtt;

/// <summary>
/// Hosted service that owns the <see cref="RoombaMqttClient"/> lifetime, bridges its
/// state changes to SignalR, and is the single entry point the REST endpoints use to
/// read state and send commands.
/// </summary>
public sealed class RoombaService : IHostedService, IAsyncDisposable
{
    private readonly RoombaMqttClient _client;
    private readonly IHubContext<RoombaHub> _hub;
    private readonly ILogger<RoombaService> _log;

    public RoombaService(RoombaMqttClient client, IHubContext<RoombaHub> hub, ILogger<RoombaService> log)
    {
        _client = client;
        _hub = hub;
        _log = log;
        _client.StateChanged += BroadcastAsync;
    }

    public RobotState State => _client.Current;
    public bool IsConnected => _client.IsConnected;
    public Task<bool> WaitUntilConnectedAsync(TimeSpan timeout, CancellationToken ct = default) =>
        _client.WaitUntilConnectedAsync(timeout, ct);
    public RobotSession? Session => _client.Session;
    public string? ActivePmapId => _client.ActivePmapId;
    public string? ActivePmapvId => _client.ActivePmapvId;
    public bool MarkMapMissing(string pmapId) => _client.MarkMapMissing(pmapId);

    public Task SendCommandAsync(string verb) => _client.SendCommandAsync(verb);
    public Task SendStartAsync(StartOptions opts) => _client.SendStartAsync(opts);
    public Task SendPointCleanAsync(double x, double y, int operatingMode, bool heatedWater) =>
        _client.SendPointCleanAsync(x, y, operatingMode, heatedWater);
    public Task SetSettingsAsync(System.Text.Json.Nodes.JsonObject desired) => _client.SetSettingsAsync(desired);
    public Task RefreshAsync() => _client.RefreshStateAsync();

    private Task BroadcastAsync(RobotState state) =>
        _hub.Clients.All.SendAsync(RoombaHub.StateEvent, state);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Don't block app startup on the robot being reachable; connect in the background.
        _ = Task.Run(async () =>
        {
            try
            {
                await _client.StartAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Initial MQTT connect failed. The dashboard will load but show disconnected.");
            }
        }, cancellationToken);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}
