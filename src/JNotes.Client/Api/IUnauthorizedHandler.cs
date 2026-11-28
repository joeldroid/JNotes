namespace JNotes.Client.Api;

/// <summary>Told when the server answers 401: the session ended (cookie expired, user deleted or role changed).</summary>
public interface IUnauthorizedHandler
{
    void OnUnauthorized();
}
