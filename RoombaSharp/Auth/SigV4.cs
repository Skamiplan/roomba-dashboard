using System.Security.Cryptography;
using System.Text;

namespace RoombaSharp.Auth;

/// <summary>
/// Minimal AWS Signature V4 signer for the iRobot /v1 API (service "execute-api").
/// Signs the request's actual method + body, so it works for GET and writes alike.
/// </summary>
public static class SigV4
{
    /// <summary>
    /// Signs <paramref name="req"/> in place, adding the SigV4 <c>Authorization</c> and
    /// <c>x-amz-*</c> headers. Reads the request body asynchronously, so it never blocks.
    /// </summary>
    public static Task SignAsync(HttpRequestMessage req, string accessKey, string secretKey,
        string sessionToken, string region, string service = "execute-api", CancellationToken ct = default) =>
        SignAsync(req, accessKey, secretKey, sessionToken, region, DateTime.UtcNow, service, ct);

    /// <summary>
    /// Clock-injectable overload used by tests for deterministic known-answer signing.
    /// Production callers use the <see cref="DateTime.UtcNow"/>-based overload above.
    /// </summary>
    internal static async Task SignAsync(HttpRequestMessage req, string accessKey, string secretKey,
        string sessionToken, string region, DateTime now, string service = "execute-api", CancellationToken ct = default)
    {
        var amzDate = now.ToString("yyyyMMddTHHmmssZ");
        var dateStamp = now.ToString("yyyyMMdd");
        var uri = req.RequestUri!;
        var method = req.Method.Method;

        var bodyBytes = req.Content is null
            ? []
            : await req.Content.ReadAsByteArrayAsync(ct);
        var payloadHash = Hex(SHA256.HashData(bodyBytes));

        var canonicalHeaders =
            $"host:{uri.Host}\n" +
            $"x-amz-content-sha256:{payloadHash}\n" +
            $"x-amz-date:{amzDate}\n" +
            $"x-amz-security-token:{sessionToken}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date;x-amz-security-token";

        var canonicalRequest = string.Join('\n',
            method, uri.AbsolutePath, CanonicalQuery(uri.Query), canonicalHeaders, signedHeaders, payloadHash);

        var scope = $"{dateStamp}/{region}/{service}/aws4_request";
        var stringToSign = string.Join('\n',
            "AWS4-HMAC-SHA256", amzDate, scope, Hex(Sha256(canonicalRequest)));

        var signature = Hex(HmacSha256(SigningKey(secretKey, dateStamp, region, service), stringToSign));

        req.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        req.Headers.TryAddWithoutValidation("x-amz-security-token", sessionToken);
        req.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        req.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private static string CanonicalQuery(string query)
    {
        if (string.IsNullOrEmpty(query) || query == "?")
        {
            return "";
        }

        var pairs = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p =>
            {
                var i = p.IndexOf('=');
                var k = i < 0 ? p : p[..i];
                var v = i < 0 ? "" : p[(i + 1)..];
                return (Key: Uri.EscapeDataString(Uri.UnescapeDataString(k)),
                        Val: Uri.EscapeDataString(Uri.UnescapeDataString(v)));
            })
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={p.Val}");
        return string.Join('&', pairs);
    }

    private static byte[] SigningKey(string secret, string date, string region, string service)
    {
        var kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secret), date);
        var kRegion = HmacSha256(kDate, region);
        var kService = HmacSha256(kRegion, service);
        return HmacSha256(kService, "aws4_request");
    }

    private static byte[] Sha256(string s) => SHA256.HashData(Encoding.UTF8.GetBytes(s));
    private static byte[] HmacSha256(byte[] key, string data) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    private static string Hex(byte[] b) => Convert.ToHexStringLower(b);
}
