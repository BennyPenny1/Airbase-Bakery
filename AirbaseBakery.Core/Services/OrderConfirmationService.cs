using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

public sealed record OrderConfirmationToken(string VerificationCode, string Signature);

public sealed record OrderVerificationResult(
    bool IsAuthentic,
    Order? Order,
    string? CustomerName,
    string? CustomerEmail,
    string? VerificationCode,
    string? FailureReason);

/// <summary>
/// Produces and verifies tamper-proof HMAC-SHA256 order confirmations (short code + QR signature).
/// Verification always recomputes the HMAC against live database records using constant-time comparison.
/// </summary>
public sealed class OrderConfirmationService(StoreDbContext db)
{
    private const string Base32Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // Excludes 0, O, 1, I

    public async Task<OrderConfirmationToken> ComputeTokenAsync(Order order, CancellationToken cancellationToken = default)
    {
        byte[] secret = await GetOrCreateSecretAsync(cancellationToken);
        return Compute(order, secret);
    }

    public async Task<string> EnsureConfirmationCodeAsync(Order order, CancellationToken cancellationToken = default)
    {
        OrderConfirmationToken token = await ComputeTokenAsync(order, cancellationToken);
        if (!string.Equals(order.ConfirmationCode, token.VerificationCode, StringComparison.Ordinal))
        {
            order.ConfirmationCode = token.VerificationCode;
            await db.SaveChangesAsync(cancellationToken);
        }

        return token.VerificationCode;
    }

    public async Task<string> BuildVerificationUrlAsync(Order order, string? baseOrigin, CancellationToken cancellationToken = default)
    {
        OrderConfirmationToken token = await ComputeTokenAsync(order, cancellationToken);
        string path = $"/Owner/VerifyOrder?id={order.Id}&sig={token.Signature}";
        return string.IsNullOrWhiteSpace(baseOrigin) ? path : baseOrigin.TrimEnd('/') + path;
    }

    public async Task<string> RenderQrSvgAsync(Order order, string? baseOrigin, CancellationToken cancellationToken = default)
    {
        string url = await BuildVerificationUrlAsync(order, baseOrigin, cancellationToken);
        return QrCodeSvg.Render(url, quietZone: 2, ariaLabel: $"Verification QR code for order #{order.Id}");
    }

    public async Task<OrderVerificationResult> VerifyAsync(
        int orderId,
        string? sigOrCode,
        CancellationToken cancellationToken = default)
    {
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

        if (order is null)
        {
            return new OrderVerificationResult(false, null, null, null, null, $"Order #{orderId} was not found.");
        }

        if (string.IsNullOrWhiteSpace(sigOrCode))
        {
            return new OrderVerificationResult(false, order, null, null, null, "No verification code or signature was provided.");
        }

        byte[] secret = await GetOrCreateSecretAsync(cancellationToken);
        OrderConfirmationToken expected = Compute(order, secret);
        string provided = sigOrCode.Trim();
        string normalizedCode = NormalizeCode(provided);

        bool sigMatches = provided.Length == expected.Signature.Length &&
                          CryptographicOperations.FixedTimeEquals(
                              Encoding.ASCII.GetBytes(provided.ToLowerInvariant()),
                              Encoding.ASCII.GetBytes(expected.Signature));

        bool codeMatches = normalizedCode.Length == expected.VerificationCode.Length &&
                           CryptographicOperations.FixedTimeEquals(
                               Encoding.ASCII.GetBytes(normalizedCode),
                               Encoding.ASCII.GetBytes(expected.VerificationCode));

        string? customerEmail = await db.Users.AsNoTracking()
            .Where(u => u.Id == order.CustomerId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);
        string? customerName = await db.CustomerProfiles.AsNoTracking()
            .Where(p => p.UserId == order.CustomerId)
            .Select(p => p.FullName)
            .FirstOrDefaultAsync(cancellationToken);

        if (!sigMatches && !codeMatches)
        {
            return new OrderVerificationResult(
                false,
                order,
                customerName,
                customerEmail,
                null,
                "The confirmation code or QR signature does not match this order. This confirmation may be invalid or tampered with.");
        }

        return new OrderVerificationResult(true, order, customerName, customerEmail, expected.VerificationCode, null);
    }

    public async Task<OrderVerificationResult> VerifyByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeCode(code);
        Order? order = await db.Orders.AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.ConfirmationCode == normalized, cancellationToken);
        if (order is null)
        {
            return new OrderVerificationResult(false, null, null, null, null, "No order matched that confirmation code.");
        }

        return await VerifyAsync(order.Id, normalized, cancellationToken);
    }

    private byte[]? secretForThisRequest;

    private async Task<byte[]> GetOrCreateSecretAsync(CancellationToken cancellationToken)
    {
        if (secretForThisRequest is not null)
        {
            return secretForThisRequest;
        }

        IQueryable<StoreSettings> settings = db.StoreSettings.OrderBy(s => s.Id);
        if (!await settings.AnyAsync(cancellationToken))
        {
            db.StoreSettings.Add(new StoreSettings());
            await db.SaveChangesAsync(cancellationToken);
        }

        string? secret = await settings.Select(s => s.OrderVerificationSecret).FirstAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(secret))
        {
            // Two first orders at once must end up with the same secret, or one customer's code would never check out.
            string made = GenerateSecret();
            int first = await settings.Select(s => s.Id).FirstAsync(cancellationToken);
            await db.StoreSettings.Where(s => s.Id == first && (s.OrderVerificationSecret == null || s.OrderVerificationSecret == ""))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.OrderVerificationSecret, made), cancellationToken);
            secret = await settings.Select(s => s.OrderVerificationSecret).FirstAsync(cancellationToken);
        }

        return secretForThisRequest = Convert.FromBase64String(secret!);
    }

    private static string GenerateSecret()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes);
    }

    private static OrderConfirmationToken Compute(Order order, byte[] secret)
    {
        string itemsCanonical = string.Join(
            "|",
            order.Items
                .OrderBy(i => i.ProductName, StringComparer.Ordinal)
                .ThenBy(i => i.Quantity)
                .ThenBy(i => i.GetLineTotalCents())
                .Select(i => $"{i.ProductName}:{i.Quantity}:{i.GetLineTotalCents()}"));

        string itemsHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(itemsCanonical)));
        // CustomerId is left out on purpose: a guest order is linked to an account when they sign in,
        // and that must not invalidate the code they were already emailed.
        string canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"v1|{order.Id}|{order.PickupDate:yyyy-MM-dd}|{order.TotalCents}|{itemsHash}");

        byte[] mac = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(canonical));
        string sig = Convert.ToHexStringLower(mac.AsSpan(0, 16)); // 128-bit signature (32 hex chars)

        var codeChars = new char[8];
        for (int i = 0; i < 8; i++)
        {
            codeChars[i] = Base32Alphabet[mac[i] & 31];
        }

        string code = $"AB-{new string(codeChars, 0, 4)}-{new string(codeChars, 4, 4)}";
        return new OrderConfirmationToken(code, sig);
    }

    public static string NormalizeCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string cleaned = new string(input.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        if (cleaned.StartsWith("AB", StringComparison.Ordinal) && cleaned.Length == 10)
        {
            return $"AB-{cleaned[2..6]}-{cleaned[6..10]}";
        }

        if (cleaned.Length == 8)
        {
            return $"AB-{cleaned[..4]}-{cleaned[4..8]}";
        }

        return input.Trim().ToUpperInvariant();
    }
}
