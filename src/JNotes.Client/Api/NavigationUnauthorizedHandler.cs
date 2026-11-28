using JNotes.Client.Auth;
using Microsoft.AspNetCore.Components;

namespace JNotes.Client.Api;

/// <summary>Sends the browser to <c>/login</c> with a full page load (a stale session must not linger in memory).</summary>
public sealed class NavigationUnauthorizedHandler(NavigationManager navigation) : IUnauthorizedHandler
{
    public void OnUnauthorized() =>
        navigation.NavigateTo(LoginUrl.For(navigation.ToBaseRelativePath(navigation.Uri)), forceLoad: true);
}
