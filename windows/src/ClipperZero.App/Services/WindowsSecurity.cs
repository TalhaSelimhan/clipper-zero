using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using ClipperZero.Core;
using Windows.Security.Credentials.UI;

namespace ClipperZero.App.Services;

/// <summary>Only the same Windows user on the same PC can read the key back.</summary>
internal sealed class DpapiKeyProtector : IKeyProtector
{
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}

/// <summary>Face, fingerprint or PIN.</summary>
/// <param name="ownerWindow">Gives the window that the prompt belongs to.</param>
internal sealed class WindowsHelloAuthenticator(Func<nint> ownerWindow) : IAuthenticator
{
    public async Task<bool> AuthenticateAsync(string reason)
    {
        try
        {
            if (await UserConsentVerifier.CheckAvailabilityAsync() != UserConsentVerifierAvailability.Available)
            {
                OfferSetup();
                return false;
            }
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(ownerWindow(), reason);
            return result == UserConsentVerificationResult.Verified;
        }
        catch (Exception error)
        {
            // Whatever goes wrong here, the answer has to be no.
            Trace.TraceError($"Windows Hello failed: {error}");
            return false;
        }
    }

    private static void OfferSetup()
    {
        var answer = MessageBox.Show(
            "Secure items are unlocked with Windows Hello, which is not set up on this PC. A PIN is enough.\n\nOpen the sign-in options now?",
            "Clipper Zero", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (answer == MessageBoxResult.Yes)
            Process.Start(new ProcessStartInfo("ms-settings:signinoptions") { UseShellExecute = true })?.Dispose();
    }
}
