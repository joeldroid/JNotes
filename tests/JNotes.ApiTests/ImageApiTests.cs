using System.Net;
using System.Net.Http.Headers;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class ImageApiTests(ApiAppFixture app)
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private static ByteArrayContent Octets(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return content;
    }

    private static byte[] Png(int length = 64)
    {
        var bytes = new byte[length];
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        header.CopyTo(bytes, 0);
        return bytes;
    }

    [Fact]
    public async Task A_png_upload_is_stored_and_served_back_from_the_callers_folder()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await alice.SendAsync(HttpMethod.Post, "/api/images", Octets(Png()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await ApiTestClient.ReadAsync<ImageUploadResult>(response);

        Assert.True(ImageFormat.IsStoredFileName(result.FileName));
        var served = await alice.GetAsync($"/images/{result.FileName}");
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);

        // Another user's folder is a 404, never alice's file.
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/images/{result.FileName}")).StatusCode);
    }

    [Fact]
    public async Task Text_bytes_are_415_unsupported_image()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await alice.SendAsync(HttpMethod.Post, "/api/images", Octets("definitely not an image"u8.ToArray()));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.UnsupportedMediaType, ApiErrorCodes.UnsupportedImage, response);
    }

    [Fact]
    public async Task An_image_over_the_cap_is_413_image_too_large()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await alice.SendAsync(HttpMethod.Post, "/api/images", Octets(Png(ImageFormat.MaxBytes + 1)));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.ImageTooLarge, response);
    }

    [Fact]
    public async Task Upload_without_the_antiforgery_header_is_400()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await alice.SendAsync(HttpMethod.Post, "/api/images", Octets(Png()), csrf: false);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }

    [Fact]
    public async Task An_Edit_recipients_upload_lands_in_the_owners_folder()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var note = await alice.CreateNoteAsync(Unique("image-edit-"));
        await alice.ShareAsync(note.Id, app.Bob, NoteSharePermission.Edit);

        var response = await bob.SendAsync(HttpMethod.Post, $"/api/notes/{note.Id}/images", Octets(Png()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = await ApiTestClient.ReadAsync<ImageUploadResult>(response);

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/images/{result.FileName}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/images/{result.FileName}")).StatusCode);
    }

    [Fact]
    public async Task A_Read_recipient_may_not_upload_and_a_stranger_gets_404()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var stranger = await ApiTestClient.SignInAsync(app, app.Admin);
        var note = await alice.CreateNoteAsync(Unique("image-read-"));
        await alice.ShareAsync(note.Id, app.Bob, NoteSharePermission.Read);

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Forbidden,
            ApiErrorCodes.NoteAccessDenied,
            await bob.SendAsync(HttpMethod.Post, $"/api/notes/{note.Id}/images", Octets(Png())));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.NotFound,
            ApiErrorCodes.NoteNotFound,
            await stranger.SendAsync(HttpMethod.Post, $"/api/notes/{note.Id}/images", Octets(Png())));
    }
}
