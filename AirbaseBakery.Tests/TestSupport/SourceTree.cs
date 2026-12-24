namespace AirbaseBakery.Tests.TestSupport;

/// <summary>Finds the website's source files, for tests that check what isn't compiled.</summary>
public static class SourceTree
{
    public static string Website()
    {
        for (DirectoryInfo? folder = new(TestContext.CurrentContext.TestDirectory); folder is not null; folder = folder.Parent)
        {
            string website = Path.Combine(folder.FullName, "AirbaseBakery.UI");
            if (Directory.Exists(Path.Combine(website, "wwwroot")))
            {
                return website;
            }
        }

        Assert.Ignore("Needs the source folder.");
        return string.Empty;
    }
}
