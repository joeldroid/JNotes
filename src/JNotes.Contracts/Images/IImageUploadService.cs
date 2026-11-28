namespace JNotes.Contracts.Images;

/// <summary>
/// Uploading an image for the current user (implicit, like <c>INoteService</c>). Core implements it on the server
/// (<c>IImageService</c>); the browser-side client implements it over the HTTP API.
/// </summary>
public interface IImageUploadService
{
    /// <summary>Stores the image in the current user's <c>images/</c> folder and returns its generated file name.</summary>
    /// <exception cref="UnsupportedImageException">The data isn't a supported image format.</exception>
    /// <exception cref="ImageTooLargeException">The data exceeds <see cref="ImageFormat.MaxBytes"/>.</exception>
    Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default);
}
