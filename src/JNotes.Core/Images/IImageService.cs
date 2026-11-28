using JNotes.Core.Storage;

namespace JNotes.Core.Images;

/// <summary>
/// Image upload/serving for whoever the current user is (implicit, like <c>INoteService</c> — see
/// <c>ICurrentUserContext</c>), so callers can't name another user's folder.
/// </summary>
public interface IImageService : IImageUploadService
{
    /// <summary>The current user's image, or <c>null</c> — including for another user's file name.</summary>
    Task<ImageContent?> OpenAsync(string fileName, CancellationToken cancellationToken = default);
}
