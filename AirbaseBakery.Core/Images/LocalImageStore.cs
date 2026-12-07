using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core.Images;

/// <summary>Stores images in a directory outside the web root.</summary>
public sealed class LocalImageStore(IOptions<ImageStorageOptions> options, IHostEnvironment environment) : IImageStore
{
    private readonly string directory = options.Value.LocalDirectory is { Length: > 0, } configured
        ? configured
        : Path.Combine(environment.ContentRootPath, "product-images");

    public async Task SaveAsync(string name, Stream content, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        await using var file = new FileStream(
            PathFor(name),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            true);
        await content.CopyToAsync(file, cancellationToken);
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
        File.Delete(PathFor(name));
        return Task.CompletedTask;
    }

    private string PathFor(string name) =>
        ImageUploads.IsValidName(name)
            ? Path.Combine(directory, name)
            : throw new ArgumentException("Invalid image name.", nameof(name));
}