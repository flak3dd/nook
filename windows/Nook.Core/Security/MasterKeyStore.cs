using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Nook.Core.Security;

public interface IMasterKeyStore
{
    byte[] LoadOrCreateKey();
    /// <summary>Returns the existing device key, or null. Never creates a key.</summary>
    byte[]? TryLoadKey();
    void DeleteKey();
}

/// <summary>
/// Protects the vault's 256-bit AES key using Windows DPAPI (CryptProtectData / CryptUnprotectData,
/// bound strictly to the current Windows user login session on this machine—the exact Windows equivalent
/// of macOS Keychain kSecAttrAccessibleWhenUnlockedThisDeviceOnly).
/// </summary>
public sealed class DpapiMasterKeyStore : IMasterKeyStore
{
    private static readonly byte[] Entropy = "com.nook.app.windows.dpapi.v2"u8.ToArray();
    private readonly string _keyFilePath;

    public DpapiMasterKeyStore(string? keyFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(keyFilePath))
        {
            _keyFilePath = keyFilePath;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _keyFilePath = Path.Combine(localAppData, "Nook", "master.dpapi");
        }
    }

    public byte[]? TryLoadKey()
    {
        if (!File.Exists(_keyFilePath)) return null;
        var encrypted = File.ReadAllBytes(_keyFilePath);
        var key = UnprotectBytes(encrypted);
        if (key.Length != 32)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new CryptographicException("Stored DPAPI master key had an unexpected length.");
        }
        return key;
    }

    public byte[] LoadOrCreateKey()
    {
        var existing = TryLoadKey();
        if (existing is not null) return existing;

        var generated = RandomNumberGenerator.GetBytes(32);
        var dir = Path.GetDirectoryName(_keyFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var protectedBlob = ProtectBytes(generated);
        var tempPath = _keyFilePath + ".tmp";
        File.WriteAllBytes(tempPath, protectedBlob);
        File.Move(tempPath, _keyFilePath, overwrite: true);
        return generated;
    }

    public void DeleteKey()
    {
        if (File.Exists(_keyFilePath))
        {
            File.Delete(_keyFilePath);
        }
    }

    private static byte[] ProtectBytes(byte[] plaintext)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI requires Windows.");
        }
        return DpapiNative.Protect(plaintext, Entropy);
    }

    private static byte[] UnprotectBytes(byte[] protectedBlob)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI requires Windows.");
        }
        return DpapiNative.Unprotect(protectedBlob, Entropy);
    }
}

internal static class DpapiNative
{
    private const uint CryptprotectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static byte[] Protect(byte[] plaintext, byte[] entropy)
    {
        var inHandle = GCHandle.Alloc(plaintext, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DataBlob { cbData = plaintext.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref dataIn, "Nook Vault Key", ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out var dataOut))
            {
                throw new CryptographicException($"CryptProtectData failed with Win32 error {Marshal.GetLastWin32Error()}.");
            }
            try
            {
                var result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                LocalFree(dataOut.pbData);
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }

    public static byte[] Unprotect(byte[] protectedBytes, byte[] entropy)
    {
        var inHandle = GCHandle.Alloc(protectedBytes, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DataBlob { cbData = protectedBytes.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DataBlob { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CryptprotectUiForbidden, out var dataOut))
            {
                throw new CryptographicException($"CryptUnprotectData failed with Win32 error {Marshal.GetLastWin32Error()}.");
            }
            try
            {
                var result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                LocalFree(dataOut.pbData);
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }
}

public sealed class InMemoryMasterKeyStore : IMasterKeyStore
{
    private readonly object _gate = new();
    private byte[]? _key;

    public InMemoryMasterKeyStore(byte[]? initialKey = null)
    {
        _key = initialKey?.ToArray();
    }

    public bool HasStoredKey
    {
        get { lock (_gate) return _key is not null; }
    }

    public byte[]? TryLoadKey()
    {
        lock (_gate) return _key?.ToArray();
    }

    public byte[] LoadOrCreateKey()
    {
        lock (_gate)
        {
            _key ??= RandomNumberGenerator.GetBytes(32);
            return _key.ToArray();
        }
    }

    public void DeleteKey()
    {
        lock (_gate)
        {
            if (_key is not null) CryptographicOperations.ZeroMemory(_key);
            _key = null;
        }
    }
}
