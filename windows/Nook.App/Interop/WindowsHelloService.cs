using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Nook.App.Interop;

internal enum WindowsHelloAvailability
{
    AvailableBiometric,
    AvailableWindowsSecurity,
    Unavailable
}

internal sealed record WindowsHelloStatus(
    WindowsHelloAvailability Availability,
    string DisplayLabel,
    string Detail)
{
    public bool IsAvailable => Availability != WindowsHelloAvailability.Unavailable;
}

internal sealed record WindowsHelloResult(
    bool Verified,
    bool Cancelled,
    string Message);

/// <summary>
/// Optional local presence verification using Windows Biometric Framework (winbio.dll) and
/// native Windows Security credentials (credui.dll + advapi32.dll LogonUserW).
/// Zero extra NuGet or WinRT SDK dependencies so macOS/Linux cross-compilation stays warning-free.
/// Security boundary: gates Device-DPAPI unlock only; Zero-Key Master Password vaults always require the Master Password.
/// </summary>
internal static class WindowsHelloService
{
    private const uint WinBioTypeFingerprint = 0x00000008;
    private const uint WinBioTypeFacialFeatures = 0x00000002;
    private const uint WinBioPoolSystem = 1;
    private const uint WinBioFlagDefault = 0x00000000;
    private const uint WinBioIdTypeSid = 3;
    private const byte WinBioSubTypeAny = 0xFF;
    private const int WinBioECanceled = unchecked((int)0x80098008);

    private const uint CredUiWinEnumerateCurrentUser = 0x00000200;
    private const uint ErrorSuccess = 0;
    private const uint ErrorCancelled = 1223;
    private const int ErrorLogonTypeNotGranted = 1385;
    private const int Logon32LogonInteractive = 2;
    private const int Logon32LogonNetwork = 3;
    private const int Logon32ProviderDefault = 0;
    private const int SecurityMaxSidSize = 68;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int CbSize;
        public IntPtr HwndParent;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? MessageText;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? CaptionText;
        public IntPtr Banner;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinBioIdentitySid
    {
        public uint Type;
        public uint SidSize;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = SecurityMaxSidSize)]
        public byte[] SidData;
    }

    [DllImport("winbio.dll")]
    private static extern int WinBioEnumBiometricUnits(
        uint factor,
        out IntPtr unitSchemaArray,
        out nuint unitCount);

    [DllImport("winbio.dll")]
    private static extern int WinBioOpenSession(
        uint factor,
        uint poolType,
        uint flags,
        IntPtr unitArray,
        nuint unitCount,
        IntPtr databaseId,
        out uint sessionHandle);

    [DllImport("winbio.dll")]
    private static extern int WinBioVerify(
        uint sessionHandle,
        ref WinBioIdentitySid identity,
        byte subFactor,
        out uint unitId,
        [MarshalAs(UnmanagedType.U1)] out bool match,
        out uint rejectDetail);

    [DllImport("winbio.dll")]
    private static extern int WinBioCloseSession(uint sessionHandle);

    [DllImport("winbio.dll")]
    private static extern int WinBioFree(IntPtr address);

    [DllImport("credui.dll", CharSet = CharSet.Unicode)]
    private static extern uint CredUIPromptForWindowsCredentialsW(
        ref CredUiInfo uiInfo,
        uint authError,
        ref uint authPackage,
        IntPtr inAuthBuffer,
        uint inAuthBufferSize,
        out IntPtr outAuthBuffer,
        out uint outAuthBufferSize,
        [MarshalAs(UnmanagedType.Bool)] ref bool save,
        uint flags);

    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredUnPackAuthenticationBufferW(
        uint flags,
        IntPtr authBuffer,
        uint authBufferSize,
        [Out] char[] userName,
        ref uint maxUserName,
        [Out] char[] domainName,
        ref uint maxDomainName,
        [Out] char[] password,
        ref uint maxPassword);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUserW(
        string lpszUsername,
        string? lpszDomain,
        string lpszPassword,
        int dwLogonType,
        int dwLogonProvider,
        out IntPtr phToken);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static WindowsHelloStatus CheckAvailability()
    {
        if (!OperatingSystem.IsWindows() || Environment.OSVersion.Version.Major < 10)
        {
            return new WindowsHelloStatus(
                WindowsHelloAvailability.Unavailable,
                "Unavailable",
                "Windows Hello / Windows Security unlock requires Windows 10 or Windows 11.");
        }

        if (HasBiometricUnit(WinBioTypeFingerprint) || HasBiometricUnit(WinBioTypeFacialFeatures))
        {
            return new WindowsHelloStatus(
                WindowsHelloAvailability.AvailableBiometric,
                "Windows Hello Ready",
                "Verifies your local biometric presence (or Windows Security credentials) before loading a DPAPI-protected vault.");
        }

        try
        {
            if (NativeLibrary.TryLoad("credui.dll", out var handle))
            {
                NativeLibrary.Free(handle);
                return new WindowsHelloStatus(
                    WindowsHelloAvailability.AvailableWindowsSecurity,
                    "Windows Security Ready",
                    "Verifies your current Windows account via the native Windows Security prompt before loading a DPAPI-protected vault.");
            }
        }
        catch
        {
            // Fall through to unavailable.
        }

        return new WindowsHelloStatus(
            WindowsHelloAvailability.Unavailable,
            "Unavailable",
            "No Windows Hello or Windows Security credential provider was detected on this PC.");
    }

    public static Task<WindowsHelloResult> VerifyUserAsync(IntPtr ownerHwnd, string reason) =>
        Task.Run(() => VerifyUserCore(ownerHwnd, reason));

    private static WindowsHelloResult VerifyUserCore(IntPtr ownerHwnd, string reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new WindowsHelloResult(false, false, "Windows Hello is only available on Windows.");
        }

        // 1. Prefer native Windows Biometric Framework when a fingerprint or facial unit is available.
        if (TryVerifyWithBiometricFactor(WinBioTypeFingerprint, out var fpResult))
        {
            return fpResult;
        }
        if (TryVerifyWithBiometricFactor(WinBioTypeFacialFeatures, out var faceResult))
        {
            return faceResult;
        }

        // 2. Fallback to native Windows Security credential prompt verified against the current Windows user.
        return VerifyWithWindowsCredentialPrompt(ownerHwnd, reason);
    }

    private static bool HasBiometricUnit(uint factor)
    {
        var schemaArray = IntPtr.Zero;
        try
        {
            var hr = WinBioEnumBiometricUnits(factor, out schemaArray, out var count);
            return hr == 0 && count > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (schemaArray != IntPtr.Zero)
            {
                try { _ = WinBioFree(schemaArray); } catch { }
            }
        }
    }

    private static bool TryVerifyWithBiometricFactor(uint factor, out WindowsHelloResult result)
    {
        result = new WindowsHelloResult(false, false, string.Empty);
        if (!HasBiometricUnit(factor)) return false;

        uint sessionHandle = 0;
        try
        {
            using var currentIdentity = WindowsIdentity.GetCurrent();
            var userSid = currentIdentity.User;
            if (userSid is null || userSid.BinaryLength > SecurityMaxSidSize)
            {
                return false;
            }

            var sidBytes = new byte[SecurityMaxSidSize];
            userSid.GetBinaryForm(sidBytes, 0);

            var openHr = WinBioOpenSession(factor, WinBioPoolSystem, WinBioFlagDefault, IntPtr.Zero, 0, IntPtr.Zero, out sessionHandle);
            if (openHr != 0 || sessionHandle == 0)
            {
                return false;
            }

            var bioIdentity = new WinBioIdentitySid
            {
                Type = WinBioIdTypeSid,
                SidSize = (uint)userSid.BinaryLength,
                SidData = sidBytes
            };

            var verifyHr = WinBioVerify(sessionHandle, ref bioIdentity, WinBioSubTypeAny, out _, out var match, out _);
            if (verifyHr == 0 && match)
            {
                result = new WindowsHelloResult(true, false, "Verified with Windows Hello.");
                return true;
            }
            if (verifyHr == WinBioECanceled)
            {
                result = new WindowsHelloResult(false, true, "Windows Hello verification was cancelled.");
                return true;
            }

            // Other biometric errors (e.g., not enrolled / sensor busy) fall through to Windows Security prompt.
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (sessionHandle != 0)
            {
                try { _ = WinBioCloseSession(sessionHandle); } catch { }
            }
        }
    }

    private static WindowsHelloResult VerifyWithWindowsCredentialPrompt(IntPtr ownerHwnd, string reason)
    {
        var uiInfo = new CredUiInfo
        {
            CbSize = Marshal.SizeOf<CredUiInfo>(),
            HwndParent = ownerHwnd,
            CaptionText = "Nook — Windows Security",
            MessageText = reason,
            Banner = IntPtr.Zero
        };

        uint authPackage = 0;
        var save = false;
        var outAuthBuffer = IntPtr.Zero;
        uint outAuthBufferSize = 0;

        var userBuf = new char[256];
        var domainBuf = new char[256];
        var passBuf = new char[512];

        try
        {
            var ret = CredUIPromptForWindowsCredentialsW(
                ref uiInfo,
                0,
                ref authPackage,
                IntPtr.Zero,
                0,
                out outAuthBuffer,
                out outAuthBufferSize,
                ref save,
                CredUiWinEnumerateCurrentUser);

            if (ret == ErrorCancelled)
            {
                return new WindowsHelloResult(false, true, "Windows Security verification was cancelled.");
            }
            if (ret != ErrorSuccess || outAuthBuffer == IntPtr.Zero || outAuthBufferSize == 0)
            {
                return new WindowsHelloResult(false, false, $"Windows Security verification did not complete (code {ret}).");
            }

            var userLen = (uint)userBuf.Length;
            var domainLen = (uint)domainBuf.Length;
            var passLen = (uint)passBuf.Length;

            if (!CredUnPackAuthenticationBufferW(
                    0,
                    outAuthBuffer,
                    outAuthBufferSize,
                    userBuf,
                    ref userLen,
                    domainBuf,
                    ref domainLen,
                    passBuf,
                    ref passLen))
            {
                return new WindowsHelloResult(false, false, "Could not verify the returned Windows Security credential. Enter your Windows password in the prompt or disable Windows Hello unlock.");
            }

            var rawUser = ExtractNullTerminated(userBuf);
            var domain = ExtractNullTerminated(domainBuf);
            var password = ExtractNullTerminated(passBuf);

            if (string.IsNullOrEmpty(rawUser) || string.IsNullOrEmpty(password))
            {
                return new WindowsHelloResult(false, false, "Windows account credential verification failed. Vault remains locked.");
            }

            var normalizedUser = NormalizeAccountName(rawUser, ref domain);
            if (!string.Equals(normalizedUser, Environment.UserName, StringComparison.OrdinalIgnoreCase))
            {
                return new WindowsHelloResult(false, false, "The verified account does not match the signed-in Windows user. Vault remains locked.");
            }

            var token = IntPtr.Zero;
            try
            {
                var logonDomain = string.IsNullOrWhiteSpace(domain) ? "." : domain;
                var verified = LogonUserW(normalizedUser, logonDomain, password, Logon32LogonNetwork, Logon32ProviderDefault, out token);
                if (!verified && Marshal.GetLastWin32Error() == ErrorLogonTypeNotGranted)
                {
                    verified = LogonUserW(normalizedUser, logonDomain, password, Logon32LogonInteractive, Logon32ProviderDefault, out token);
                }

                return verified
                    ? new WindowsHelloResult(true, false, "Verified with Windows Security.")
                    : new WindowsHelloResult(false, false, "Windows could not verify your credentials. Vault remains locked.");
            }
            finally
            {
                if (token != IntPtr.Zero)
                {
                    _ = CloseHandle(token);
                }
            }
        }
        catch (Exception ex)
        {
            return new WindowsHelloResult(false, false, $"Windows Security verification failed: {ex.Message}");
        }
        finally
        {
            Array.Clear(userBuf);
            Array.Clear(domainBuf);
            Array.Clear(passBuf);
            if (outAuthBuffer != IntPtr.Zero)
            {
                ZeroUnmanagedMemory(outAuthBuffer, outAuthBufferSize);
                Marshal.FreeCoTaskMem(outAuthBuffer);
            }
        }
    }

    private static string ExtractNullTerminated(char[] buffer)
    {
        var idx = Array.IndexOf(buffer, '\0');
        return idx >= 0 ? new string(buffer, 0, idx) : new string(buffer);
    }

    private static string NormalizeAccountName(string rawUser, ref string domain)
    {
        var slash = rawUser.IndexOf('\\');
        if (slash >= 0)
        {
            if (string.IsNullOrWhiteSpace(domain))
            {
                domain = rawUser[..slash];
            }
            return rawUser[(slash + 1)..];
        }
        var at = rawUser.IndexOf('@');
        if (at >= 0)
        {
            return rawUser[..at];
        }
        return rawUser;
    }

    private static void ZeroUnmanagedMemory(IntPtr ptr, uint byteCount)
    {
        if (ptr == IntPtr.Zero || byteCount == 0) return;
        var zeros = new byte[Math.Min(4096, (int)Math.Min(byteCount, int.MaxValue))];
        long offset = 0;
        while (offset < byteCount)
        {
            var chunk = (int)Math.Min(zeros.Length, byteCount - offset);
            Marshal.Copy(zeros, 0, IntPtr.Add(ptr, (int)offset), chunk);
            offset += chunk;
        }
    }
}
