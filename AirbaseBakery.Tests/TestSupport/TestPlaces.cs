using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>Pickup hours and place, read from a test database with default settings.</summary>
public static class TestPlaces
{
    public static PickupPlaces For(StoreDbContext db) =>
        new(db, new StoreConfigReader(db, new Fixed<StoreOptions>(new StoreOptions()), new Fixed<MaintenanceOptions>(new MaintenanceOptions()), TimeProvider.System), new StoreCalendar(db, TimeProvider.System));

    private sealed class Fixed<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
