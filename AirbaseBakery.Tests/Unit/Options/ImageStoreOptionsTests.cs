using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;

[TestFixture]
[Category("Unit")]
public class ImageStoreOptionsTests
{
    private static ValidateOptionsResult Run(ImageStorageOptions options) =>
        new ImageStorageOptionsValidator().Validate(null, options);

    [Test]
    public void ValidLocalOptionsPass() => Run(new ImageStorageOptions()).Succeeded.Should().BeTrue();

    [Test]
    public void MaximumSupportedMaxPhotoBytesPasses() =>
        Run(new ImageStorageOptions { MaxPhotoBytes = int.MaxValue, }).Succeeded.Should().BeTrue();

    [Test]
    public void AzureBlobWithHttpsUriPasses() =>
        Run(
                new ImageStorageOptions
                {
                    Provider = ImageStorageOptions.AzureBlob,
                    BlobServiceUri = "https://account.blob.core.windows.net"
                })
            .Succeeded.Should()
            .BeTrue();

    [Test]
    public void AzureBlobWithConnectionStringPasses() =>
        Run(
                new ImageStorageOptions
                {
                    Provider = ImageStorageOptions.AzureBlob,
                    BlobConnectionString = "UseDevelopmentStorage=true"
                })
            .Succeeded.Should()
            .BeTrue();

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase((long)int.MaxValue + 1)]
    public void OutOfRangeMaxPhotoBytesFails(long maxPhotoBytes)
    {
        ValidateOptionsResult result = Run(new ImageStorageOptions { MaxPhotoBytes = maxPhotoBytes, });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Images:MaxPhotoBytes");
    }

    [Test]
    public void UnsupportedProviderFails()
    {
        ValidateOptionsResult result = Run(new ImageStorageOptions { Provider = "S3", });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Images:Provider");
    }

    [Test]
    public void AzureBlobWithoutCredentialsFails()
    {
        ValidateOptionsResult result = Run(new ImageStorageOptions { Provider = ImageStorageOptions.AzureBlob, });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("BlobServiceUri or Images:BlobConnectionString");
    }

    [Test]
    public void AzureBlobWithNonHttpsUriFails()
    {
        ValidateOptionsResult result = Run(
            new ImageStorageOptions
            {
                Provider = ImageStorageOptions.AzureBlob,
                BlobServiceUri = "http://account.blob.core.windows.net"
            });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Images:BlobServiceUri");
    }

    [Test]
    public void AzureBlobWithBlankContainerNameFails()
    {
        ValidateOptionsResult result = Run(
            new ImageStorageOptions
            {
                Provider = ImageStorageOptions.AzureBlob,
                BlobConnectionString = "UseDevelopmentStorage=true",
                ContainerName = " "
            });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Images:ContainerName");
    }
}