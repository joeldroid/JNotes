namespace JNotes.Client.Api;

internal static class ImageBuffer
{
    /// <summary>
    /// Reads the whole upload into memory (so a stale-antiforgery retry can resend it), refusing anything over
    /// <see cref="ImageFormat.MaxBytes"/> without reading the rest.
    /// </summary>
    public static async Task<byte[]> ReadAsync(Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > ImageFormat.MaxBytes)
            {
                throw new ImageTooLargeException();
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
