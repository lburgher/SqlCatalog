// ============================================================
//  Dpapi.cs
//
//  Decrypts SqlDance's secrets.json values. Same Windows DPAPI call and the
//  same entropy as SqlDance.Core/Security/Dpapi.cs, so a password entered in
//  SqlDance can be read here -- by the same Windows user on the same machine
//  (CurrentUser scope), or by any user on that machine (LocalMachine scope).
// ============================================================

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace SqlCatalog;

[SupportedOSPlatform("windows")]
internal static class Dpapi
{
    // Must match SqlDance exactly, or nothing it stored can be read.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DEV_Refresh_V3/secrets/v1");

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    public static string Unprotect(string base64)
    {
        byte[] input = Convert.FromBase64String(base64);

        var inBlob = new DATA_BLOB();
        var entropyBlob = new DATA_BLOB();
        var outBlob = new DATA_BLOB();
        try
        {
            inBlob = ToBlob(input);
            entropyBlob = ToBlob(Entropy);

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, ref outBlob))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "The secret could not be decrypted. It was probably stored by a different Windows user or on another machine.");

            byte[] result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return Encoding.UTF8.GetString(result);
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
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn, IntPtr ppszDataDescr, ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
