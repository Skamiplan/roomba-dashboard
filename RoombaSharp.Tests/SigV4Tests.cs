using System.Security.Cryptography;
using System.Text;
using RoombaSharp.Auth;
using Xunit;

namespace RoombaSharp.Tests;

public class SigV4Tests
{
    // Fixed inputs matching the independent Python oracle (tools, not shipped) used to
    // compute the golden signature below. The oracle re-implements the documented AWS
    // SigV4 steps in stdlib hashlib/hmac — a cross-language check that our canonical
    // request / string-to-sign / signing-key chain is byte-correct.
    private const string AccessKey = "AKIDEXAMPLE";
    private const string SecretKey = "wJalrXUtnFEMI/K7MDENG+bPxRfiCYEXAMPLEKEY";
    private const string SessionToken = "SESSIONTOKEN123";
    private const string Region = "us-east-1";
    private static readonly DateTime FixedNow = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private const string EmptyBodySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private static string Header(HttpRequestMessage req, string name) =>
        req.Headers.TryGetValues(name, out var v) ? string.Concat(v) : "";

    [Fact]
    public async Task Known_answer_matches_independent_oracle()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "https://test.example.com/v1/p2maps/PM123/versions?b=2&a=1");

        await SigV4.SignAsync(req, AccessKey, SecretKey, SessionToken, Region, FixedNow);

        const string expected =
            "AWS4-HMAC-SHA256 Credential=AKIDEXAMPLE/20260102/us-east-1/execute-api/aws4_request, " +
            "SignedHeaders=host;x-amz-content-sha256;x-amz-date;x-amz-security-token, " +
            "Signature=7a2ed80698be008b0151fc43071e4eddb25afc47306f9edb605e9594affed338";
        Assert.Equal(expected, Header(req, "Authorization"));
    }

    [Fact]
    public async Task Adds_amz_headers_with_expected_values()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://test.example.com/v1/x");

        await SigV4.SignAsync(req, AccessKey, SecretKey, SessionToken, Region, FixedNow);

        Assert.Equal("20260102T030405Z", Header(req, "x-amz-date"));
        Assert.Equal(SessionToken, Header(req, "x-amz-security-token"));
        Assert.Equal(EmptyBodySha256, Header(req, "x-amz-content-sha256"));
    }

    [Fact]
    public async Task Payload_hash_is_sha256_of_the_actual_body()
    {
        const string body = """{"edit_cmd":{"command":"merge_rooms"}}""";
        var expectedHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://test.example.com/v1/x")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

        await SigV4.SignAsync(req, AccessKey, SecretKey, SessionToken, Region, FixedNow);

        Assert.Equal(expectedHash, Header(req, "x-amz-content-sha256"));
    }

    [Fact]
    public async Task Same_inputs_and_clock_are_deterministic()
    {
        var a = await SignedAuth("https://test.example.com/v1/x?z=1&a=2", SecretKey);
        var b = await SignedAuth("https://test.example.com/v1/x?z=1&a=2", SecretKey);
        Assert.Equal(a, b);
    }

    [Fact]
    public async Task Different_secret_changes_the_signature()
    {
        var a = await SignedAuth("https://test.example.com/v1/x", SecretKey);
        var b = await SignedAuth("https://test.example.com/v1/x", SecretKey + "X");
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Query_is_canonicalised_order_independent()
    {
        // a=1&b=2 and b=2&a=1 must sign identically — canonical query sorts by key.
        var a = await SignedAuth("https://test.example.com/v1/x?a=1&b=2", SecretKey);
        var b = await SignedAuth("https://test.example.com/v1/x?b=2&a=1", SecretKey);
        Assert.Equal(a, b);
    }

    private static async Task<string> SignedAuth(string url, string secret)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        await SigV4.SignAsync(req, AccessKey, secret, SessionToken, Region, FixedNow);
        return Header(req, "Authorization");
    }
}
