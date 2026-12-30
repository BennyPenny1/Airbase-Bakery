# Airbase Bakery

The website of a home bakery. Customers pick bakes and a pickup date and pay online. The owner runs everything from the same site.

Built with ASP.NET Core (.NET 10), EF Core and Stripe.

## Run it

Install the .NET 10 SDK, then:

```powershell
dotnet dev-certs https --trust
dotnet run --project AirbaseBakery.UI --launch-profile https
```

Open <https://localhost:7062>. The owner login is in [appsettings.Development.json](AirbaseBakery.UI/appsettings.Development.json). If the maintenance page shows, sign in as the owner and turn it off in Store settings.

To start over, stop the site and delete `AirbaseBakery.UI/airbasebakery.db`.

## Test it

```powershell
dotnet test
```

## Publish it

Work on `dev`. Pushing `main` runs the tests, updates the live database and puts the site live.

## More

- [Setup and hosting](docs/SETUP.md): settings, email, payments and deployment
- [How the code is organized](docs/CODE.md): where things live, and how to change the database
- [What the site promises](docs/RULES.md)
- [Design system](docs/DESIGN.md)
