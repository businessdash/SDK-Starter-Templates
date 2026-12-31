using System.Windows;
using System.Windows.Controls;
using BusinessDash.Wpf;

namespace BdStarter.Views;

/// <summary>The SDK's sign-in screen, joined to this app: which site, which buttons, and
/// where the session goes. Made when it's shown, so a second sign-in starts empty.</summary>
public sealed class SignInHost : ContentControl
{
    public SignInHost()
    {
        Focusable = false;
        IsVisibleChanged += (_, _) => Arrange();
        DataContextChanged += (_, _) => Arrange();
    }

    private void Arrange()
    {
        if (!IsVisible || DataContext is not AccountScreen { App: { } app } || app.SignInBackend() is not { } backend)
        {
            Content = null;
            return;
        }

        if (Content is not null) return;
        var screen = new BdSignIn { Backend = backend, Client = app.Client, Providers = app.Settings.OAuthProviders };
        screen.SignedIn += (_, session) => app.Account.Adopt(session);
        Content = screen;
    }
}
