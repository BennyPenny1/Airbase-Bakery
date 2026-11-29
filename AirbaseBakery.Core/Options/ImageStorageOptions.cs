namespace AirbaseBakery.Core.Options;

/// <summary>Uploaded image storage. Bound from "Images".</summary>
public sealed class ImageStorageOptions
{
    public const string Section = "Images";
    public const string Local = "Local";
    public const string AzureBlob = "AzureBlob";
    public const long DefaultMaxPhotoBytes = 10 * 1024 * 1024;

    public long MaxPhotoBytes { get; set; } = DefaultMaxPhotoBytes;
    public string Provider { get; set; } = Local;

    /// <summary>Directory for the local store; defaults to "product-images" under the content root.</summary>
    public string? LocalDirectory { get; set; }

    /// <summary>Blob service URI (used with managed identity), e.g. https://account.blob.core.windows.net.</summary>
    public string? BlobServiceUri { get; set; }

    public string? BlobConnectionString { get; set; }
    public string ContainerName { get; set; } = "images";
}