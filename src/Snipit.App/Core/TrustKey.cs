using System.Security.Cryptography;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// The per-user, per-machine key behind the workflow trust hash (Core WorkflowTrust). Created once,
/// kept in HKCU — wrapped with DPAPI (CurrentUser), so the stored bytes are useless copied to
/// another user or machine. Keys written by older builds sit in the registry as the raw
/// 32 bytes; the first read of one migrates it (same key, re-stored wrapped), so existing
/// installs keep their approvals. If the registry cannot be read or written, or a wrapped
/// value cannot be unwrapped, the key is random for this run only, so every settings file
/// reads as changed: it fails closed, never open.
/// </summary>
internal static class TrustKey
{
    private const string KeyPath = @"Software\Snipit";
    private const string ValueName = "TrustKey";
    private static byte[]? _key;

    public static byte[] Get()
    {
        if (_key is not null) return _key;
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (k.GetValue(ValueName) is byte[] existing)
            {
                if (existing.Length == WorkflowTrust.KeyBytes)
                {
                    // Legacy (pre-DPAPI) value: the raw key itself. Keep using it and
                    // re-store it wrapped, so the approval it backs stays valid.
                    Store(k, existing);
                    return _key = existing;
                }
                var unwrapped = ProtectedData.Unprotect(existing, null, DataProtectionScope.CurrentUser);
                if (unwrapped.Length == WorkflowTrust.KeyBytes) return _key = unwrapped;
                // Wrong shape after unwrap: treat as unavailable (fail closed below).
                throw new CryptographicException("Stored trust key has an unexpected shape.");
            }
            var fresh = RandomNumberGenerator.GetBytes(WorkflowTrust.KeyBytes);
            Store(k, fresh);
            return _key = fresh;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or CryptographicException)
        {
            Log.Warn("Trust key unavailable (" + ex.Message + "); workflow settings will read as changed this run.");
            return _key = RandomNumberGenerator.GetBytes(WorkflowTrust.KeyBytes);
        }
    }

    private static void Store(RegistryKey k, byte[] key) =>
        k.SetValue(ValueName, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser), RegistryValueKind.Binary);
}
