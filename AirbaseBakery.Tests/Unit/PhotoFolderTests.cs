using AirbaseBakery.Core.Images;

namespace AirbaseBakery.Tests.Unit;

public class PhotoFolderTests
{
    [Test]
    public void OnAzurePhotosAreKeptOutsideTheFolderThatPublishingReplaces()
    {
        var azure = new Dictionary<string, string?> { ["WEBSITE_INSTANCE_ID"] = "abc", ["HOME"] = "/home" };

        LocalImageStore.DefaultParent("/home/site/wwwroot", azure.GetValueOrDefault).Should().Be(Path.Combine("/home", "data"));
        LocalImageStore.DefaultParent("/app", _ => null).Should().Be("/app");
    }
}
