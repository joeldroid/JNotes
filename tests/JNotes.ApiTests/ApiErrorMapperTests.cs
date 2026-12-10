using JNotes.Contracts.Api;
using JNotes.Web.Api;

namespace JNotes.ApiTests;

public class ApiErrorMapperTests
{
    public static TheoryData<Exception, int, string> Mapped => new()
    {
        { new NoteNotFoundException(Guid.NewGuid()), 404, ApiErrorCodes.NoteNotFound },
        { new NoteAccessDeniedException(Guid.NewGuid(), "no"), 403, ApiErrorCodes.NoteAccessDenied },
        { new UnsupportedImageException(), 415, ApiErrorCodes.UnsupportedImage },
        { new ImageTooLargeException(), 413, ApiErrorCodes.ImageTooLarge },
        { new DuplicateEmailException("a@b.c"), 409, ApiErrorCodes.DuplicateEmail },
        { new InvalidEmailException("nope"), 400, ApiErrorCodes.InvalidEmail },
        { new IncorrectPasswordException(), 400, ApiErrorCodes.IncorrectPassword },
        { new ReauthenticationRequiredException(), 403, ApiErrorCodes.ReauthRequired },
        { new PasswordPolicyException("too short"), 400, ApiErrorCodes.PasswordPolicy },
        { new TooManyAttemptsException(TimeSpan.FromMinutes(15)), 429, ApiErrorCodes.TooManyAttempts },
        { new AdminRequiredException(), 403, ApiErrorCodes.AdminRequired },
        { new UserNotFoundException(), 404, ApiErrorCodes.UserNotFound },
        { new DuplicateUsernameException("taken"), 409, ApiErrorCodes.DuplicateUsername },
        { new InvalidUsernameException("Upper"), 400, ApiErrorCodes.InvalidUsername },
        { new CannotDeleteSelfException(), 400, ApiErrorCodes.CannotDeleteSelf },
        { new CannotDeleteLastAdminException(), 409, ApiErrorCodes.CannotDeleteLastAdmin },
        { new AdminValidationException("check the form"), 400, ApiErrorCodes.Validation },
        { new ImageCleanupFailedException(), 500, ApiErrorCodes.ImageCleanupFailed },
        { new UserDeleteFailedException(), 500, ApiErrorCodes.UserDeleteFailed },
        { new NotesRescanFailedException(), 500, ApiErrorCodes.RescanFailed },
    };

    [Theory]
    [MemberData(nameof(Mapped))]
    public void Domain_exceptions_map_to_their_status_and_code(Exception exception, int status, string code)
    {
        Assert.Equal((status, code), ApiErrorMapper.Map(exception));
    }

    [Theory]
    [MemberData(nameof(Mapped))]
    public void Mapped_exceptions_are_JNotes_Contracts_types(Exception exception, int status, string code)
    {
        // A mapped exception's Message is sent to the browser as the problem detail (see ApiErrorMapper): only
        // JNotes-owned types with user-facing messages may be mapped.
        _ = (status, code);
        Assert.Same(typeof(Note).Assembly, exception.GetType().Assembly);
    }

    [Fact]
    public void Endpoint_specific_and_unknown_exceptions_are_not_mapped()
    {
        Assert.Null(ApiErrorMapper.Map(new InvalidOperationException("endpoint decides")));
        Assert.Null(ApiErrorMapper.Map(new IOException("endpoint decides")));
        Assert.Null(ApiErrorMapper.Map(new NullReferenceException()));
    }
}
