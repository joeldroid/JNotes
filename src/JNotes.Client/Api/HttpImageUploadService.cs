namespace JNotes.Client.Api;

/// <inheritdoc cref="IImageUploadService"/>
public sealed class HttpImageUploadService(JNotesApiClient api) : IImageUploadService
{
    public async Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default)
    {
        var bytes = await ImageBuffer.ReadAsync(content, cancellationToken);
        return (await api.UploadImageAsync(ApiRoutes.Images, bytes, cancellationToken: cancellationToken)).FileName;
    }
}
