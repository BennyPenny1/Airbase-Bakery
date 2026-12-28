namespace AirbaseBakery.Core.Services;

/// <summary>
/// Lets one thing at a time change what is for sale. Checking stock and saving an order must happen as one step, or two people
/// could both get the last rolls. It is also held while points and rewards change hands, so a reward can't go into an order and
/// back into points at once, and while an order is cancelled that another one is priced with.
/// </summary>
internal static class StockGate
{
    private static readonly SemaphoreSlim Gate = new(1);

    public static Task WaitAsync(CancellationToken cancellationToken) => Gate.WaitAsync(cancellationToken);

    public static void Release() => Gate.Release();
}
