using AirbaseBakery.Core.Options;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AirbaseBakery.Core.Images;

/// <summary>
/// Stores images in a private Azure Blob Storage container. Images are always streamed through the app
/// (see the /media endpoint) so hidden product photos stay private. Authenticates with managed identity
/// (<see cref="ImageStorageOptions.BlobServiceUri"/>) or, for local testing, a connection string.
/// </summary>
public sealed class AzureBlobImageStore : IImageStore
{
    private readonly BlobContainerClient container;
    private volatile bool containerExists;

    public AzureBlobImageStore(IOptions<ImageStorageOptions> options)
    {
        ImageStorageOptions settings = options.Value;
        BlobServiceClient service = !string.IsNullOrWhiteSpace(settings.BlobConnectionString)
            ? new BlobServiceClient(settings.BlobConnectionString)
            : new BlobServiceClient(
                new Uri(
                    settings.BlobServiceUri ??
                    throw new InvalidOperationException(
                        "Images:BlobServiceUri or Images:BlobConnectionString is required for Azure Blob storage.")),
                new DefaultAzureCredential());
        container = service.GetBlobContainerClient(settings.ContainerName);
    }

    public async Task SaveAsync(string name, Stream content, CancellationToken cancellationToken = default)
    {
        if (!containerExists)
        {
            await container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
            containerExists = true; // only remembered once it worked, so an outage doesn't block photos until a restart
        }

        await container.GetBlobClient(Validate(name))
            .UploadAsync(
                content,
                new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders
                        { ContentType = ImageUploads.GetContentType(name), CacheControl = "public, max-age=31536000, immutable", },
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All, }
                },
                cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken = default)
    {
        try
        {
            return await container.GetBlobClient(Validate(name)).OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public Task DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        container.GetBlobClient(Validate(name)).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    private static string Validate(string name) =>
        ImageUploads.IsStorableName(name) ? name : throw new ArgumentException("Invalid image name.", nameof(name));
}