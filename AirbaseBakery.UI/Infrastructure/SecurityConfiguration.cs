using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>HTTP security response headers and IP-partitioned rate limiting for sensitive POST endpoints.</summary>
internal static class SecurityConfiguration
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; " +
        // No inline scripts: text that slips past encoding still can't run. Page scripts live in wwwroot/js.
        "script-src 'self' https://js.stripe.com; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self' data:; " +
        "frame-src https://js.stripe.com https://hooks.stripe.com; " +
        "connect-src 'self' https://api.stripe.com; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    public static IServiceCollection AddSecurityRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (!HttpMethods.IsPost(context.Request.Method))
                {
                    return RateLimitPartition.GetNoLimiter("read");
                }

                PathString path = context.Request.Path;
                string ip = Visitor(context.Connection.RemoteIpAddress);

                if (path.StartsWithSegments("/CustomRequest", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"custom-request:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 20,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                if (path.StartsWithSegments("/Contact", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"contact:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 8,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                if (path.StartsWithSegments("/Messages", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"messages:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 30,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                // Each of these can send an email to whatever address was typed in.
                if (path.StartsWithSegments("/Identity/Account/ForgotPassword", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWithSegments("/Identity/Account/Manage/Email", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"forgot-password:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 5,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                // A new account can hold rolls without paying, so one address can't make them by the dozen.
                if (path.StartsWithSegments("/Identity/Account/Register", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"register:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                if (path.StartsWithSegments("/Identity/Account", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"identity:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 15,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        });
                }

                if (path.StartsWithSegments("/Maintenance", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"maintenance:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        });
                }

                string? handler = context.Request.Query["handler"].FirstOrDefault(); // the one the page uses
                if (string.Equals(handler, "SubscribeAlerts", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(handler, "Subscribe", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"alerts:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                // Every guest checkout holds rolls for a while, so one person can't be allowed to hold them all.
                if (string.Equals(handler, "Checkout", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetFixedWindowLimiter(
                        $"checkout:{ip}",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 40,
                            Window = TimeSpan.FromMinutes(10),
                            QueueLimit = 0
                        });
                }

                // Owner tools are behind sign-in, and Stripe retries webhooks from a few shared addresses.
                if (path.StartsWithSegments("/Owner", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWithSegments("/api/stripe", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetNoLimiter("other");
                }

                // Cart, checkout and everything else. Generous, because homes and offices share one address.
                return RateLimitPartition.GetFixedWindowLimiter(
                    $"post:{ip}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 120,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    });
            });
        });

        return services;
    }

    /// <summary>One home gets a whole block of IPv6 addresses, so the block counts as one visitor.</summary>
    internal static string Visitor(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        return address is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv4MappedToIPv6: false }
            ? Convert.ToHexString(address.GetAddressBytes(), 0, 8)
            : address.ToString();
    }

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            // Set as the response starts, because the error page clears anything set earlier.
            context.Response.OnStarting(() =>
            {
                IHeaderDictionary headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin-allow-popups";
                headers["Content-Security-Policy"] = ContentSecurityPolicy;
                return Task.CompletedTask;
            });
            await next();
        });
}
