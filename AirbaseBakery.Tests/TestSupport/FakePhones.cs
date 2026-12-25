using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>
/// Stands in for Apple's and Google's notification services. Each phone has real keys and opens what it is sent the
/// way a browser does, so the tests read what a person would.
/// </summary>
public sealed partial class FakePhones : HttpMessageHandler, IHttpClientFactory
{
    private readonly ECDsa site = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly List<Phone> phones = [];

    public sealed record Shown(string Title, string Body, string Url, string? Tag);

    /// <summary>What the app's settings need for notifications to be on.</summary>
    public Dictionary<string, string?> Settings => new()
    {
        ["Push:PublicKey"] = Base64Url.EncodeToString(Point(site.ExportParameters(false))),
        ["Push:PrivateKey"] = Base64Url.EncodeToString(site.ExportParameters(true).D!),
        ["Stripe:PublicOrigin"] = "https://shop.example.com"
    };

    /// <summary>For tests that build a service by hand and don't care about phones.</summary>
    public static PhoneNotices Off(StoreDbContext db) =>
        new(db, new FakePhones(), MsOptions.Create(new PushOptions()), MsOptions.Create(new StripeOptions()), TimeProvider.System, NullLogger<PhoneNotices>.Instance);

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    /// <summary>Turns notifications on in this browser, as app.js does.</summary>
    public async Task<Phone> TurnOnAsync(HttpClient browser, string page, Phone? phone = null)
    {
        phone ??= AddPhone();
        using HttpResponseMessage answer = await PostAsync(browser, page, "/push/on", phone.SignUp);
        answer.StatusCode.Should().Be(HttpStatusCode.NoContent);
        return phone;
    }

    public static async Task<HttpResponseMessage> PostAsync(HttpClient browser, string page, string path, object body)
    {
        Match token = TokenPattern().Match(await browser.GetStringAsync(page));
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("RequestVerificationToken", WebUtility.HtmlDecode(token.Groups[1].Value));
        return await browser.SendAsync(request);
    }

    public Phone AddPhone()
    {
        lock (phones)
        {
            phones.Add(new Phone($"https://web.push.apple.com/phone-{phones.Count}"));
            return phones[^1];
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        byte[] body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
        lock (phones)
        {
            Phone phone = phones.Single(p => p.Address == request.RequestUri!.AbsoluteUri);
            if (phone.IsGone)
            {
                return new HttpResponseMessage(HttpStatusCode.Gone);
            }

            CheckSender(request);
            phone.Shown.Add(phone.Open(body));
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    /// <summary>The services refuse a site that can't prove who it is.</summary>
    private void CheckSender(HttpRequestMessage request)
    {
        Match proof = Regex.Match(request.Headers.GetValues("Authorization").Single(), "^vapid t=([^.]+)\\.([^.]+)\\.([^,]+), ?k=(.+)$");
        proof.Success.Should().BeTrue();
        proof.Groups[4].Value.Should().Be(Settings["Push:PublicKey"]);
        site.VerifyData(
                Encoding.ASCII.GetBytes(proof.Groups[1].Value + "." + proof.Groups[2].Value), Base64Url.DecodeFromChars(proof.Groups[3].Value), HashAlgorithmName.SHA256)
            .Should().BeTrue();
        using JsonDocument claims = JsonDocument.Parse(Base64Url.DecodeFromChars(proof.Groups[2].Value));
        claims.RootElement.GetProperty("aud").GetString().Should().Be("https://web.push.apple.com");
        claims.RootElement.GetProperty("sub").GetString().Should().Be("https://shop.example.com");
    }

    private static byte[] Point(ECParameters key) => [4, .. key.Q.X!, .. key.Q.Y!];

    [GeneratedRegex("name=\"push-key\"[^>]*data-token=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();

    public sealed class Phone(string address)
    {
        private readonly ECDiffieHellman key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        private readonly byte[] secret = RandomNumberGenerator.GetBytes(16);

        public string Address => address;
        public List<Shown> Shown { get; } = [];

        /// <summary>The app was deleted from it.</summary>
        public bool IsGone { get; set; }

        public object SignUp => new
        {
            endpoint = address, publicKey = Base64Url.EncodeToString(Point(key.ExportParameters(false))), secret = Base64Url.EncodeToString(secret)
        };

        /// <summary>RFC 8291, from the receiving side.</summary>
        internal Shown Open(byte[] body)
        {
            byte[] salt = body[..16], sender = body[21..86], locked = body[86..];
            using var other = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = sender[1..33], Y = sender[33..] }
            });
            byte[] shared = key.DeriveRawSecretAgreement(other.PublicKey);
            byte[] start = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, secret,
                [.. "WebPush: info\0"u8, .. Point(key.ExportParameters(false)), .. sender]);
            byte[] lockKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, start, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
            byte[] nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, start, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());
            var open = new byte[locked.Length - 16];
            using var aes = new AesGcm(lockKey, 16);
            aes.Decrypt(nonce, locked[..^16], locked[^16..], open);
            return JsonSerializer.Deserialize<Shown>(open.AsSpan(0, Array.LastIndexOf(open, (byte)2)), JsonSerializerOptions.Web)!;
        }
    }
}
