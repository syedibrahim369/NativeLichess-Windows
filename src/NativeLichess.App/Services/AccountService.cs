using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using NativeLichess.Lichess;
using NativeLichess.Lichess.Models;
using NativeLichess.Lichess.OAuth;

namespace NativeLichess.Services;

/// <summary>
/// The signed-in Lichess account: sign in through the browser (OAuth with PKCE) or with a pasted
/// personal API token, restore the saved token at startup, and sign out.
/// Used from the UI thread; awaits resume there, so property changes are safe to bind to.
/// </summary>
public sealed class AccountService : INotifyPropertyChanged
{
    private CancellationTokenSource? _signIn;

    public static AccountService Current { get; } = new();

    /// <summary>The one Lichess client the whole app shares (it holds the token).</summary>
    public LichessClient Client { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public User? Account { get; private set => Set(ref field, value, nameof(IsSignedIn)); }

    public bool IsSignedIn => Account is not null;

    /// <summary>True while restoring, signing in or checking a token.</summary>
    public bool IsWorking { get; private set => Set(ref field, value); }

    /// <summary>True while waiting for the user to finish signing in in the browser.</summary>
    public bool IsWaitingForBrowser { get; private set => Set(ref field, value); }

    public string? Error { get; private set => Set(ref field, value); }

    /// <summary>
    /// Permissions the app needs that the signed-in token lacks (empty when it has them all, or
    /// when they could not be checked). Personal tokens made without ticking them end up here.
    /// </summary>
    public IReadOnlyList<string> MissingScopes { get; private set => Set(ref field, value, nameof(LacksPlayScopes)); } = [];

    /// <summary>The token can't create games or challenges.</summary>
    public bool LacksPlayScopes => MissingScopes.Contains("board:play") || MissingScopes.Contains("challenge:write");

    /// <summary>Whether the token has a permission (assumed yes when it couldn't be checked).</summary>
    public bool HasScope(string scope) => !MissingScopes.Contains(scope);

    private async Task CheckScopesAsync()
    {
        try
        {
            var scopes = await Client.TokenScopesAsync();
            MissingScopes = scopes is null ? [] : LichessOAuth.Scopes.Where(s => !scopes.Contains(s)).ToList();
        }
        catch (LichessException)
        {
            // Not worth an error: requests that need a missing scope explain it themselves.
        }
    }

    /// <summary>Loads the saved token, if any, and checks it with Lichess.</summary>
    public async Task RestoreAsync()
    {
        string? token;
        try
        {
            token = await Task.Run(CredentialStore.Load);
        }
        catch (Win32Exception ex)
        {
            Error = $"Could not read the saved sign-in: {ex.Message}";
            return;
        }
        if (string.IsNullOrEmpty(token)) return;

        Client.Token = token;
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (Client.Token is null) return;
        IsWorking = true;
        try
        {
            Account = await Client.AccountAsync();
            Error = null;
            await CheckScopesAsync();
        }
        catch (LichessException ex) when (ex.IsUnauthorized)
        {
            ClearLocal();
            Error = "Your Lichess session expired. Please sign in again.";
        }
        catch (LichessException ex)
        {
            // Offline or Lichess unavailable: keep the token and try again later.
            Error = ex.Message;
        }
        finally
        {
            IsWorking = false;
        }
    }

    /// <summary>Opens lichess.org in the browser and waits (up to 5 minutes) for the user to approve.</summary>
    public async Task SignInWithBrowserAsync()
    {
        CancelSignIn();
        Error = null;
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        _signIn = cts;
        IsWorking = true;
        IsWaitingForBrowser = true;
        try
        {
            using var listener = new LoopbackRedirectListener();
            string verifier = LichessOAuth.RandomString(64);
            string state = LichessOAuth.RandomString(24);
            var url = LichessOAuth.AuthorizationUrl(listener.RedirectUri, LichessOAuth.ChallengeFor(verifier), state);
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });

            var result = await listener.WaitForCallbackAsync(cts.Token);
            IsWaitingForBrowser = false;

            if (result["error"] is string error)
            {
                // "access_denied" means the user pressed Cancel on lichess.org: not worth an error message.
                if (error != "access_denied") Error = result["error_description"] ?? error;
                return;
            }
            if (result["state"] != state || result["code"] is not string code)
            {
                Error = "Sign-in failed: Lichess returned an unexpected response.";
                return;
            }

            string token = await LichessOAuth.ExchangeCodeAsync(Client, code, verifier, listener.RedirectUri, cts.Token);
            await UseTokenCoreAsync(token);
        }
        catch (OperationCanceledException)
        {
            // CancelSignIn clears _signIn before cancelling, so a cancellation that still finds our
            // own source here came from the 5-minute timer.
            if (_signIn == cts && !IsSignedIn) Error = "Sign-in timed out. Please try again.";
        }
        catch (LichessException ex)
        {
            Error = ex.Message;
        }
        catch (Exception ex) when (ex is Win32Exception or System.Net.Sockets.SocketException)
        {
            Error = $"Could not start sign-in: {ex.Message}";
        }
        finally
        {
            if (_signIn == cts)
            {
                _signIn = null;
                IsWorking = false;
                IsWaitingForBrowser = false;
            }
            cts.Dispose();
        }
    }

    /// <summary>Stops waiting for the browser.</summary>
    public void CancelSignIn()
    {
        var cts = _signIn;
        _signIn = null;
        if (cts is null) return;
        cts.Cancel();
        IsWorking = false;
        IsWaitingForBrowser = false;
    }

    /// <summary>Signs in with a personal API token pasted by the user.</summary>
    public async Task UseTokenAsync(string token)
    {
        token = token.Trim();
        if (token.Length == 0) return;
        CancelSignIn(); // a browser sign-in may still be waiting in the background
        Error = null;
        IsWorking = true;
        try
        {
            await UseTokenCoreAsync(token);
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task UseTokenCoreAsync(string token)
    {
        string? previous = Client.Token;
        Client.Token = token;
        try
        {
            Account = await Client.AccountAsync();
        }
        catch (LichessException ex)
        {
            Client.Token = previous;
            Error = ex.IsUnauthorized ? "That token didn't work. Check that you copied all of it." : ex.Message;
            return;
        }

        try
        {
            await Task.Run(() => CredentialStore.Save(token));
            Error = null;
        }
        catch (Win32Exception ex)
        {
            Error = $"Signed in, but the token could not be saved for next time: {ex.Message}";
        }
        await CheckScopesAsync();
    }

    public async Task SignOutAsync()
    {
        IsWorking = true;
        try
        {
            if (Client.Token is not null)
            {
                try { await Client.RevokeTokenAsync(); }
                catch (LichessException) { } // Signing out locally still works when offline.
            }
            ClearLocal();
            Error = null;
        }
        finally
        {
            IsWorking = false;
        }
    }

    private void ClearLocal()
    {
        Client.Token = null;
        Account = null;
        MissingScopes = [];
        try { CredentialStore.Delete(); }
        catch (Win32Exception) { }
    }

    private void Set<T>(ref T field, T value, string? also = null, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (also is not null) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(also));
    }
}
