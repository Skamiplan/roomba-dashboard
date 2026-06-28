using Microsoft.AspNetCore.SignalR;
using RoombaControl.Api.Mqtt;

namespace RoombaControl.Api.Hubs;

/// <summary>SignalR hub that streams live RobotState to the dashboard.</summary>
public sealed class RoombaHub(RoombaService svc) : Hub
{
    public const string StateEvent = "state";

    /// <summary>
    /// Push the current snapshot to each (re)connecting client. SignalR auto-reconnect makes
    /// a fresh connection (new id), so this also covers reconnects — without it a client that
    /// reconnects while the robot is idle would sit on stale state until the next shadow update.
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync(StateEvent, svc.State);
        await base.OnConnectedAsync();
    }
}
