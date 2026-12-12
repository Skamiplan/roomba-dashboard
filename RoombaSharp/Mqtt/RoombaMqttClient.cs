using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Protocol;
using RoombaSharp.Auth;
using RoombaSharp.Models;

namespace RoombaSharp.Mqtt;

/// <summary>
/// Connects to iRobot's AWS IoT broker (cloud path) using the custom authorizer,
/// subscribes to the named device shadows that hold live telemetry, aggregates them
/// into a <see cref="RobotState"/>, publishes commands, and refreshes the short-lived
/// auth token before it expires.
/// </summary>
public sealed class RoombaMqttClient : IAsyncDisposable
{
    // Named shadows we care about. ro-currentstate carries battery/mission/dock/bin;
    // the rw-* shadows carry settings/connectivity/firmware.
    private static readonly string[] Shadows =
        ["ro-currentstate", "rw-settings", "rw-constatus", "rw-software"];

    // AWS IoT custom-authorizer connections on port 443 negotiate ALPN "mqtt".
    // ("x-amzn-mqtt-ca" is for X.509 client-cert auth and resets the socket without a cert.)
    private const string AlpnProtocol = "mqtt";
    private const string TokenHeader = "x-irobot-auth";
    private const int MqttPort = 443;
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(240); // tokens last ~5 min
    // Grace before a dropped link is surfaced to the UI — long enough that the planned
    // token-refresh bounce (~2-3s) never flickers the dashboard, short enough that a real
    // outage shows promptly.
    private static readonly TimeSpan LinkDownGrace = TimeSpan.FromSeconds(8);

    private readonly IRobotCloudClient _cloud;
    private readonly ILogger<RoombaMqttClient> _log;
    private readonly IMqttClient _client;
    // Long-lived singleton: recycle pooled connections so DNS changes are picked up.
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

    private readonly ConcurrentDictionary<string, JsonObject> _shadows = new();
    private double? _poseX, _poseY, _poseTheta;
    private readonly List<double[]> _path = [];
    private readonly Lock _pathLock = new();
    private string? _missionId;
    private readonly SemaphoreSlim _connLock = new(1, 1);
    private RobotSession? _session;
    private Timer? _refreshTimer;
    private Timer? _livemapTimer;
    private readonly CancellationTokenSource _cts = new(); // cancelled on dispose for prompt shutdown
    private volatile bool _disposed;
    private int _refreshing; // 0 = idle, 1 = a reconnect is in-flight (single-flight gate)

    public RoombaMqttClient(IRobotCloudClient cloud, ILogger<RoombaMqttClient> log)
    {
        _cloud = cloud;
        _log = log;
        _client = new MqttClientFactory().CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnMessageAsync;
        _client.DisconnectedAsync += OnDisconnectedAsync;
    }

    /// <summary>Raised whenever aggregated state changes.</summary>
    public event Func<RobotState, Task>? StateChanged;

    public RobotState Current { get; private set; } = new();
    public bool IsConnected => _client.IsConnected;

    /// <summary>
    /// Returns true once the MQTT link is up. If it is momentarily down — e.g. during the
    /// periodic token refresh, which disconnects then reconnects (~2-3s) — waits up to
    /// <paramref name="timeout"/> for it to return, so a command issued in that window rides
    /// through instead of failing with "not connected".
    /// </summary>
    public async Task<bool> WaitUntilConnectedAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        if (_client.IsConnected)
        {
            return true;
        }

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token, _cts.Token);
        try
        {
            while (!_client.IsConnected)
            {
                await Task.Delay(100, linked.Token);
            }
        }
        catch (OperationCanceledException) { /* timed out, request aborted, or disposing */ }
        return _client.IsConnected;
    }

    /// <summary>Current authenticated session (creds refresh every ~4 min).</summary>
    public RobotSession? Session => _session;

    /// <summary>Active persistent-map ids from the robot shadow (for fetching the map).</summary>
    public string? ActivePmapId { get; private set; }
    public string? ActivePmapvId { get; private set; }

    // The maps the robot lists, and those of them the cloud has said it does not have.
    private readonly Lock _mapsLock = new();
    private List<(string Id, string Version)> _maps = [];
    private readonly HashSet<string> _missingMaps = [];

    /// <summary>
    /// Chooses the active map from the ones the robot lists. The robot can keep listing a map
    /// that no longer exists in the cloud (deleted, or replaced by a new mapping run), and it can
    /// list that one first. So: skip the maps the cloud reported missing, and of the rest take the
    /// one changed last (version ids are timestamps, "yyMMddTHHmmss.fff", so they sort as text).
    /// </summary>
    internal static (string Id, string Version)? PickActiveMap(
        IEnumerable<(string Id, string Version)> maps, IReadOnlySet<string> missing)
    {
        (string Id, string Version)? best = null;
        foreach (var m in maps)
        {
            if (missing.Contains(m.Id))
            {
                continue;
            }

            if (best is null || string.CompareOrdinal(m.Version, best.Value.Version) > 0)
            {
                best = m;
            }
        }

        return best;
    }

    /// <summary>
    /// Call when the cloud answered that a map does not exist: it is skipped from then on and the
    /// active map moves to the next one the robot lists. Returns true when another map became active.
    /// </summary>
    public bool MarkMapMissing(string pmapId)
    {
        lock (_mapsLock)
        {
            _missingMaps.Add(pmapId);
            var pick = PickActiveMap(_maps, _missingMaps);
            ActivePmapId = pick?.Id;
            ActivePmapvId = pick?.Version;
            _log.LogWarning("Map {Map} does not exist in the cloud; active map is now {Active}", pmapId, pick?.Id ?? "(none)");
            return pick is not null;
        }
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await ConnectAsync(ct);
        _refreshTimer = new Timer(async _ => await SafeRefreshAsync(), null, RefreshEvery, RefreshEvery);
        // Keep the on-demand livemap stream alive (expires ~8s) while the robot is moving.
        _livemapTimer = new Timer(async _ => await PokeLivemapAsync(), null,
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(6));
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        await _connLock.WaitAsync(ct);
        try
        {
            _session = await _cloud.LoginAsync(ct);
            _log.LogInformation("Connecting to AWS IoT {Endpoint} as {Robot} [{Blid}]",
                _session.MqttEndpoint, _session.RobotName, _session.Blid);

            var username = BuildCustomAuthorizerUsername(_session);
            var options = new MqttClientOptionsBuilder()
                .WithTcpServer(_session.MqttEndpoint, MqttPort)
                .WithClientId(_session.ClientId)
                .WithCredentials(username, (byte[]?)null) // custom authorizer: no password
                .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
                .WithCleanSession(true)
                .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311)
                .WithTlsOptions(o => o
                    .UseTls(true)
                    .WithApplicationProtocols(
                    [
                        new(AlpnProtocol),
                    ]))
                .Build();

            await _client.ConnectAsync(options, ct);
            _log.LogInformation("MQTT connected.");

            await SubscribeShadowsAsync(_session.Blid, ct);
            await RequestAllShadowsAsync(_session.Blid, ct);

            // Live robot position streams here during a mission (not in the shadow).
            var liveTopic = $"{_session.IrbtTopics}/things/{_session.Blid}/livemap/update";
            var sub = await _client.SubscribeAsync(liveTopic, MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: ct);
            _log.LogInformation("Subscribed livemap {Topic} -> {Result}", liveTopic,
                string.Join(",", sub.Items.Select(i => i.ResultCode)));
        }
        finally
        {
            _connLock.Release();
        }
    }

    /// <summary>
    /// Builds the MQTT CONNECT username exactly as aws-iot's direct_with_custom_authorizer does:
    /// ?x-amz-customauthorizer-name=&lt;name&gt;&amp;x-amz-customauthorizer-signature=&lt;urlenc sig&gt;&amp;&lt;tokenKey&gt;=&lt;token&gt;
    /// The signature is URL-encoded (leaving '/' intact, matching Python urllib.quote default).
    /// The token value is appended verbatim.
    /// </summary>
    private static string BuildCustomAuthorizerUsername(RobotSession s)
    {
        var encodedSig = Uri.EscapeDataString(s.IotSignature).Replace("%2F", "/");
        var sb = new StringBuilder();
        sb.Append("?x-amz-customauthorizer-name=").Append(s.AuthorizerName);
        sb.Append("&x-amz-customauthorizer-signature=").Append(encodedSig);
        sb.Append('&').Append(TokenHeader).Append('=').Append(s.IotToken);
        return sb.ToString();
    }

    private async Task SubscribeShadowsAsync(string blid, CancellationToken ct = default)
    {
        foreach (var name in Shadows)
        {
            var baseTopic = $"$aws/things/{blid}/shadow/name/{name}";
            await _client.SubscribeAsync($"{baseTopic}/get/accepted", MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: ct);
            await _client.SubscribeAsync($"{baseTopic}/update/accepted", MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: ct);
            await _client.SubscribeAsync($"{baseTopic}/update/rejected", MqttQualityOfServiceLevel.AtLeastOnce, cancellationToken: ct);
        }
    }

    private async Task RequestAllShadowsAsync(string blid, CancellationToken ct = default)
    {
        foreach (var name in Shadows)
        {
            await _client.PublishAsync(new MqttApplicationMessageBuilder()
                .WithTopic($"$aws/things/{blid}/shadow/name/{name}/get")
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build(), ct);
        }
    }

    // MQTTnet invokes this callback sequentially (it awaits each handler before the next) for a
    // single client, so the shadow/pose/path state mutated downstream is single-threaded and needs
    // no extra locking beyond _pathLock (which guards _path only because Current snapshots it).
    private Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        var topic = e.ApplicationMessage.Topic;

        if (topic.Contains("/livemap/"))
        {
            HandleLivemap(e.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        }

        if (topic.EndsWith("/update/rejected"))
        {
            _log.LogWarning("Shadow update REJECTED on {Topic}: {Body}", topic, e.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        }

        var name = ExtractShadowName(topic);
        if (name is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            var payload = e.ApplicationMessage.ConvertPayloadToString();
            if (string.IsNullOrEmpty(payload))
            {
                return Task.CompletedTask;
            }

            var node = JsonNode.Parse(payload)?.AsObject();
            var reported = node?["state"]?["reported"]?.AsObject();
            if (reported is null)
            {
                return Task.CompletedTask;
            }

            // Merge into any existing reported state for this shadow.
            var merged = _shadows.GetOrAdd(name, _ => []);
            foreach (var kv in reported)
            {
                merged[kv.Key] = kv.Value?.DeepClone();
            }

            RebuildState();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to handle shadow message on {Topic}", topic);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Parses the livemap stream: pos_update.cur_path is [hdr, (x,y,theta,type)…, ts].
    /// The robot's current position is the last point (already in map metres).
    /// </summary>
    private void HandleLivemap(string payload)
    {
        try
        {
            var path = JsonNode.Parse(payload)?["pos_update"]?["cur_path"]?.AsArray();
            _log.LogDebug("livemap msg {Len}b, path={Count}", payload.Length, path?.Count ?? -1);
            if (path is null || path.Count < 6)
            {
                return;
            }

            var n = path.Count;
            _poseX = (double?)path[n - 5];
            _poseY = (double?)path[n - 4];
            _poseTheta = (double?)path[n - 3];

            // Accumulate the whole path (groups of 4 after the leading header, before the trailing ts).
            lock (_pathLock)
            {
                for (var i = 1; i <= n - 5; i += 4)
                {
                    var x = (double?)path[i];
                    var y = (double?)path[i + 1];
                    if (x is null || y is null)
                    {
                        continue;
                    }

                    if (_path.Count == 0 ||
                        Math.Abs(_path[^1][0] - x.Value) + Math.Abs(_path[^1][1] - y.Value) > 0.05)
                    {
                        _path.Add([x.Value, y.Value]);
                        if (_path.Count > 3000)
                        {
                            _path.RemoveAt(0);
                        }
                    }
                }
            }
            RebuildState();
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "livemap parse failed");
        }
    }

    private static string? ExtractShadowName(string topic)
    {
        // $aws/things/{blid}/shadow/name/{shadowName}/...
        var parts = topic.Split('/');
        var idx = Array.IndexOf(parts, "name");
        return idx >= 0 && idx + 1 < parts.Length ? parts[idx + 1] : null;
    }

    private void RebuildState()
    {
        var cs = _shadows.GetValueOrDefault("ro-currentstate");
        var settings = _shadows.GetValueOrDefault("rw-settings");
        var constat = _shadows.GetValueOrDefault("rw-constatus");
        var software = _shadows.GetValueOrDefault("rw-software");

        var st = new RobotState
        {
            HasData = true,
            UpdatedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Name = Str(settings, "name") ?? _session?.RobotName,
            Model = _session?.Sku,
            Firmware = Str(software, "softwareVer"),
            Connected = Bool(constat, "connected") ?? _client.IsConnected,
        };

        if (cs is not null)
        {
            st.BatteryPct = Int(cs, "batPct");
            st.DetectedPad = Str(cs, "detectedPad");
            st.TankPresent = Bool(cs, "tankPresent") ?? false;

            if (cs["bin"]?.AsObject() is { } bin)
            {
                st.BinPresent = Bool(bin, "present") ?? false;
            }

            if (cs["dock"]?.AsObject() is { } dock)
            {
                st.DockKnown = Bool(dock, "known") ?? false;
            }

            if (cs["cleanMissionStatus"]?.AsObject() is { } m)
            {
                // New mission → reset the breadcrumb trail.
                var mid = Str(m, "missionId");
                if (mid is not null && mid != _missionId)
                {
                    _missionId = mid;
                    lock (_pathLock)
                    {
                        _path.Clear();
                    }

                    _poseX = _poseY = _poseTheta = null; // don't render last mission's position
                }
                st.Phase = Str(m, "phase");
                st.PhaseLabel = st.Phase is not null ? RobotMaps.Phase.GetValueOrDefault(st.Phase, st.Phase) : null;
                st.Cycle = Str(m, "cycle");
                st.CycleLabel = st.Cycle is not null ? RobotMaps.Cycle.GetValueOrDefault(st.Cycle, st.Cycle) : null;
                st.ErrorCode = Int(m, "error") ?? 0;
                st.ErrorLabel = RobotMaps.Error.GetValueOrDefault(st.ErrorCode, $"Code {st.ErrorCode}");
                st.AreaSqFt = Int(m, "sqft");
            }

            if (cs["runtimeStats"]?.AsObject() is { } rt)
            {
                st.RuntimeMinutes = (Int(rt, "hr") ?? 0) * 60 + (Int(rt, "min") ?? 0);
            }

            // Live pose comes from the livemap stream (HandleLivemap); show it only while
            // the robot is actually running, so it reverts to the dock when parked.
            if (st.Phase == "run" && _poseX is not null && _poseY is not null)
            {
                st.PoseX = _poseX;
                st.PoseY = _poseY;
                st.PoseTheta = _poseTheta;
            }

            // Persistent maps: this robot family reports "p2maps" (older ones "pmaps").
            var maps = cs["p2maps"] as JsonArray ?? cs["pmaps"] as JsonArray;
            if (maps is not null)
            {
                st.MapCount = maps.Count;
                st.HasMap = maps.Count > 0;
                var listed = new List<(string Id, string Version)>();
                foreach (var entry in maps.OfType<JsonObject>())
                {
                    if (Str(entry, "p2map_id") is { } id && Str(entry, "p2mapv_id") is { } version)
                    {
                        listed.Add((id, version));
                    }
                }

                lock (_mapsLock)
                {
                    _maps = listed;
                    _missingMaps.IntersectWith(listed.Select(listedMap => listedMap.Id)); // forget maps the robot no longer lists
                    // Not simply the first: see PickActiveMap. With no usable map (none listed, or
                    // all deleted) the ids are dropped, so room-clean and spot-clean don't target
                    // a map that no longer exists.
                    var pick = PickActiveMap(_maps, _missingMaps);
                    ActivePmapId = pick?.Id;
                    ActivePmapvId = pick?.Version;
                }
            }

            st.Docked = st.Phase == "charge" && st.DockKnown;
            st.Status = DeriveStatus(st);
            lock (_pathLock)
            {
                if (_path.Count > 1)
                {
                    st.Path = [.. _path];
                }
            }
        }

        if (settings is not null)
        {
            st.SuctionLevel = Int(settings, "suctionLevel");
            st.CarpetBoost = Bool(settings, "carpetBoost");
            st.ChildLock = Bool(settings, "childLock");
            if (settings["audio"]?.AsObject() is { } audio)
            {
                st.Volume = Int(audio, "volume");
            }

            if (settings["padWetness"]?.AsObject() is { } pw)
            {
                st.PadWetness = Int(pw, "padPlate");
            }
        }

        Current = st;
        var broadcast = StateChanged?.Invoke(st);
        if (broadcast is not null)
        {
            _ = broadcast.ContinueWith(t => _log.LogWarning(t.Exception, "StateChanged handler faulted"),
                TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    internal static string DeriveStatus(RobotState s)
    {
        if (s.ErrorCode > 0)
        {
            return "Error";
        }

        return s.Phase switch
        {
            "charge" => "Charging",
            "run" => "Cleaning",
            "pause" => "Paused",
            "hmUsrDock" or "hmMidMsn" or "hmPostMsn" => "Docking",
            "evac" => "Emptying bin",
            "stop" => "Idle",
            null => "Unknown",
            _ => RobotMaps.Phase.GetValueOrDefault(s.Phase, "Idle"),
        };
    }

    /// <summary>Publishes a fire-and-forget command verb to the robot's cmd topic.</summary>
    public Task SendCommandAsync(string verb) => PublishCommandAsync(verb, null);

    /// <summary>Starts a cleaning mission with an explicit mode (vac / vac+mop / mop) and wetness.</summary>
    public Task SendStartAsync(StartOptions opts)
    {
        if (!opts.HasRooms)
        {
            // Whole-house clean.
            var prms = new JsonObject { ["operatingMode"] = opts.OperatingMode };
            if (opts.IncludesMop)
            {
                prms["padWetness"] = new JsonObject
                                         {
                                             ["disposable"] = opts.ClampedWetness,
                                             ["reusable"] = opts.ClampedWetness,
                                         };
            }

            return PublishCommandAsync("start", prms);
        }

        // Room-targeted clean — mirror the app's authoritative command structure:
        // p2map_id / user_p2mapv_id / robot_id / regions at the command top level,
        // with per-region params. (Missing user_p2mapv_id makes the robot ignore the
        // region and do a broad clean.)
        var regions = new JsonArray();
        foreach (var r in opts.Regions!)
        {
            var rp = new JsonObject
            {
                ["operatingMode"] = opts.OperatingMode,
                ["suctionLevel"] = Current.SuctionLevel ?? 2,
                ["carpetBoost"] = Current.CarpetBoost ?? true,
                ["twoPass"] = false,
            };
            if (opts.IncludesMop)
            {
                rp["padWetness"] = new JsonObject { ["padPlate"] = opts.ClampedWetness };
            }

            regions.Add(new JsonObject { ["region_id"] = r, ["type"] = "rid", ["params"] = rp });
        }
        var msg = new JsonObject
        {
            ["command"] = "start",
            ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["initiator"] = "localApp",
            ["ordered"] = 1,
            ["p2map_id"] = opts.PmapId,
            ["user_p2mapv_id"] = ActivePmapvId,
            ["robot_id"] = _session?.Blid,
            ["params"] = new JsonObject { ["adaptive"] = true, ["profile"] = "smart" },
            ["regions"] = regions,
        };
        return PublishMessageAsync(msg);
    }

    /// <summary>
    /// Writes one or more persistent robot preferences (e.g. suctionLevel, carpetBoost,
    /// childLock) by updating the rw-settings named shadow's <c>desired</c> state. The robot
    /// applies the delta and echoes the new value back on .../update/accepted, which refreshes
    /// our aggregated state. Safe to call while docked.
    /// </summary>
    public async Task SetSettingsAsync(JsonObject desired)
    {
        if (_session is null)
        {
            throw new InvalidOperationException("Not connected.");
        }

        var topic = $"$aws/things/{_session.Blid}/shadow/name/rw-settings/update";
        var payload = new JsonObject { ["state"] = new JsonObject { ["desired"] = desired } };
        var result = await _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(Encoding.UTF8.GetBytes(payload.ToJsonString()))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build());
        // QoS-1 publish returns a PUBACK reason code; don't claim success on a broker reject.
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Broker rejected the settings update ({result.ReasonCode}).");
        }

        _log.LogInformation("Set rw-settings {Desired}", desired.ToJsonString());
    }

    /// <summary>
    /// Spot clean: the robot drives to a point and cleans the small area around it
    /// (point_clean command). Center is in map metres. operatingMode: 2=vac, 4=mop, 6=vac+mop.
    /// </summary>
    public Task SendPointCleanAsync(double x, double y, int operatingMode, bool heatedWater)
    {
        var msg = new JsonObject
        {
            ["command"] = "point_clean",
            ["geom"] = new JsonObject { ["center"] = new JsonArray { x, y } },
            ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["initiator"] = "localApp",
            ["p2map_id"] = ActivePmapId,
            ["user_p2mapv_id"] = ActivePmapvId,
            ["params"] = new JsonObject
            {
                ["heatedWater"] = heatedWater ? 1 : 0,
                ["operatingMode"] = operatingMode,
                ["routine_type"] = "SPOT_CLEAN",
            },
        };
        return PublishMessageAsync(msg);
    }

    private Task PublishCommandAsync(string verb, JsonObject? prms)
    {
        var msg = new JsonObject
        {
            ["command"] = verb,
            ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["initiator"] = "localApp",
        };
        if (prms is not null)
        {
            msg["params"] = prms;
        }

        return PublishMessageAsync(msg);
    }

    private async Task PublishMessageAsync(JsonObject msg)
    {
        if (_session is null)
        {
            throw new InvalidOperationException("Not connected.");
        }

        var topic = $"{_session.IrbtTopics}/things/{_session.Blid}/cmd";
        var result = await _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(Encoding.UTF8.GetBytes(msg.ToJsonString()))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build());
        // QoS-1 publish returns a PUBACK reason code; don't claim "sent" on a broker reject.
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"Broker rejected the command ({result.ReasonCode}).");
        }

        _log.LogInformation("Sent cmd {Msg}", msg.ToJsonString());
    }

    /// <summary>
    /// Pokes the livemap REST endpoint to (re)activate the robot's position stream.
    /// The robot only publishes pose while a recent request keeps it alive.
    /// </summary>
    private async Task PokeLivemapAsync()
    {
        if (_disposed || _session is null || !_client.IsConnected || Current.Phase != "run")
        {
            return;
        }

        try
        {
            var url = $"{_session.HttpBaseAuth}/v1/p2maps/livemap?robotId={_session.Blid}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("content-type", "application/json");
            await SigV4.SignAsync(req, _session.AwsAccessKeyId, _session.AwsSecretKey, _session.AwsSessionToken, _session.Region, ct: _cts.Token);
            using var _ = await _http.SendAsync(req, _cts.Token);
        }
        catch (Exception ex) { _log.LogDebug(ex, "livemap poke failed"); }
    }

    /// <summary>Forces a fresh shadow snapshot.</summary>
    public Task RefreshStateAsync() =>
        _session is null ? Task.CompletedTask : RequestAllShadowsAsync(_session.Blid);

    // Reconnects the MQTT link: on the ~240s timer (the IoT token has a ~5 min TTL and requires
    // a fresh login + reconnect) and on any unexpected disconnect (OnDisconnectedAsync). Retries
    // with capped backoff until connected or disposed, so the link recovers within ~30s of the
    // network returning instead of waiting for the next token-refresh interval. Single-flight:
    // the planned refresh disconnect re-enters via OnDisconnectedAsync, and that re-entry (and an
    // overlapping timer tick) is deduped by the CAS gate.
    private async Task SafeRefreshAsync()
    {
        if (_disposed || Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
        {
            return;
        }

        try
        {
            for (var attempt = 1; !_disposed; attempt++)
            {
                try
                {
                    if (_client.IsConnected)
                    {
                        await _client.DisconnectAsync();
                    }

                    await ConnectAsync(_cts.Token);
                    return; // reconnected
                }
                catch (Exception ex) when (!_disposed)
                {
                    var delay = TimeSpan.FromSeconds(Math.Min(30, 5 * attempt)); // 5s,10s,…capped 30s
                    _log.LogWarning(ex, "Token refresh/reconnect attempt {Attempt} failed; retrying in {Delay}s.",
                        attempt, delay.TotalSeconds);
                    // Own try/catch: a cancellation thrown from inside this catch block would
                    // otherwise bypass the sibling `catch when (_disposed)` and escape the
                    // async-void timer callback, crashing the process at shutdown.
                    try { await Task.Delay(delay, _cts.Token); }
                    catch (OperationCanceledException) { return; }
                }
                catch when (_disposed) { return; } // cancelled by dispose — expected, stop quietly
            }
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    // MQTTnet raises this on every disconnect, including the planned token-refresh bounce.
    // Flagging the UI immediately would flicker "disconnected" every ~240s, so defer to a
    // grace check. Fire-and-forget: blocking here would stall MQTTnet's own disconnect
    // handling and delay the reconnect we're waiting on.
    private Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        if (!_disposed)
        {
            _ = MarkDisconnectedAfterGraceAsync();
            // Reconnect promptly instead of waiting for the next token-refresh interval. The
            // single-flight gate dedupes the planned-refresh disconnect (a reconnect is already
            // running there) and any overlapping timer tick.
            _ = SafeRefreshAsync();
        }

        return Task.CompletedTask;
    }

    // After the grace window, if the link is genuinely still down (failed reconnect / real
    // outage), push a disconnected snapshot so the dashboard stops showing a stale "Connected".
    // A successful reconnect (the normal refresh case) re-fetches the shadows, which rebuilds
    // and broadcasts a connected state, so recovery needs no special handling here.
    private async Task MarkDisconnectedAfterGraceAsync()
    {
        try
        {
            _log.LogDebug("MQTT disconnected; starting {Grace}s link-down grace check.", LinkDownGrace.TotalSeconds);
            try { await Task.Delay(LinkDownGrace, _cts.Token); }
            catch (OperationCanceledException) { return; } // disposing

            if (_disposed || _client.IsConnected)
            {
                _log.LogDebug("MQTT reconnected within grace window; no disconnect flagged.");
                return;
            }

            var st = Current;
            if (!st.Connected)
            {
                return; // already shown as disconnected
            }

            st.Connected = false;
            Current = st;
            _log.LogWarning("MQTT link down past the {Grace}s grace window; marking dashboard disconnected.",
                LinkDownGrace.TotalSeconds);
            var broadcast = StateChanged?.Invoke(st);
            if (broadcast is not null)
            {
                _ = broadcast.ContinueWith(t => _log.LogWarning(t.Exception, "StateChanged handler faulted"),
                    TaskContinuationOptions.OnlyOnFaulted);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to publish disconnected state");
        }
    }

    // ---- JSON helpers (internal for unit testing the type-safe extraction) ----
    internal static string? Str(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    internal static int? Int(JsonObject? o, string k) =>
        o?[k] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    internal static bool? Bool(JsonObject? o, string k) =>
        o?[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _cts.Cancel(); // abort any in-flight refresh/backoff so disposal doesn't wait on it
        if (_livemapTimer is not null)
        {
            await _livemapTimer.DisposeAsync();
        }

        if (_refreshTimer is not null)
        {
            await _refreshTimer.DisposeAsync();
        }

        _http.Dispose();
        try { if (_client.IsConnected)
            {
                await _client.DisconnectAsync();
            }
        } catch { /* ignore */ }
        _client.Dispose();
        _connLock.Dispose();
        _cts.Dispose();
    }
}
