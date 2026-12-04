// ============================================================
//  Dpapi.cs
//
//  Encrypts and decrypts the values in secrets.json with Windows DPAPI.
//  Same call and the same entropy SqlDance has always used, so values
//  can be moved from SqlDance's secrets.json to SqlCatalog's as they are
//  (no re-entry). A value can only be read by the same Windows user on
//  the same machine (CurrentUser scope), or by any user on that machine
//  (LocalMachine scope).
//
//  2026-12-04  LDB/Claude - Protect added (SqlCatalog writes secrets now); public
// ============================================================

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SqlCatalog;

[SupportedOSPlatform("windows")]
public static class Dpapi
{
    // Must match SqlDance exactly, or values moved over from it could not be read. Never change it.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DEV_Refresh_V3/secrets/v1");

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private const int CRYPTPROTECT_LOCAL_MACHINE = 0x4;

    public static string Protect(string plainText, SecretScope scope)
    {
        byte[] input = Encoding.UTF8.GetBytes(plainText);
        int flags = CRYPTPROTECT_UI_FORBIDDEN | (scope == SecretScope.LocalMachine ? CRYPTPROTECT_LOCAL_MACHINE : 0);
        return Convert.ToBase64String(Transform(input, flags, protect: true));
    }

    public static string Unprotect(string base64)
    {
        byte[] input = Convert.FromBase64String(base64);
        return Encoding.UTF8.GetString(Transform(input, CRYPTPROTECT_UI_FORBIDDEN, protect: false));
    }

    private static byte[] Transform(byte[] data, int flags, bool protect)
    {
        var inBlob = new DATA_BLOB();
        var entropyBlob = new DATA_BLOB();
        var outBlob = new DATA_BLOB();
        try
        {
            inBlob = ToBlob(data);
            entropyBlob = ToBlob(Entropy);

            bool ok = protect
                ? CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, flags, ref outBlob);
            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    protect
                        ? "The password could not be encrypted."
                        : "The password could not be decrypted. It was probably stored by a different Windows user or on another machine.");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (entropyBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(entropyBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    private static DATA_BLOB ToBlob(byte[] data)
    {
        var blob = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        Marshal.Copy(data, 0, blob.pbData, data.Length);
        return blob;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn, string? szDataDescr, ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
