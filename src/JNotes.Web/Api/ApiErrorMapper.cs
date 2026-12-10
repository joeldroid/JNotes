using JNotes.Contracts.Api;

namespace JNotes.Web.Api;

/// <summary>
/// Maps the domain exceptions Core throws to an HTTP status and a stable <see cref="ApiErrorCodes"/> value. Pure, so it's
/// unit-tested directly. <see cref="InvalidOperationException"/> and <see cref="IOException"/> are deliberately not
/// mapped here: their meaning depends on the endpoint (an <c>InvalidOperationException</c> is a user-facing 400 on the
/// profile and share endpoints but a bug anywhere else), so those endpoints catch them locally.
/// The mapped exception's <c>Message</c> is sent to the browser verbatim as the problem <c>detail</c> (see
/// <see cref="ApiExceptionFilter"/>). Only map JNotes-owned exception types whose messages are written for the user and
/// never contain paths, hosts, connection strings or other internals. If such an exception ever needs to carry internals,
/// map it with a fixed detail instead.
/// </summary>
internal static class ApiErrorMapper
{
    /// <summary>The status and code for <paramref name="exception"/>, or <c>null</c> when it isn't a known domain exception.</summary>
    public static (int Status, string Code)? Map(Exception exception) => exception switch
    {
        NoteNotFoundException => (StatusCodes.Status404NotFound, ApiErrorCodes.NoteNotFound),
        NoteAccessDeniedException => (StatusCodes.Status403Forbidden, ApiErrorCodes.NoteAccessDenied),
        UnsupportedImageException => (StatusCodes.Status415UnsupportedMediaType, ApiErrorCodes.UnsupportedImage),
        ImageTooLargeException => (StatusCodes.Status413PayloadTooLarge, ApiErrorCodes.ImageTooLarge),
        DuplicateEmailException => (StatusCodes.Status409Conflict, ApiErrorCodes.DuplicateEmail),
        InvalidEmailException => (StatusCodes.Status400BadRequest, ApiErrorCodes.InvalidEmail),
        IncorrectPasswordException => (StatusCodes.Status400BadRequest, ApiErrorCodes.IncorrectPassword),
        ReauthenticationRequiredException => (StatusCodes.Status403Forbidden, ApiErrorCodes.ReauthRequired),
        ApiTokenValidationException => (StatusCodes.Status400BadRequest, ApiErrorCodes.Validation),
        PasswordPolicyException => (StatusCodes.Status400BadRequest, ApiErrorCodes.PasswordPolicy),
        TooManyAttemptsException => (StatusCodes.Status429TooManyRequests, ApiErrorCodes.TooManyAttempts),
        AdminRequiredException => (StatusCodes.Status403Forbidden, ApiErrorCodes.AdminRequired),
        UserNotFoundException => (StatusCodes.Status404NotFound, ApiErrorCodes.UserNotFound),
        DuplicateUsernameException => (StatusCodes.Status409Conflict, ApiErrorCodes.DuplicateUsername),
        InvalidUsernameException => (StatusCodes.Status400BadRequest, ApiErrorCodes.InvalidUsername),
        CannotDeleteSelfException => (StatusCodes.Status400BadRequest, ApiErrorCodes.CannotDeleteSelf),
        CannotDeleteLastAdminException => (StatusCodes.Status409Conflict, ApiErrorCodes.CannotDeleteLastAdmin),
        AdminValidationException => (StatusCodes.Status400BadRequest, ApiErrorCodes.Validation),
        ImageCleanupFailedException => (StatusCodes.Status500InternalServerError, ApiErrorCodes.ImageCleanupFailed),
        UserDeleteFailedException => (StatusCodes.Status500InternalServerError, ApiErrorCodes.UserDeleteFailed),
        NotesRescanFailedException => (StatusCodes.Status500InternalServerError, ApiErrorCodes.RescanFailed),
        _ => null,
    };
}
