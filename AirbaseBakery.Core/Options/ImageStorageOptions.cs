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

public sealed class ImageStorageOptionsValidator : IValidateOptions<ImageStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, ImageStorageOptions options)
    {
        var errors = new List<string>();

        if (options.MaxPhotoBytes <= 0 || options.MaxPhotoBytes > int.MaxValue)
        {
            errors.Add("Images:MaxPhotoBytes must be between 1 and 2147483647 bytes.");
        }

        bool isLocal = options.Provider.Equals(ImageStorageOptions.Local, StringComparison.OrdinalIgnoreCase);
        bool isBlob = options.Provider.Equals(ImageStorageOptions.AzureBlob, StringComparison.OrdinalIgnoreCase);

        if (!isLocal && !isBlob)
        {
            errors.Add(
                $"Images:Provider '{options.Provider}' is not supported. " +
                $"Use {ImageStorageOptions.Local} or {ImageStorageOptions.AzureBlob}.");
        }

        if (isBlob)
        {
            bool hasUri = !string.IsNullOrWhiteSpace(options.BlobServiceUri);
            bool hasConnectionString = !string.IsNullOrWhiteSpace(options.BlobConnectionString);

            if (!hasUri && !hasConnectionString)
            {
                errors.Add(
                    "Images:Provider is AzureBlob, so Images:BlobServiceUri or Images:BlobConnectionString is required.");
            }

            if (hasUri &&
                !(Uri.TryCreate(options.BlobServiceUri!.Trim(), UriKind.Absolute, out Uri? uri) &&
                  uri.Scheme == Uri.UriSchemeHttps))
            {
                errors.Add("Images:BlobServiceUri must be an https:// URI.");
            }

            if (string.IsNullOrWhiteSpace(options.ContainerName))
            {
                errors.Add("Images:ContainerName is required for AzureBlob.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}