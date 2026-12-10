using System.Text.Json;
using System.Text.Json.Serialization;
using JNotes.Contracts.Agents;
using JNotes.Contracts.Notes;
using JNotes.Contracts.Sharing;
using JNotes.Contracts.Users;

namespace JNotes.Contracts.Api;

/// <summary>
/// Source-generated JSON for every type that crosses the <c>/api</c> boundary (trim-safe in the browser, and the
/// one contract both ends serialize with). Enums are written as their names.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SessionInfo))]
[JsonSerializable(typeof(CreateNoteRequest))]
[JsonSerializable(typeof(AutosaveNoteRequest))]
[JsonSerializable(typeof(ImageUploadResult))]
[JsonSerializable(typeof(SetShareRequest))]
[JsonSerializable(typeof(UpdateProfileRequest))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(SetThemeRequest))]
[JsonSerializable(typeof(SetPasswordAuthRequest))]
[JsonSerializable(typeof(SetImageCleanupIntervalRequest))]
[JsonSerializable(typeof(CreateUserRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(AdminOverview))]
[JsonSerializable(typeof(AdminUser))]
[JsonSerializable(typeof(IReadOnlyList<AdminUser>))]
[JsonSerializable(typeof(List<AdminUser>))]
[JsonSerializable(typeof(AdminRescanResult))]
[JsonSerializable(typeof(AdminImageCleanupResult))]
[JsonSerializable(typeof(CreateApiTokenRequest))]
[JsonSerializable(typeof(CreatedApiToken))]
[JsonSerializable(typeof(ApiProblem))]
[JsonSerializable(typeof(Note))]
[JsonSerializable(typeof(NoteWithAccess))]
[JsonSerializable(typeof(IReadOnlyList<NoteSummary>))]
[JsonSerializable(typeof(List<NoteSummary>))]
[JsonSerializable(typeof(IReadOnlyList<TrashedNoteSummary>))]
[JsonSerializable(typeof(List<TrashedNoteSummary>))]
[JsonSerializable(typeof(IReadOnlyList<NoteShareEntry>))]
[JsonSerializable(typeof(List<NoteShareEntry>))]
[JsonSerializable(typeof(IReadOnlyList<ShareRecipientCandidate>))]
[JsonSerializable(typeof(List<ShareRecipientCandidate>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<ApiTokenInfo>))]
[JsonSerializable(typeof(List<ApiTokenInfo>))]
[JsonSerializable(typeof(MyAccount))]
public sealed partial class JNotesJsonContext : JsonSerializerContext;
