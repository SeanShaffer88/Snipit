using System.Security.Cryptography;
using Microsoft.Win32;
using Snipit.Core;

namespace Snipit;

/// <summary>
/// The per-user, per-machine key behind the workflow trust hash (Core WorkflowTrust). Created once
/// and wrapped with DPAPI (CurrentUser), so the stored bytes are useless copied to another user
/// or machine. Where it is kept depends on the copy: an installed copy uses HKCU — keys written
/// by older builds sit there as the raw 32 bytes, and the first read of one migrates it (same
/// key, re-stored wrapped), so existing installs keep their approvals. A portable copy
/// (AppPaths.Portable) keeps the wrapped key in a file inside its own data folder instead, so
/// running portable writes nothing to the host registry and the key travels with the folder.
/// If the store cannot be read or written, or a wrapped value cannot be unwrapped, the key is
/// random for this run only, so every settings file reads as changed: it fails closed, never open.
/// </summary>
internal static class TrustKey
{
    private const string KeyPath = @"Software\Snipit";
    private const string ValueName = "TrustKey";
    private const string FileName = "trust.key";
    private static byte[]? _key;

    public static byte[] Get()
    {
        if (_key is not null) return _key;
        return _key = AppPaths.Portable ? GetPortable() : GetInstalled();
    }

    private static byte[] GetInstalled()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (k.GetValue(ValueName) is byte[] existing)
            {
                if (existing.Length == WorkflowTrust.KeyBytes)
                {
                    // Legacy (pre-DPAPI) value: the raw key itself. Keep using it and
                    // re-store it wrapped, so the approval it backs stays valid.
                    StoreInstalled(k, existing);
                    return existing;
                }
                return Unwrap(existing);
            }
            var fresh = RandomNumberGenerator.GetBytes(WorkflowTrust.KeyBytes);
            StoreInstalled(k, fresh);
            return fresh;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or CryptographicException)
        {
            return FailClosed(ex);
        }
    }

    private static byte[] GetPortable()
    {
        string path = Path.Combine(AppPaths.DataDir, FileName);
        try
        {
            if (File.Exists(path))
            {
                byte[] existing = File.ReadAllBytes(path);
                if (existing.Length == WorkflowTrust.KeyBytes)
                {
                    // Same legacy shape as the registry store: raw bytes written by a
                    // build that did not wrap yet. Keep the key, re-store it wrapped.
                    StorePortable(path, existing);
                    return existing;
                }
                return Unwrap(existing);
            }
            var fresh = RandomNumberGenerator.GetBytes(WorkflowTrust.KeyBytes);
            StorePortable(path, fresh);
            return fresh;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or CryptographicException)
        {
            return FailClosed(ex);
        }
    }

    private static byte[] Unwrap(byte[] wrapped)
    {
        var unwrapped = ProtectedData.Unprotect(wrapped, null, DataProtectionScope.CurrentUser);
        if (unwrapped.Length == WorkflowTrust.KeyBytes) return unwrapped;
        // Wrong shape after unwrap: treat as unavailable (fail closed below).
        throw new CryptographicException("Stored trust key has an unexpected shape.");
    }

    private static byte[] FailClosed(Exception ex)
    {
        Log.Warn("Trust key unavailable (" + ex.Message + "); workflow settings will read as changed this run.");
        return RandomNumberGenerator.GetBytes(WorkflowTrust.KeyBytes);
    }

    private static void StoreInstalled(RegistryKey k, byte[] key) =>
        k.SetValue(ValueName, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser), RegistryValueKind.Binary);

    private static void StorePortable(string path, byte[] key)
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        File.WriteAllBytes(path, ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
    }
}
