using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core.Images;

/// <summary>Stores images in a directory outside the web root.</summary>
public sealed class LocalImageStore(IOptions<ImageStorageOptions> options, IHostEnvironment environment) : IImageStore
{
    private readonly string directory = options.Value.LocalDirectory is { Length: > 0, } configured
        ? configured
        : Path.Combine(DefaultParent(environment.ContentRootPath, Environment.GetEnvironmentVariable), "product-images");

    /// <summary>On Azure App Service, publishing can wipe the site's own folder, so photos go in the storage that is kept.</summary>
    public static string DefaultParent(string contentRoot, Func<string, string?> variable) =>
        variable("WEBSITE_INSTANCE_ID") is { Length: > 0 } && variable("HOME") is { Length: > 0 } home
            ? Path.Combine(home, "data")
            : contentRoot;

    public async Task SaveAsync(string name, Stream content, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        // Write to a temporary file first so a half-written photo is never served.
        string path = PathFor(name);
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                await content.CopyToAsync(file, cancellationToken);
            }

            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Task<Stream?> OpenReadAsync(string name, CancellationToken cancellationToken = default)
    {
        string path = PathFor(name);
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        if (Directory.Exists(directory))
        {
            File.Delete(PathFor(name));
        }

        return Task.CompletedTask;
    }

    private string PathFor(string name) =>
        ImageUploads.IsStorableName(name)
            ? Path.Combine(directory, name)
            : throw new ArgumentException("Invalid image name.", nameof(name));
}