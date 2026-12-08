namespace JNotes.Contracts.Api;

/// <summary>Stable machine-readable <see cref="ApiProblem.Code"/> values.</summary>
public static class ApiErrorCodes
{
    public const string NoteNotFound = "note_not_found";
    public const string NoteAccessDenied = "note_access_denied";
    public const string UnsupportedImage = "unsupported_image";
    public const string ImageTooLarge = "image_too_large";
    public const string DuplicateEmail = "duplicate_email";
    public const string InvalidEmail = "invalid_email";
    public const string InvalidOperation = "invalid_operation";
    public const string IncorrectPassword = "incorrect_password";
    public const string ReauthRequired = "reauth_required";
    public const string PasswordPolicy = "password_policy";
    public const string TooManyAttempts = "too_many_attempts";
    public const string Validation = "validation";
    public const string SaveConflict = "save_conflict";
    public const string Antiforgery = "antiforgery";
    public const string AccountNotFound = "account_not_found";
    public const string TokenNotFound = "token_not_found";
    public const string ServerError = "server_error";
}
