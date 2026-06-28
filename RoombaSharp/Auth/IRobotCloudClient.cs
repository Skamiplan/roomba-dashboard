using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using RoombaSharp.Config;

namespace RoombaSharp.Auth;

/// <summary>
/// Everything needed to open an authenticated AWS IoT MQTT connection for one robot.
/// Tokens are short-lived (~5 min); call <see cref="IRobotCloudClient.LoginAsync"/> again
/// to refresh. The device password is intentionally not retained — the cloud path
/// authenticates with <see cref="IotToken"/>, not the per-device password.
/// </summary>
public sealed record RobotSession(
    string MqttEndpoint,
    string IrbtTopics,
    string Region,
    string IotToken,
    string IotSignature,
    string AuthorizerName,
    string ClientId,
    string Blid,
    string RobotName,
    string? Sku,
    // AWS STS credentials (from /v2/login) — authorized for the /v1/p2maps map API.
    string AwsAccessKeyId,
    string AwsSecretKey,
    string AwsSessionToken,
    // Authenticated REST base, e.g. https://auth1.prod.iot.irobotapi.com
    string HttpBaseAuth,
    // Auto-discovered from /v1/user/households (for the schedules API). Null if not found.
    string? HouseholdId);

/// <summary>
/// Faithful C# port of the validated Python V4 auth flow:
/// discovery -> Gigya login -> iRobot /v2/login. Produces a <see cref="RobotSession"/>.
/// </summary>
public sealed class IRobotCloudClient
{
    // Constants lifted from the reference implementation (validated against a Roomba Max 705).
    private const string DiscoveryUrl = "https://disc-prod.iot.irobotapi.com/v1/discover/endpoints";
    private const string AppId = "ANDROID-C7FB240E-DF34-42D7-AE4E-A8C17079A294";
    private const string UserAgent = "aspen production/4 CFNetwork/1474 Darwin/23.0.0";

    private readonly HttpClient _http;
    private readonly RoombaSettings _settings;
    private readonly ILogger<IRobotCloudClient> _log;

    public IRobotCloudClient(HttpClient http, RoombaSettings settings, ILogger<IRobotCloudClient> log)
    {
        _http = http;
        _http.DefaultRequestHeaders.UserAgent.Clear();
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        _settings = settings;
        _log = log;
    }

    private sealed record Discovery(
        string HttpBase, string HttpBaseAuth, string Region, string Mqtt, string IrbtTopics,
        string Deployment, string? SvcDeplId, string GigyaKey, string GigyaDomain);

    private async Task<Discovery> DiscoverAsync(CancellationToken ct)
    {
        var url = $"{DiscoveryUrl}?country_code={Uri.EscapeDataString(_settings.CountryCode)}";
        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        var root = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))!.AsObject();

        var current = (string)root["current_deployment"]!;
        var dep = root["deployments"]![current]!.AsObject();
        var gigya = root["gigya"]!.AsObject();

        return new Discovery(
            HttpBase: (string)dep["httpBase"]!,
            HttpBaseAuth: (string?)dep["httpBaseAuth"] ?? (string)dep["httpBase"]!,
            Region: (string)dep["awsRegion"]!,
            Mqtt: (string?)dep["mqttAts"] ?? (string)dep["mqtt"]!,
            IrbtTopics: (string)dep["irbtTopics"]!,
            Deployment: current,
            SvcDeplId: (string?)dep["svcDeplId"],
            GigyaKey: (string)gigya["api_key"]!,
            GigyaDomain: (string)gigya["datacenter_domain"]!);
    }

    private async Task<(string Uid, string Signature, string Timestamp)> GigyaLoginAsync(Discovery d, CancellationToken ct)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["apiKey"] = d.GigyaKey,
            ["targetenv"] = "mobile",
            ["targetEnv"] = "mobile",
            ["loginID"] = _settings.Email,
            ["password"] = _settings.Password,
            ["format"] = "json",
        });
        using var resp = await _http.PostAsync($"https://accounts.{d.GigyaDomain}/accounts.login", form, ct);
        resp.EnsureSuccessStatusCode();
        var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))!.AsObject();

        if ((int?)j["statusCode"] != 200)
        {
            var err = (string?)j["errorDetails"] ?? (string?)j["errorMessage"] ?? "Authentication failed";
            throw new InvalidOperationException($"Gigya login failed: {err}");
        }
        return ((string)j["UID"]!, (string)j["UIDSignature"]!, j["signatureTimestamp"]!.ToString());
    }

    private async Task<JsonObject> AccountLoginAsync(Discovery d, (string Uid, string Signature, string Timestamp) g, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["app_id"] = AppId,
            ["assume_robot_ownership"] = "0",
            ["gigya"] = new JsonObject
            {
                ["signature"] = g.Signature,
                ["timestamp"] = g.Timestamp,
                ["uid"] = g.Uid,
            },
        };
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync($"{d.HttpBase}/v2/login", content, ct);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))!.AsObject();
    }

    /// <summary>Runs the full auth chain and returns a ready-to-connect session.</summary>
    public async Task<RobotSession> LoginAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.Email) || string.IsNullOrWhiteSpace(_settings.Password))
        {
            throw new InvalidOperationException(
                "iRobot credentials are not configured. Set Roomba:Email and Roomba:Password via user-secrets or appsettings.Local.json.");
        }

        var d = await DiscoverAsync(ct);
        _log.LogInformation("Discovery: deployment={Deployment} svcDeplId={Svc} mqtt={Mqtt} topics={Topics}",
            d.Deployment, d.SvcDeplId, d.Mqtt, d.IrbtTopics);

        var gigya = await GigyaLoginAsync(d, ct);
        var account = await AccountLoginAsync(d, gigya, ct);

        foreach (var key in new[] { "iot_token", "iot_signature", "iot_authorizer_name", "iot_clientid" })
        {
            if (account[key] is null)
            {
                throw new InvalidOperationException($"Login response missing '{key}'.");
            }
        }

        var robots = account["robots"]?.AsObject()
                     ?? throw new InvalidOperationException("No robots linked to this account.");
        if (robots.Count == 0)
        {
            throw new InvalidOperationException("No robots linked to this account.");
        }

        var blid = _settings.Blid;
        if (string.IsNullOrWhiteSpace(blid) || !robots.ContainsKey(blid))
        {
            blid = robots.First().Key;
        }

        var info = robots[blid]!.AsObject();
        var creds = account["credentials"]?.AsObject()
            ?? throw new InvalidOperationException("Login response missing AWS credentials.");

        var ak = (string)creds["AccessKeyId"]!;
        var sk = (string)creds["SecretKey"]!;
        var tok = (string)creds["SessionToken"]!;

        // Household id is needed for the routines/schedules API. Auto-discover it (config overrides).
        var householdId = string.IsNullOrWhiteSpace(_settings.HouseholdId)
            ? await FetchHouseholdIdAsync(d.HttpBaseAuth, ak, sk, tok, d.Region, blid, ct)
            : _settings.HouseholdId;

        return new RobotSession(
            MqttEndpoint: d.Mqtt,
            IrbtTopics: d.IrbtTopics,
            Region: d.Region,
            IotToken: (string)account["iot_token"]!,
            IotSignature: (string)account["iot_signature"]!,
            AuthorizerName: (string)account["iot_authorizer_name"]!,
            ClientId: (string)account["iot_clientid"]!,
            Blid: blid,
            RobotName: (string?)info["name"] ?? blid,
            Sku: (string?)info["sku"],
            AwsAccessKeyId: ak,
            AwsSecretKey: sk,
            AwsSessionToken: tok,
            HttpBaseAuth: d.HttpBaseAuth,
            HouseholdId: householdId);
    }

    /// <summary>
    /// Fetches the account's household id from /v1/user/households (SigV4-signed with the STS
    /// creds). Prefers the household that actually contains this robot. Best-effort: returns null
    /// on any failure so login still succeeds (routines just stay unavailable).
    /// </summary>
    private async Task<string?> FetchHouseholdIdAsync(
        string httpBaseAuth, string ak, string sk, string token, string region, string blid, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{httpBaseAuth}/v1/user/households");
            req.Headers.TryAddWithoutValidation("content-type", "application/json; charset=utf-8");
            await SigV4.SignAsync(req, ak, sk, token, region, ct: ct);
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var households = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct))?.AsArray();
            if (households is not { Count: > 0 })
            {
                return null;
            }

            foreach (var h in households)
            {
                var hasRobot = h?["household_robots"]?.AsArray()?
                    .Any(r => (string?)r?["robot_id"] == blid) ?? false;
                if (hasRobot)
                {
                    return (string?)h?["household_id"];
                }
            }
            return (string?)households[0]?["household_id"];
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Household id auto-discovery failed; routines will be unavailable unless configured.");
            return null;
        }
    }
}
