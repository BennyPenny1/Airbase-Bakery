using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Security")]
public class TwoStepSignInTests
{
    private const string PageUrl = "/Identity/Account/Manage/TwoStep";
    private const string Email = "twostep@example.com";
    private const string Password = "TestPassword123!";

    [Test]
    public async Task PasswordAloneNoLongerSignsInOnceTwoStepIsOn()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email, Password);
        string key = await SetupKeyAsync(client);

        using HttpResponseMessage wrong = await client.PostFormAsync(PageUrl, new Dictionary<string, string> { ["code"] = "abc" }, PageUrl + "?handler=TurnOn");
        (await wrong.Content.ReadAsStringAsync()).Should().Contain("match");
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.TwoFactorEnabled))).Should().BeFalse();

        using HttpResponseMessage on = await client.PostFormAsync(PageUrl, new Dictionary<string, string> { ["code"] = Totp(key) }, PageUrl + "?handler=TurnOn");
        string html = await on.Content.ReadAsStringAsync();
        string[] backup = [.. Regex.Matches(html, "<li[^>]*><code[^>]*>([^<]+)</code></li>").Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))];
        backup.Should().HaveCount(10);

        HttpClient fresh = factory.CreateBrowser();
        using HttpResponseMessage first = await LoginAsync(fresh);
        first.Location().Should().Contain("LoginWith2fa");
        using HttpResponseMessage orders = await fresh.GetAsync("/Orders");
        orders.StatusCode.Should().Be(HttpStatusCode.Redirect, "the password alone must not sign in");

        string step = "/Identity/Account/LoginWith2fa";
        using HttpResponseMessage bad = await fresh.PostFormAsync(step, new Dictionary<string, string> { ["Code"] = "not-a-code" });
        bad.StatusCode.Should().Be(HttpStatusCode.OK);
        using HttpResponseMessage good = await fresh.PostFormAsync(step, new Dictionary<string, string> { ["Code"] = backup[0] });
        good.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await fresh.GetAsync("/Orders")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Each backup code works once.
        HttpClient again = factory.CreateBrowser();
        (await LoginAsync(again)).Dispose();
        using HttpResponseMessage reused = await again.PostFormAsync(step, new Dictionary<string, string> { ["Code"] = backup[0] });
        reused.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task TurningTwoStepOffNeedsThePassword()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(Email, Password);
        string key = await SetupKeyAsync(client);
        (await client.PostFormAsync(PageUrl, new Dictionary<string, string> { ["code"] = Totp(key) }, PageUrl + "?handler=TurnOn")).Dispose();

        (await client.PostFormAsync(PageUrl, new Dictionary<string, string> { ["password"] = "WrongPassword1!" }, PageUrl + "?handler=TurnOff")).Dispose();
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.TwoFactorEnabled))).Should().BeTrue();

        (await client.PostFormAsync(PageUrl, new Dictionary<string, string> { ["password"] = Password }, PageUrl + "?handler=TurnOff")).Dispose();
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.TwoFactorEnabled))).Should().BeFalse();
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client) =>
        client.PostFormAsync("/Identity/Account/Login", new Dictionary<string, string> { ["Input.Email"] = Email, ["Input.Password"] = Password });

    private static async Task<string> SetupKeyAsync(HttpClient client)
    {
        string html = await client.GetStringAsync(PageUrl);
        html.Should().Contain("<svg");
        return Regex.Match(html, "<code[^>]*>([A-Z2-7 ]+)</code>").Groups[1].Value.Replace(" ", string.Empty);
    }

    private static string Totp(string key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var secret = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in key)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                secret.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }

        byte[] step = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(step, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        byte[] hash = HMACSHA1.HashData(secret.ToArray(), step);
        int value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF)) & 0x7FFFFFFF;
        return (value % 1_000_000).ToString("D6");
    }
}
