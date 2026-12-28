namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What _PaymentForm needs to take a payment. The page also loads Stripe and stripe-elements.js.</summary>
/// <param name="Button">What the pay button says, with the amount.</param>
public sealed record PaymentForm(string? PublishableKey, string? ClientSecret, string? ReturnUrl, string? CustomerEmail, string Button);
